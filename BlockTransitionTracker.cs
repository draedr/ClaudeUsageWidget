namespace ClaudeUsageWidget;

public enum BlockEvent
{
    None,
    /// <summary>The 5-hour block we knew about has reached its reset time.</summary>
    Ended,
    /// <summary>A new 5-hour block appeared after the previous one ended (or after an idle period).</summary>
    Started,
    /// <summary>Both at once, e.g. the machine slept through the reset and a new block was already running.</summary>
    EndedAndStarted
}

/// <summary>
/// Detects 5-hour block transitions from the local clock and from fetched snapshots.
/// Pure logic (no UI): each transition is reported exactly once.
/// </summary>
public sealed class BlockTransitionTracker
{
    /// <summary>Reset times within this distance are treated as the same block (backend rounding/recompute).</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(2);

    private bool _initialized;
    private DateTimeOffset? _knownResetsAt; // null = no active block
    private bool _endedReported;

    /// <summary>Reset instant of the block currently being tracked, if any.</summary>
    public DateTimeOffset? KnownResetsAt => _knownResetsAt;

    /// <summary>Call frequently (every second). Returns <see cref="BlockEvent.Ended"/> once when the clock passes the reset.</summary>
    public BlockEvent OnClock(DateTimeOffset nowUtc)
    {
        if (_knownResetsAt is { } resetsAt && !_endedReported && nowUtc >= resetsAt)
        {
            _endedReported = true;
            return BlockEvent.Ended;
        }
        return BlockEvent.None;
    }

    /// <summary>Call after each successful fetch. The first call only establishes a baseline.</summary>
    public BlockEvent OnSnapshot(UsageSnapshot snapshot, DateTimeOffset nowUtc)
    {
        // A missing (MaxValue) or already-passed reset time means there is no running block.
        DateTimeOffset? newResetsAt =
            snapshot.FiveHourResetsAt != DateTimeOffset.MaxValue && snapshot.FiveHourResetsAt > nowUtc
                ? snapshot.FiveHourResetsAt
                : null;

        if (!_initialized)
        {
            _initialized = true;
            _knownResetsAt = newResetsAt;
            _endedReported = false;
            return BlockEvent.None;
        }

        var previous = _knownResetsAt;
        bool previousPending = previous is not null && !_endedReported;

        // Same block as before (allowing for small drift): just track the latest value.
        if (newResetsAt is { } n && previous is { } p && (n - p).Duration() <= Tolerance)
        {
            _knownResetsAt = n;
            return BlockEvent.None;
        }

        if (newResetsAt is null)
        {
            _knownResetsAt = null;
            _endedReported = false;
            // Block disappeared before the clock tick reported it (e.g. polled right after resume).
            return previousPending ? BlockEvent.Ended : BlockEvent.None;
        }

        // A different reset time than the one we track.
        if (previousPending && nowUtc < previous!.Value)
        {
            // Our block hasn't ended yet, so this is the backend moving the reset, not a new block.
            _knownResetsAt = newResetsAt;
            return BlockEvent.None;
        }

        _knownResetsAt = newResetsAt;
        _endedReported = false;
        return previousPending ? BlockEvent.EndedAndStarted : BlockEvent.Started;
    }
}

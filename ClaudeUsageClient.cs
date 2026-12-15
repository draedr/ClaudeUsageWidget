using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClaudeUsageWidget;

public sealed class UsageSnapshot
{
    /// <summary>Current 5-hour block utilization percent (precise, e.g. 55.3).</summary>
    public double FiveHourPercent { get; init; }
    /// <summary>UTC instant the 5-hour block resets.</summary>
    public DateTimeOffset FiveHourResetsAt { get; init; }
    /// <summary>7-day rolling utilization percent (precise).</summary>
    public double SevenDayPercent { get; init; }
    /// <summary>UTC instant the 7-day window resets.</summary>
    public DateTimeOffset SevenDayResetsAt { get; init; }
    /// <summary>Raw response for debugging/probe.</summary>
    [JsonIgnore]
    public string RawJson { get; init; } = "";
    /// <summary>When this snapshot was fetched (local time).</summary>
    public DateTimeOffset FetchedAt { get; init; } = DateTimeOffset.Now;

    public TimeSpan TimeUntilFiveHourReset => HasActiveFiveHourBlock
        ? FiveHourResetsAt - DateTimeOffset.UtcNow
        : TimeSpan.Zero;

    /// <summary>False when the API reported no reset time (no block running, e.g. after an idle period).</summary>
    public bool HasActiveFiveHourBlock => FiveHourResetsAt != DateTimeOffset.MaxValue;
}

public sealed class ClaudeUsageClient
{
    private readonly ClaudeAuthService _auth;

    public ClaudeUsageClient(ClaudeAuthService auth) => _auth = auth;

    /// <summary>
    /// GET /api/oauth/usage?skip_spend=1 — the endpoint Claude Code itself uses
    /// (verified live 2026-12-14). Utilization + reset times for both windows.
    /// </summary>
    public async Task<UsageSnapshot> GetUsageAsync(CancellationToken ct = default)
    {
        var json = await _auth.GetWithAuthAsync("api/oauth/usage?skip_spend=1", ct);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        DateTimeOffset GetResets(string section)
        {
            if (root.TryGetProperty(section, out var s) &&
                s.ValueKind == JsonValueKind.Object &&
                s.TryGetProperty("resets_at", out var r) &&
                r.ValueKind == JsonValueKind.String)
            {
                return DateTimeOffset.Parse(r.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            }
            return DateTimeOffset.MaxValue;
        }

        double GetPrecise(string section)
        {
            if (root.TryGetProperty(section, out var s) && s.ValueKind == JsonValueKind.Object)
            {
                if (s.TryGetProperty("utilization_precise", out var p) && p.ValueKind == JsonValueKind.Number)
                {
                    return p.GetDouble();
                }
                if (s.TryGetProperty("utilization", out var u) && u.ValueKind == JsonValueKind.Number)
                {
                    return u.GetDouble();
                }
            }
            return 0;
        }

        return new UsageSnapshot
        {
            FiveHourPercent = GetPrecise("five_hour"),
            FiveHourResetsAt = GetResets("five_hour"),
            SevenDayPercent = GetPrecise("seven_day"),
            SevenDayResetsAt = GetResets("seven_day"),
            RawJson = json,
            FetchedAt = DateTimeOffset.Now
        };
    }
}



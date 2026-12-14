using Microsoft.Win32;

namespace ClaudeUsageWidget;

/// <summary>
/// WinForms application context owning the tray icon, timers, and popup window.
/// </summary>
public sealed class WidgetContext : ApplicationContext
{
    private readonly ClaudeAuthService _auth = new();
    private readonly ClaudeUsageClient _client;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _pollTimer = new();
    private readonly System.Windows.Forms.Timer _uiTimer = new();
    private UsagePopupForm? _popup;
    private UsageSnapshot? _lastSnapshot;
    private WidgetState _state = WidgetState.Loading;
    private string _statusMessage = "Fetching usage…";
    private Icon? _currentIcon;
    private string? _currentIconKey;
    private DateTime _nextRetry = DateTime.MinValue;
    private readonly Random _jitter = new();

    public enum WidgetState { Loading, Ok, Error }

    public WidgetContext()
    {
        _client = new ClaudeUsageClient(_auth);
        _auth.AuthFailed += OnAuthFailed;

        _currentIcon = IconFactory.BuildPlaceholderIcon();
        _currentIconKey = "loading";
        _trayIcon = new NotifyIcon
        {
            Text = "Claude usage: loading…",
            Icon = _currentIcon,
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };
        _trayIcon.MouseClick += TrayIconOnMouseClick;

        _pollTimer.Interval = 5 * 60 * 1000;
        _pollTimer.Tick += async (_, _) => await PollAsync();
        _pollTimer.Start();

        _uiTimer.Interval = 1000;
        _uiTimer.Tick += (_, _) => OnTick();
        _uiTimer.Start();

        SystemEvents.PowerModeChanged += OnPowerChanged;
        SystemEvents.SessionEnded += OnSessionEnded;

        _ = PollAsync();
    }

    // ---------- polling ----------

    private async Task PollAsync()
    {
        if (DateTime.UtcNow < _nextRetry)
        {
            return; // backoff window
        }

        try
        {
            var snapshot = await _client.GetUsageAsync();
            _lastSnapshot = snapshot;
            _state = WidgetState.Ok;
            _statusMessage = $"Updated {DateTime.Now:HH:mm:ss}";
            Render();
        }
        catch (Exception ex)
        {
            _state = WidgetState.Error;
            _statusMessage = ex.Message;
            _nextRetry = DateTime.UtcNow.AddMinutes(2);
            Render();
        }
    }

    private void OnAuthFailed(string message)
    {
        _state = WidgetState.Error;
        _statusMessage = message + "  Run 'claude' to re-authenticate.";
        _nextRetry = DateTime.UtcNow.AddMinutes(5);
        Render();
    }

    // ---------- UI ----------

    private void OnTick()
    {
        Render();
        if (_popup is { Visible: true })
        {
            _popup.Update(_lastSnapshot, _state, _statusMessage);
        }
    }

    private void Render()
    {
        var snapshot = _lastSnapshot;
        switch (_state)
        {
            case WidgetState.Loading:
                _trayIcon.Text = "Claude usage: loading…";
                SwapIcon("loading", IconFactory.BuildPlaceholderIcon);
                break;
            case WidgetState.Error:
                _trayIcon.Text = TruncateTooltip("Claude usage: error — see popup");
                SwapIcon("error", IconFactory.BuildErrorIcon);
                break;
            case WidgetState.Ok when snapshot is not null:
                var remaining = snapshot.TimeUntilFiveHourReset;
                var text = $"Claude {snapshot.FiveHourPercent:F0}% · resets in {FormatDuration(remaining)}";
                _trayIcon.Text = TruncateTooltip(text);
                var five = snapshot.FiveHourPercent;
                var seven = snapshot.SevenDayPercent;
                SwapIcon(FormattableString.Invariant($"ring:{five:F1}:{seven:F1}"),
                    () => IconFactory.BuildRingIcon(five, seven));
                break;
        }
    }

    private void TrayIconOnMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            TogglePopup();
        }
    }

    private void TogglePopup()
    {
        if (_popup is { Visible: true })
        {
            _popup.Hide();
        }
        else
        {
            _popup ??= new UsagePopupForm(() => _ = PollAsync());
            _popup.Update(_lastSnapshot, _state, _statusMessage);
            PositionPopupNearTray(_popup);
            _popup.Show();
            _popup.Activate();
        }
    }

    private void PositionPopupNearTray(Form popup)
    {
        var screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        var working = screen.WorkingArea;
        // Taskbar default is bottom; top taskbar also handled.
        bool taskbarBottom = working.Bottom < screen.Bounds.Bottom || working.Height >= screen.Bounds.Height;
        int x = working.Right - popup.Width - 12;
        int y = taskbarBottom ? working.Bottom - popup.Height : working.Top + 12;
        popup.Location = new Point(Math.Max(x, working.Left), y);
    }

    private void SwapIcon(string key, Func<Icon> build)
    {
        // Render() runs every second; only rebuild the icon when its look changes.
        if (_currentIcon is not null && key == _currentIconKey)
        {
            return;
        }

        var newIcon = build();
        _currentIconKey = key;
        var old = _currentIcon;
        _trayIcon.Icon = newIcon;
        _currentIcon = newIcon;
        if (old is not null)
        {
            old.Dispose();
        }
    }

    private void OnPowerChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _nextRetry = DateTime.MinValue;
            _ = PollAsync();
        }
    }

    private void OnSessionEnded(object? sender, SessionEndedEventArgs e)
    {
        ExitThread();
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        var refresh = new ToolStripMenuItem("Refresh now");
        refresh.Click += async (_, _) => { _nextRetry = DateTime.MinValue; await PollAsync(); };
        menu.Items.Add(refresh);
        menu.Items.Add(new ToolStripSeparator());
        var exit = new ToolStripMenuItem("Exit");
        exit.Click += (_, _) => ExitThread();
        menu.Items.Add(exit);
        return menu;
    }

    private static string TruncateTooltip(string s) => s.Length <= 63 ? s : s[..63];

    internal static string FormatDuration(TimeSpan t) => t < TimeSpan.Zero
        ? "0m"
        : $"{(int)t.TotalHours}h {t.Minutes}m";

    protected override void ExitThreadCore()
    {
        _pollTimer.Stop();
        _uiTimer.Stop();
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        SystemEvents.SessionEnded -= OnSessionEnded;
        _popup?.Close();
        _popup?.Dispose();
        if (_currentIcon is not null) _currentIcon.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _auth.Dispose();
        base.ExitThreadCore();
    }
}

using System.Drawing.Drawing2D;

namespace ClaudeUsageWidget;

/// <summary>
/// The flyout window shown on left-click of the tray icon:
/// a large progress ring with percentage, reset countdowns, and status text.
/// Borderless, topmost, closes when it loses focus. Works on Windows 10 and 11.
/// Styling mirrors Claude desktop's usage indicator: warm dark card, cream text,
/// terracotta accent.
/// </summary>
public sealed class UsagePopupForm : Form
{
    // Claude desktop palette
    private static readonly Color CardColor = Color.FromArgb(38, 35, 34);      // warm dark
    private static readonly Color PanelColor = Color.FromArgb(48, 45, 43);     // slightly lighter
    private static readonly Color TextColor = Color.FromArgb(240, 234, 222);  // cream
    private static readonly Color MutedColor = Color.FromArgb(160, 152, 140); // muted cream
    private static readonly Color AccentColor = Color.FromArgb(217, 119, 87);  // terracotta

    private readonly Action _refreshRequested;
    private readonly Button _refreshButton;
    private readonly Label _countdownLabel;
    private readonly Label _weeklyLabel;
    private readonly Label _statusLabel;
    private UsageSnapshot? _snapshot;

    public UsagePopupForm(Action refreshRequested)
    {
        _refreshRequested = refreshRequested;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = CardColor;
        Size = new Size(320, 430);
        DoubleBuffered = true;

        var title = new Label
        {
            Text = "Claude Usage",
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 14f, FontStyle.Bold),
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
            Location = new Point(20, 14),
            Size = new Size(200, 32)
        };
        Controls.Add(title);

        var closeButton = new Button
        {
            Text = "✕",
            ForeColor = MutedColor,
            FlatStyle = FlatStyle.Flat,
            BackColor = CardColor,          // match card: no black square
            Size = new Size(34, 34),
            Location = new Point(Width - 46, 12),
            TabStop = false,
            Font = new Font("Segoe UI", 10f)
        };
        closeButton.FlatAppearance.BorderSize = 0;
        closeButton.FlatAppearance.MouseOverBackColor = PanelColor;
        closeButton.Click += (_, _) => Hide();
        Controls.Add(closeButton);

        var ringHost = new Panel
        {
            Location = new Point(60, 56),
            Size = new Size(200, 200),
            BackColor = CardColor
        };
        Controls.Add(ringHost);

        _countdownLabel = new Label
        {
            Text = "…",
            ForeColor = TextColor,
            Font = new Font("Segoe UI", 11.5f),
            AutoSize = false,
            TextAlign = ContentAlignment.TopCenter,
            Location = new Point(20, 268),
            Size = new Size(280, 30)
        };
        Controls.Add(_countdownLabel);

        _weeklyLabel = new Label
        {
            Text = "",
            ForeColor = MutedColor,
            Font = new Font("Segoe UI", 10f),
            AutoSize = false,
            TextAlign = ContentAlignment.TopCenter,
            Location = new Point(20, 300),
            Size = new Size(280, 40)
        };
        Controls.Add(_weeklyLabel);

        _statusLabel = new Label
        {
            Text = "",
            ForeColor = Color.FromArgb(120, 113, 104),
            Font = new Font("Segoe UI", 8.5f),
            AutoSize = false,
            TextAlign = ContentAlignment.TopCenter,
            Location = new Point(20, 342),
            Size = new Size(280, 44)
        };
        Controls.Add(_statusLabel);

        _refreshButton = new Button
        {
            Text = "Refresh now",
            FlatStyle = FlatStyle.Flat,
            BackColor = PanelColor,
            ForeColor = TextColor,
            Size = new Size(130, 34),
            Location = new Point((Width - 130) / 2, 386),
            Font = new Font("Segoe UI", 9.5f)
        };
        _refreshButton.FlatAppearance.BorderSize = 0;
        _refreshButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(58, 55, 52);
        _refreshButton.Click += (_, _) => _refreshRequested();
        Controls.Add(_refreshButton);

        ringHost.Paint += RingHostOnPaint;

        // Close when the user clicks elsewhere.
        Deactivate += (_, _) => Hide();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Rounded corners on Win11; plain square on Win10 — both fine.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            NativeMethods.ApplyRoundCorners(Handle);
        }
    }

    private void RingHostOnPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var size = 200f;
        var inset = 12f;
        var diameter = size - inset * 2;
        var rect = new RectangleF(inset, inset, diameter, diameter);

        double percent = _snapshot?.FiveHourPercent ?? 0;
        var color = percent switch
        {
            >= 90 => Color.FromArgb(216, 55, 55),
            >= 75 => Color.FromArgb(230, 145, 12),
            _ => AccentColor
        };

        using (var track = new Pen(Color.FromArgb(64, 60, 57), 16f))
        {
            g.DrawArc(track, rect, 0, 360);
        }

        var sweep = (float)Math.Clamp(percent / 100.0, 0, 1) * 360f;
        if (sweep > 0)
        {
            using var pen = new Pen(color, 16f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(pen, rect, -90, sweep);
        }

        var text = $"{percent:F0}%";
        using var font = new Font("Segoe UI", 30f, FontStyle.Bold);
        using var brush = new SolidBrush(TextColor);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };
        g.DrawString(text, font, brush, new RectangleF(0, 0, size, size), format);
    }

    public void Update(UsageSnapshot? snapshot, WidgetContext.WidgetState state, string statusMessage)
    {
        _snapshot = snapshot;

        if (snapshot is not null)
        {
            var remaining = snapshot.TimeUntilFiveHourReset;
            _countdownLabel.Text = !snapshot.HasActiveFiveHourBlock
                ? "No active 5-hour block"
                : remaining <= TimeSpan.Zero
                    ? "5-hour block: resetting…"
                    : $"5-hour block resets in {WidgetContext.FormatDuration(remaining)}";
            _weeklyLabel.Text = snapshot.SevenDayResetsAt == DateTimeOffset.MaxValue
                ? $"Weekly: {snapshot.SevenDayPercent:F0}% used"
                : $"Weekly: {snapshot.SevenDayPercent:F0}% used · resets {snapshot.SevenDayResetsAt.LocalDateTime:ddd HH:mm}";
            _statusLabel.Text = statusMessage;
        }
        else
        {
            _countdownLabel.Text = state == WidgetContext.WidgetState.Error ? "Could not fetch usage" : "Loading…";
            _weeklyLabel.Text = "";
            _statusLabel.Text = statusMessage;
        }

        Invalidate(true);
    }

    internal static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        internal static void ApplyRoundCorners(IntPtr handle)
        {
            var pref = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
    }
}

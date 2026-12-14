using System.Drawing.Drawing2D;

namespace ClaudeUsageWidget;

/// <summary>
/// Renders dynamic tray icons: a circular progress ring for the 5-hour block,
/// plus error/loading states. GDI+ drawn, Windows 10/11 compatible.
/// </summary>
internal static class IconFactory
{
    // Styling follows Claude desktop's usage indicator: warm dark card, cream text,
    // terracotta accent. Severity bands keep traffic-light colors for accessibility.
    private static readonly Color OkColor = Color.FromArgb(217, 119, 87);      // Claude terracotta
    private static readonly Color WarnColor = Color.FromArgb(230, 145, 12);  // amber
    private static readonly Color CriticalColor = Color.FromArgb(216, 55, 55); // red
    private const int IconSize = 32;

    private static readonly Color TrackColor = Color.FromArgb(82, 78, 72);

    public static Icon BuildRingIcon(double fiveHourPercent, double sevenDayPercent)
    {
        var color = fiveHourPercent switch
        {
            >= 90 => CriticalColor,
            >= 75 => WarnColor,
            _ => OkColor
        };

        using var bmp = new Bitmap(IconSize, IconSize);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Thick, high-contrast ring: pen is 1/4 of the canvas, small inset.
            var inset = 3f;
            var diameter = IconSize - inset * 2;
            var rect = new RectangleF(inset, inset, diameter, diameter);

            // Track
            using (var track = new Pen(TrackColor, 7f))
            {
                g.DrawArc(track, rect, 0, 360);
            }

            // Progress arc: 0% at 12 o'clock, clockwise
            var sweep = (float)Math.Clamp(fiveHourPercent / 100.0, 0, 1) * 360f;
            if (sweep > 0)
            {
                using var pen = new Pen(color, 7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(pen, rect, -90, sweep);
            }

            // Percentage label centered inside the ring
            var label = fiveHourPercent >= 99.5 ? "99" : ((int)Math.Round(fiveHourPercent)).ToString();
            using var font = new Font("Segoe UI", label.Length > 1 ? 8.5f : 10f, FontStyle.Bold, GraphicsUnit.Point);
            var size = g.MeasureString(label, font);
            using var textBrush = new SolidBrush(Color.White);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString(label, font, textBrush, new RectangleF(0, 0, IconSize, IconSize), format);

            // Weekly indicator: outer thin arc, only when its severity differs
            var weeklyColor = sevenDayPercent >= 90 ? CriticalColor : sevenDayPercent >= 75 ? WarnColor : OkColor;
            if (weeklyColor != color)
            {
                using var weeklyPen = new Pen(weeklyColor, 2f);
                var outerRect = new RectangleF(1f, 1f, IconSize - 2f, IconSize - 2f);
                var weeklySweep = (float)Math.Clamp(sevenDayPercent / 100.0, 0, 1) * 360f;
                g.DrawArc(weeklyPen, outerRect, -90, weeklySweep);
            }
        }

        return IconFromBitmap(bmp);
    }

    public static Icon BuildErrorIcon()
    {
        using var bmp = new Bitmap(IconSize, IconSize);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(CriticalColor, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, 9, 9, IconSize - 9, IconSize - 9);
            g.DrawLine(pen, IconSize - 9, 9, 9, IconSize - 9);
        }
        return IconFromBitmap(bmp);
    }

    public static Icon BuildPlaceholderIcon()
    {
        using var bmp = new Bitmap(IconSize, IconSize);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var track = new Pen(TrackColor, 4f);
            var rect = new RectangleF(5, 5, IconSize - 10, IconSize - 10);
            g.DrawArc(track, rect, -90, 270);
        }
        return IconFromBitmap(bmp);
    }

    private static Icon IconFromBitmap(Bitmap bmp)
    {
        var ptr = bmp.GetHicon();
        try
        {
            return Icon.FromHandle(ptr);
        }
        catch
        {
            NativeMethods.DestroyIcon(ptr);
            throw;
        }
    }

    internal static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        internal static extern bool DestroyIcon(IntPtr hIcon);
    }
}

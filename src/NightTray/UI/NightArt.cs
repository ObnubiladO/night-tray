using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NightTray.UI;

/// <summary>Vector artwork shared by the flyout header, the executable icon, and the tray icon.</summary>
internal static class NightArt
{
    private static readonly Color MoonStart = Color.FromArgb(255, 0xE7, 0xB3);
    private static readonly Color MoonEnd = Color.FromArgb(255, 0xAE, 0x4F);

    public static GraphicsPath RoundedRectangle(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float diameter = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        if (diameter <= 0.5f)
        {
            path.AddRectangle(rect);
            return path;
        }

        var arc = new RectangleF(rect.X, rect.Y, diameter, diameter);
        path.AddArc(arc, 180, 90);
        arc.X = rect.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = rect.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = rect.X;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Draws the rounded app tile with its crescent moon and sparkles.</summary>
    public static void DrawAppTile(Graphics g, RectangleF rect, float cornerRadius)
    {
        var state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using var clip = RoundedRectangle(rect, cornerRadius);
            g.SetClip(clip, CombineMode.Replace);

            using (var background = new LinearGradientBrush(
                       rect,
                       Color.FromArgb(0x12, 0x1C, 0x38),
                       Color.FromArgb(0x2C, 0x1A, 0x47),
                       55f))
            {
                g.FillRectangle(background, rect);
            }

            DrawMoonArt(g, rect, MoonStart, MoonEnd, Color.FromArgb(255, 0xEE, 0xD6), glowAlpha: 58);
        }
        finally
        {
            g.Restore(state);
        }

        // A hairline stroke just inside the rounded edge.
        using var border = RoundedRectangle(new RectangleF(rect.X + 0.75f, rect.Y + 0.75f, rect.Width - 1.5f, rect.Height - 1.5f), cornerRadius - 0.75f);
        using var pen = new Pen(Color.FromArgb(46, 255, 255, 255), Math.Max(1f, rect.Width / 40f));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawPath(pen, border);
    }

    /// <summary>
    /// Draws the crescent and sparkles. The geometry is described relative to the supplied square,
    /// so the same proportions scale from a 16 px tray glyph to the header tile.
    /// </summary>
    public static void DrawMoonArt(
        Graphics g,
        RectangleF tile,
        Color moonStart,
        Color moonEnd,
        Color sparkleColor,
        int glowAlpha = 0)
    {
        float s = Math.Min(tile.Width, tile.Height);
        if (s <= 0)
        {
            return;
        }

        float x = tile.X + (tile.Width - s) * 0.5f;
        float y = tile.Y + (tile.Height - s) * 0.5f;

        // A soft warm radial glow behind the moon.
        if (glowAlpha > 0)
        {
            var glowBounds = new RectangleF(x + s * 0.06f, y + s * 0.12f, s * 0.88f, s * 0.88f);
            using var glowPath = new GraphicsPath();
            glowPath.AddEllipse(glowBounds);
            using var glowBrush = new PathGradientBrush(glowPath)
            {
                CenterColor = Color.FromArgb(glowAlpha, 255, 184, 98),
                SurroundColors = [Color.FromArgb(0, 255, 184, 98)],
                CenterPoint = new PointF(x + s * 0.45f, y + s * 0.50f),
            };
            g.FillPath(glowBrush, glowPath);
        }

        // Trace the exposed outer arc and return along the inside of the cutout.
        // The triangle between both centers and either intersection gives the two
        // half-angles. GDI+ measures clockwise from the positive x-axis.
        using var crescent = new GraphicsPath();
        float cx = x + s * 0.455f;
        float cy = y + s * 0.525f;
        float radius = s * 0.275f;
        float cutX = x + s * 0.575f;
        float cutY = y + s * 0.405f;
        float cutRadius = s * 0.245f;
        float dx = cutX - cx;
        float dy = cutY - cy;
        float distance = MathF.Sqrt(dx * dx + dy * dy);
        float axis = float.RadiansToDegrees(MathF.Atan2(dy, dx));
        float chordX = (distance * distance + radius * radius - cutRadius * cutRadius) / (2 * distance);
        float outer = float.RadiansToDegrees(MathF.Acos(chordX / radius));
        float inner = float.RadiansToDegrees(MathF.Acos((distance - chordX) / cutRadius));
        crescent.AddArc(cx - radius, cy - radius, radius * 2, radius * 2, axis + outer, 360 - 2 * outer);
        crescent.AddArc(cutX - cutRadius, cutY - cutRadius, cutRadius * 2, cutRadius * 2, axis + 180 + inner, -2 * inner);
        crescent.CloseFigure();

        var moonBounds = new RectangleF(x, y, s, s);
        using (var moonBrush = new LinearGradientBrush(moonBounds, moonStart, moonEnd, 55f))
        {
            g.FillPath(moonBrush, crescent);
        }

        DrawSparkle(g, x + s * 0.735f, y + s * 0.305f, Math.Max(1.35f, s * 0.070f),
            Math.Max(0.52f, s * 0.018f), sparkleColor);
        DrawSparkle(g, x + s * 0.815f, y + s * 0.755f, Math.Max(1.1f, s * 0.052f),
            Math.Max(0.48f, s * 0.018f), Color.FromArgb(210, sparkleColor));
    }

    /// <summary>Draws the compact mouse icon used by the scroll-wheel footer hint.</summary>
    public static void DrawScrollHintIcon(Graphics g, RectangleF rect, ThemePalette palette)
    {
        DrawMouseHint(g, rect, palette, highlightWheel: true, highlightRightButton: false);
    }

    /// <summary>Draws the compact mouse icon used by the right-click footer hint.</summary>
    public static void DrawRightClickHintIcon(Graphics g, RectangleF rect, ThemePalette palette)
    {
        DrawMouseHint(g, rect, palette, highlightWheel: false, highlightRightButton: true);
    }

    private static void DrawMouseHint(
        Graphics g,
        RectangleF rect,
        ThemePalette palette,
        bool highlightWheel,
        bool highlightRightButton)
    {
        var state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float stroke = Math.Max(1f, rect.Width * 0.085f);
            var body = new RectangleF(
                rect.X + stroke * 0.5f,
                rect.Y + stroke * 0.5f,
                rect.Width - stroke,
                rect.Height - stroke);
            float radius = body.Width * 0.40f;
            float seamY = body.Y + body.Height * 0.40f;
            float centerX = body.X + body.Width * 0.5f;

            using var bodyPath = RoundedRectangle(body, radius);

            if (highlightRightButton)
            {
                var clipState = g.Save();
                try
                {
                    g.SetClip(bodyPath, CombineMode.Intersect);
                    using var accent = new SolidBrush(palette.AccentEnd);
                    g.FillRectangle(accent, centerX, body.Y, body.Right - centerX, seamY - body.Y);
                }
                finally
                {
                    g.Restore(clipState);
                }
            }

            using var pen = new Pen(palette.TextSecondary, stroke)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };

            g.DrawLine(pen, body.X + stroke * 0.6f, seamY, body.Right - stroke * 0.6f, seamY);
            if (highlightRightButton)
            {
                g.DrawLine(pen, centerX, body.Y + stroke * 0.4f, centerX, seamY);
            }

            g.DrawPath(pen, bodyPath);

            if (highlightWheel)
            {
                float wheelWidth = Math.Max(stroke * 1.6f, rect.Width * 0.25f);
                float wheelHeight = rect.Height * 0.32f;
                var wheel = new RectangleF(
                    centerX - wheelWidth * 0.5f,
                    body.Y + body.Height * 0.08f,
                    wheelWidth,
                    wheelHeight);
                using var wheelPath = RoundedRectangle(wheel, wheelWidth * 0.5f);
                using var accent = new SolidBrush(palette.AccentEnd);
                g.FillPath(accent, wheelPath);
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    private static void DrawSparkle(Graphics g, float cx, float cy, float outer, float inner, Color color)
    {
        // Keep the bright center on one pixel at small tray sizes.
        if (outer < 2f)
        {
            cx = MathF.Floor(cx) + 0.5f;
            cy = MathF.Floor(cy) + 0.5f;
        }

        var points = new PointF[8];
        for (int i = 0; i < 8; i++)
        {
            double angle = -Math.PI / 2 + i * Math.PI / 4;
            float radius = i % 2 == 0 ? outer : inner;
            points[i] = new PointF(cx + (float)Math.Cos(angle) * radius, cy + (float)Math.Sin(angle) * radius);
        }

        using var brush = new SolidBrush(color);
        g.FillPolygon(brush, points);
    }

    /// <summary>Renders a tray icon at <paramref name="size"/> pixels for the current state.</summary>
    public static Icon CreateTrayIcon(bool on, ThemePalette systemPalette, int size = 64)
    {
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;

            var bounds = new RectangleF(0, 0, size, size);
            Color start = on ? systemPalette.TrayOnStart : systemPalette.TrayOff;
            Color end = on ? systemPalette.TrayOnEnd : systemPalette.TrayOff;
            Color sparkle = on ? Color.FromArgb(255, 0xF1, 0xD2) : systemPalette.TrayOff;
            DrawMoonArt(g, bounds, start, end, sparkle, glowAlpha: on ? 30 : 0);
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

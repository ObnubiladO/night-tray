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

    /// <summary>
    /// Draws the rounded app tile with its crescent moon and sparkles. As <paramref name="activeAmount"/>
    /// moves from 1 to 0, an eclipse shadow sweeps across the crescent into muted monochrome slate.
    /// </summary>
    public static void DrawAppTile(
        Graphics g,
        RectangleF rect,
        float cornerRadius,
        bool isLight = false,
        float activeAmount = 1f)
    {
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        float on = float.IsFinite(activeAmount) ? Math.Clamp(activeAmount, 0f, 1f) : 0f;
        float off = 1f - on;

        Color onBgTop = Color.FromArgb(0x12, 0x1C, 0x38);
        Color onBgBottom = Color.FromArgb(0x2C, 0x1A, 0x47);
        Color offBgTop = isLight ? Color.FromArgb(0xDC, 0xDD, 0xE3) : Color.FromArgb(0x2F, 0x2F, 0x35);
        Color offBgBottom = isLight ? Color.FromArgb(0xCC, 0xCD, 0xD6) : Color.FromArgb(0x23, 0x23, 0x28);

        Color offMoonStart = isLight ? Color.FromArgb(0x7B, 0x7E, 0x8A) : Color.FromArgb(0xA6, 0xA9, 0xB4);
        Color offMoonEnd = isLight ? Color.FromArgb(0x5E, 0x62, 0x6E) : Color.FromArgb(0x7B, 0x7F, 0x8C);

        Color onSparkle = Color.FromArgb(255, 0xEE, 0xD6);
        Color offSparkle = isLight
            ? Color.FromArgb(165, 0x6F, 0x72, 0x7F)
            : Color.FromArgb(165, 0xA6, 0xA9, 0xB4);

        var state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using var clip = RoundedRectangle(rect, cornerRadius);
            g.SetClip(clip, CombineMode.Replace);

            using (var background = new LinearGradientBrush(
                       rect,
                       Blend(offBgTop, onBgTop, on),
                       Blend(offBgBottom, onBgBottom, on),
                       55f))
            {
                g.FillRectangle(background, rect);
            }

            float s = Math.Min(rect.Width, rect.Height);
            if (s > 0)
            {
                float x = rect.X + (rect.Width - s) * 0.5f;
                float y = rect.Y + (rect.Height - s) * 0.5f;

                int glowAlpha = (int)Math.Round(58 * on * on);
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

                using var crescent = BuildCrescentPath(x, y, s);
                var moonBounds = new RectangleF(x, y, s, s);

                if (off >= 0.995f)
                {
                    // Resting off state fills the vector path directly for smooth anti-aliased edges.
                    using var coolBrush = new LinearGradientBrush(moonBounds, offMoonStart, offMoonEnd, 55f);
                    g.FillPath(coolBrush, crescent);
                }
                else
                {
                    using var warmBrush = new LinearGradientBrush(moonBounds, MoonStart, MoonEnd, 55f);
                    g.FillPath(warmBrush, crescent);

                    if (off > 0.005f)
                    {
                        var clipState = g.Save();
                        try
                        {
                            g.SetClip(crescent, CombineMode.Intersect);
                            float sweepRadius = s * 0.48f;
                            float startX = x + s * 0.98f;
                            float startY = y + s * 0.04f;
                            float endX = x + s * 0.40f;
                            float endY = y + s * 0.54f;
                            float sweepX = startX + (endX - startX) * off;
                            float sweepY = startY + (endY - startY) * off;

                            // A faint lunar terminator leads the monochrome sweep mid-transition.
                            int penumbraAlpha = (int)Math.Round(120 * MathF.Sin(off * MathF.PI));
                            if (penumbraAlpha > 2)
                            {
                                float penumbraRadius = sweepRadius + s * 0.055f;
                                using var penumbraBrush = new SolidBrush(Color.FromArgb(penumbraAlpha, 0x18, 0x1A, 0x26));
                                g.FillEllipse(
                                    penumbraBrush,
                                    sweepX - penumbraRadius,
                                    sweepY - penumbraRadius,
                                    penumbraRadius * 2f,
                                    penumbraRadius * 2f);
                            }

                            using var coolBrush = new LinearGradientBrush(moonBounds, offMoonStart, offMoonEnd, 55f);
                            g.FillEllipse(
                                coolBrush,
                                sweepX - sweepRadius,
                                sweepY - sweepRadius,
                                sweepRadius * 2f,
                                sweepRadius * 2f);
                        }
                        finally
                        {
                            g.Restore(clipState);
                        }
                    }
                }

                float topOff = Math.Clamp(off * 1.45f, 0f, 1f);
                float bottomOff = Math.Clamp((off - 0.15f) * 1.35f, 0f, 1f);
                DrawSparkle(
                    g,
                    x + s * 0.735f,
                    y + s * 0.305f,
                    Math.Max(1.35f, s * 0.070f),
                    Math.Max(0.52f, s * 0.018f),
                    Blend(onSparkle, offSparkle, topOff));
                DrawSparkle(
                    g,
                    x + s * 0.815f,
                    y + s * 0.755f,
                    Math.Max(1.1f, s * 0.052f),
                    Math.Max(0.48f, s * 0.018f),
                    Blend(Color.FromArgb(210, onSparkle), Color.FromArgb(145, offSparkle), bottomOff));
            }
        }
        finally
        {
            g.Restore(state);
        }

        // A hairline stroke just inside the rounded edge.
        if (rect.Width > 1.5f && rect.Height > 1.5f)
        {
            Color borderColor = isLight
                ? Blend(Color.FromArgb(32, 0, 0, 0), Color.FromArgb(46, 255, 255, 255), on)
                : Color.FromArgb((int)Math.Round(34 + 12 * on), 255, 255, 255);
            using var border = RoundedRectangle(
                new RectangleF(rect.X + 0.75f, rect.Y + 0.75f, rect.Width - 1.5f, rect.Height - 1.5f),
                Math.Max(0f, cornerRadius - 0.75f));
            using var pen = new Pen(borderColor, Math.Max(1f, rect.Width / 40f));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawPath(pen, border);
        }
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

        using var crescent = BuildCrescentPath(x, y, s);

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
    public static void DrawScrollHintIcon(Graphics g, RectangleF rect, ThemePalette palette, float activeAmount = 1f)
    {
        DrawMouseHint(g, rect, palette, highlightWheel: true, highlightRightButton: false, activeAmount);
    }

    /// <summary>Draws the compact mouse icon used by the right-click footer hint.</summary>
    public static void DrawRightClickHintIcon(Graphics g, RectangleF rect, ThemePalette palette, float activeAmount = 1f)
    {
        DrawMouseHint(g, rect, palette, highlightWheel: false, highlightRightButton: true, activeAmount);
    }

    private static void DrawMouseHint(
        Graphics g,
        RectangleF rect,
        ThemePalette palette,
        bool highlightWheel,
        bool highlightRightButton,
        float activeAmount)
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

            Color offAccent = palette.IsLight ? Color.FromArgb(0x88, 0x8A, 0x94) : Color.FromArgb(0xB6, 0xB8, 0xC2);
            Color accentColor = Blend(offAccent, palette.AccentEnd, activeAmount);

            using var bodyPath = RoundedRectangle(body, radius);

            if (highlightRightButton)
            {
                var clipState = g.Save();
                try
                {
                    g.SetClip(bodyPath, CombineMode.Intersect);
                    using var accent = new SolidBrush(accentColor);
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
                using var accent = new SolidBrush(accentColor);
                g.FillPath(accent, wheelPath);
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    private static GraphicsPath BuildCrescentPath(float x, float y, float s)
    {
        // Trace the exposed outer arc and return along the inside of the cutout.
        // The triangle between both centers and either intersection gives the two
        // half-angles. GDI+ measures clockwise from the positive x-axis.
        var crescent = new GraphicsPath();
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
        return crescent;
    }

    internal static Color Blend(Color from, Color to, float amount)
    {
        amount = float.IsFinite(amount) ? Math.Clamp(amount, 0f, 1f) : 0f;
        return Color.FromArgb(
            (int)Math.Round(from.A + (to.A - from.A) * amount),
            (int)Math.Round(from.R + (to.R - from.R) * amount),
            (int)Math.Round(from.G + (to.G - from.G) * amount),
            (int)Math.Round(from.B + (to.B - from.B) * amount));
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

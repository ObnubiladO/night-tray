using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NightTray.UI;

/// <summary>Vector artwork shared by the flyout header, the executable icon, and the tray icon.</summary>
internal static class NightArt
{
    private static readonly Color TileShadeTop = Color.FromArgb(0xFF, 0x97, 0x32);
    private static readonly Color TileShadeMid = Color.FromArgb(0xFF, 0xD7, 0x84);
    private static readonly Color TileShadeBottom = Color.FromArgb(0xFF, 0xF3, 0xCC);
    private static readonly Color TileStandOn = Color.FromArgb(0xD4, 0xD8, 0xE0);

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
    /// Draws the T3 Direct Tray Mirror rounded app tile with the Clean Classic bedside lamp. As
    /// <paramref name="activeAmount"/> moves from 0 to 1, the tile warms into a dark studio
    /// surface, ambient lamplight blooms behind the shade, and the lamp fills from its hollow
    /// wireframe state into glowing amber.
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

        Color onBgTop = Color.FromArgb(0x26, 0x23, 0x21);
        Color onBgBottom = Color.FromArgb(0x19, 0x17, 0x16);
        Color offBgTop = isLight ? Color.FromArgb(0xDF, 0xE1, 0xE7) : Color.FromArgb(0x2E, 0x2E, 0x34);
        Color offBgBottom = isLight ? Color.FromArgb(0xCF, 0xD2, 0xDA) : Color.FromArgb(0x21, 0x21, 0x26);

        Color offInk = isLight ? Color.FromArgb(0x4E, 0x51, 0x5C) : Color.FromArgb(0xC9, 0xCD, 0xD6);
        Color standColor = Blend(offInk, TileStandOn, on);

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
            if (s > 0f)
            {
                float x = rect.X + (rect.Width - s) * 0.5f;
                float y = rect.Y + (rect.Height - s) * 0.5f;

                // Soft warm radial bloom behind the shade.
                int glowAlpha = (int)Math.Round(72 * on * on);
                if (glowAlpha > 0)
                {
                    float glowRadius = s * (28f / 64f);
                    float glowCenterX = x + s * 0.5f;
                    float glowCenterY = y + s * (28f / 64f);
                    var glowBounds = new RectangleF(
                        glowCenterX - glowRadius,
                        glowCenterY - glowRadius,
                        glowRadius * 2f,
                        glowRadius * 2f);
                    using var glowPath = new GraphicsPath();
                    glowPath.AddEllipse(glowBounds);
                    using var glowBrush = new PathGradientBrush(glowPath)
                    {
                        CenterColor = Color.FromArgb(glowAlpha, 0xFF, 0xB9, 0x5A),
                        SurroundColors = [Color.FromArgb(0, 0xFF, 0xB9, 0x5A)],
                        CenterPoint = new PointF(glowCenterX, glowCenterY),
                    };
                    g.FillPath(glowBrush, glowPath);
                }

                // Stand (stem + flat base). Drawn beneath the shade so the underside stays crisp.
                float stemWidth = Math.Max(1.1f, s * (4.4f / 64f));
                float baseWidth = Math.Max(1.15f, s * (4.6f / 64f));
                using (var stemPen = new Pen(standColor, stemWidth)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                })
                {
                    g.DrawLine(
                        stemPen,
                        x + s * (32f / 64f),
                        y + s * (35.1f / 64f),
                        x + s * (32f / 64f),
                        y + s * (51.2f / 64f));
                }

                using (var basePen = new Pen(standColor, baseWidth)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                })
                {
                    g.DrawLine(
                        basePen,
                        x + s * (21.5f / 64f),
                        y + s * (51.6f / 64f),
                        x + s * (42.5f / 64f),
                        y + s * (51.6f / 64f));
                }

                // Hollow wireframe lampshade fades out as the solid lit shade illuminates.
                if (off > 0.005f)
                {
                    int wireAlpha = (int)Math.Round(255f * off);
                    Color wireColor = Color.FromArgb(wireAlpha, Blend(offInk, TileShadeMid, on * 0.45f));
                    float wireWidth = Math.Max(1.1f, s * (4.2f / 64f));
                    using var strokePath = BuildTileShadeStrokePath(x, y, s);
                    using var wirePen = new Pen(wireColor, wireWidth)
                    {
                        LineJoin = LineJoin.Round,
                        StartCap = LineCap.Round,
                        EndCap = LineCap.Round,
                    };
                    g.DrawPath(wirePen, strokePath);
                }

                if (on > 0.005f)
                {
                    using var fillPath = BuildTileShadeFillPath(x, y, s);
                    int fillAlpha = on >= 0.995f ? 255 : (int)Math.Round(255f * on);
                    float topY = y + s * (13.2f / 64f);
                    float bottomY = y + s * (36.3f / 64f);
                    using var shadeBrush = CreateLampShadeBrush(
                        topY,
                        bottomY,
                        Color.FromArgb(fillAlpha, TileShadeTop),
                        Color.FromArgb(fillAlpha, TileShadeMid),
                        Color.FromArgb(fillAlpha, TileShadeBottom),
                        midStop: 0.60f);
                    g.FillPath(shadeBrush, fillPath);
                }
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
                ? Blend(Color.FromArgb(36, 0, 0, 0), Color.FromArgb(52, 255, 255, 255), on)
                : Color.FromArgb((int)Math.Round(34 + 18 * on), 255, 255, 255);
            using var border = RoundedRectangle(
                new RectangleF(rect.X + 0.75f, rect.Y + 0.75f, rect.Width - 1.5f, rect.Height - 1.5f),
                Math.Max(0f, cornerRadius - 0.75f));
            using var pen = new Pen(borderColor, Math.Max(1f, rect.Width / 40f));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawPath(pen, border);
        }
    }

    /// <summary>
    /// Draws the full-frame Clean Classic bedside lamp tray glyph inside <paramref name="tile"/>.
    /// When off, it renders as a crisp hollow outline matching Windows 11 tray icons; when on, the
    /// shade fills with a top-to-bottom warm amber glow over a neutral stand.
    /// </summary>
    public static void DrawTrayLamp(Graphics g, RectangleF tile, bool on, ThemePalette systemPalette)
    {
        float s = Math.Min(tile.Width, tile.Height);
        if (s <= 0f)
        {
            return;
        }

        float x = tile.X + (tile.Width - s) * 0.5f;
        float y = tile.Y + (tile.Height - s) * 0.5f;
        float u = s / 24f;

        var state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            if (!on)
            {
                float shadeStroke = Math.Max(1.55f, 2.0f * u);
                float stemStroke = Math.Max(1.55f, 2.05f * u);
                float baseStroke = Math.Max(1.6f, 2.1f * u);

                using var shadePath = BuildTrayShadeStrokePath(x, y, u);
                using (var shadePen = new Pen(systemPalette.TrayOff, shadeStroke)
                {
                    LineJoin = LineJoin.Round,
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                })
                {
                    g.DrawPath(shadePen, shadePath);
                }

                using (var stemPen = new Pen(systemPalette.TrayOff, stemStroke)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                })
                {
                    g.DrawLine(stemPen, x + 12f * u, y + 13.2f * u, x + 12f * u, y + 20.8f * u);
                }

                using (var basePen = new Pen(systemPalette.TrayOff, baseStroke)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                })
                {
                    g.DrawLine(basePen, x + 7.2f * u, y + 21.0f * u, x + 16.8f * u, y + 21.0f * u);
                }

                return;
            }

            // Lit state: draw stand first so it tucks cleanly behind the flat shade rim.
            float onStemStroke = Math.Max(1.6f, 2.1f * u);
            float onBaseStroke = Math.Max(1.65f, 2.15f * u);
            using (var stemPen = new Pen(systemPalette.TrayOnStand, onStemStroke)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            })
            {
                g.DrawLine(stemPen, x + 12f * u, y + 13.5f * u, x + 12f * u, y + 20.8f * u);
            }

            using (var basePen = new Pen(systemPalette.TrayOnStand, onBaseStroke)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            })
            {
                g.DrawLine(basePen, x + 7.0f * u, y + 21.0f * u, x + 17.0f * u, y + 21.0f * u);
            }

            using var fillPath = BuildTrayShadeFillPath(x, y, u);
            using var shadeBrush = CreateLampShadeBrush(
                y + 2.2f * u,
                y + 14.0f * u,
                systemPalette.TrayOnStart,
                systemPalette.TrayOnMid,
                systemPalette.TrayOnEnd,
                midStop: 0.62f);
            g.FillPath(shadeBrush, fillPath);
        }
        finally
        {
            g.Restore(state);
        }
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

    private static GraphicsPath BuildTrayShadeStrokePath(float x, float y, float u)
    {
        var path = new GraphicsPath();
        path.AddPolygon(
        [
            new PointF(x + 7.6f * u, y + 3.2f * u),
            new PointF(x + 16.4f * u, y + 3.2f * u),
            new PointF(x + 20.2f * u, y + 13.0f * u),
            new PointF(x + 3.8f * u, y + 13.0f * u),
        ]);
        return path;
    }

    private static GraphicsPath BuildTrayShadeFillPath(float x, float y, float u)
    {
        PointF P(float px, float py) => new(x + px * u, y + py * u);

        var path = new GraphicsPath();
        path.AddLine(P(7.1f, 2.4f), P(16.9f, 2.4f));
        path.AddBezier(P(16.9f, 2.4f), P(17.4f, 2.4f), P(17.8f, 2.7f), P(18.0f, 3.2f));
        path.AddLine(P(18.0f, 3.2f), P(21.2f, 12.6f));
        path.AddBezier(P(21.2f, 12.6f), P(21.4f, 13.2f), P(21.0f, 13.8f), P(20.3f, 13.8f));
        path.AddLine(P(20.3f, 13.8f), P(3.7f, 13.8f));
        path.AddBezier(P(3.7f, 13.8f), P(3.0f, 13.8f), P(2.6f, 13.2f), P(2.8f, 12.6f));
        path.AddLine(P(2.8f, 12.6f), P(6.0f, 3.2f));
        path.AddBezier(P(6.0f, 3.2f), P(6.2f, 2.7f), P(6.6f, 2.4f), P(7.1f, 2.4f));
        path.CloseFigure();
        return path;
    }

    private static GraphicsPath BuildTileShadeStrokePath(float x, float y, float s)
    {
        float u = s / 64f;
        var path = new GraphicsPath();
        path.AddPolygon(
        [
            new PointF(x + 23.0f * u, y + 14.8f * u),
            new PointF(x + 41.0f * u, y + 14.8f * u),
            new PointF(x + 48.6f * u, y + 34.8f * u),
            new PointF(x + 15.4f * u, y + 34.8f * u),
        ]);
        return path;
    }

    private static GraphicsPath BuildTileShadeFillPath(float x, float y, float s)
    {
        float u = s / 64f;
        PointF P(float px, float py) => new(x + px * u, y + py * u);

        var path = new GraphicsPath();
        path.AddLine(P(22.8f, 13.5f), P(41.2f, 13.5f));
        path.AddBezier(P(41.2f, 13.5f), P(42.3f, 13.5f), P(43.2f, 14.2f), P(43.6f, 15.2f));
        path.AddLine(P(43.6f, 15.2f), P(50.4f, 33.4f));
        path.AddBezier(P(50.4f, 33.4f), P(50.9f, 34.7f), P(49.9f, 36.0f), P(48.5f, 36.0f));
        path.AddLine(P(48.5f, 36.0f), P(15.5f, 36.0f));
        path.AddBezier(P(15.5f, 36.0f), P(14.1f, 36.0f), P(13.1f, 34.7f), P(13.6f, 33.4f));
        path.AddLine(P(13.6f, 33.4f), P(20.4f, 15.2f));
        path.AddBezier(P(20.4f, 15.2f), P(20.8f, 14.2f), P(21.7f, 13.5f), P(22.8f, 13.5f));
        path.CloseFigure();
        return path;
    }

    private static LinearGradientBrush CreateLampShadeBrush(
        float topY,
        float bottomY,
        Color topColor,
        Color midColor,
        Color bottomColor,
        float midStop)
    {
        if (bottomY <= topY + 0.5f)
        {
            bottomY = topY + 1f;
        }

        var brush = new LinearGradientBrush(
            new PointF(0f, topY),
            new PointF(0f, bottomY),
            topColor,
            bottomColor)
        {
            WrapMode = WrapMode.TileFlipXY,
            InterpolationColors = new ColorBlend(3)
            {
                Colors = [topColor, midColor, bottomColor],
                Positions = [0f, midStop, 1f],
            },
        };
        return brush;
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

    /// <summary>Renders a tray icon at <paramref name="size"/> pixels for the current state.</summary>
    public static Icon CreateTrayIcon(bool on, ThemePalette systemPalette, int size = 32)
    {
        int clamped = Math.Clamp(size, 16, 128);
        using var bitmap = new Bitmap(clamped, clamped, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;

            DrawTrayLamp(g, new RectangleF(0, 0, clamped, clamped), on, systemPalette);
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

using System.Drawing.Drawing2D;

namespace NightTray.UI;

/// <summary>Renders the tray and flyout context menus in the same palette as the flyout.</summary>
internal sealed class NightMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly ThemePalette _theme;

    public NightMenuRenderer(ThemePalette theme)
        : base(new NightColorTable(theme))
    {
        _theme = theme;
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(_theme.MenuBackground);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        float s = e.ToolStrip.DeviceDpi / 96f;
        using var pen = new Pen(_theme.MenuBorder, Math.Max(1f, s));
        var rect = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        e.Graphics.DrawRectangle(pen, rect);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(_theme.MenuBackground);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected && !e.Item.Pressed)
        {
            return;
        }

        float s = (e.ToolStrip?.DeviceDpi ?? 96) / 96f;
        var bounds = new RectangleF(2f * s, 1f * s, e.Item.Width - 4f * s, e.Item.Height - 2f * s);
        using var path = NightArt.RoundedRectangle(bounds, 5f * s);
        using var brush = new SolidBrush(e.Item.Pressed ? _theme.MenuPressed : _theme.MenuHover);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? _theme.MenuText : _theme.MenuSecondary;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        float s = (e.ToolStrip?.DeviceDpi ?? 96) / 96f;
        float y = e.Item.Height * 0.5f;
        using var pen = new Pen(_theme.MenuSeparator, Math.Max(1f, s));
        e.Graphics.DrawLine(pen, 8f * s, y, e.Item.Width - 8f * s, y);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        float s = (e.ToolStrip?.DeviceDpi ?? 96) / 96f;
        var bounds = e.ImageRectangle;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            bounds = new Rectangle(4 * (int)s, 0, e.Item.Height, e.Item.Height);
        }

        using var pen = new Pen(_theme.AccentText, 1.8f * s)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float x = bounds.Left + bounds.Width * 0.24f;
        float y = bounds.Top + bounds.Height * 0.52f;
        var points = new[]
        {
            new PointF(x, y),
            new PointF(x + bounds.Width * 0.18f, y + bounds.Height * 0.18f),
            new PointF(x + bounds.Width * 0.50f, y - bounds.Height * 0.22f),
        };
        e.Graphics.DrawLines(pen, points);
    }

    private sealed class NightColorTable : ProfessionalColorTable
    {
        private readonly ThemePalette _theme;

        public NightColorTable(ThemePalette theme)
        {
            _theme = theme;
        }

        public override Color ToolStripDropDownBackground => _theme.MenuBackground;

        public override Color MenuBorder => _theme.MenuBorder;

        public override Color MenuItemBorder => _theme.MenuHover;

        public override Color MenuItemSelected => _theme.MenuHover;

        public override Color MenuItemSelectedGradientBegin => _theme.MenuHover;

        public override Color MenuItemSelectedGradientEnd => _theme.MenuHover;

        public override Color MenuItemPressedGradientBegin => _theme.MenuPressed;

        public override Color MenuItemPressedGradientMiddle => _theme.MenuPressed;

        public override Color MenuItemPressedGradientEnd => _theme.MenuPressed;

        public override Color ImageMarginGradientBegin => _theme.MenuBackground;

        public override Color ImageMarginGradientMiddle => _theme.MenuBackground;

        public override Color ImageMarginGradientEnd => _theme.MenuBackground;

        public override Color SeparatorDark => _theme.MenuSeparator;

        public override Color SeparatorLight => _theme.MenuSeparator;

        public override Color CheckBackground => _theme.MenuHover;

        public override Color CheckSelectedBackground => _theme.MenuHover;

        public override Color CheckPressedBackground => _theme.MenuPressed;
    }
}

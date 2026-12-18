using System.Drawing.Drawing2D;

namespace NightTray.UI;

/// <summary>
/// A small non-activating, click-through tooltip shown while the pointer rests on the tray icon.
/// The Shell suppresses its stock version-4 tooltip so the callback can receive hover messages;
/// this form replaces it with the same Night Tray styling.
/// </summary>
internal sealed class TrayTooltipForm : Form
{
    private readonly Font _font;
    private ThemePalette _theme = ThemePalette.Dark;
    private string _text = string.Empty;
    private Rectangle _anchorBounds;
    private bool _hasAnchor;

    public TrayTooltipForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);

        _font = CreateFont();
        Font = _font;
        Text = "Night Tray status";
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
            cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT (click-through)
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            return cp;
        }
    }

    public void ShowFor(Rectangle iconBounds, string text, ThemePalette palette)
    {
        _hasAnchor = true;
        _anchorBounds = iconBounds;
        _text = text ?? string.Empty;
        _theme = palette;

        _ = Handle;
        UpdateBoundsAndRegion();
        if (!Visible)
        {
            Show();
        }

        Invalidate();
    }

    public void UpdateText(string text, ThemePalette palette)
    {
        if (!_hasAnchor)
        {
            return;
        }

        if (_text == text && _theme.IsLight == palette.IsLight)
        {
            return;
        }

        _text = text ?? string.Empty;
        _theme = palette;
        UpdateBoundsAndRegion();
        if (Visible)
        {
            Invalidate();
        }
    }

    public void HideTooltip()
    {
        _hasAnchor = false;
        if (Visible)
        {
            Hide();
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_hasAnchor)
        {
            UpdateBoundsAndRegion();
            Invalidate();
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        using var brush = new SolidBrush(_theme.TooltipBackground);
        e.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        float s = DeviceDpi / 96f;
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var border = NightArt.RoundedRectangle(
                   new RectangleF(0.5f * s, 0.5f * s, ClientSize.Width - s, ClientSize.Height - s),
                   6f * s))
        using (var pen = new Pen(_theme.PanelBorder, Math.Max(1f, s)))
        {
            g.DrawPath(pen, border);
        }

        TextRenderer.DrawText(
            g,
            _text,
            _font,
            new Rectangle(0, 0, ClientSize.Width, ClientSize.Height),
            _theme.TooltipText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _font.Dispose();
        }
    }

    private void UpdateBoundsAndRegion()
    {
        if (!_hasAnchor)
        {
            return;
        }

        _ = Handle;
        float s = DeviceDpi / 96f;
        using var graphics = CreateGraphics();
        Size measured = TextRenderer.MeasureText(
            graphics,
            _text,
            _font,
            new Size(4096, 1024),
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        int paddingX = (int)Math.Round(11f * s);
        int paddingY = (int)Math.Round(7f * s);
        int width = Math.Max((int)Math.Round(48f * s), measured.Width + paddingX * 2);
        int height = Math.Max((int)Math.Round(30f * s), measured.Height + paddingY * 2);

        var iconCenter = new Point(
            _anchorBounds.X + _anchorBounds.Width / 2,
            _anchorBounds.Y + _anchorBounds.Height / 2);
        Screen screen = Screen.FromPoint(iconCenter);
        Rectangle work = screen.WorkingArea;
        int gap = (int)Math.Round(7f * s);

        int x = _anchorBounds.X + (_anchorBounds.Width - width) / 2;
        int y = _anchorBounds.Y - height - gap;
        if (y < work.Top + (int)Math.Round(4f * s))
        {
            y = _anchorBounds.Bottom + gap;
        }

        int minX = work.Left + (int)Math.Round(4f * s);
        int minY = work.Top + (int)Math.Round(4f * s);
        int maxX = Math.Max(minX, work.Right - width - (int)Math.Round(4f * s));
        int maxY = Math.Max(minY, work.Bottom - height - (int)Math.Round(4f * s));
        Bounds = new Rectangle(Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY), width, height);

        using var path = NightArt.RoundedRectangle(
            new RectangleF(0, 0, ClientSize.Width, ClientSize.Height),
            6f * s);
        Region = new Region(path);
    }

    private static Font CreateFont()
    {
        try
        {
            return new Font("Segoe UI Variable Text", 9f, FontStyle.Regular, GraphicsUnit.Point);
        }
        catch
        {
            return new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        }
    }
}

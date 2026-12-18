using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace NightTray.UI;

/// <summary>A small transparent button that draws a Segoe Fluent Icons glyph.</summary>
internal sealed class GlyphButton : Control
{
    private ThemePalette _theme = ThemePalette.Dark;
    private Font _glyphFont = SystemFonts.IconTitleFont ?? SystemFonts.DefaultFont;
    private string _glyph = string.Empty;
    private bool _hover;
    private bool _pressed;

    public GlyphButton()
    {
        SetStyle(
            ControlStyles.SupportsTransparentBackColor |
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true);

        BackColor = Color.Transparent;
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ThemePalette Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Font GlyphFont
    {
        get => _glyphFont;
        set
        {
            _glyphFont = value ?? SystemFonts.IconTitleFont ?? SystemFonts.DefaultFont;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph
    {
        get => _glyph;
        set
        {
            _glyph = value ?? string.Empty;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float s = DeviceDpi / 96f;
        var area = new RectangleF(0, 0, Width, Height);
        if (_hover || _pressed || Focused)
        {
            Color background = _pressed ? _theme.ButtonPressed : _theme.ButtonHover;
            if (Focused && !_hover && !_pressed)
            {
                background = _theme.ButtonHover;
            }

            using var path = NightArt.RoundedRectangle(
                new RectangleF(area.X + 1f * s, area.Y + 1f * s, area.Width - 2f * s, area.Height - 2f * s),
                7f * s);
            using var brush = new SolidBrush(background);
            g.FillPath(brush, path);
        }

        Color color = !Enabled ? _theme.TextTertiary : (_hover || _pressed ? _theme.TextPrimary : _theme.TextSecondary);
        var textRect = new Rectangle(0, 0, Width, Height);
        TextRenderer.DrawText(
            g,
            _glyph,
            _glyphFont,
            textRect,
            color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

        if (Focused)
        {
            using var focusPath = NightArt.RoundedRectangle(
                new RectangleF(1.5f * s, 1.5f * s, Width - 3f * s, Height - 3f * s),
                7f * s);
            using var focusPen = new Pen(Color.FromArgb(170, _theme.FocusRing), 1.2f * s);
            g.DrawPath(focusPen, focusPath);
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        _pressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _pressed = true;
            Focus();
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_pressed)
        {
            _pressed = false;
            Invalidate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (Enabled)
            {
                OnClick(EventArgs.Empty);
            }

            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        _hover = false;
        _pressed = false;
        Invalidate();
    }
}

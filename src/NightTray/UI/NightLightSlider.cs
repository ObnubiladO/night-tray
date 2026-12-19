using System.ComponentModel;
using System.Drawing.Drawing2D;
using NightTray.Core;

namespace NightTray.UI;

/// <summary>
/// The strength slider. It mirrors the Windows Night Light strength mapping: the left end is
/// neutral (6500 K, 0%) and the right end is the warmest value (1200 K, 100%).
/// </summary>
internal sealed class NightLightSlider : Control
{
    public const int WheelStep = 2;

    private readonly WheelDeltaAccumulator _wheel = new();
    private ThemePalette _theme = ThemePalette.Dark;
    private float _activeAmount = 1f;
    private int _value;
    private bool _dragging;
    private bool _hover;

    public NightLightSlider()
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
        AccessibleRole = AccessibleRole.Slider;
        AccessibleName = "Night light strength";
        AccessibleDescription = "Adjusts the Night light strength from 0 to 100 percent.";
    }

    public delegate void UserValueChangedHandler(int value);

    /// <summary>Raised when the user changes the value with the mouse, keyboard, or wheel.</summary>
    public event UserValueChangedHandler? UserValueChanged;

    /// <summary>Raised once when a mouse drag ends or is cancelled.</summary>
    public event EventHandler? DragEnded;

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
    public float ActiveAmount
    {
        get => _activeAmount;
        set
        {
            float clamped = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
            bool endpointChange = (clamped is 0f or 1f) && _activeAmount != clamped;
            if (!endpointChange && Math.Abs(_activeAmount - clamped) < 0.001f)
            {
                return;
            }

            _activeAmount = clamped;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            int clamped = Math.Clamp(value, StrengthMapping.MinimumStrength, StrengthMapping.MaximumStrength);
            if (_value == clamped)
            {
                return;
            }

            _value = clamped;
            Invalidate();
            NotifyAccessibilityValueChanged();
        }
    }

    public bool IsDragging => _dragging;

    /// <summary>Applies a wheel delta, as when the panel routes a wheel message to this slider.</summary>
    public void ApplyWheelDelta(int delta)
    {
        if (!Enabled || _dragging)
        {
            return;
        }

        int notches = _wheel.Accumulate(delta);
        if (notches != 0)
        {
            ChangeValueByUser(_value + notches * WheelStep);
        }
    }

    /// <summary>Ends a drag if the panel is closing or focus moved elsewhere.</summary>
    public void CancelDrag()
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        if (Capture)
        {
            Capture = false;
        }

        Invalidate();
        DragEnded?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float s = DeviceDpi / 96f;
        float padding = 10f * s;
        float trackTop = Height * 0.5f - 2.25f * s;
        float trackHeight = 4.5f * s;
        float left = padding;
        float right = Math.Max(left + 1f, Width - padding);
        float trackWidth = right - left;

        var track = new RectangleF(left, trackTop, trackWidth, trackHeight);
        float radius = trackHeight * 0.5f;

        Color trackColor = _theme.SliderTrack;
        if (!Enabled)
        {
            trackColor = _theme.IsLight ? Color.FromArgb(0xE6, 0xE6, 0xEA) : Color.FromArgb(0x36, 0x36, 0x3B);
        }
        else if (_hover || _dragging)
        {
            trackColor = NightArt.Blend(trackColor, _theme.IsLight ? Color.Black : Color.White, 0.08f);
        }

        using (var basePath = NightArt.RoundedRectangle(track, radius))
        using (var baseBrush = new SolidBrush(trackColor))
        {
            g.FillPath(baseBrush, basePath);
        }

        float on = Enabled ? _activeAmount : 0f;
        Color offFillStart = _theme.IsLight ? Color.FromArgb(0x9E, 0xA0, 0xAA) : Color.FromArgb(0x90, 0x92, 0x9C);
        Color offFillEnd = _theme.IsLight ? Color.FromArgb(0x82, 0x84, 0x8F) : Color.FromArgb(0x74, 0x76, 0x80);
        Color fillStart = NightArt.Blend(offFillStart, _theme.AccentStart, on);
        Color fillEnd = NightArt.Blend(offFillEnd, _theme.AccentEnd, on);

        float fraction = _value / 100f;
        float thumbX = left + trackWidth * fraction;
        float fillWidth = thumbX - left;
        if (fillWidth > 0.5f)
        {
            var fill = new RectangleF(left, trackTop, Math.Max(trackHeight, fillWidth), trackHeight);
            using var fillPath = NightArt.RoundedRectangle(fill, radius);
            using var fillBrush = new LinearGradientBrush(
                track,
                fillStart,
                fillEnd,
                0f);
            g.FillPath(fillBrush, fillPath);
        }

        bool active = _hover || _dragging;
        float haloRadius = (active ? 9.5f : 10.5f) * s;
        float coreRadius = (active ? 6f : 5f) * s;
        var thumbCenter = new PointF(thumbX, Height * 0.5f);

        Color offCore = _theme.IsLight
            ? (active ? Color.FromArgb(0x66, 0x68, 0x73) : Color.FromArgb(0x76, 0x78, 0x83))
            : (active ? Color.FromArgb(0xC6, 0xC8, 0xD2) : Color.FromArgb(0xB4, 0xB6, 0xC0));
        Color onCore = active ? _theme.SliderThumbCoreHover : _theme.SliderThumbCore;
        Color coreColor = NightArt.Blend(offCore, onCore, on);

        int onHaloAlpha = _theme.IsLight ? 42 : 52;
        int offHaloAlpha = _theme.IsLight ? 28 : 34;
        int haloAlpha = (int)Math.Round(offHaloAlpha + (onHaloAlpha - offHaloAlpha) * on);
        Color haloColor = Enabled
            ? Color.FromArgb(haloAlpha, coreColor)
            : Color.FromArgb(22, _theme.TextSecondary);
        using (var haloBrush = new SolidBrush(haloColor))
        {
            g.FillEllipse(
                haloBrush,
                thumbCenter.X - haloRadius,
                thumbCenter.Y - haloRadius,
                haloRadius * 2f,
                haloRadius * 2f);
        }

        if (Enabled)
        {
            using var shadowBrush = new SolidBrush(Color.FromArgb(34, 0, 0, 0));
            g.FillEllipse(
                shadowBrush,
                thumbCenter.X - coreRadius,
                thumbCenter.Y - coreRadius + 1f * s,
                coreRadius * 2f,
                coreRadius * 2f);
            using var coreBrush = new SolidBrush(coreColor);
            g.FillEllipse(
                coreBrush,
                thumbCenter.X - coreRadius,
                thumbCenter.Y - coreRadius,
                coreRadius * 2f,
                coreRadius * 2f);
        }
        else
        {
            using var coreBrush = new SolidBrush(Color.FromArgb(140, _theme.TextSecondary));
            g.FillEllipse(
                coreBrush,
                thumbCenter.X - coreRadius,
                thumbCenter.Y - coreRadius,
                coreRadius * 2f,
                coreRadius * 2f);
        }

        if (Focused)
        {
            float focusRadius = haloRadius + 2.5f * s;
            Color offFocus = _theme.IsLight ? Color.FromArgb(0x6E, 0x70, 0x7A) : Color.FromArgb(0xB4, 0xB6, 0xC0);
            using var focusPen = new Pen(NightArt.Blend(offFocus, _theme.FocusRing, on), 1.4f * s);
            g.DrawEllipse(
                focusPen,
                thumbCenter.X - focusRadius,
                thumbCenter.Y - focusRadius,
                focusRadius * 2f,
                focusRadius * 2f);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Enabled)
        {
            return;
        }

        Focus();
        _wheel.Reset();
        _dragging = true;
        Capture = true;
        SetValueFromMouse(e.X, raiseEvent: true);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            SetValueFromMouse(e.X, raiseEvent: true);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            EndDrag();
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_dragging && !Capture)
        {
            EndDrag();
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
        if (!_dragging)
        {
            _hover = false;
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Enabled && ClientRectangle.Contains(e.Location))
        {
            ApplyWheelDelta(e.Delta);
            if (e is HandledMouseEventArgs handled)
            {
                handled.Handled = true;
            }

            return;
        }

        base.OnMouseWheel(e);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData switch
        {
            Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown => true,
            _ => base.IsInputKey(keyData),
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int target = e.KeyCode switch
        {
            Keys.Left or Keys.Down => _value - 1,
            Keys.Right or Keys.Up => _value + 1,
            Keys.PageDown => _value - 10,
            Keys.PageUp => _value + 10,
            Keys.Home => StrengthMapping.MinimumStrength,
            Keys.End => StrengthMapping.MaximumStrength,
            _ => _value,
        };

        if (target != _value)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            ChangeValueByUser(target);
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

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            _wheel.Reset();
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled)
        {
            _wheel.Reset();
            CancelDrag();
        }

        Invalidate();
    }

    protected override AccessibleObject CreateAccessibilityInstance()
    {
        return new NightLightSliderAccessibleObject(this);
    }

    private void EndDrag()
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        if (Capture)
        {
            Capture = false;
        }

        _hover = ClientRectangle.Contains(PointToClient(Cursor.Position));
        Invalidate();
        DragEnded?.Invoke(this, EventArgs.Empty);
    }

    private void SetValueFromMouse(int x, bool raiseEvent)
    {
        float s = DeviceDpi / 96f;
        float padding = 10f * s;
        float trackWidth = Math.Max(1f, Width - padding * 2f);
        float fraction = (x - padding) / trackWidth;
        int value = (int)Math.Round(Math.Clamp(fraction, 0f, 1f) * 100f, MidpointRounding.AwayFromZero);
        if (value == _value)
        {
            return;
        }

        _value = value;
        Invalidate();
        NotifyAccessibilityValueChanged();
        if (raiseEvent)
        {
            UserValueChanged?.Invoke(_value);
        }
    }

    private void ChangeValueByUser(int target)
    {
        target = Math.Clamp(target, StrengthMapping.MinimumStrength, StrengthMapping.MaximumStrength);
        if (target == _value)
        {
            return;
        }

        _value = target;
        Invalidate();
        NotifyAccessibilityValueChanged();
        UserValueChanged?.Invoke(_value);
    }

    private void NotifyAccessibilityValueChanged()
    {
        if (IsHandleCreated)
        {
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }
    }

    private sealed class NightLightSliderAccessibleObject(NightLightSlider owner) : ControlAccessibleObject(owner)
    {
        public override AccessibleRole Role => AccessibleRole.Slider;

        public override string Value => StrengthMapping.FormatPercent(owner.Value);
    }
}

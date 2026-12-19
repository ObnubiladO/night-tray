using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace NightTray.UI;

/// <summary>A custom-drawn Windows 11 style toggle switch.</summary>
internal sealed class ToggleSwitch : Control
{
    private const float AnimationMilliseconds = 180f;

    private readonly System.Windows.Forms.Timer _animationTimer;
    private ThemePalette _theme = ThemePalette.Dark;
    private bool _isOn;
    private float _progress;
    private float _animationFrom;
    private float _animationTo;
    private long _animationStart;

    public ToggleSwitch()
    {
        SetStyle(
            ControlStyles.SupportsTransparentBackColor |
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable |
            ControlStyles.StandardClick,
            true);

        // Like a Button: rapid clicks must each toggle the switch. Without this, the second
        // click is delivered as a double-click and produces no second Click event.
        SetStyle(ControlStyles.StandardDoubleClick, false);

        BackColor = Color.Transparent;
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.CheckButton;
        AccessibleName = "Night light";
        AccessibleDescription = "Turns Night light on or off";

        _animationTimer = new System.Windows.Forms.Timer { Interval = 15 };
        _animationTimer.Tick += OnAnimationTick;
    }

    public event EventHandler? Toggled;

    public event EventHandler? ProgressChanged;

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

    public bool IsOn => _isOn;

    public float Progress => Math.Clamp(_progress, 0f, 1f);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<bool>? AnimationsEnabledOverride { get; set; }

    public void SetOn(bool value, bool animate = true)
    {
        float target = value ? 1f : 0f;
        if (!animate || !ShouldAnimate())
        {
            bool stateChanged = _isOn != value;
            bool progressChanged = _progress != target || _animationTimer.Enabled;
            _isOn = value;
            _animationTimer.Stop();
            _progress = target;
            if (stateChanged || progressChanged)
            {
                Invalidate();
            }

            if (stateChanged)
            {
                NotifyAccessibilityStateChanged();
            }

            if (progressChanged)
            {
                ProgressChanged?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        if (_isOn == value)
        {
            return;
        }

        _isOn = value;
        NotifyAccessibilityStateChanged();
        _animationFrom = _progress;
        _animationTo = target;
        _animationStart = Stopwatch.GetTimestamp();
        _animationTimer.Start();
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Toggle();
    }

    /// <summary>Toggles the switch as though the user had clicked it.</summary>
    internal void ToggleFromUser()
    {
        Toggle();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            Focus();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            Toggle();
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
        Invalidate();
    }

    protected override AccessibleObject CreateAccessibilityInstance()
    {
        return new ToggleSwitchAccessibleObject(this);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float s = DeviceDpi / 96f;
        float inset = 2f * s;
        var track = new RectangleF(inset, (Height - 24f * s) * 0.5f, Width - inset * 2f, 24f * s);
        float radius = track.Height * 0.5f;

        var offColor = _theme.SwitchOffTrack;
        if (!Enabled)
        {
            offColor = _theme.IsLight ? Color.FromArgb(0xDD, 0xDD, 0xE2) : Color.FromArgb(0x3E, 0x3E, 0x43);
        }

        using (var offBrush = new SolidBrush(offColor))
        using (var offPath = NightArt.RoundedRectangle(track, radius))
        {
            g.FillPath(offBrush, offPath);
        }

        // The on-state gradient fades in during the animation.
        float onAmount = Math.Clamp(_progress, 0f, 1f);
        if (onAmount > 0.005f && Enabled)
        {
            using var onPath = NightArt.RoundedRectangle(track, radius);
            using var onBrush = new LinearGradientBrush(
                track,
                Color.FromArgb((int)Math.Round(255 * onAmount), _theme.AccentStart),
                Color.FromArgb((int)Math.Round(255 * onAmount), _theme.AccentEnd),
                0f);
            g.FillPath(onBrush, onPath);
        }
        else if (onAmount > 0.005f)
        {
            using var onPath = NightArt.RoundedRectangle(track, radius);
            using var onBrush = new SolidBrush(Color.FromArgb((int)Math.Round(150 * onAmount), _theme.AccentEnd));
            g.FillPath(onBrush, onPath);
        }

        float thumbDiameter = 18f * s;
        float thumbInset = 3f * s;
        float travel = Math.Max(0f, track.Width - thumbDiameter - thumbInset * 2f);
        float thumbX = track.X + thumbInset + travel * onAmount;
        float thumbY = track.Y + (track.Height - thumbDiameter) * 0.5f;
        var thumb = new RectangleF(thumbX, thumbY, thumbDiameter, thumbDiameter);

        using (var shadowBrush = new SolidBrush(Color.FromArgb(42, 0, 0, 0)))
        {
            g.FillEllipse(shadowBrush, thumb.X, thumb.Y + 1.2f * s, thumb.Width, thumb.Height);
        }

        Color thumbColor = Enabled
            ? NightArt.Blend(_theme.SwitchOffThumb, _theme.SwitchOnThumb, onAmount)
            : (_theme.IsLight ? Color.FromArgb(0xF2, 0xF2, 0xF5) : Color.FromArgb(0xA8, 0xA8, 0xAF));
        using (var thumbBrush = new SolidBrush(thumbColor))
        {
            g.FillEllipse(thumbBrush, thumb);
        }

        if (Focused)
        {
            var ring = RectangleF.Inflate(track, 1.5f * s, 1.5f * s);
            using var ringPath = NightArt.RoundedRectangle(ring, ring.Height * 0.5f);
            using var ringPen = new Pen(_theme.FocusRing, 1.4f * s);
            g.DrawPath(ringPen, ringPath);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animationTimer.Stop();
            _animationTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Toggle()
    {
        if (!Enabled)
        {
            return;
        }

        SetOn(!_isOn);
        Toggled?.Invoke(this, EventArgs.Empty);
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        double elapsed = (Stopwatch.GetTimestamp() - _animationStart) * 1000.0 / Stopwatch.Frequency;
        float t = (float)Math.Clamp(elapsed / AnimationMilliseconds, 0.0, 1.0);
        float eased = 1f - (1f - t) * (1f - t);
        _progress = _animationFrom + (_animationTo - _animationFrom) * eased;
        if (t >= 1.0)
        {
            _progress = _animationTo;
            _animationTimer.Stop();
        }

        Invalidate();
        ProgressChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool ShouldAnimate()
    {
        if (AnimationsEnabledOverride is not null)
        {
            return AnimationsEnabledOverride();
        }

        return SystemInformation.UIEffectsEnabled && NativeMethods.AreClientAreaAnimationsEnabled();
    }

    private void NotifyAccessibilityStateChanged()
    {
        if (IsHandleCreated)
        {
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }
    }

    private sealed class ToggleSwitchAccessibleObject(ToggleSwitch owner) : ControlAccessibleObject(owner)
    {
        public override AccessibleRole Role => AccessibleRole.CheckButton;

        public override AccessibleStates State =>
            owner.IsOn ? base.State | AccessibleStates.Checked : base.State;

        public override string Value => owner.IsOn ? "On" : "Off";

        public override void DoDefaultAction() => owner.ToggleFromUser();
    }
}

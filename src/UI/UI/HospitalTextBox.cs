using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;

namespace HospitalUsers.UI;

/// <summary>
/// Rounded clinical input box inheriting <see cref="Panel"/> (<c>TabStop = false</c>) and wrapping
/// a native <see cref="TextBox"/> (<c>TabStop = true</c>) so WinForms focus, Tab order, Vietnamese IME,
/// and automated UI tests accessing <see cref="InnerTextBox"/> by name work seamlessly.
/// </summary>
public class HospitalTextBox : Panel
{
    private const int AnimationDurationMs = 120;

    private readonly TextBox innerTextBox;
    private readonly System.Windows.Forms.Timer animTimer;

    private HospitalIconKind? iconKind;
    private bool isPassword;
    private bool passwordVisible;
    private bool hasError;
    private int cornerRadius = 8;

    private bool isHovered;
    private bool isInnerFocused;
    private bool isOverEyeToggle;

    private Color currentBorder;
    private Color currentIcon;
    private float currentBorderWidth;

    private Color startBorder;
    private Color startIcon;
    private float startBorderWidth;

    private Color targetBorder;
    private Color targetIcon;
    private float targetBorderWidth;

    private long animStartTick;
    private RectangleF eyeToggleBounds;

    public HospitalTextBox()
    {
        DoubleBuffered = true;
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);

        TabStop = false;
        BackColor = Color.Transparent;
        Font = UiTheme.Body;
        Cursor = Cursors.IBeam;

        innerTextBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.Body,
            TabStop = true
        };

        innerTextBox.TextChanged += (_, e) => OnTextChanged(e);
        innerTextBox.GotFocus += (_, _) =>
        {
            isInnerFocused = true;
            TransitionVisualState();
        };
        innerTextBox.LostFocus += (_, _) =>
        {
            isInnerFocused = false;
            TransitionVisualState();
        };
        innerTextBox.EnabledChanged += (_, _) =>
        {
            innerTextBox.BackColor = ResolveFillColor();
            Cursor = IsEffectivelyEnabled ? Cursors.IBeam : Cursors.Default;
            TransitionVisualState();
            Invalidate();
        };
        innerTextBox.MouseEnter += (_, _) =>
        {
            isHovered = true;
            TransitionVisualState();
        };
        innerTextBox.MouseLeave += (_, _) =>
        {
            isHovered = IsPointerInsideControl();
            TransitionVisualState();
        };
        innerTextBox.KeyDown += (_, e) => OnKeyDown(e);
        innerTextBox.KeyPress += (_, e) => OnKeyPress(e);
        innerTextBox.KeyUp += (_, e) => OnKeyUp(e);

        Controls.Add(innerTextBox);

        animTimer = new System.Windows.Forms.Timer { Interval = 15 };
        animTimer.Tick += OnAnimationTick;

        Size = new Size(280, 40);
        MinimumSize = new Size(80, 34);

        ApplyImmediateVisualState();
        UpdateInnerLayout();
    }

    /// <summary>
    /// Exposes the wrapped native <see cref="TextBox"/> for direct binding, Tab order, and UI tests.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TextBox InnerTextBox => innerTextBox;

    /// <summary>
    /// Assigns the <see cref="Control.Name"/> directly to the wrapped <see cref="InnerTextBox"/>
    /// so <c>Controls.Find(name, true)</c> resolves the native <see cref="TextBox"/>.
    /// </summary>
    public void SetInnerName(string name)
    {
        innerTextBox.Name = name;
        Name = name + "Wrap";
    }

    [AllowNull]
    [Browsable(true)]
    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public override string Text
    {
        get => innerTextBox.Text;
        set => innerTextBox.Text = value ?? string.Empty;
    }

    [Category("Appearance")]
    [Description("Placeholder text shown when the input is empty.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string PlaceholderText
    {
        get => innerTextBox.PlaceholderText;
        set => innerTextBox.PlaceholderText = value ?? string.Empty;
    }

    [Category("Appearance")]
    [Description("Optional thin-stroke vector icon displayed on the left side.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public HospitalIconKind? IconKind
    {
        get => iconKind;
        set
        {
            if (iconKind == value) return;
            iconKind = value;
            UpdateInnerLayout();
            Invalidate();
        }
    }

    [Category("Behavior")]
    [Description("Enables password masking with an integrated eye toggle button.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool IsPassword
    {
        get => isPassword;
        set
        {
            if (isPassword == value) return;
            isPassword = value;
            ApplyPasswordMask();
            UpdateInnerLayout();
            Invalidate();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool PasswordVisible
    {
        get => isPassword && !innerTextBox.UseSystemPasswordChar;
        set
        {
            passwordVisible = value;
            ApplyPasswordMask();
            Invalidate();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool HasError
    {
        get => hasError;
        set
        {
            if (hasError == value) return;
            hasError = value;
            TransitionVisualState();
        }
    }

    [Category("Appearance")]
    [Description("Corner radius in logical pixels (96 DPI).")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int CornerRadius
    {
        get => cornerRadius;
        set
        {
            int next = Math.Max(0, value);
            if (cornerRadius == next) return;
            cornerRadius = next;
            Invalidate();
        }
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool ReadOnly
    {
        get => innerTextBox.ReadOnly;
        set
        {
            innerTextBox.ReadOnly = value;
            innerTextBox.BackColor = ResolveFillColor();
            Invalidate();
        }
    }

    [Category("Behavior")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int MaxLength
    {
        get => innerTextBox.MaxLength;
        set => innerTextBox.MaxLength = value;
    }

    private bool IsEffectivelyEnabled => Enabled && innerTextBox.Enabled;

    public new bool Focus() => innerTextBox.Focus();

    public void Clear() => innerTextBox.Clear();

    public void SelectAll() => innerTextBox.SelectAll();

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (innerTextBox is not null)
        {
            innerTextBox.Font = Font;
            UpdateInnerLayout();
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (innerTextBox is null) return;
        innerTextBox.Enabled = Enabled;
        innerTextBox.BackColor = ResolveFillColor();
        Cursor = IsEffectivelyEnabled ? Cursors.IBeam : Cursors.Default;
        TransitionVisualState();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateInnerLayout();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateInnerLayout();
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        isHovered = true;
        TransitionVisualState();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        isHovered = IsPointerInsideControl();
        if (isOverEyeToggle)
        {
            isOverEyeToggle = false;
            Cursor = IsEffectivelyEnabled ? Cursors.IBeam : Cursors.Default;
        }

        TransitionVisualState();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool overEye = isPassword && IsEffectivelyEnabled && eyeToggleBounds.Contains(e.Location);
        if (overEye != isOverEyeToggle)
        {
            isOverEyeToggle = overEye;
            Cursor = !IsEffectivelyEnabled ? Cursors.Default : overEye ? Cursors.Hand : Cursors.IBeam;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !IsEffectivelyEnabled)
        {
            return;
        }

        if (isPassword && eyeToggleBounds.Contains(e.Location))
        {
            int selStart = innerTextBox.SelectionStart;
            int selLen = innerTextBox.SelectionLength;
            bool nextVisible = innerTextBox.UseSystemPasswordChar;
            PasswordVisible = nextVisible;
            innerTextBox.Focus();
            innerTextBox.SelectionStart = selStart;
            innerTextBox.SelectionLength = selLen;
            return;
        }

        innerTextBox.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float scaledBorder = UiTheme.ScaleF(this, currentBorderWidth);
        float inset = Math.Max(0.75f, scaledBorder / 2f);
        var rect = new RectangleF(inset, inset, Width - inset * 2f - 0.5f, Height - inset * 2f - 0.5f);
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        float radius = UiTheme.ScaleF(this, cornerRadius);
        Color fillColor = ResolveFillColor();

        using (var path = UiTheme.CreateRoundedRectPath(rect, radius))
        {
            using var bgBrush = new SolidBrush(fillColor);
            g.FillPath(bgBrush, path);

            using var borderPen = new Pen(currentBorder, scaledBorder);
            g.DrawPath(borderPen, path);
        }

        float iconPx = UiTheme.ScaleF(this, 18f);
        float sidePad = UiTheme.ScaleF(this, 12f);

        if (iconKind.HasValue)
        {
            var leftRect = new RectangleF(sidePad, (Height - iconPx) / 2f, iconPx, iconPx);
            HospitalIcons.Draw(g, iconKind.Value, leftRect, currentIcon);
        }

        if (isPassword)
        {
            bool shown = !innerTextBox.UseSystemPasswordChar;
            var eyeIcon = shown ? HospitalIconKind.EyeOff : HospitalIconKind.Eye;
            var eyeRect = new RectangleF(Width - sidePad - iconPx, (Height - iconPx) / 2f, iconPx, iconPx);
            Color eyeColor = isOverEyeToggle && IsEffectivelyEnabled ? UiTheme.TextPrimary : UiTheme.TextMuted;
            HospitalIcons.Draw(g, eyeIcon, eyeRect, eyeColor);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            animTimer.Stop();
            animTimer.Tick -= OnAnimationTick;
            animTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void UpdateInnerLayout()
    {
        if (innerTextBox is null)
        {
            return;
        }

        int sidePad = UiTheme.Scale(this, 12);
        int iconPx = UiTheme.Scale(this, 18);
        int iconGap = UiTheme.Scale(this, 8);

        int leftMargin = iconKind.HasValue ? sidePad + iconPx + iconGap : sidePad;
        int rightMargin = isPassword ? sidePad + iconPx + iconGap : sidePad;

        int innerWidth = Math.Max(16, Width - leftMargin - rightMargin);
        int preferredHeight = innerTextBox.PreferredHeight;
        int innerTop = Math.Max(2, (Height - preferredHeight) / 2);

        innerTextBox.SetBounds(leftMargin, innerTop, innerWidth, preferredHeight);
        innerTextBox.BackColor = ResolveFillColor();

        float toggleSize = UiTheme.ScaleF(this, 28f);
        eyeToggleBounds = new RectangleF(
            Width - sidePad - iconPx - UiTheme.ScaleF(this, 5f),
            (Height - toggleSize) / 2f,
            toggleSize,
            toggleSize);
    }

    private void ApplyPasswordMask()
    {
        innerTextBox.UseSystemPasswordChar = isPassword && !passwordVisible;
    }

    private Color ResolveFillColor()
        => (innerTextBox is not null && !IsEffectivelyEnabled) ? UiTheme.DisabledBg : UiTheme.CardBg;

    private bool IsPointerInsideControl()
        => IsHandleCreated && ClientRectangle.Contains(PointToClient(Cursor.Position));

    private (Color Border, Color Icon, float BorderWidth) ResolveTargetVisualState()
    {
        if (!IsEffectivelyEnabled)
        {
            return (UiTheme.DisabledBorder, UiTheme.DisabledText, 1f);
        }

        if (hasError)
        {
            return (UiTheme.DangerText, UiTheme.DangerText, 1.5f);
        }

        if (isInnerFocused)
        {
            return (UiTheme.BorderFocus, UiTheme.Primary, 1.5f);
        }

        if (isHovered)
        {
            return (UiTheme.BorderHover, UiTheme.TextSecondary, 1f);
        }

        return (UiTheme.BorderSubtle, UiTheme.TextMuted, 1f);
    }

    private void ApplyImmediateVisualState()
    {
        var state = ResolveTargetVisualState();
        currentBorder = startBorder = targetBorder = state.Border;
        currentIcon = startIcon = targetIcon = state.Icon;
        currentBorderWidth = startBorderWidth = targetBorderWidth = state.BorderWidth;
    }

    private void TransitionVisualState()
    {
        var state = ResolveTargetVisualState();
        if (targetBorder == state.Border &&
            targetIcon == state.Icon &&
            Math.Abs(targetBorderWidth - state.BorderWidth) < 0.01f)
        {
            return;
        }

        startBorder = currentBorder;
        startIcon = currentIcon;
        startBorderWidth = currentBorderWidth;

        targetBorder = state.Border;
        targetIcon = state.Icon;
        targetBorderWidth = state.BorderWidth;

        animStartTick = Environment.TickCount64;
        if (!animTimer.Enabled)
        {
            animTimer.Start();
        }
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        long elapsed = Environment.TickCount64 - animStartTick;
        float progress = Math.Clamp(elapsed / (float)AnimationDurationMs, 0f, 1f);
        float eased = 1f - (1f - progress) * (1f - progress);

        currentBorder = UiTheme.BlendColor(startBorder, targetBorder, eased);
        currentIcon = UiTheme.BlendColor(startIcon, targetIcon, eased);
        currentBorderWidth = startBorderWidth + (targetBorderWidth - startBorderWidth) * eased;

        Invalidate();

        if (progress >= 1f)
        {
            animTimer.Stop();
        }
    }
}

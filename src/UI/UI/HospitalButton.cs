using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HospitalUsers.UI;

/// <summary>
/// Visual variants for <see cref="HospitalButton"/>.
/// </summary>
public enum HospitalButtonVariant
{
    Primary,
    Secondary,
    Ghost,
    Danger
}

/// <summary>
/// Rounded GDI+ button inheriting <see cref="Button"/> so existing code and UI tests
/// casting controls to <see cref="Button"/> continue to work seamlessly.
/// Supports 4 clinical variants, crisp left vector icons, smooth ~120ms hover/press transitions,
/// an inline loading state, and optional custom <see cref="Control.BackColor"/> override.
/// </summary>
public class HospitalButton : Button
{
    private const int AnimationDurationMs = 120;

    private readonly System.Windows.Forms.Timer animTimer;
    private HospitalButtonVariant variant = HospitalButtonVariant.Primary;
    private int cornerRadius = 8;
    private HospitalIconKind? iconKind;
    private Image? iconImage;
    private int iconSize = 16;
    private int iconGap = 8;
    private bool isLoading;
    private string loadingText = "Đang xử lý...";
    private bool useCustomBackColor;
    private bool isDefault;

    private bool isHovered;
    private bool isPressed;

    private Color currentBack;
    private Color currentBorder;
    private Color currentFore;

    private Color startBack;
    private Color startBorder;
    private Color startFore;

    private Color targetBack;
    private Color targetBorder;
    private Color targetFore;

    private long animStartTick;

    public HospitalButton()
    {
        DoubleBuffered = true;
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);

        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        Font = UiTheme.LabelBold;
        Size = new Size(140, 40);
        BackColor = Color.Transparent;

        animTimer = new System.Windows.Forms.Timer { Interval = 15 };
        animTimer.Tick += OnAnimationTick;

        ApplyImmediatePalette();
    }

    [Category("Appearance")]
    [Description("Visual style variant of the button.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public HospitalButtonVariant Variant
    {
        get => variant;
        set
        {
            if (variant == value) return;
            variant = value;
            TransitionToTargetPalette();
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

    [Category("Appearance")]
    [Description("Optional built-in monochrome vector icon rendered left of the label.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public HospitalIconKind? IconKind
    {
        get => iconKind;
        set
        {
            if (iconKind == value) return;
            iconKind = value;
            Invalidate();
        }
    }

    [Category("Appearance")]
    [Description("Optional custom image rendered left of the label when IconKind is not set.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public Image? IconImage
    {
        get => iconImage;
        set
        {
            if (ReferenceEquals(iconImage, value)) return;
            iconImage = value;
            Invalidate();
        }
    }

    [Category("Appearance")]
    [Description("Icon size in logical pixels (96 DPI).")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int IconSize
    {
        get => iconSize;
        set
        {
            int next = Math.Clamp(value, 10, 48);
            if (iconSize == next) return;
            iconSize = next;
            Invalidate();
        }
    }

    [Category("Appearance")]
    [Description("Spacing between icon and text in logical pixels (96 DPI).")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int IconGap
    {
        get => iconGap;
        set
        {
            int next = Math.Max(0, value);
            if (iconGap == next) return;
            iconGap = next;
            Invalidate();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsLoading
    {
        get => isLoading;
        set
        {
            if (isLoading == value) return;
            isLoading = value;
            if (isLoading)
            {
                isPressed = false;
                Cursor = Cursors.Default;
            }
            else
            {
                Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            }

            TransitionToTargetPalette();
            Invalidate();
        }
    }

    [Category("Appearance")]
    [Description("Text displayed while IsLoading is true.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string LoadingText
    {
        get => loadingText;
        set
        {
            string next = string.IsNullOrEmpty(value) ? "Đang xử lý..." : value;
            if (loadingText == next) return;
            loadingText = next;
            if (isLoading) Invalidate();
        }
    }

    /// <summary>
    /// When true, renders the button fill directly from <see cref="Control.BackColor"/>
    /// (with subtle hover/press darkening) and white text, preserving callers or tests that assert exact BackColor.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool UseCustomBackColor
    {
        get => useCustomBackColor;
        set
        {
            if (useCustomBackColor == value) return;
            useCustomBackColor = value;
            ApplyImmediatePalette();
            Invalidate();
        }
    }

    public override void NotifyDefault(bool value)
    {
        base.NotifyDefault(value);
        if (isDefault == value) return;
        isDefault = value;
        Invalidate();
    }

    public new void PerformClick()
    {
        if (!Enabled || isLoading || !CanSelect)
        {
            return;
        }

        base.PerformClick();
    }

    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        if (useCustomBackColor)
        {
            ApplyImmediatePalette();
            Invalidate();
        }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled)
        {
            isHovered = false;
            isPressed = false;
            Cursor = Cursors.Default;
        }
        else if (!isLoading)
        {
            Cursor = Cursors.Hand;
        }

        TransitionToTargetPalette();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        isHovered = true;
        if (Enabled && !isLoading)
        {
            TransitionToTargetPalette();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        isHovered = false;
        isPressed = false;
        TransitionToTargetPalette();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Enabled || isLoading)
        {
            return;
        }

        isPressed = true;
        TransitionToTargetPalette();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!isPressed)
        {
            return;
        }

        isPressed = false;
        TransitionToTargetPalette();
    }

    protected override void OnClick(EventArgs e)
    {
        if (!Enabled || isLoading)
        {
            return;
        }

        base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled || isLoading)
        {
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            isPressed = true;
            TransitionToTargetPalette();
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            isPressed = false;
            TransitionToTargetPalette();
        }

        if (!Enabled || isLoading)
        {
            e.Handled = true;
            return;
        }

        base.OnKeyUp(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        isPressed = false;
        TransitionToTargetPalette();
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        Color parentBg = ResolveOpaqueParentColor();
        pevent.Graphics.Clear(parentBg);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        // Paint parent surface behind rounded corners so non-transparent BackColor never leaves square corners.
        g.Clear(ResolveOpaqueParentColor());

        float borderWidth = UiTheme.ScaleF(this, 1f);
        var rect = new RectangleF(
            borderWidth / 2f,
            borderWidth / 2f,
            Width - borderWidth - 0.5f,
            Height - borderWidth - 0.5f);

        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        float radius = UiTheme.ScaleF(this, cornerRadius);

        using (var path = UiTheme.CreateRoundedRectPath(rect, radius))
        {
            if (currentBack.A > 0)
            {
                using var bgBrush = new SolidBrush(currentBack);
                g.FillPath(bgBrush, path);
            }

            if (currentBorder.A > 0)
            {
                using var borderPen = new Pen(currentBorder, borderWidth);
                g.DrawPath(borderPen, path);
            }
        }

        if (Focused && ShowFocusCues && Enabled && !isLoading)
        {
            float focusInset = borderWidth + UiTheme.ScaleF(this, 2f);
            var focusRect = new RectangleF(
                focusInset,
                focusInset,
                Width - focusInset * 2f - 0.5f,
                Height - focusInset * 2f - 0.5f);
            if (focusRect.Width > 4f && focusRect.Height > 4f)
            {
                using var focusPath = UiTheme.CreateRoundedRectPath(focusRect, Math.Max(2f, radius - UiTheme.ScaleF(this, 2f)));
                Color focusColor = useCustomBackColor || variant is HospitalButtonVariant.Primary or HospitalButtonVariant.Danger
                    ? Color.FromArgb(145, Color.White)
                    : Color.FromArgb(140, UiTheme.BorderFocus);
                using var focusPen = new Pen(focusColor, UiTheme.ScaleF(this, 1.2f));
                g.DrawPath(focusPen, focusPath);
            }
        }

        string displayText = isLoading ? loadingText : Text;
        bool hasIcon = !isLoading && (iconKind.HasValue || iconImage is not null);
        bool hasText = !string.IsNullOrEmpty(displayText);

        int scaledIcon = UiTheme.Scale(this, iconSize);
        int scaledGap = UiTheme.Scale(this, iconGap);

        var textSize = hasText
            ? TextRenderer.MeasureText(
                g,
                displayText,
                Font,
                new Size(Math.Max(1, Width - UiTheme.Scale(this, 16)), Math.Max(1, Height)),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine)
            : Size.Empty;

        int contentWidth = (hasIcon ? scaledIcon : 0)
                           + (hasIcon && hasText ? scaledGap : 0)
                           + (hasText ? textSize.Width : 0);

        int startX = Math.Max(UiTheme.Scale(this, 8), (Width - contentWidth) / 2);

        if (hasIcon)
        {
            var iconRect = new RectangleF(startX, (Height - scaledIcon) / 2f, scaledIcon, scaledIcon);
            if (iconKind.HasValue)
            {
                HospitalIcons.Draw(g, iconKind.Value, iconRect, currentFore);
            }
            else if (iconImage is not null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(iconImage, iconRect);
            }

            startX += scaledIcon + (hasText ? scaledGap : 0);
        }

        if (hasText)
        {
            int availableTextWidth = Math.Max(1, Width - startX - UiTheme.Scale(this, 8));
            var textRect = new Rectangle(startX, 0, availableTextWidth, Height);
            TextRenderer.DrawText(
                g,
                displayText,
                Font,
                textRect,
                currentFore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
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

    private Color ResolveOpaqueParentColor()
    {
        Control? p = Parent;
        while (p is not null)
        {
            if (p is HospitalCardPanel card && card.CardBackColor.A == 255)
            {
                return card.CardBackColor;
            }

            if (p.BackColor.A == 255 && p.BackColor != Color.Transparent)
            {
                return p.BackColor;
            }

            p = p.Parent;
        }

        return UiTheme.CardBg;
    }

    private (Color Back, Color Border, Color Fore) ResolveTargetPalette()
    {
        if (!Enabled)
        {
            return variant switch
            {
                HospitalButtonVariant.Ghost => (Color.Transparent, Color.Transparent, UiTheme.DisabledText),
                _ => (UiTheme.DisabledBg, UiTheme.DisabledBorder, UiTheme.DisabledText)
            };
        }

        if (isLoading)
        {
            if (useCustomBackColor && BackColor.A > 0)
            {
                return (UiTheme.BlendColor(BackColor, Color.White, 0.25f), Color.Transparent, Color.White);
            }

            return variant switch
            {
                HospitalButtonVariant.Primary => (UiTheme.BlendColor(UiTheme.Primary, Color.White, 0.25f), Color.Transparent, Color.White),
                HospitalButtonVariant.Danger => (UiTheme.BlendColor(UiTheme.DangerText, Color.White, 0.25f), Color.Transparent, Color.White),
                HospitalButtonVariant.Ghost => (UiTheme.SurfaceSubtle, Color.Transparent, UiTheme.TextMuted),
                _ => (UiTheme.SurfaceSubtle, UiTheme.BorderSubtle, UiTheme.TextMuted)
            };
        }

        if (useCustomBackColor && BackColor.A > 0)
        {
            Color baseColor = BackColor;
            Color hoverColor = UiTheme.BlendColor(baseColor, Color.Black, 0.14f);
            Color pressColor = UiTheme.BlendColor(baseColor, Color.Black, 0.26f);
            Color fill = isPressed ? pressColor : isHovered ? hoverColor : baseColor;
            return (fill, Color.Transparent, Color.White);
        }

        return variant switch
        {
            HospitalButtonVariant.Primary => isPressed
                ? (UiTheme.PrimaryPressed, Color.Transparent, Color.White)
                : isHovered
                    ? (UiTheme.PrimaryHover, Color.Transparent, Color.White)
                    : (UiTheme.Primary, Color.Transparent, Color.White),

            HospitalButtonVariant.Secondary => isPressed
                ? (UiTheme.SecondaryPressed, UiTheme.BorderHover, UiTheme.TextPrimary)
                : isHovered
                    ? (UiTheme.SecondaryHover, UiTheme.BorderHover, UiTheme.TextPrimary)
                    : (UiTheme.CardBg, UiTheme.BorderSubtle, UiTheme.TextPrimary),

            HospitalButtonVariant.Ghost => isPressed
                ? (UiTheme.SecondaryPressed, Color.Transparent, UiTheme.TextPrimary)
                : isHovered
                    ? (UiTheme.SecondaryHover, Color.Transparent, UiTheme.TextPrimary)
                    : (Color.Transparent, Color.Transparent, UiTheme.TextSecondary),

            HospitalButtonVariant.Danger => isPressed
                ? (UiTheme.DangerPressed, Color.Transparent, Color.White)
                : isHovered
                    ? (UiTheme.DangerHover, Color.Transparent, Color.White)
                    : (UiTheme.DangerText, Color.Transparent, Color.White),

            _ => (UiTheme.Primary, Color.Transparent, Color.White)
        };
    }

    private void ApplyImmediatePalette()
    {
        var palette = ResolveTargetPalette();
        currentBack = startBack = targetBack = palette.Back;
        currentBorder = startBorder = targetBorder = palette.Border;
        currentFore = startFore = targetFore = palette.Fore;
    }

    private void TransitionToTargetPalette()
    {
        var palette = ResolveTargetPalette();
        if (targetBack == palette.Back && targetBorder == palette.Border && targetFore == palette.Fore)
        {
            return;
        }

        startBack = currentBack;
        startBorder = currentBorder;
        startFore = currentFore;

        targetBack = palette.Back;
        targetBorder = palette.Border;
        targetFore = palette.Fore;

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

        currentBack = UiTheme.BlendColor(startBack, targetBack, eased);
        currentBorder = UiTheme.BlendColor(startBorder, targetBorder, eased);
        currentFore = UiTheme.BlendColor(startFore, targetFore, eased);

        Invalidate();

        if (progress >= 1f)
        {
            animTimer.Stop();
        }
    }
}

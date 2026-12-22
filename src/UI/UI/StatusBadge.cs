using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HospitalUsers.UI;

/// <summary>
/// Semantic tone for <see cref="StatusBadge"/>.
/// </summary>
public enum StatusBadgeTone
{
    Approved,
    Pending,
    Rejected,
    Alert,
    Info,
    Neutral
}

/// <summary>
/// Pill-shaped pastel status indicator with bold high-contrast text and optional status dot.
/// </summary>
public class StatusBadge : Control
{
    private StatusBadgeTone tone = StatusBadgeTone.Neutral;
    private bool showDot = true;

    public StatusBadge()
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
        Font = UiTheme.BadgeFont;
        AutoSize = true;
    }

    [Category("Appearance")]
    [Description("Semantic status color tone.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public StatusBadgeTone Tone
    {
        get => tone;
        set
        {
            if (tone == value) return;
            tone = value;
            Invalidate();
        }
    }

    [Category("Appearance")]
    [Description("Displays a small filled circular indicator dot left of the text.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool ShowDot
    {
        get => showDot;
        set
        {
            if (showDot == value) return;
            showDot = value;
            UpdateAutoSize();
            Invalidate();
        }
    }

    [DefaultValue(true)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public override bool AutoSize
    {
        get => base.AutoSize;
        set
        {
            if (base.AutoSize == value) return;
            base.AutoSize = value;
            UpdateAutoSize();
        }
    }

    /// <summary>
    /// Maps a backend status code string (e.g. APPROVED, PENDING, REJECTED, ALERT) to tone and display text.
    /// </summary>
    public void SetStatus(string? statusCode, string? displayText = null)
    {
        string normalized = (statusCode ?? string.Empty).Trim().ToUpperInvariant();
        (StatusBadgeTone resolvedTone, string defaultLabel) = normalized switch
        {
            "APPROVED" or "ACTIVE" or "OK" or "ONLINE" or "VERIFIED" or "COMPLETED"
                => (StatusBadgeTone.Approved, "Đã duyệt"),
            "PENDING" or "WAITING" or "IN_REVIEW" or "PROCESSING"
                => (StatusBadgeTone.Pending, "Chờ duyệt"),
            "REJECTED" or "REVOKED" or "DENIED" or "LOCKED" or "DISABLED"
                => (StatusBadgeTone.Rejected, "Từ chối"),
            "ALERT" or "CRITICAL" or "HIGH" or "FALL" or "WARNING"
                => (StatusBadgeTone.Alert, "Cảnh báo"),
            "INFO" or "NEW" or "OPEN"
                => (StatusBadgeTone.Info, "Thông tin"),
            _ => (StatusBadgeTone.Neutral, string.IsNullOrWhiteSpace(statusCode) ? "Không rõ" : statusCode.Trim())
        };

        Tone = resolvedTone;
        Text = string.IsNullOrWhiteSpace(displayText) ? defaultLabel : displayText;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int padX = UiTheme.Scale(this, 10);
        int padY = UiTheme.Scale(this, 4);
        int dotPx = showDot ? UiTheme.Scale(this, 6) : 0;
        int dotGap = showDot ? UiTheme.Scale(this, 6) : 0;

        string label = string.IsNullOrEmpty(Text) ? " " : Text;
        Size textSize = TextRenderer.MeasureText(label, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        int width = padX * 2 + dotPx + dotGap + textSize.Width;
        int height = Math.Max(UiTheme.Scale(this, 24), textSize.Height + padY * 2);
        return new Size(width, height);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        UpdateAutoSize();
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateAutoSize();
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateAutoSize();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var (bg, fg, border) = ResolveToneColors();

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        float radius = rect.Height / 2f;
        using (var path = UiTheme.CreateRoundedRectPath(rect, radius))
        {
            using var bgBrush = new SolidBrush(bg);
            g.FillPath(bgBrush, path);

            if (border.A > 0)
            {
                using var borderPen = new Pen(border, UiTheme.ScaleF(this, 1f));
                g.DrawPath(borderPen, path);
            }
        }

        int padX = UiTheme.Scale(this, 10);
        int dotPx = showDot ? UiTheme.Scale(this, 6) : 0;
        int dotGap = showDot ? UiTheme.Scale(this, 6) : 0;

        string label = Text ?? string.Empty;
        Size textSize = TextRenderer.MeasureText(
            g,
            label,
            Font,
            new Size(Math.Max(1, Width - padX * 2), Height),
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        int contentWidth = dotPx + (showDot && !string.IsNullOrEmpty(label) ? dotGap : 0) + textSize.Width;
        int startX = Math.Max(padX, (Width - contentWidth) / 2);

        if (showDot)
        {
            float dotY = (Height - dotPx) / 2f;
            using var dotBrush = new SolidBrush(fg);
            g.FillEllipse(dotBrush, startX, dotY, dotPx, dotPx);
            startX += dotPx + dotGap;
        }

        if (!string.IsNullOrEmpty(label))
        {
            int availableWidth = Math.Max(1, Width - startX - padX / 2);
            var textRect = new Rectangle(startX, 0, availableWidth, Height);
            TextRenderer.DrawText(
                g,
                label,
                Font,
                textRect,
                fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    private void UpdateAutoSize()
    {
        if (AutoSize)
        {
            Size = GetPreferredSize(Size.Empty);
        }
    }

    private (Color Bg, Color Fg, Color Border) ResolveToneColors()
        => tone switch
        {
            StatusBadgeTone.Approved => (UiTheme.SuccessBg, UiTheme.SuccessText, Color.Transparent),
            StatusBadgeTone.Pending => (UiTheme.WarningBg, UiTheme.WarningText, Color.Transparent),
            StatusBadgeTone.Rejected => (UiTheme.DangerBg, UiTheme.DangerText, Color.Transparent),
            StatusBadgeTone.Alert => (UiTheme.DangerBg, UiTheme.DangerText, UiTheme.DangerBorder),
            StatusBadgeTone.Info => (UiTheme.InfoBg, UiTheme.InfoText, Color.Transparent),
            _ => (UiTheme.SurfaceSubtle, UiTheme.TextSecondary, UiTheme.BorderSubtle)
        };
}

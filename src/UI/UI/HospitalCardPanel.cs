using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HospitalUsers.UI;

/// <summary>
/// Clean white rounded card container with a subtle 1px border and generous default padding.
/// </summary>
public class HospitalCardPanel : Panel
{
    private int cornerRadius = 10;
    private Color cardBackColor = UiTheme.CardBg;
    private Color borderColor = UiTheme.BorderSubtle;
    private float borderThickness = 1f;

    public HospitalCardPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);

        BackColor = Color.Transparent;
        Padding = new Padding(20);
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
    [Description("Fill color inside the rounded card surface.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public Color CardBackColor
    {
        get => cardBackColor;
        set
        {
            if (cardBackColor == value) return;
            cardBackColor = value;
            Invalidate();
        }
    }

    [Category("Appearance")]
    [Description("Outline color drawn around the card border.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public Color BorderColor
    {
        get => borderColor;
        set
        {
            if (borderColor == value) return;
            borderColor = value;
            Invalidate();
        }
    }

    [Category("Appearance")]
    [Description("Border thickness in logical pixels (96 DPI).")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public float BorderThickness
    {
        get => borderThickness;
        set
        {
            float next = Math.Max(0f, value);
            if (Math.Abs(borderThickness - next) < 0.01f) return;
            borderThickness = next;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        float scaledBorder = UiTheme.ScaleF(this, borderThickness);
        float inset = Math.Max(0.5f, scaledBorder / 2f);
        var rect = new RectangleF(inset, inset, Width - inset * 2f - 0.5f, Height - inset * 2f - 0.5f);
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        float radius = UiTheme.ScaleF(this, cornerRadius);

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        using var path = UiTheme.CreateRoundedRectPath(rect, radius);
        using var fillBrush = new SolidBrush(cardBackColor);
        e.Graphics.FillPath(fillBrush, path);

        if (scaledBorder > 0.01f && borderColor.A > 0)
        {
            using var pen = new Pen(borderColor, scaledBorder);
            e.Graphics.DrawPath(pen, path);
        }
    }
}

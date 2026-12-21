using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HospitalUsers.Forms.CsiControls;

// Chấm màu trạng thái tự vẽ; kích thước quy đổi theo DPI hiện tại.
internal sealed class ToneDot : Control
{
    private readonly int logicalSize;
    private CsiTone tone = CsiTone.Neutral;

    internal ToneDot(int logicalSize = 12)
    {
        this.logicalSize = logicalSize;
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        AutoSize = true;
        CsiDesign.OnDpiSettled(this, () => { Margin = DotMargin; Invalidate(); });
        Margin = DotMargin;
    }

    // Trạng thái thời gian chạy, không phải dữ liệu thiết kế.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal CsiTone Tone
    {
        get => tone;
        set
        {
            if (tone == value) return;
            tone = value;
            Invalidate();
        }
    }

    private Size DotSize
    {
        get
        {
            int px = Math.Max(4, LogicalToDeviceUnits(logicalSize));
            return new Size(px, px);
        }
    }

    private Padding DotMargin => new(0, LogicalToDeviceUnits(4), LogicalToDeviceUnits(6), 0);

    public override Size GetPreferredSize(Size proposedSize) => DotSize;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int inset = Math.Max(1, LogicalToDeviceUnits(1));
        int diameter = Math.Min(ClientSize.Width, ClientSize.Height) - inset * 2;
        if (diameter <= 0) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(CsiDesign.DotColor(tone));
        e.Graphics.FillEllipse(brush, inset, inset, diameter, diameter);
    }
}

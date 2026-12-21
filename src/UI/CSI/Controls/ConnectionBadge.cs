namespace HospitalUsers.Forms.CsiControls;

// Huy hiệu kết nối: viền và nền nhạt theo tông, luôn kèm văn bản trạng thái.
internal sealed class ConnectionBadge : FlowLayoutPanel, ICsiWrap
{
    private const int PadXLogical = 8;
    private const int PadYLogical = 3;

    private readonly ToneDot dot = new(10);
    private readonly Label label = new() { AutoSize = true, TabStop = false, Margin = Padding.Empty };
    private readonly Font font = CsiDesign.BodyBold();
    private Color borderColor = CsiDesign.Separator;
    private int wrapWidth;

    public ConnectionBadge()
    {
        FlowDirection = FlowDirection.LeftToRight;
        WrapContents = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
        DoubleBuffered = true;
        Margin = Padding.Empty;
        label.Font = font;
        label.ForeColor = CsiDesign.Navy;
        Controls.Add(dot);
        Controls.Add(label);
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = "Trạng thái kết nối";
        ApplyMetrics();
        CsiDesign.OnDpiSettled(this, () => { ApplyMetrics(); SetWrapWidth(wrapWidth); });
        SetStatus("Chưa kết nối", CsiTone.Neutral);
    }

    public void SetStatus(string text, CsiTone tone)
    {
        label.Text = text;
        label.ForeColor = CsiDesign.TextColor(tone);
        dot.Tone = tone;
        BackColor = CsiDesign.SurfaceColor(tone);
        borderColor = CsiDesign.BorderColor(tone);
        AccessibleDescription = text;
        Invalidate();
    }

    public void SetWrapWidth(int deviceWidth)
    {
        wrapWidth = deviceWidth;
        if (deviceWidth <= 0) return;
        int dotWidth = dot.GetPreferredSize(Size.Empty).Width + dot.Margin.Horizontal;
        label.MaximumSize = new Size(Math.Max(40, deviceWidth - dotWidth - Padding.Horizontal), 0);
        MaximumSize = new Size(Math.Max(40, deviceWidth), 0);
    }

    private void ApplyMetrics() =>
        Padding = new Padding(LogicalToDeviceUnits(PadXLogical), LogicalToDeviceUnits(PadYLogical),
            LogicalToDeviceUnits(PadXLogical), LogicalToDeviceUnits(PadYLogical));

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int pen = Math.Max(1, LogicalToDeviceUnits(1));
        using var border = new Pen(borderColor, pen);
        e.Graphics.DrawRectangle(border, pen / 2, pen / 2,
            Math.Max(0, ClientSize.Width - pen), Math.Max(0, ClientSize.Height - pen));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) font.Dispose();
        base.Dispose(disposing);
    }
}

namespace HospitalUsers.Forms.CsiControls;

// Thẻ nền trắng dùng chung: viền mềm, đệm theo DPI và tự gói văn bản khi đổi chiều rộng.
internal abstract class CsiCard : FlowLayoutPanel, ICsiWrap
{
    private const int PadLogical = 16;
    private const int GapLogical = 10;
    internal const int DefaultWidthLogical = 445;

    private int contentWidthLogical;

    protected CsiCard()
    {
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.White;
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
        DoubleBuffered = true;
        ApplyMetrics();
        CsiDesign.OnDpiSettled(this, ApplyMetrics);
    }

    // Chiều rộng thẻ tính bằng pixel logic (96 DPI); 0 = dùng chiều rộng mặc định.
    internal void SetContentWidth(int logicalWidth)
    {
        contentWidthLogical = Math.Max(0, logicalWidth);
        ApplyMetrics();
    }

    public void SetWrapWidth(int deviceWidth)
    {
        contentWidthLogical = deviceWidth <= 0 ? 0 :
            (int)Math.Round(deviceWidth * 96f / Math.Max(96, DeviceDpi));
        ApplyMetrics();
    }

    private void ApplyMetrics()
    {
        int pad = LogicalToDeviceUnits(PadLogical);
        Padding = new Padding(pad);
        Margin = new Padding(LogicalToDeviceUnits(GapLogical));
        int width = LogicalToDeviceUnits(contentWidthLogical > 0 ? contentWidthLogical : DefaultWidthLogical);
        MinimumSize = new Size(width, 0);
        MaximumSize = contentWidthLogical > 0 ? new Size(width, 0) : Size.Empty;
        int inner = Math.Max(LogicalToDeviceUnits(120), width - pad * 2);
        foreach (Control child in Controls)
            ApplyWrap(child, inner);
    }

    private static void ApplyWrap(Control child, int inner)
    {
        switch (child)
        {
            case ICsiWrap wrap:
                wrap.SetWrapWidth(inner);
                break;
            case Label label:
                label.MaximumSize = new Size(inner, 0);
                break;
            case FlowLayoutPanel panel:
                panel.MaximumSize = new Size(inner, 0);
                break;
        }
    }

    // Thêm nhãn tự co giãn; chiều rộng gói được cập nhật trong ApplyMetrics.
    protected Label AddLabel(string text, Font font, Color color)
    {
        var label = new Label
        {
            AutoSize = true,
            TabStop = false,
            Text = text,
            Font = font,
            ForeColor = color,
            Margin = new Padding(0, LogicalToDeviceUnits(2), 0, LogicalToDeviceUnits(2))
        };
        Controls.Add(label);
        return label;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int pen = Math.Max(1, LogicalToDeviceUnits(1));
        using var border = new Pen(CsiDesign.Separator, pen);
        e.Graphics.DrawRectangle(border, pen / 2, pen / 2,
            Math.Max(0, ClientSize.Width - pen), Math.Max(0, ClientSize.Height - pen));
    }
}

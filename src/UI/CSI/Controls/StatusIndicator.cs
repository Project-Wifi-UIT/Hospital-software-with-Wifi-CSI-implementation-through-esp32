namespace HospitalUsers.Forms.CsiControls;

// Dòng trạng thái: chấm màu luôn đi kèm văn bản để ý nghĩa không phụ thuộc vào màu sắc.
internal sealed class StatusIndicator : FlowLayoutPanel, ICsiWrap
{
    private readonly ToneDot dot = new();
    private readonly Label label = new() { AutoSize = true, TabStop = false, Margin = Padding.Empty };
    private readonly Font font = CsiDesign.Body();
    private int wrapWidth;

    public StatusIndicator()
    {
        FlowDirection = FlowDirection.LeftToRight;
        WrapContents = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Margin = Padding.Empty;
        Padding = Padding.Empty;
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
        label.Font = font;
        label.ForeColor = CsiDesign.Navy;
        Controls.Add(dot);
        Controls.Add(label);
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = "Trạng thái";
        CsiDesign.OnDpiSettled(this, () => SetWrapWidth(wrapWidth));
        SetStatus("Chưa có dữ liệu", CsiTone.Neutral);
    }

    public void SetStatus(string text, CsiTone tone)
    {
        label.Text = text;
        label.ForeColor = CsiDesign.TextColor(tone);
        dot.Tone = tone;
        AccessibleDescription = text;
    }

    public void SetWrapWidth(int deviceWidth)
    {
        wrapWidth = deviceWidth;
        if (deviceWidth <= 0) return;
        int dotWidth = dot.GetPreferredSize(Size.Empty).Width + dot.Margin.Horizontal;
        label.MaximumSize = new Size(Math.Max(40, deviceWidth - dotWidth), 0);
        MaximumSize = new Size(Math.Max(40, deviceWidth), 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) font.Dispose();
        base.Dispose(disposing);
    }
}

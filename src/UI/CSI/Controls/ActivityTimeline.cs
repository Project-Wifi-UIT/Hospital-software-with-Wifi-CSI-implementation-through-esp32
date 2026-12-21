using Hospital.Csi;

namespace HospitalUsers.Forms.CsiControls;

// Dòng thời gian đánh giá theo phòng; mỗi hàng gồm mốc giờ và trạng thái bằng chữ.
internal sealed class ActivityTimeline : FlowLayoutPanel, ICsiWrap
{
    private const int TimeColumnLogical = 72;

    private readonly Font font = CsiDesign.Body();
    private int wrapWidth;

    public ActivityTimeline()
    {
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Margin = Padding.Empty;
        Padding = Padding.Empty;
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = "Dòng thời gian đánh giá";
        CsiDesign.OnDpiSettled(this, () => SetWrapWidth(wrapWidth));
    }

    public void SetHistory(IReadOnlyList<Assessment> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        SuspendLayout();
        try
        {
            while (Controls.Count != 0) Controls[0].Dispose();
            if (history.Count == 0)
            {
                Controls.Add(MakeLabel("Chưa có dữ liệu", CsiDesign.Muted));
            }
            else
            {
                foreach (var assessment in history)
                {
                    var row = new TransparentFlowPanel
                    {
                        FlowDirection = FlowDirection.LeftToRight,
                        WrapContents = true,
                        AutoSize = true,
                        AutoSizeMode = AutoSizeMode.GrowAndShrink
                    };
                    var time = MakeLabel(assessment.EffectiveUtc.ToLocalTime().ToString("HH:mm:ss"), CsiDesign.Navy);
                    time.MinimumSize = new Size(LogicalToDeviceUnits(TimeColumnLogical), 0);
                    row.Controls.Add(time);
                    row.Controls.Add(MakeLabel(CsiDesign.StateText(assessment.State), CsiDesign.Navy));
                    Controls.Add(row);
                }
            }
            AccessibleDescription = history.Count == 0
                ? "Chưa có dữ liệu"
                : $"{history.Count} đánh giá gần nhất";
        }
        finally
        {
            ResumeLayout(true);
        }
        if (wrapWidth > 0) SetWrapWidth(wrapWidth);
    }

    public void SetWrapWidth(int deviceWidth)
    {
        wrapWidth = deviceWidth;
        if (deviceWidth <= 0) return;
        int timeColumn = LogicalToDeviceUnits(TimeColumnLogical) + LogicalToDeviceUnits(8);
        foreach (Control child in Controls)
        {
            switch (child)
            {
                case Label label:
                    label.MaximumSize = new Size(deviceWidth, 0);
                    break;
                case FlowLayoutPanel row:
                    row.MaximumSize = new Size(deviceWidth, 0);
                    if (row.Controls.Count == 2 && row.Controls[1] is Label state)
                        state.MaximumSize = new Size(Math.Max(40, deviceWidth - timeColumn), 0);
                    break;
            }
        }
        MaximumSize = new Size(deviceWidth, 0);
    }

    private Label MakeLabel(string text, Color color) => new()
    {
        AutoSize = true,
        TabStop = false,
        Text = text,
        Font = font,
        ForeColor = color,
        Margin = new Padding(0, LogicalToDeviceUnits(1), LogicalToDeviceUnits(8), LogicalToDeviceUnits(1))
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing) font.Dispose();
        base.Dispose(disposing);
    }
}

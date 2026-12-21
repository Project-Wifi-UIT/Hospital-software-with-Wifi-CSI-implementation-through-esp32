namespace HospitalUsers.Forms.CsiControls;

// FlowLayoutPanel trong suốt để đặt trên nền thẻ trắng hoặc nền sân khấu.
internal class TransparentFlowPanel : FlowLayoutPanel
{
    public TransparentFlowPanel()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Margin = Padding.Empty;
        Padding = Padding.Empty;
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
    }
}

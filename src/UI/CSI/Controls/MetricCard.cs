namespace HospitalUsers.Forms.CsiControls;

// Thẻ chỉ số: tiêu đề nhỏ, giá trị lớn và dòng mô tả; cập nhật tại chỗ giữ nguyên focus.
internal sealed class MetricCard : CsiCard
{
    private readonly Font bodyFont = CsiDesign.Body();
    private readonly Font valueFont = CsiDesign.Value();
    private readonly Label title;
    private readonly Label value;
    private readonly Label detail;

    public MetricCard()
    {
        title = AddLabel("", bodyFont, CsiDesign.Muted);
        value = AddLabel("", valueFont, CsiDesign.Navy);
        detail = AddLabel("", bodyFont, CsiDesign.Navy);
        AccessibleName = "Thẻ chỉ số";
        SetValue("", "", "");
    }

    public void SetValue(string title, string value, string detail)
    {
        this.title.Text = title;
        this.value.Text = value;
        this.detail.Text = detail;
        AccessibleName = string.IsNullOrWhiteSpace(title) ? "Thẻ chỉ số" : title;
        AccessibleDescription = string.Join(". ",
            new[] { title, value, detail }.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            bodyFont.Dispose();
            valueFont.Dispose();
        }
        base.Dispose(disposing);
    }
}

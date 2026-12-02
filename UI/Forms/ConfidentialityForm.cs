// Mo noi dung thoa thuan bao mat de nguoi dang ky doc.
// Viec mo cua so khong tu danh dau nguoi dung da dong y.
namespace HospitalUsers.Forms;

public partial class ConfidentialityForm : Form
{
    // Doc van ban thoa thuan bao mat duoc nhung san trong tai nguyen cua assembly va hien thi len o van ban.
    public ConfidentialityForm()
    {
        InitializeComponent();
        using var stream = typeof(ConfidentialityForm).Assembly.GetManifestResourceStream(
            "HospitalUsers.Policies.ThoaThuanBaoMatBenhVien.txt")
            ?? throw new InvalidOperationException("Missing confidentiality agreement resource.");
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        txtAgreement.Text = reader.ReadToEnd().ReplaceLineEndings(Environment.NewLine);
        txtAgreement.SelectionStart = 0;
        txtAgreement.SelectionLength = 0;
    }

    // Can chuan kich thuoc hop thoai thoa thuan bao mat theo man hinh hien tai tranh bi tran hoac qua nho.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        AppForm.FitToWorkingArea(this, 820, 640, 560, 420, enlargeOnHiRes: true);
    }
}

namespace HospitalUsers.Forms;

public partial class ConfidentialityForm : Form
{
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
}

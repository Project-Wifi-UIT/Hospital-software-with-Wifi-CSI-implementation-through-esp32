// Man hinh dang nhap cong thong tin benh nhan va man hinh ho so dieu tri minh hoa.
// Tach biet hoan toan voi luong dang nhap nhan vien SQL Server / JWT.
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

// Form dang nhap cho benh nhan bang ma ho so, so dien thoai hoac email.
public partial class PatientLoginForm : AppForm
{
    // SubmitAsync goi service de xac thuc thong tin benh nhan.
    private readonly IPatientAuthService service;
    // SetBusy va SubmitAsync dung busy de ngan gui trung va dong form khi dang xu ly.
    private bool busy;

    public PatientLoginForm() : this(new PatientPortalService()) { }

    // Khoi tao form dang nhap cong benh nhan va gan su kien tuong tac ban phim/nut bam.
    public PatientLoginForm(IPatientAuthService patientService)
    {
        service = patientService;
        InitializeComponent();
        chkHienMatKhau.CheckedChanged += (_, _) => txtMatKhauBenhNhan.UseSystemPasswordChar = !chkHienMatKhau.Checked;
        btnDangNhapBenhNhan.Click += async (_, _) => await SubmitAsync();
        btnQuayLaiNhanVien.Click += (_, _) => Close();
        Content.Resize += (_, _) => AlignInputs();
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
        AlignInputs();
    }

    // Can lai do rong cac o nhap theo vung Content sau khi WinForms/AppForm scale theo DPI.
    private void AlignInputs()
    {
        // AlignInputs tinh scale, le va do rong de can giua cac dieu khien theo DPI.
        float scale = Math.Max(1f, DeviceDpi / 96f);
        int sideMargin = (int)Math.Round(48 * scale);
        int maxBox = (int)Math.Round(606 * scale);
        int boxW = Math.Min(maxBox, Math.Max((int)Math.Round(260 * scale), Content.ClientSize.Width - sideMargin * 2));
        int boxX = Math.Max((int)Math.Round(16 * scale), (Content.ClientSize.Width - boxW) / 2);

        // AlignInputs ap dung cung vi tri va do rong cho nhom dieu khien nay.
        Control[] fullWidthControls =
        [
            lblPageTitle, lblPageSubtitle, lblIdentifier, txtMaBenhNhan, lblLoiTaiKhoan,
            lblPassword, txtMatKhauBenhNhan, lblLoiMatKhau, btnDangNhapBenhNhan,
            btnQuayLaiNhanVien, lblHintDemo, lblThongBao
        ];
        foreach (var ctrl in fullWidthControls)
        {
            ctrl.Left = boxX;
            ctrl.Width = boxW;
        }
        chkHienMatKhau.Left = boxX;
    }

    // Kiem tra dau vao va xac thuc dang nhap cong benh nhan.
    private async Task SubmitAsync()
    {
        if (busy) return;
        lblLoiTaiKhoan.Text = lblLoiMatKhau.Text = lblThongBao.Text = "";
        SetBusy(true);

        // result chua ket qua dang nhap de SubmitAsync hien loi hoac mo ho so.
        var result = await service.LoginAsync(txtMaBenhNhan.Text, txtMatKhauBenhNhan.Text);
        txtMatKhauBenhNhan.Clear();
        SetBusy(false);

        if (!result.Success || result.Patient is null)
        {
            lblThongBao.ForeColor = Red;
            lblThongBao.Text = result.Message;
            if (result.Errors is not null)
            {
                lblLoiTaiKhoan.Text = result.Errors.GetValueOrDefault("Identifier", "");
                lblLoiMatKhau.Text = result.Errors.GetValueOrDefault("Password", "");
            }
            if (lblLoiTaiKhoan.Text.Length > 0) txtMaBenhNhan.Focus();
            else txtMatKhauBenhNhan.Focus();
            return;
        }

        chkHienMatKhau.Checked = false;
        Hide();
        var portalService = service as IPatientPortalService ?? new PatientPortalService();
        using (var portal = new PatientPortalForm(result.Patient, portalService))
            portal.ShowDialog(this);
        await service.LogoutAsync();
        Show();
        txtMatKhauBenhNhan.Focus();
    }

    // Khoa cac o nhap va nut bam trong luc cho xac thuc.
    private void SetBusy(bool value)
    {
        busy = value;
        foreach (Control c in new Control[] { txtMaBenhNhan, txtMatKhauBenhNhan, chkHienMatKhau, btnDangNhapBenhNhan, btnQuayLaiNhanVien })
            c.Enabled = !value;
        btnDangNhapBenhNhan.Text = value ? "Đang xác thực..." : "Đăng nhập cổng bệnh nhân";
        UseWaitCursor = value;
    }
}

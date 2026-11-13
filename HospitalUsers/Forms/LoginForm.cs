using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class LoginForm : AppForm
{
    private readonly IAuthService service;
    private bool busy;
    private readonly bool adminOnly;

    public LoginForm() : this(new AuthService(new HospitalUsers.Data.UserRepository(
        () => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? ""))) { }

    public LoginForm(IAuthService auth, bool adminOnly = false)
    {
        this.adminOnly = adminOnly;
        service = auth;
        InitializeComponent();
        if (adminOnly)
        {
            Text = "Hospital administration — Tailscale";
            btnDangKy.Visible = false;
        }
        chkHienMatKhau.CheckedChanged += (_, _) => txtMatKhau.UseSystemPasswordChar = !chkHienMatKhau.Checked;
        btnDangNhap.Click += async (_, _) => await SubmitAsync();
        btnThoat.Click += (_, _) => Close();
        btnDangKy.Click += (_, _) => OpenRegistration();
        btnQuenMatKhau.Click += (_, _) =>
        {
            if (service is not IOtpAuthService otp) { lblThongBao.Text = "Khôi phục mật khẩu cần chế độ Internet API."; return; }
            txtMatKhau.Clear(); using var recovery = new ForgotPasswordForm(otp, txtTenDangNhap.Text); recovery.ShowDialog(this);
        };
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private async Task SubmitAsync()
    {
        if (busy) return;
        lblLoiTaiKhoan.Text = lblLoiMatKhau.Text = lblThongBao.Text = "";
        SetBusy(true);
        var result = await service.LoginAsync(txtTenDangNhap.Text, txtMatKhau.Text);
        txtMatKhau.Clear();
        if (service is IOtpAuthService otp && (result.DeliveryTicket is not null || result.ChallengeId is not null))
            result = OtpForm.Complete(this, otp, result);
        SetBusy(false);
        if (!result.Success)
        {
            lblThongBao.Text = result.Message;
            if (result.Errors is not null)
            {
                lblLoiTaiKhoan.Text = result.Errors.GetValueOrDefault("Identifier", "");
                lblLoiMatKhau.Text = result.Errors.GetValueOrDefault("Password", "");
            }
            txtMatKhau.Clear();
            if (lblLoiTaiKhoan.Text.Length > 0) txtTenDangNhap.Focus(); else txtMatKhau.Focus();
            return;
        }
        txtMatKhau.Clear();
        chkHienMatKhau.Checked = false;
        if (adminOnly && (result.User is not { IsAdmin: true } || service is not IAdminService))
        {
            await service.LogoutAsync();
            lblThongBao.Text = "An administrator account is required.";
            return;
        }
        Hide();
        if (adminOnly)
        {
            using var admin = new AdminForm(result.User!, (IAdminService)service);
            admin.ShowDialog();
        }
        else
        {
            using var main = new MainForm(result.User!, service as IAdminService);
            main.ShowDialog();
        }
        await service.LogoutAsync();
        Show();
        txtMatKhau.Focus();
    }

    private void OpenRegistration()
    {
        txtMatKhau.Clear();
        Hide();
        using var register = new RegisterForm(service);
        register.ShowDialog();
        Show();
        if (register.RegisteredStaffId is not null)
        {
            txtTenDangNhap.Text = register.RegisteredStaffId;
            lblThongBao.ForeColor = Color.FromArgb(24, 114, 76);
            lblThongBao.Text = "Đăng ký thành công. Vui lòng đăng nhập.";
        }
        txtMatKhau.Focus();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        foreach (Control c in new Control[] { txtTenDangNhap, txtMatKhau, chkHienMatKhau, btnDangNhap, btnDangKy, btnThoat, btnQuenMatKhau }) c.Enabled = !value;
        btnDangNhap.Text = value ? "Đang xử lý..." : "Đăng nhập";
        lblThongBao.ForeColor = Red;
        UseWaitCursor = value;
    }

    internal Task TestSubmitAsync(string identifier, string password)
    {
        txtTenDangNhap.Text = identifier;
        txtMatKhau.Text = password;
        return SubmitAsync();
    }
    internal bool ReadyAfterFailure => btnDangNhap.Enabled && txtMatKhau.Text.Length == 0;
    internal string StatusText => lblThongBao.Text;
}

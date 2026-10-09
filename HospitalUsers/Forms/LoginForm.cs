using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public sealed class LoginForm : AppForm
{
    private readonly AuthService service;
    private readonly TextBox txtTenDangNhap;
    private readonly TextBox txtMatKhau;
    private readonly Label lblLoiTaiKhoan;
    private readonly Label lblLoiMatKhau;
    private readonly Label lblThongBao;
    private readonly Button btnDangNhap;
    private readonly Button btnDangKy;
    private readonly Button btnThoat;
    private readonly CheckBox chkHienMatKhau;
    private bool busy;

    public LoginForm(AuthService auth) : base("Đăng nhập")
    {
        service = auth;
        Content.Controls.Add(TextLabel("Đăng nhập", 80, 65, 590, 54, 26, bold: true));
        Content.Controls.Add(TextLabel("Truy cập hồ sơ nhân viên bệnh viện", 80, 127, 590, 30, 11, Muted));
        Content.Controls.Add(TextLabel("Email nội bộ / Mã nhân viên *", 80, 191, 590, 26, bold: true));
        txtTenDangNhap = Input("txtTenDangNhap", 80, 223, 570, 100);
        txtTenDangNhap.PlaceholderText = "BV-1024 hoặc ten@hospitalX.vn";
        lblLoiTaiKhoan = ErrorLabel(80, 255, 570);
        Content.Controls.Add(TextLabel("Mật khẩu *", 80, 304, 570, 26, bold: true));
        txtMatKhau = Input("txtMatKhau", 80, 336, 570, 64, true);
        lblLoiMatKhau = ErrorLabel(80, 369, 570);
        chkHienMatKhau = new CheckBox { Name = "chkHienMatKhau", Text = "Hiện mật khẩu", Location = new Point(80, 410), AutoSize = true };
        chkHienMatKhau.CheckedChanged += (_, _) => txtMatKhau.UseSystemPasswordChar = !chkHienMatKhau.Checked;
        btnDangNhap = ActionButton("Đăng nhập", "btnDangNhap", 80, 451, 570);
        btnDangKy = ActionButton("Đăng ký tài khoản mới", "btnDangKy", 80, 507, 405, false);
        btnThoat = ActionButton("Thoát", "btnThoat", 500, 507, 150, false);
        lblThongBao = ErrorLabel(80, 567, 570, 68);
        Content.Controls.AddRange([txtTenDangNhap, lblLoiTaiKhoan, txtMatKhau, lblLoiMatKhau,
            chkHienMatKhau, btnDangNhap, btnDangKy, btnThoat, lblThongBao]);
        Control[] order = [txtTenDangNhap, txtMatKhau, chkHienMatKhau, btnDangNhap, btnDangKy, btnThoat];
        for (int i = 0; i < order.Length; i++) order[i].TabIndex = i;
        AcceptButton = btnDangNhap;
        CancelButton = btnThoat;
        btnDangNhap.Click += async (_, _) => await SubmitAsync();
        btnThoat.Click += (_, _) => Close();
        btnDangKy.Click += (_, _) => OpenRegistration();
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private async Task SubmitAsync()
    {
        if (busy) return;
        lblLoiTaiKhoan.Text = lblLoiMatKhau.Text = lblThongBao.Text = "";
        SetBusy(true);
        var result = await service.LoginAsync(txtTenDangNhap.Text, txtMatKhau.Text);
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
        Hide();
        using (var main = new MainForm(result.User!)) main.ShowDialog();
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
        foreach (Control c in new Control[] { txtTenDangNhap, txtMatKhau, chkHienMatKhau, btnDangNhap, btnDangKy, btnThoat }) c.Enabled = !value;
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

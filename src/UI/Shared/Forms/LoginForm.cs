// Nhan tai khoan, mat khau va mo buoc xac thuc tiep theo.
// Xoa o mat khau sau khi gui; dang xuat khi dong man hinh da dang nhap.
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

public partial class LoginForm : AppForm
{
    private readonly IAuthService service;
    private bool busy;
    private readonly bool adminOnly;
    // SubmitAsync luu han khoa tung ten dang nhap; UpdateLoginAvailability kiem tra han nay.
    private readonly Dictionary<string, DateTimeOffset> blockedLogins = new(StringComparer.OrdinalIgnoreCase);
    // lockTimer dinh ky don han khoa va cap nhat o nhap trong UpdateLoginAvailability.
    private readonly System.Windows.Forms.Timer lockTimer = new() { Interval = 1000 };

    public LoginForm() : this(new HospitalApiClient(Program.StableApiUrl)) { }

    // Khoi tao form dang nhap, gan su kien nut bam va an nut dang ky neu chi danh cho admin
    public LoginForm(IAuthService auth, bool adminOnly = false)
    {
        this.adminOnly = adminOnly;
        service = auth;
        InitializeComponent();
        if (service is HospitalApiClient api)
        {
            lblServerStatus.Text = "Đang kiểm tra kết nối máy chủ…";
            // Timer goi lai RefreshServerStatusAsync de phat hien mat va phuc hoi ket noi.
            var serverStatusTimer = new System.Windows.Forms.Timer(components!) { Interval = 15_000 };
            serverStatusTimer.Tick += async (_, _) => await RefreshServerStatusAsync(api, serverStatusTimer);
            Shown += async (_, _) => await RefreshServerStatusAsync(api, serverStatusTimer);
        }
        // v0.9.0 - Admin path API-only: da xoa else if (service is AuthService) branch
        lockTimer.Tick += (_, _) =>
        {
            foreach (var entry in blockedLogins.Where(entry => entry.Value <= DateTimeOffset.UtcNow).ToArray())
                blockedLogins.Remove(entry.Key);
            UpdateLoginAvailability();
            if (blockedLogins.Count == 0) lockTimer.Stop();
        };
        txtTenDangNhap.TextChanged += (_, _) =>
        {
            UpdateLoginAvailability();
            if (lblLoiTaiKhoan.Text.Length > 0)
            {
                lblLoiTaiKhoan.Text = "";
                boxTenDangNhap.HasError = false;
            }
        };
        txtMatKhau.TextChanged += (_, _) =>
        {
            if (lblLoiMatKhau.Text.Length > 0)
            {
                lblLoiMatKhau.Text = "";
                boxMatKhau.HasError = false;
            }
        };
        FormClosed += (_, _) => lockTimer.Dispose();
#if Worker_CLIENT
        Text = "Hospital App — Nhân viên y tế";
        btnCongBenhNhan.Visible = btnCongBenhNhan.TabStop = false;
#else
        btnCongBenhNhan.Click += (_, _) => OpenPatientPortal();
#endif
        if (adminOnly)
        {
            Text = "Hospital administration — Tailscale";
            btnDangKy.Visible = false;
            btnCongBenhNhan.Visible = false;
            btnCongBenhNhan.TabStop = false;
        }
        chkHienMatKhau.CheckedChanged += (_, _) => boxMatKhau.PasswordVisible = chkHienMatKhau.Checked;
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

    protected override void OnResponsiveLayoutChanged()
    {
        if (Content is null || lblPageTitle is null) return;
        int w = Content.ClientSize.Width;
        int padX = ScalePx(IsNarrowWindow ? 20 : 48);
        int maxFormW = ScalePx(480);
        int formW = Math.Min(maxFormW, Math.Max(ScalePx(240), w - padX * 2));
        int left = Math.Max(padX, (w - formW) / 2);

        SizeButtonToText(btnCongBenhNhan, 160, 34, horizontalPad96: 24);
        btnCongBenhNhan.Location = new Point(Math.Max(padX, w - ScalePx(20) - btnCongBenhNhan.Width), ScalePx(18));

        int y = (btnCongBenhNhan.Visible ? btnCongBenhNhan.Bottom : ScalePx(24)) + ScalePx(20);
        int titleH = MeasureTextHeight(lblPageTitle, formW, ScalePx(42));
        lblPageTitle.SetBounds(left, y, formW, titleH);
        y += titleH + ScalePx(6);

        int subH = MeasureTextHeight(lblPageSubtitle, formW, ScalePx(36), multiLine: true);
        lblPageSubtitle.SetBounds(left, y, formW, subH);
        y += subH + ScalePx(4);

        int statusH = MeasureTextHeight(lblServerStatus, formW, ScalePx(22));
        lblServerStatus.SetBounds(left, y, formW, statusH);
        y += statusH + ScalePx(22);

        int labelH = ScalePx(22);
        int inputH = ScalePx(42);
        int errH = ScalePx(24);

        lblIdentifier.SetBounds(left, y, formW, labelH);
        y += labelH + ScalePx(4);
        boxTenDangNhap.SetBounds(left, y, formW, inputH);
        y += inputH + ScalePx(2);
        lblLoiTaiKhoan.SetBounds(left, y, formW, errH);
        y += errH + ScalePx(8);

        lblPassword.SetBounds(left, y, formW, labelH);
        y += labelH + ScalePx(4);
        boxMatKhau.SetBounds(left, y, formW, inputH);
        y += inputH + ScalePx(2);
        lblLoiMatKhau.SetBounds(left, y, formW, errH);
        y += errH + ScalePx(6);

        SizeButtonToText(btnQuenMatKhau, 136, 30, horizontalPad96: 16);
        int rowH = Math.Max(chkHienMatKhau.Height, btnQuenMatKhau.Height);
        chkHienMatKhau.Location = new Point(left, y + (rowH - chkHienMatKhau.Height) / 2);
        btnQuenMatKhau.Location = new Point(left + formW - btnQuenMatKhau.Width, y + (rowH - btnQuenMatKhau.Height) / 2);
        y += rowH + ScalePx(18);

        btnDangNhap.SetBounds(left, y, formW, ScalePx(44));
        y += btnDangNhap.Height + ScalePx(16);

        lblDivider.SetBounds(left, y, formW, ScalePx(22));
        y += lblDivider.Height + ScalePx(12);

        int exitW = ScalePx(128);
        int gap = ScalePx(12);
        if (btnDangKy.Visible)
        {
            int regW = Math.Max(ScalePx(140), formW - exitW - gap);
            btnDangKy.SetBounds(left, y, regW, ScalePx(42));
            btnThoat.SetBounds(left + regW + gap, y, formW - regW - gap, ScalePx(42));
        }
        else
        {
            btnThoat.SetBounds(left, y, formW, ScalePx(42));
        }
        y += ScalePx(42) + ScalePx(14);

        lblThongBao.SetBounds(left, y, formW, ScalePx(48));
    }

    // Mo cong dang nhap danh cho benh nhan va xoa mat khau nhan vien dang nhap do.
    private void OpenPatientPortal()
    {
        if (busy || adminOnly) return;
        txtMatKhau.Clear();
        Hide();
        using var patientApi = service is HospitalApiClient api ? new PatientPortalApiService(api.BaseUrl) : null;
        using var patientLogin = patientApi is null ? new PatientLoginForm() : new PatientLoginForm(patientApi);
        patientLogin.OnLoginSucceededAsync = (patient, authService) =>
        {
            var portalService = authService as IPatientPortalService ?? PatientPortalAuthService.Shared;
            var assistantService = ReferenceEquals(authService, patientApi) ? patientApi as IPatientAssistantService : null;
            using var portal = new PatientPortalForm(patient, portalService, assistantService);
            portal.ShowDialog(patientLogin);
            return Task.CompletedTask;
        };
        patientLogin.ShowDialog();
        Show();
        txtTenDangNhap.Focus();
    }

    // Xu ly gui thong tin dang nhap va hoan tat buoc xac thuc OTP/Authenticator neu co
    private async Task SubmitAsync()
    {
        if (busy || !btnDangNhap.Enabled) return;
        lblLoiTaiKhoan.Text = lblLoiMatKhau.Text = lblThongBao.Text = "";
        boxTenDangNhap.HasError = boxMatKhau.HasError = false;
        SetBusy(true);
        // identifier gan ket phan hoi khoa cua LoginAsync voi gia tri vua nhap.
        string identifier = txtTenDangNhap.Text.Trim();
        var result = await service.LoginAsync(identifier, txtMatKhau.Text);
        if (result.BlockedUntil is { } until)
        {
            blockedLogins[identifier] = until;
            lockTimer.Start();
        }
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
                boxTenDangNhap.HasError = lblLoiTaiKhoan.Text.Length > 0;
                boxMatKhau.HasError = lblLoiMatKhau.Text.Length > 0;
            }
            txtMatKhau.Clear();
            if (lblLoiTaiKhoan.Text.Length > 0) txtTenDangNhap.Focus(); else txtMatKhau.Focus();
            return;
        }
        txtMatKhau.Clear();
        chkHienMatKhau.Checked = false;
#if Worker_CLIENT
        if (!Program.CanOpenWorker(result.User))
        {
            SetBusy(true);
            try { await service.LogoutAsync(); }
            finally { SetBusy(false); }
            lblThongBao.Text = "Chỉ dành cho tài khoản bác sĩ hoặc điều dưỡng đã được duyệt.";
            return;
        }
#endif
        if (adminOnly && service is HospitalApiClient client && await CsiNavigation.FleetOnly(this, client))
        {
            await service.LogoutAsync();
            txtMatKhau.Focus();
            return;
        }
        // Kiem tra quyen quan tri neu dang mo che do chi danh cho admin
        if (adminOnly && (service is not HospitalApiClient api || !await AdminDashboardForm.SelectAppointmentAsync(this, api)))
        {
            await service.LogoutAsync();
            lblThongBao.Text = "An administrator account is required.";
            return;
        }
        // Mo man hinh quan tri hoac man hinh chinh tuy vai tro roi dang xuat khi dong
        Hide();
        if (adminOnly)
        {
            using var admin = new AdminDashboardForm(result.User!, (IAdminService)service, standaloneSession: true);
            admin.ShowDialog();
        }
        else
        {
            // Truyen ca authService (service) de MainForm co the tai lai ho so va gui quan sat cho Bac si.
            using var main = new MainForm(result.User!, service as IAdminService, service);
            main.ShowDialog();
        }
        await service.LogoutAsync();
        Show();
        txtMatKhau.Focus();
    }

    // Mo form dang ky va tu dien ma nhan vien neu dang ky thanh cong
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
            lblThongBao.ForeColor = UiTheme.SuccessText;
            lblThongBao.Text = "Đăng ký thành công. Vui lòng đăng nhập.";
        }
        txtMatKhau.Focus();
    }

    // Khoa/mo khoa cac control nhap lieu khi dang goi dich vu
    private void SetBusy(bool value)
    {
        busy = value;
        foreach (Control c in new Control[] { txtTenDangNhap, txtMatKhau, chkHienMatKhau, btnDangNhap, btnDangKy, btnThoat, btnQuenMatKhau, btnCongBenhNhan }) c.Enabled = !value;
        UpdateLoginAvailability();
        btnDangNhap.IsLoading = value;
        btnDangNhap.Text = value ? "Đang xử lý..." : "Đăng nhập";
        lblThongBao.ForeColor = Red;
        UseWaitCursor = value;
    }

    private void UpdateLoginAvailability()
    {
        // locked quyet dinh nut dang nhap va o mat khau co duoc su dung hay khong.
        bool locked = blockedLogins.TryGetValue(txtTenDangNhap.Text.Trim(), out var until) && until > DateTimeOffset.UtcNow;
        txtMatKhau.Enabled = chkHienMatKhau.Enabled = btnDangNhap.Enabled = !busy && !locked;
    }

    private async Task RefreshServerStatusAsync(HospitalApiClient api, System.Windows.Forms.Timer timer)
    {
        timer.Stop();
        bool connected = await api.CheckServerAsync();
        if (IsDisposed || Disposing) return;
        lblServerStatus.Text = connected ? "Đã kết nối máy chủ" : "Không thể kết nối máy chủ";
        lblServerStatus.ForeColor = connected ? UiTheme.SuccessText : Red;
        timer.Start();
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

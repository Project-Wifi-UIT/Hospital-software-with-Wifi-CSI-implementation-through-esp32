using System.ComponentModel;
using HospitalUsers.Models;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

/// <summary>
/// Event payload raised when a patient authenticates successfully through <see cref="PatientLoginForm"/>.
/// </summary>
public sealed class PatientAuthenticatedEventArgs(PatientProfile patient, IPatientAuthService authService) : EventArgs
{
    public PatientProfile Patient { get; } = patient;
    public IPatientAuthService AuthService { get; } = authService;
}

/// <summary>
/// Split-screen Patient Portal Login form using the <c>HospitalUsers.UI</c> Design System.
/// Provides ready hooks (<see cref="Authenticated"/> / <see cref="OnLoginSucceededAsync"/>) for
/// connecting the main patient dashboard without embedding dashboard UI here.
/// </summary>
public partial class PatientLoginForm : PatientAuthSplitForm
{
    private static bool AllowLocalMockAuthFlows =>
#if CLIENT_DISTRIBUTION
        false;
#else
        true;
#endif

    private static string? rememberedIdentifier;

    private readonly IPatientAuthService service;
    private readonly PatientPortalAuthService localAuthService;
    private bool busy;

    private readonly Label lblTitle;
    private readonly Label lblSubtitle;
    private readonly Label lblBanner;
    private readonly Label lblIdentifier;
    private readonly HospitalTextBox txtIdentifier;
    private readonly Label lblIdentifierError;
    private readonly Label lblPassword;
    private readonly HospitalTextBox txtPassword;
    private readonly Label lblPasswordError;
    private readonly CheckBox chkRemember;
    private readonly LinkLabel lnkForgotPassword;
    private readonly HospitalButton btnLogin;
    private readonly Label lblNoAccount;
    private readonly LinkLabel lnkRegister;
    private readonly Panel divider;
    private readonly HospitalButton btnBackToStaff;
    private readonly Label lblDemoHint;

    /// <summary>
    /// Raised after a patient signs in successfully.
    /// </summary>
    public event EventHandler<PatientAuthenticatedEventArgs>? Authenticated;

    /// <summary>
    /// Optional async hook invoked on successful login to launch the patient dashboard.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<PatientProfile, IPatientAuthService, Task>? OnLoginSucceededAsync { get; set; }

    /// <summary>
    /// Most recently authenticated patient profile in this dialog instance.
    /// </summary>
    public PatientProfile? AuthenticatedPatient { get; private set; }

    public PatientLoginForm() : this(PatientPortalAuthService.Shared) { }

    public PatientLoginForm(
        IPatientAuthService patientService,
        Func<PatientProfile, IPatientAuthService, Task>? onLoginSucceededAsync = null)
    {
        service = patientService ?? PatientPortalAuthService.Shared;
        localAuthService = service as PatientPortalAuthService ?? PatientPortalAuthService.Shared;
        OnLoginSucceededAsync = onLoginSucceededAsync;

        InitializeComponent();

        lblTitle = new Label
        {
            Text = "Đăng nhập bệnh nhân",
            Font = UiTheme.PageTitle,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            AutoSize = false,
            TabStop = false
        };

        lblSubtitle = new Label
        {
            Text = "Tra cứu hồ sơ khám chữa bệnh và lịch hẹn trực tuyến",
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            AutoSize = false,
            TabStop = false
        };

        lblBanner = new Label
        {
            Font = UiTheme.Body,
            Padding = new Padding(12, 8, 12, 8),
            AutoSize = false,
            Visible = false,
            TabStop = false
        };

        lblIdentifier = CreateFieldLabel("Mã bệnh nhân / Số điện thoại / Email *");
        txtIdentifier = new HospitalTextBox
        {
            IconKind = HospitalIconKind.User,
            PlaceholderText = "VD: BN-202601, 0912345678 hoặc email",
            MaxLength = 100,
            TabIndex = 0
        };
        lblIdentifierError = CreateErrorLabel();

        lblPassword = CreateFieldLabel("Mật khẩu *");
        txtPassword = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Lock,
            IsPassword = true,
            PlaceholderText = "Nhập mật khẩu của bạn",
            MaxLength = 64,
            TabIndex = 1
        };
        lblPasswordError = CreateErrorLabel();

        chkRemember = new CheckBox
        {
            Text = "Ghi nhớ tài khoản",
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            AutoSize = true,
            Cursor = Cursors.Hand,
            TabIndex = 2
        };

        lnkForgotPassword = CreateActionLink("Quên mật khẩu?");
        lnkForgotPassword.TabIndex = 3;

        btnLogin = new HospitalButton
        {
            Text = "Đăng nhập",
            LoadingText = "Đang xác thực...",
            Variant = HospitalButtonVariant.Primary,
            TabIndex = 4
        };

        lblNoAccount = new Label
        {
            Text = "Chưa có tài khoản bệnh nhân?",
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            AutoSize = true,
            TabStop = false
        };

        lnkRegister = CreateActionLink("Đăng ký ngay");
        lnkRegister.TabIndex = 5;

        divider = CreateDivider();

        btnBackToStaff = new HospitalButton
        {
#if Patient_CLIENT
            Text = "Thoát cổng bệnh nhân",
#else
            Text = "Quay lại cổng nhân viên y tế",
#endif
            Variant = HospitalButtonVariant.Secondary,
            IconKind = HospitalIconKind.ArrowLeft,
            TabIndex = 6
        };

        lblDemoHint = new Label
        {
            Text = "Tài khoản mẫu: BN-202601 / 0912345678 • Mật khẩu: BenhNhan@2026",
            Font = UiTheme.Caption,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = false,
            TabStop = false
        };

        if (!AllowLocalMockAuthFlows)
        {
            foreach (Control control in new Control[] { lblNoAccount, lnkRegister, lblDemoHint })
            {
                control.Visible = false;
                control.TabStop = false;
                control.Enabled = false;
            }
        }

        CardPanel.Controls.AddRange(
        [
            lblTitle, lblSubtitle, lblBanner,
            lblIdentifier, txtIdentifier, lblIdentifierError,
            lblPassword, txtPassword, lblPasswordError,
            chkRemember, lnkForgotPassword,
            btnLogin, lblNoAccount, lnkRegister,
            divider, btnBackToStaff, lblDemoHint
        ]);

        AcceptButton = btnLogin;
        CancelButton = btnBackToStaff;

        if (!string.IsNullOrWhiteSpace(rememberedIdentifier))
        {
            txtIdentifier.Text = rememberedIdentifier;
            chkRemember.Checked = true;
        }

        txtIdentifier.TextChanged += (_, _) =>
        {
            if (lblIdentifierError.Visible)
            {
                BindErrorText(lblIdentifierError, txtIdentifier, null);
                UpdateSplitLayout();
            }
        };

        txtPassword.TextChanged += (_, _) =>
        {
            if (lblPasswordError.Visible)
            {
                BindErrorText(lblPasswordError, txtPassword, null);
                UpdateSplitLayout();
            }
        };

        btnLogin.Click += async (_, _) => await SubmitAsync();
        btnBackToStaff.Click += (_, _) => Close();
        lnkRegister.LinkClicked += (_, _) => OpenRegisterForm();
        lnkForgotPassword.LinkClicked += (_, _) => OpenResetPasswordForm();
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
    }

    protected override int LayoutCardContent(int innerWidth, int startX, int startY)
    {
        int y = startY;
        int gapSm = UiTheme.Scale(this, 6);
        int gapMd = UiTheme.Scale(this, 14);
        int gapLg = UiTheme.Scale(this, 20);
        int inputH = UiTheme.Scale(this, 42);
        int btnH = UiTheme.Scale(this, 42);
        int labelH = UiTheme.Scale(this, 20);

        lblTitle.SetBounds(startX, y, innerWidth, UiTheme.Scale(this, 36));
        y += lblTitle.Height + UiTheme.Scale(this, 4);

        int subH = Math.Max(UiTheme.Scale(this, 22), MeasureWrappedHeight(this, lblSubtitle.Text, lblSubtitle.Font, innerWidth));
        lblSubtitle.SetBounds(startX, y, innerWidth, subH);
        y += subH + gapLg;

        if (lblBanner.Visible)
        {
            int padV = UiTheme.Scale(this, 18);
            int padH = UiTheme.Scale(this, 24);
            int bannerH = Math.Max(UiTheme.Scale(this, 38), MeasureWrappedHeight(this, lblBanner.Text, lblBanner.Font, innerWidth - padH) + padV);
            lblBanner.SetBounds(startX, y, innerWidth, bannerH);
            y += bannerH + gapMd;
        }

        lblIdentifier.SetBounds(startX, y, innerWidth, labelH);
        y += labelH + gapSm;

        txtIdentifier.SetBounds(startX, y, innerWidth, inputH);
        y += inputH;

        if (lblIdentifierError.Visible)
        {
            y += UiTheme.Scale(this, 4);
            int errH = Math.Max(UiTheme.Scale(this, 18), MeasureWrappedHeight(this, lblIdentifierError.Text, lblIdentifierError.Font, innerWidth));
            lblIdentifierError.SetBounds(startX, y, innerWidth, errH);
            y += errH;
        }
        y += gapMd;

        lblPassword.SetBounds(startX, y, innerWidth, labelH);
        y += labelH + gapSm;

        txtPassword.SetBounds(startX, y, innerWidth, inputH);
        y += inputH;

        if (lblPasswordError.Visible)
        {
            y += UiTheme.Scale(this, 4);
            int errH = Math.Max(UiTheme.Scale(this, 18), MeasureWrappedHeight(this, lblPasswordError.Text, lblPasswordError.Font, innerWidth));
            lblPasswordError.SetBounds(startX, y, innerWidth, errH);
            y += errH;
        }
        y += UiTheme.Scale(this, 12);

        // Remember checkbox & Forgot Password link aligned on one row.
        int rowH = chkRemember.PreferredSize.Height;
        if (lnkForgotPassword.Visible)
        {
            rowH = Math.Max(rowH, lnkForgotPassword.PreferredSize.Height);
            lnkForgotPassword.Location = new Point(startX + innerWidth - lnkForgotPassword.PreferredSize.Width, y + (rowH - lnkForgotPassword.PreferredSize.Height) / 2);
        }
        chkRemember.Location = new Point(startX, y + (rowH - chkRemember.PreferredSize.Height) / 2);
        y += rowH + gapLg;

        btnLogin.SetBounds(startX, y, innerWidth, btnH);
        y += btnH;
        if (lblNoAccount.Visible || lnkRegister.Visible)
        {
            y += gapMd;
            // Centered register prompt.
            int promptGap = UiTheme.Scale(this, 6);
            int promptTotalW = lblNoAccount.PreferredSize.Width + promptGap + lnkRegister.PreferredSize.Width;
            int promptX = startX + Math.Max(0, (innerWidth - promptTotalW) / 2);
            int promptH = Math.Max(lblNoAccount.PreferredSize.Height, lnkRegister.PreferredSize.Height);
            lblNoAccount.Location = new Point(promptX, y + (promptH - lblNoAccount.PreferredSize.Height) / 2);
            lnkRegister.Location = new Point(promptX + lblNoAccount.PreferredSize.Width + promptGap, y + (promptH - lnkRegister.PreferredSize.Height) / 2);
            y += promptH;
        }
        y += gapLg;

        divider.SetBounds(startX, y, innerWidth, 1);
        y += UiTheme.Scale(this, 16);

        btnBackToStaff.SetBounds(startX, y, innerWidth, btnH);
        y += btnH;
        if (lblDemoHint.Visible)
        {
            y += UiTheme.Scale(this, 14);
            int hintH = Math.Max(UiTheme.Scale(this, 20), MeasureWrappedHeight(this, lblDemoHint.Text, lblDemoHint.Font, innerWidth));
            lblDemoHint.SetBounds(startX, y, innerWidth, hintH);
            y += hintH;
        }

        return y;
    }

    private async Task SubmitAsync()
    {
        if (busy)
        {
            return;
        }

        string identifier = txtIdentifier.Text.Trim();
        string password = txtPassword.Text;

        SetBanner(lblBanner, null, isError: false);
        BindErrorText(lblIdentifierError, txtIdentifier, null);
        BindErrorText(lblPasswordError, txtPassword, null);

        string? idError = PatientPortalAuthService.ValidateIdentifier(identifier);
        string? pwdError = string.IsNullOrEmpty(password) ? "Vui lòng nhập mật khẩu." : null;
        if (idError is not null || pwdError is not null)
        {
            BindErrorText(lblIdentifierError, txtIdentifier, idError);
            BindErrorText(lblPasswordError, txtPassword, pwdError);
            // Security requirement: always clear password field after submit attempt.
            ClearPasswordField();
            UpdateSplitLayout();
            if (idError is not null) txtIdentifier.Focus();
            else txtPassword.Focus();
            return;
        }

        SetBusy(true);
        IPatientAuthService activeService = service;
        PatientLoginResult result;
        try
        {
            if (service is PatientPortalApiService apiService)
            {
                result = await apiService.LoginAsync(identifier, password);
                if (!result.Success)
                {
                    bool useLocal = apiService.EndpointUnavailable;
#if !CLIENT_DISTRIBUTION
                    useLocal = useLocal || localAuthService.HasSessionModifiedAccount(identifier);
#endif
                    if (useLocal)
                    {
                        activeService = localAuthService;
                        result = await localAuthService.LoginAsync(identifier, password);
                    }
                }
            }
            else
            {
                result = await service.LoginAsync(identifier, password);
            }
        }
        finally
        {
            // Security requirement: clear password unconditionally after submit.
            ClearPasswordField();
            SetBusy(false);
        }

        if (!result.Success || result.Patient is null)
        {
            string? errId = result.Errors?.GetValueOrDefault("Identifier");
            string? errPwd = result.Errors?.GetValueOrDefault("Password");

            BindErrorText(lblIdentifierError, txtIdentifier, errId);
            BindErrorText(lblPasswordError, txtPassword, errPwd);
            SetBanner(lblBanner, result.Message, isError: true);
            UpdateSplitLayout();

            if (!string.IsNullOrEmpty(errId)) txtIdentifier.Focus();
            else txtPassword.Focus();
            return;
        }

        rememberedIdentifier = chkRemember.Checked ? identifier : null;
        AuthenticatedPatient = result.Patient;
        Authenticated?.Invoke(this, new PatientAuthenticatedEventArgs(result.Patient, activeService));

        if (OnLoginSucceededAsync is not null)
        {
            Hide();
            try
            {
                await OnLoginSucceededAsync(result.Patient, activeService);
            }
            finally
            {
                await activeService.LogoutAsync();
                if (!IsDisposed)
                {
                    Show();
                    txtPassword.Focus();
                }
            }

            return;
        }

        if (Authenticated is null)
        {
            MessageBox.Show(
                this,
                $"Đăng nhập thành công!\n\nBệnh nhân: {result.Patient.FullName}\nMã hồ sơ: {result.Patient.PatientId}\n\n(Giao diện màn hình chính Cổng bệnh nhân sẽ được nối vào hook OnLoginSucceededAsync / sự kiện Authenticated.)",
                "Cổng Thông Tin Bệnh Nhân",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            await activeService.LogoutAsync();
        }

        SetBanner(lblBanner, $"Chào mừng {result.Patient.FullName} ({result.Patient.PatientId}). Đăng nhập thành công.", isError: false);
        UpdateSplitLayout();
        txtPassword.Focus();
    }

    private void OpenRegisterForm()
    {
        if (busy || !AllowLocalMockAuthFlows)
        {
            return;
        }

        ClearPasswordField();
        using var registerForm = new PatientRegisterForm(localAuthService);
        CopyWindowBounds(this, registerForm);

        Hide();
        DialogResult dr = registerForm.ShowDialog(this);
        if (registerForm.ReturnToStaffPortal)
        {
            Close();
            return;
        }

        Show();
        if (dr == DialogResult.OK && !string.IsNullOrWhiteSpace(registerForm.RegisteredIdentifier))
        {
            txtIdentifier.Text = registerForm.RegisteredIdentifier;
            BindErrorText(lblIdentifierError, txtIdentifier, null);
            BindErrorText(lblPasswordError, txtPassword, null);
            string codeHint = string.IsNullOrWhiteSpace(registerForm.RegisteredPatientId)
                ? string.Empty
                : $" Mã hồ sơ: {registerForm.RegisteredPatientId}.";
            SetBanner(lblBanner, $"Đăng ký thành công!{codeHint} Vui lòng đăng nhập.", isError: false);
            UpdateSplitLayout();
            txtPassword.Focus();
        }
        else
        {
            txtIdentifier.Focus();
        }
    }

    private void OpenResetPasswordForm()
    {
        if (busy || (!AllowLocalMockAuthFlows && service is not PatientPortalApiService))
        {
            return;
        }

        ClearPasswordField();
        using var resetForm = new PatientResetPasswordForm(service, txtIdentifier.Text);
        CopyWindowBounds(this, resetForm);

        Hide();
        DialogResult dr = resetForm.ShowDialog(this);
        (service as PatientPortalApiService)?.ClearRecovery();
        if (resetForm.ReturnToStaffPortal)
        {
            Close();
            return;
        }

        Show();
        if (dr == DialogResult.OK)
        {
            if (!string.IsNullOrWhiteSpace(resetForm.ResetContact))
            {
                txtIdentifier.Text = resetForm.ResetContact;
            }

            BindErrorText(lblIdentifierError, txtIdentifier, null);
            BindErrorText(lblPasswordError, txtPassword, null);
            SetBanner(lblBanner, "Đặt lại mật khẩu thành công. Vui lòng đăng nhập bằng mật khẩu mới.", isError: false);
            UpdateSplitLayout();
            txtPassword.Focus();
        }
        else
        {
            txtPassword.Focus();
        }
    }

    private void ClearPasswordField()
    {
        txtPassword.Clear();
        txtPassword.PasswordVisible = false;
    }

    private void SetBusy(bool value)
    {
        busy = value;
        btnLogin.IsLoading = value;
        txtIdentifier.Enabled = !value;
        txtPassword.Enabled = !value;
        chkRemember.Enabled = !value;
        lnkForgotPassword.Enabled = !value && (AllowLocalMockAuthFlows || service is PatientPortalApiService);
        lnkRegister.Enabled = !value && AllowLocalMockAuthFlows;
        btnBackToStaff.Enabled = !value;
        UseWaitCursor = value;
    }
}

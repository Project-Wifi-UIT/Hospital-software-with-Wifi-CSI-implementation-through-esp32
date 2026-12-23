using System.ComponentModel;
using System.Drawing.Drawing2D;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

/// <summary>
/// Split-screen 3-step Patient Portal Password Reset form:
/// (1) Verify Email/Phone -> (2) Verify 6-digit OTP with 60s resend countdown -> (3) Set new password.
/// </summary>
public class PatientResetPasswordForm : PatientAuthSplitForm
{
    private readonly IPatientAuthService authService;
    private readonly System.Windows.Forms.Timer resendTimer;

    private int currentStep = 1;
    private int resendSecondsRemaining;
    private string activeContact = string.Empty;
    private string verifiedOtpCode = string.Empty;
    private string maskedDestination = string.Empty;
#if !CLIENT_DISTRIBUTION
    private string? demoOtpCode;
#endif
    private bool busy;

    private readonly Label lblTitle;
    private readonly Label lblSubtitle;
    private readonly StepIndicatorControl stepIndicator;
    private readonly Label lblBanner;

    // Step 1 controls
    private readonly Label lblContact;
    private readonly HospitalTextBox txtContact;
    private readonly Label lblContactError;
    private readonly HospitalButton btnSendOtp;

    // Step 2 controls
    private readonly Label lblOtpInfo;
    private readonly HospitalCardPanel pnlDemoOtp;
    private readonly Label lblDemoOtp;
    private readonly Label lblOtp;
    private readonly HospitalTextBox txtOtp;
    private readonly Label lblOtpError;
    private readonly Label lblCountdown;
    private readonly LinkLabel lnkResendOtp;
    private readonly HospitalButton btnVerifyOtp;
    private readonly HospitalButton btnChangeContact;

    // Step 3 controls
    private readonly Label lblNewPassword;
    private readonly HospitalTextBox txtNewPassword;
    private readonly Label lblNewPasswordError;
    private readonly Label lblConfirmPassword;
    private readonly HospitalTextBox txtConfirmPassword;
    private readonly Label lblConfirmPasswordError;
    private readonly HospitalButton btnUpdatePassword;

    // Footer controls
    private readonly Panel divider;
    private readonly LinkLabel lnkBackToLogin;
    private readonly HospitalButton btnBackToStaff;

    protected override int CardMaxWidth96 => 480;

    public string? ResetContact { get; private set; }
    public bool ReturnToStaffPortal { get; private set; }

    public PatientResetPasswordForm() : this(PatientPortalAuthService.Shared) { }

    public PatientResetPasswordForm(IPatientAuthService authService, string? initialContact = null)
    {
        this.authService = authService ?? PatientPortalAuthService.Shared;

        Name = "PatientResetPasswordForm";
        Text = "Đặt lại mật khẩu | Cổng Thông Tin Bệnh Nhân";

        resendTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        resendTimer.Tick += OnResendTimerTick;

        lblTitle = new Label
        {
            Text = "Đặt lại mật khẩu",
            Font = UiTheme.PageTitle,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            AutoSize = false,
            TabStop = false
        };

        lblSubtitle = new Label
        {
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            AutoSize = false,
            TabStop = false
        };

        stepIndicator = new StepIndicatorControl();

        lblBanner = new Label
        {
            Font = UiTheme.Body,
            Padding = new Padding(12, 8, 12, 8),
            AutoSize = false,
            Visible = false,
            TabStop = false
        };

        // --- Step 1 ---
        lblContact = CreateFieldLabel("Email hoặc Số điện thoại đã đăng ký *");
        txtContact = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Mail,
            PlaceholderText = "VD: 0912345678 hoặc ten@email.com",
            MaxLength = 120,
            TabIndex = 0
        };
        if (!string.IsNullOrWhiteSpace(initialContact) &&
            (PatientPortalAuthService.IsValidPhone(initialContact) || PatientPortalAuthService.IsValidEmail(initialContact)))
        {
            txtContact.Text = initialContact.Trim();
        }
        lblContactError = CreateErrorLabel();
        btnSendOtp = new HospitalButton
        {
            Text = "Gửi mã xác thực",
            LoadingText = "Đang gửi mã...",
            Variant = HospitalButtonVariant.Primary,
            TabIndex = 1
        };

        // --- Step 2 ---
        lblOtpInfo = new Label
        {
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            AutoSize = false,
            TabStop = false
        };

        pnlDemoOtp = new HospitalCardPanel
        {
            CornerRadius = 8,
            CardBackColor = UiTheme.InfoBg,
            BorderColor = Color.FromArgb(0xBF, 0xDB, 0xFE),
            BorderThickness = 1f,
            Padding = new Padding(10),
            Visible = false
        };
        lblDemoOtp = new Label
        {
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.InfoText,
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = false,
            TabStop = false
        };
        pnlDemoOtp.Controls.Add(lblDemoOtp);

        lblOtp = CreateFieldLabel("Mã xác thực OTP (6 chữ số) *");
        txtOtp = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Key,
            PlaceholderText = "Nhập 6 chữ số OTP",
            MaxLength = 6,
            TabIndex = 0
        };
        txtOtp.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar))
            {
                e.Handled = true;
            }
        };
        lblOtpError = CreateErrorLabel();

        lblCountdown = new Label
        {
            Font = UiTheme.Caption,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            AutoSize = true,
            TabStop = false
        };
        lnkResendOtp = CreateActionLink("Gửi lại mã OTP");
        lnkResendOtp.TabIndex = 1;

        btnVerifyOtp = new HospitalButton
        {
            Text = "Xác nhận mã OTP",
            LoadingText = "Đang xác thực...",
            Variant = HospitalButtonVariant.Primary,
            TabIndex = 2
        };
        btnChangeContact = new HospitalButton
        {
            Text = "Thay đổi Email / SĐT",
            Variant = HospitalButtonVariant.Secondary,
            IconKind = HospitalIconKind.ArrowLeft,
            TabIndex = 3
        };

        // --- Step 3 ---
        lblNewPassword = CreateFieldLabel("Mật khẩu mới *");
        txtNewPassword = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Lock,
            IsPassword = true,
            PlaceholderText = "Tối thiểu 8 ký tự, gồm chữ và số",
            MaxLength = 64,
            TabIndex = 0
        };
        lblNewPasswordError = CreateErrorLabel();

        lblConfirmPassword = CreateFieldLabel("Xác nhận mật khẩu mới *");
        txtConfirmPassword = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Lock,
            IsPassword = true,
            PlaceholderText = "Nhập lại mật khẩu mới",
            MaxLength = 64,
            TabIndex = 1
        };
        lblConfirmPasswordError = CreateErrorLabel();

        btnUpdatePassword = new HospitalButton
        {
            Text = "Cập nhật mật khẩu",
            LoadingText = "Đang cập nhật...",
            Variant = HospitalButtonVariant.Primary,
            TabIndex = 2
        };

        // --- Footer ---
        divider = CreateDivider();
        lnkBackToLogin = CreateActionLink("Quay lại đăng nhập bệnh nhân");
        btnBackToStaff = new HospitalButton
        {
#if Patient_CLIENT
            Text = "Thoát cổng bệnh nhân",
#else
            Text = "Quay lại cổng nhân viên y tế",
#endif
            Variant = HospitalButtonVariant.Ghost,
            IconKind = HospitalIconKind.ArrowLeft
        };

        CardPanel.Controls.AddRange(
        [
            lblTitle, lblSubtitle, stepIndicator, lblBanner,
            lblContact, txtContact, lblContactError, btnSendOtp,
            lblOtpInfo, pnlDemoOtp, lblOtp, txtOtp, lblOtpError, lblCountdown, lnkResendOtp, btnVerifyOtp, btnChangeContact,
            lblNewPassword, txtNewPassword, lblNewPasswordError, lblConfirmPassword, txtConfirmPassword, lblConfirmPasswordError, btnUpdatePassword,
            divider, lnkBackToLogin, btnBackToStaff
        ]);

        txtContact.TextChanged += (_, _) =>
        {
            if (lblContactError.Visible)
            {
                BindErrorText(lblContactError, txtContact, null);
                UpdateSplitLayout();
            }
        };
        txtOtp.TextChanged += (_, _) =>
        {
            if (lblOtpError.Visible)
            {
                BindErrorText(lblOtpError, txtOtp, null);
                UpdateSplitLayout();
            }
        };
        txtNewPassword.TextChanged += (_, _) =>
        {
            if (lblNewPasswordError.Visible)
            {
                BindErrorText(lblNewPasswordError, txtNewPassword, null);
                UpdateSplitLayout();
            }
        };
        txtConfirmPassword.TextChanged += (_, _) =>
        {
            if (lblConfirmPasswordError.Visible)
            {
                BindErrorText(lblConfirmPasswordError, txtConfirmPassword, null);
                UpdateSplitLayout();
            }
        };

        btnSendOtp.Click += async (_, _) => await SendOtpAsync(isResend: false);
        lnkResendOtp.LinkClicked += async (_, _) => await SendOtpAsync(isResend: true);
        btnVerifyOtp.Click += async (_, _) => await VerifyOtpAsync();
        btnChangeContact.Click += (_, _) =>
        {
            if (busy) return;
            resendTimer.Stop();
            SetBanner(lblBanner, null, isError: false);
            SwitchToStep(1);
        };
        btnUpdatePassword.Click += async (_, _) => await UpdatePasswordAsync();

        lnkBackToLogin.LinkClicked += (_, _) =>
        {
            if (!busy)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };
        btnBackToStaff.Click += (_, _) =>
        {
            if (!busy)
            {
                ReturnToStaffPortal = true;
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };
        CancelButton = btnBackToStaff;
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };

        SwitchToStep(1);
    }

    protected override int LayoutCardContent(int innerWidth, int startX, int startY)
    {
        int y = startY;
        int gapSm = UiTheme.Scale(this, 6);
        int gapMd = UiTheme.Scale(this, 14);
        int gapLg = UiTheme.Scale(this, 18);
        int inputH = UiTheme.Scale(this, 42);
        int btnH = UiTheme.Scale(this, 42);
        int labelH = UiTheme.Scale(this, 20);

        lblTitle.SetBounds(startX, y, innerWidth, UiTheme.Scale(this, 36));
        y += lblTitle.Height + UiTheme.Scale(this, 4);

        int subH = Math.Max(UiTheme.Scale(this, 22), MeasureWrappedHeight(this, lblSubtitle.Text, lblSubtitle.Font, innerWidth));
        lblSubtitle.SetBounds(startX, y, innerWidth, subH);
        y += subH + gapMd;

        stepIndicator.SetBounds(startX, y, innerWidth, UiTheme.Scale(this, 56));
        y += stepIndicator.Height + gapMd;

        if (lblBanner.Visible)
        {
            int bannerH = Math.Max(UiTheme.Scale(this, 38), MeasureWrappedHeight(this, lblBanner.Text, lblBanner.Font, innerWidth - UiTheme.Scale(this, 24)) + UiTheme.Scale(this, 16));
            lblBanner.SetBounds(startX, y, innerWidth, bannerH);
            y += bannerH + gapMd;
        }

        if (currentStep == 1)
        {
            lblContact.SetBounds(startX, y, innerWidth, labelH);
            y += labelH + gapSm;

            txtContact.SetBounds(startX, y, innerWidth, inputH);
            y += inputH;

            if (lblContactError.Visible)
            {
                y += UiTheme.Scale(this, 4);
                int errH = Math.Max(UiTheme.Scale(this, 18), MeasureWrappedHeight(this, lblContactError.Text, lblContactError.Font, innerWidth));
                lblContactError.SetBounds(startX, y, innerWidth, errH);
                y += errH;
            }
            y += gapLg;

            btnSendOtp.SetBounds(startX, y, innerWidth, btnH);
            y += btnH + gapLg;
        }
        else if (currentStep == 2)
        {
            int infoH = Math.Max(UiTheme.Scale(this, 22), MeasureWrappedHeight(this, lblOtpInfo.Text, lblOtpInfo.Font, innerWidth));
            lblOtpInfo.SetBounds(startX, y, innerWidth, infoH);
            y += infoH + gapMd;

            if (pnlDemoOtp.Visible)
            {
                int boxH = UiTheme.Scale(this, 40);
                pnlDemoOtp.SetBounds(startX, y, innerWidth, boxH);
                lblDemoOtp.SetBounds(UiTheme.Scale(this, 8), 0, innerWidth - UiTheme.Scale(this, 16), boxH);
                y += boxH + gapMd;
            }

            lblOtp.SetBounds(startX, y, innerWidth, labelH);
            y += labelH + gapSm;

            txtOtp.SetBounds(startX, y, innerWidth, inputH);
            y += inputH;

            if (lblOtpError.Visible)
            {
                y += UiTheme.Scale(this, 4);
                int errH = Math.Max(UiTheme.Scale(this, 18), MeasureWrappedHeight(this, lblOtpError.Text, lblOtpError.Font, innerWidth));
                lblOtpError.SetBounds(startX, y, innerWidth, errH);
                y += errH;
            }
            y += UiTheme.Scale(this, 12);

            int rowH = Math.Max(lblCountdown.PreferredSize.Height, lnkResendOtp.PreferredSize.Height);
            lblCountdown.Location = new Point(startX, y + (rowH - lblCountdown.PreferredSize.Height) / 2);
            lnkResendOtp.Location = new Point(startX + innerWidth - lnkResendOtp.PreferredSize.Width, y + (rowH - lnkResendOtp.PreferredSize.Height) / 2);
            y += rowH + gapLg;

            btnVerifyOtp.SetBounds(startX, y, innerWidth, btnH);
            y += btnH + UiTheme.Scale(this, 10);

            btnChangeContact.SetBounds(startX, y, innerWidth, UiTheme.Scale(this, 38));
            y += btnChangeContact.Height + gapLg;
        }
        else
        {
            lblNewPassword.SetBounds(startX, y, innerWidth, labelH);
            y += labelH + gapSm;

            txtNewPassword.SetBounds(startX, y, innerWidth, inputH);
            y += inputH;

            if (lblNewPasswordError.Visible)
            {
                y += UiTheme.Scale(this, 4);
                int errH = Math.Max(UiTheme.Scale(this, 18), MeasureWrappedHeight(this, lblNewPasswordError.Text, lblNewPasswordError.Font, innerWidth));
                lblNewPasswordError.SetBounds(startX, y, innerWidth, errH);
                y += errH;
            }
            y += gapMd;

            lblConfirmPassword.SetBounds(startX, y, innerWidth, labelH);
            y += labelH + gapSm;

            txtConfirmPassword.SetBounds(startX, y, innerWidth, inputH);
            y += inputH;

            if (lblConfirmPasswordError.Visible)
            {
                y += UiTheme.Scale(this, 4);
                int errH = Math.Max(UiTheme.Scale(this, 18), MeasureWrappedHeight(this, lblConfirmPasswordError.Text, lblConfirmPasswordError.Font, innerWidth));
                lblConfirmPasswordError.SetBounds(startX, y, innerWidth, errH);
                y += errH;
            }
            y += gapLg;

            btnUpdatePassword.SetBounds(startX, y, innerWidth, btnH);
            y += btnH + gapLg;
        }

        divider.SetBounds(startX, y, innerWidth, 1);
        y += UiTheme.Scale(this, 14);

        int backLinkX = startX + Math.Max(0, (innerWidth - lnkBackToLogin.PreferredSize.Width) / 2);
        lnkBackToLogin.Location = new Point(backLinkX, y);
        y += lnkBackToLogin.PreferredSize.Height + UiTheme.Scale(this, 8);

        btnBackToStaff.SetBounds(startX, y, innerWidth, UiTheme.Scale(this, 36));
        y += btnBackToStaff.Height;

        return y;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            resendTimer.Stop();
            resendTimer.Tick -= OnResendTimerTick;
            resendTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void SwitchToStep(int step)
    {
        currentStep = step;
        stepIndicator.ActiveStep = step;

        lblSubtitle.Text = step switch
        {
            1 => "Bước 1: Nhập email hoặc số điện thoại đã đăng ký tài khoản",
            2 => "Bước 2: Xác minh danh tính bằng mã OTP 6 chữ số",
            _ => "Bước 3: Tạo mật khẩu mới an toàn cho tài khoản của bạn"
        };

        bool s1 = step == 1;
        bool s2 = step == 2;
        bool s3 = step == 3;

        lblContact.Visible = txtContact.Visible = btnSendOtp.Visible = s1;
        lblContactError.Visible = s1 && lblContactError.Text.Length > 0;

        lblOtpInfo.Visible = lblOtp.Visible = txtOtp.Visible = lblCountdown.Visible = lnkResendOtp.Visible = btnVerifyOtp.Visible = btnChangeContact.Visible = s2;
#if CLIENT_DISTRIBUTION
        pnlDemoOtp.Visible = false;
#else
        pnlDemoOtp.Visible = s2 && !string.IsNullOrWhiteSpace(demoOtpCode);
#endif
        lblOtpError.Visible = s2 && lblOtpError.Text.Length > 0;

        lblNewPassword.Visible = txtNewPassword.Visible = lblConfirmPassword.Visible = txtConfirmPassword.Visible = btnUpdatePassword.Visible = s3;
        lblNewPasswordError.Visible = s3 && lblNewPasswordError.Text.Length > 0;
        lblConfirmPasswordError.Visible = s3 && lblConfirmPasswordError.Text.Length > 0;

        AcceptButton = step switch
        {
            1 => btnSendOtp,
            2 => btnVerifyOtp,
            _ => btnUpdatePassword
        };

        UpdateSplitLayout();

        if (step == 1) txtContact.Focus();
        else if (step == 2) txtOtp.Focus();
        else txtNewPassword.Focus();
    }

    private async Task SendOtpAsync(bool isResend)
    {
        if (busy || (isResend && resendSecondsRemaining > 0))
        {
            return;
        }

        string contact = isResend ? activeContact : txtContact.Text.Trim();
        SetBanner(lblBanner, null, isError: false);
        BindErrorText(lblContactError, txtContact, null);

        if (!PatientPortalAuthService.IsValidPhone(contact) && !PatientPortalAuthService.IsValidEmail(contact))
        {
            BindErrorText(lblContactError, txtContact, "Vui lòng nhập email hoặc số điện thoại 10 chữ số hợp lệ.");
            UpdateSplitLayout();
            txtContact.Focus();
            return;
        }

        SetBusy(true, isResend ? null : btnSendOtp);
        PatientPasswordResetOtpResult result;
        try
        {
            result = await authService.RequestPasswordResetAsync(contact);
        }
        finally
        {
            SetBusy(false, isResend ? null : btnSendOtp);
        }

        if (!result.Success)
        {
            if (currentStep == 1)
            {
                BindErrorText(lblContactError, txtContact, result.Errors?.GetValueOrDefault("Contact"));
                txtContact.Focus();
            }

            SetBanner(lblBanner, result.Message, isError: true);
            UpdateSplitLayout();
            return;
        }

        activeContact = contact;
        maskedDestination = result.MaskedDestination ?? PatientPortalAuthService.MaskContact(contact);

        lblOtpInfo.Text = $"Nhập mã xác thực 6 chữ số đã gửi tới {maskedDestination}:";
#if CLIENT_DISTRIBUTION
        lblDemoOtp.Text = string.Empty;
        pnlDemoOtp.Visible = false;
#else
        demoOtpCode = result.DemoOtpCode;
        lblDemoOtp.Text = string.IsNullOrWhiteSpace(demoOtpCode)
            ? string.Empty
            : $"Chế độ giả lập — Mã OTP kiểm thử: {demoOtpCode}";
#endif

        txtOtp.Clear();
        BindErrorText(lblOtpError, txtOtp, null);
        StartResendCountdown(result.ResendCooldownSeconds > 0 ? result.ResendCooldownSeconds : 60);

        if (isResend)
        {
            SetBanner(lblBanner, "Đã gửi lại mã xác thực OTP mới.", isError: false);
#if !CLIENT_DISTRIBUTION
            pnlDemoOtp.Visible = !string.IsNullOrWhiteSpace(demoOtpCode);
#endif
            UpdateSplitLayout();
            txtOtp.Focus();
        }
        else
        {
            SwitchToStep(2);
        }
    }

    private async Task VerifyOtpAsync()
    {
        if (busy)
        {
            return;
        }

        string otp = txtOtp.Text.Trim();
        SetBanner(lblBanner, null, isError: false);
        BindErrorText(lblOtpError, txtOtp, null);

        if (otp.Length != 6 || !otp.All(char.IsAsciiDigit))
        {
            BindErrorText(lblOtpError, txtOtp, "Mã OTP phải gồm đúng 6 chữ số.");
            UpdateSplitLayout();
            txtOtp.Focus();
            return;
        }

        SetBusy(true, btnVerifyOtp);
        PatientAuthActionResult result;
        try
        {
            result = await authService.VerifyResetOtpAsync(activeContact, otp);
        }
        finally
        {
            SetBusy(false, btnVerifyOtp);
        }

        if (!result.Success)
        {
            BindErrorText(lblOtpError, txtOtp, result.Errors?.GetValueOrDefault("OtpCode"));
            SetBanner(lblBanner, result.Message, isError: true);
            UpdateSplitLayout();
            txtOtp.Focus();
            return;
        }

        resendTimer.Stop();
        verifiedOtpCode = otp;
        txtNewPassword.Clear();
        txtConfirmPassword.Clear();
        BindErrorText(lblNewPasswordError, txtNewPassword, null);
        BindErrorText(lblConfirmPasswordError, txtConfirmPassword, null);
        SetBanner(lblBanner, "Xác thực OTP thành công. Hãy đặt mật khẩu mới cho tài khoản.", isError: false);
        SwitchToStep(3);
    }

    private async Task UpdatePasswordAsync()
    {
        if (busy)
        {
            return;
        }

        string newPassword = txtNewPassword.Text;
        string confirmPassword = txtConfirmPassword.Text;

        SetBanner(lblBanner, null, isError: false);
        BindErrorText(lblNewPasswordError, txtNewPassword, null);
        BindErrorText(lblConfirmPasswordError, txtConfirmPassword, null);

        string? pwdError = PatientPortalAuthService.ValidatePasswordStrength(newPassword);
        string? confirmError = string.IsNullOrEmpty(confirmPassword)
            ? "Vui lòng xác nhận mật khẩu mới."
            : !string.Equals(newPassword, confirmPassword, StringComparison.Ordinal)
                ? "Mật khẩu xác nhận không khớp."
                : null;

        if (pwdError is not null || confirmError is not null)
        {
            BindErrorText(lblNewPasswordError, txtNewPassword, pwdError);
            BindErrorText(lblConfirmPasswordError, txtConfirmPassword, confirmError);
            // Security requirement: always clear password fields after submit attempt.
            ClearPasswordFields();
            UpdateSplitLayout();
            if (pwdError is not null) txtNewPassword.Focus();
            else txtConfirmPassword.Focus();
            return;
        }

        SetBusy(true, btnUpdatePassword);
        PatientAuthActionResult result;
        try
        {
            result = await authService.ResetPasswordAsync(activeContact, verifiedOtpCode, newPassword, confirmPassword);
        }
        finally
        {
            // Security requirement: clear password fields unconditionally after submit.
            ClearPasswordFields();
            SetBusy(false, btnUpdatePassword);
        }

        if (!result.Success)
        {
            if (result.Errors is not null)
            {
                BindErrorText(lblNewPasswordError, txtNewPassword, result.Errors.GetValueOrDefault("NewPassword"));
                BindErrorText(lblConfirmPasswordError, txtConfirmPassword, result.Errors.GetValueOrDefault("ConfirmPassword"));
            }

            SetBanner(lblBanner, result.Message, isError: true);
            UpdateSplitLayout();
            return;
        }

        ResetContact = result.SuggestedLoginIdentifier ?? activeContact;

        MessageBox.Show(
            this,
            "Mật khẩu của bạn đã được cập nhật thành công!\n\nVui lòng đăng nhập lại bằng mật khẩu mới.",
            "Cập nhật mật khẩu thành công",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);

        DialogResult = DialogResult.OK;
        Close();
    }

    private void ClearPasswordFields()
    {
        txtNewPassword.Clear();
        txtNewPassword.PasswordVisible = false;
        txtConfirmPassword.Clear();
        txtConfirmPassword.PasswordVisible = false;
    }

    private void StartResendCountdown(int seconds)
    {
        resendSecondsRemaining = Math.Max(1, seconds);
        UpdateCountdownUi();
        resendTimer.Stop();
        resendTimer.Start();
    }

    private void OnResendTimerTick(object? sender, EventArgs e)
    {
        resendSecondsRemaining--;
        if (resendSecondsRemaining <= 0)
        {
            resendSecondsRemaining = 0;
            resendTimer.Stop();
        }

        UpdateCountdownUi();
    }

    private void UpdateCountdownUi()
    {
        if (resendSecondsRemaining > 0)
        {
            lblCountdown.Text = $"Gửi lại mã sau {resendSecondsRemaining}s";
            lnkResendOtp.Enabled = false;
        }
        else
        {
            lblCountdown.Text = "Chưa nhận được mã xác thực?";
            lnkResendOtp.Enabled = !busy;
        }
    }

    private void SetBusy(bool value, HospitalButton? activeButton)
    {
        busy = value;
        if (activeButton is not null)
        {
            activeButton.IsLoading = value;
        }

        txtContact.Enabled = !value;
        btnSendOtp.Enabled = !value || ReferenceEquals(activeButton, btnSendOtp);
        txtOtp.Enabled = !value;
        btnVerifyOtp.Enabled = !value || ReferenceEquals(activeButton, btnVerifyOtp);
        btnChangeContact.Enabled = !value;
        lnkResendOtp.Enabled = !value && resendSecondsRemaining <= 0;
        txtNewPassword.Enabled = !value;
        txtConfirmPassword.Enabled = !value;
        btnUpdatePassword.Enabled = !value || ReferenceEquals(activeButton, btnUpdatePassword);
        lnkBackToLogin.Enabled = !value;
        btnBackToStaff.Enabled = !value;
        UseWaitCursor = value;
    }

    /// <summary>
    /// Crisp horizontal 3-step indicator (1. Xác nhận -> 2. Mã OTP -> 3. Mật khẩu mới).
    /// </summary>
    private sealed class StepIndicatorControl : Control
    {
        private static readonly string[] Labels = ["Xác nhận", "Mã OTP", "Mật khẩu mới"];
        private int activeStep = 1;

        public StepIndicatorControl()
        {
            DoubleBuffered = true;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor,
                true);
            BackColor = Color.Transparent;
            TabStop = false;
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int ActiveStep
        {
            get => activeStep;
            set
            {
                int next = Math.Clamp(value, 1, 3);
                if (activeStep == next) return;
                activeStep = next;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float circleDiameter = UiTheme.ScaleF(this, 26f);
            float centerY = UiTheme.ScaleF(this, 16f);
            float edgePad = UiTheme.ScaleF(this, 42f);
            float span = Math.Max(1f, Width - edgePad * 2f);

            float[] centersX = [edgePad, edgePad + span / 2f, edgePad + span];

            // Draw connecting lines behind circles.
            for (int i = 0; i < 2; i++)
            {
                bool completed = (i + 1) < activeStep;
                Color lineColor = completed ? UiTheme.TealAccent : UiTheme.BorderSubtle;
                using var linePen = new Pen(lineColor, UiTheme.ScaleF(this, 2f));
                g.DrawLine(
                    linePen,
                    centersX[i] + circleDiameter / 2f + 2f,
                    centerY,
                    centersX[i + 1] - circleDiameter / 2f - 2f,
                    centerY);
            }

            using var numFont = new Font("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Point);

            for (int i = 0; i < 3; i++)
            {
                int stepNumber = i + 1;
                bool isCompleted = stepNumber < activeStep;
                bool isActive = stepNumber == activeStep;

                var circleRect = new RectangleF(
                    centersX[i] - circleDiameter / 2f,
                    centerY - circleDiameter / 2f,
                    circleDiameter,
                    circleDiameter);

                if (isCompleted)
                {
                    using var fill = new SolidBrush(UiTheme.TealAccent);
                    g.FillEllipse(fill, circleRect);
                    float inset = UiTheme.ScaleF(this, 6f);
                    HospitalIcons.Draw(
                        g,
                        HospitalIconKind.Check,
                        new RectangleF(circleRect.X + inset, circleRect.Y + inset, circleRect.Width - inset * 2f, circleRect.Height - inset * 2f),
                        Color.White,
                        2f);
                }
                else if (isActive)
                {
                    using var fill = new SolidBrush(UiTheme.Primary);
                    g.FillEllipse(fill, circleRect);
                    TextRenderer.DrawText(
                        g,
                        stepNumber.ToString(),
                        numFont,
                        Rectangle.Round(circleRect),
                        Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                else
                {
                    using var fill = new SolidBrush(UiTheme.SurfaceSubtle);
                    using var border = new Pen(UiTheme.BorderHover, UiTheme.ScaleF(this, 1.25f));
                    g.FillEllipse(fill, circleRect);
                    g.DrawEllipse(border, circleRect);
                    TextRenderer.DrawText(
                        g,
                        stepNumber.ToString(),
                        numFont,
                        Rectangle.Round(circleRect),
                        UiTheme.TextMuted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }

                Color labelColor = isActive
                    ? UiTheme.Primary
                    : isCompleted
                        ? UiTheme.TealAccent
                        : UiTheme.TextMuted;
                Font labelFont = isActive ? UiTheme.LabelBold : UiTheme.Caption;

                int labelW = UiTheme.Scale(this, 96);
                var labelRect = new Rectangle(
                    (int)Math.Round(centersX[i] - labelW / 2f),
                    (int)Math.Round(centerY + circleDiameter / 2f + UiTheme.ScaleF(this, 4f)),
                    labelW,
                    UiTheme.Scale(this, 20));

                TextRenderer.DrawText(
                    g,
                    Labels[i],
                    labelFont,
                    labelRect,
                    labelColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding);
            }
        }
    }
}

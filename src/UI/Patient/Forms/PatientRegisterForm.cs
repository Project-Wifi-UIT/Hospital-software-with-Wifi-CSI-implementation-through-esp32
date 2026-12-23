using System.Drawing.Drawing2D;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

/// <summary>
/// Split-screen Patient Portal Registration form with real-time validation
/// and seamless return back to <see cref="PatientLoginForm"/>.
/// </summary>
public class PatientRegisterForm : PatientAuthSplitForm
{
    private readonly IPatientAuthService authService;
    private bool busy;
    private bool submittedOnce;

    private readonly Label lblTitle;
    private readonly Label lblSubtitle;
    private readonly Label lblBanner;

    private readonly Label lblFullName;
    private readonly HospitalTextBox txtFullName;
    private readonly Label lblFullNameError;

    private readonly Label lblPhone;
    private readonly HospitalTextBox txtPhone;
    private readonly Label lblPhoneError;

    private readonly Label lblEmail;
    private readonly HospitalTextBox txtEmail;
    private readonly Label lblEmailError;

    private readonly Label lblBirthDate;
    private readonly Panel birthDateShell;
    private readonly DateTimePicker dtpBirthDate;
    private readonly Label lblBirthDateError;

    private readonly Label lblOptionalCode;
    private readonly HospitalTextBox txtOptionalCode;
    private readonly Label lblOptionalCodeError;

    private readonly Label lblPassword;
    private readonly HospitalTextBox txtPassword;
    private readonly Label lblPasswordError;

    private readonly Label lblConfirmPassword;
    private readonly HospitalTextBox txtConfirmPassword;
    private readonly Label lblConfirmPasswordError;

    private readonly CheckBox chkTerms;
    private readonly Label lblTermsError;

    private readonly HospitalButton btnRegister;
    private readonly Label lblHaveAccount;
    private readonly LinkLabel lnkBackToLogin;
    private readonly Panel divider;
    private readonly HospitalButton btnBackToStaff;

    private bool birthDateHasError;
    private bool birthDateFocused;

    protected override int CardMaxWidth96 => 540;

    public string? RegisteredIdentifier { get; private set; }
    public string? RegisteredPatientId { get; private set; }
    public bool ReturnToStaffPortal { get; private set; }

    public PatientRegisterForm() : this(PatientPortalAuthService.Shared) { }

    public PatientRegisterForm(IPatientAuthService authService)
    {
        this.authService = authService ?? PatientPortalAuthService.Shared;

        Name = "PatientRegisterForm";
        Text = "Đăng ký bệnh nhân | Cổng Thông Tin Bệnh Nhân";

        lblTitle = new Label
        {
            Text = "Đăng ký tài khoản bệnh nhân",
            Font = UiTheme.PageTitle,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            AutoSize = false,
            TabStop = false
        };

        lblSubtitle = new Label
        {
            Text = "Tạo tài khoản để tra cứu kết quả khám và quản lý lịch tái khám",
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

        lblFullName = CreateFieldLabel("Họ và tên *");
        txtFullName = new HospitalTextBox
        {
            IconKind = HospitalIconKind.User,
            PlaceholderText = "VD: Nguyễn Văn An",
            MaxLength = 100,
            TabIndex = 0
        };
        lblFullNameError = CreateErrorLabel();

        lblPhone = CreateFieldLabel("Số điện thoại *");
        txtPhone = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Phone,
            PlaceholderText = "10 số (vd: 0912345678)",
            MaxLength = 10,
            TabIndex = 1
        };
        lblPhoneError = CreateErrorLabel();

        lblEmail = CreateFieldLabel("Email *");
        txtEmail = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Mail,
            PlaceholderText = "ten@email.com",
            MaxLength = 120,
            TabIndex = 2
        };
        lblEmailError = CreateErrorLabel();

        lblBirthDate = CreateFieldLabel("Ngày sinh *");
        birthDateShell = new RoundedInputShell();
        birthDateShell.Paint += OnBirthDateShellPaint;
        dtpBirthDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "dd/MM/yyyy",
            Value = new DateTime(1995, 1, 1),
            MaxDate = DateTime.Today,
            MinDate = DateTime.Today.AddYears(-120),
            Font = UiTheme.Body,
            CalendarForeColor = UiTheme.TextPrimary,
            CalendarTitleBackColor = UiTheme.Primary,
            CalendarTitleForeColor = Color.White,
            TabIndex = 3
        };
        dtpBirthDate.GotFocus += (_, _) =>
        {
            birthDateFocused = true;
            birthDateShell.Invalidate();
        };
        dtpBirthDate.LostFocus += (_, _) =>
        {
            birthDateFocused = false;
            birthDateShell.Invalidate();
        };
        birthDateShell.Controls.Add(dtpBirthDate);
        lblBirthDateError = CreateErrorLabel();

        lblOptionalCode = CreateFieldLabel("Số CCCD / Mã hồ sơ (tùy chọn)");
        txtOptionalCode = new HospitalTextBox
        {
            IconKind = HospitalIconKind.FileLog,
            PlaceholderText = "12 số CCCD hoặc BN-xxxxxx",
            MaxLength = 16,
            TabIndex = 4
        };
        lblOptionalCodeError = CreateErrorLabel();

        lblPassword = CreateFieldLabel("Mật khẩu *");
        txtPassword = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Lock,
            IsPassword = true,
            PlaceholderText = "Tối thiểu 8 ký tự (chữ & số)",
            MaxLength = 64,
            TabIndex = 5
        };
        lblPasswordError = CreateErrorLabel();

        lblConfirmPassword = CreateFieldLabel("Xác nhận mật khẩu *");
        txtConfirmPassword = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Lock,
            IsPassword = true,
            PlaceholderText = "Nhập lại mật khẩu",
            MaxLength = 64,
            TabIndex = 6
        };
        lblConfirmPasswordError = CreateErrorLabel();

        chkTerms = new CheckBox
        {
            Text = "Tôi đồng ý với điều khoản bảo mật thông tin y tế của bệnh viện",
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            AutoSize = false,
            Cursor = Cursors.Hand,
            TabIndex = 7
        };
        lblTermsError = CreateErrorLabel();

        btnRegister = new HospitalButton
        {
            Text = "Đăng ký tài khoản",
            LoadingText = "Đang tạo tài khoản...",
            Variant = HospitalButtonVariant.Primary,
            TabIndex = 8
        };

        lblHaveAccount = new Label
        {
            Text = "Đã có tài khoản bệnh nhân?",
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            AutoSize = true,
            TabStop = false
        };

        lnkBackToLogin = CreateActionLink("Đăng nhập");
        lnkBackToLogin.TabIndex = 9;

        divider = CreateDivider();

        btnBackToStaff = new HospitalButton
        {
#if Patient_CLIENT
            Text = "Thoát cổng bệnh nhân",
#else
            Text = "Quay lại cổng nhân viên y tế",
#endif
            Variant = HospitalButtonVariant.Ghost,
            IconKind = HospitalIconKind.ArrowLeft,
            TabIndex = 10
        };

        CardPanel.Controls.AddRange(
        [
            lblTitle, lblSubtitle, lblBanner,
            lblFullName, txtFullName, lblFullNameError,
            lblPhone, txtPhone, lblPhoneError,
            lblEmail, txtEmail, lblEmailError,
            lblBirthDate, birthDateShell, lblBirthDateError,
            lblOptionalCode, txtOptionalCode, lblOptionalCodeError,
            lblPassword, txtPassword, lblPasswordError,
            lblConfirmPassword, txtConfirmPassword, lblConfirmPasswordError,
            chkTerms, lblTermsError,
            btnRegister, lblHaveAccount, lnkBackToLogin,
            divider, btnBackToStaff
        ]);

        AcceptButton = btnRegister;
        CancelButton = btnBackToStaff;

        WireValidationEvents();

        btnRegister.Click += async (_, _) => await SubmitAsync();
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
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
    }

    protected override int LayoutCardContent(int innerWidth, int startX, int startY)
    {
        int y = startY;
        int gapSm = UiTheme.Scale(this, 5);
        int gapMd = UiTheme.Scale(this, 12);
        int gapLg = UiTheme.Scale(this, 18);
        int inputH = UiTheme.Scale(this, 40);
        int labelH = UiTheme.Scale(this, 19);
        int colGap = UiTheme.Scale(this, 14);
        int btnH = UiTheme.Scale(this, 42);

        bool twoColumns = innerWidth >= UiTheme.Scale(this, 410);
        int colW = twoColumns ? (innerWidth - colGap) / 2 : innerWidth;
        int rightColX = twoColumns ? startX + colW + colGap : startX;

        lblTitle.SetBounds(startX, y, innerWidth, UiTheme.Scale(this, 36));
        y += lblTitle.Height + UiTheme.Scale(this, 4);

        int subH = Math.Max(UiTheme.Scale(this, 20), MeasureWrappedHeight(this, lblSubtitle.Text, lblSubtitle.Font, innerWidth));
        lblSubtitle.SetBounds(startX, y, innerWidth, subH);
        y += subH + gapLg;

        if (lblBanner.Visible)
        {
            int bannerH = Math.Max(UiTheme.Scale(this, 38), MeasureWrappedHeight(this, lblBanner.Text, lblBanner.Font, innerWidth - UiTheme.Scale(this, 24)) + UiTheme.Scale(this, 16));
            lblBanner.SetBounds(startX, y, innerWidth, bannerH);
            y += bannerH + gapMd;
        }

        // Row 1: Full name (full width).
        y = LayoutSingleField(lblFullName, txtFullName, lblFullNameError, startX, y, innerWidth, labelH, inputH, gapSm);
        y += gapMd;

        // Row 2: Phone | Email.
        if (twoColumns)
        {
            int yLeft = LayoutSingleField(lblPhone, txtPhone, lblPhoneError, startX, y, colW, labelH, inputH, gapSm);
            int yRight = LayoutSingleField(lblEmail, txtEmail, lblEmailError, rightColX, y, colW, labelH, inputH, gapSm);
            y = Math.Max(yLeft, yRight) + gapMd;
        }
        else
        {
            y = LayoutSingleField(lblPhone, txtPhone, lblPhoneError, startX, y, innerWidth, labelH, inputH, gapSm) + gapMd;
            y = LayoutSingleField(lblEmail, txtEmail, lblEmailError, startX, y, innerWidth, labelH, inputH, gapSm) + gapMd;
        }

        // Row 3: BirthDate | Optional National ID / Record Code.
        if (twoColumns)
        {
            int yLeft = LayoutBirthDateField(startX, y, colW, labelH, inputH, gapSm);
            int yRight = LayoutSingleField(lblOptionalCode, txtOptionalCode, lblOptionalCodeError, rightColX, y, colW, labelH, inputH, gapSm);
            y = Math.Max(yLeft, yRight) + gapMd;
        }
        else
        {
            y = LayoutBirthDateField(startX, y, innerWidth, labelH, inputH, gapSm) + gapMd;
            y = LayoutSingleField(lblOptionalCode, txtOptionalCode, lblOptionalCodeError, startX, y, innerWidth, labelH, inputH, gapSm) + gapMd;
        }

        // Row 4: Password | Confirm Password.
        if (twoColumns)
        {
            int yLeft = LayoutSingleField(lblPassword, txtPassword, lblPasswordError, startX, y, colW, labelH, inputH, gapSm);
            int yRight = LayoutSingleField(lblConfirmPassword, txtConfirmPassword, lblConfirmPasswordError, rightColX, y, colW, labelH, inputH, gapSm);
            y = Math.Max(yLeft, yRight) + gapMd;
        }
        else
        {
            y = LayoutSingleField(lblPassword, txtPassword, lblPasswordError, startX, y, innerWidth, labelH, inputH, gapSm) + gapMd;
            y = LayoutSingleField(lblConfirmPassword, txtConfirmPassword, lblConfirmPasswordError, startX, y, innerWidth, labelH, inputH, gapSm) + gapMd;
        }

        // Terms checkbox.
        int termsH = Math.Max(UiTheme.Scale(this, 24), MeasureWrappedHeight(this, chkTerms.Text, chkTerms.Font, innerWidth - UiTheme.Scale(this, 24)) + UiTheme.Scale(this, 4));
        chkTerms.SetBounds(startX, y, innerWidth, termsH);
        y += termsH;

        if (lblTermsError.Visible)
        {
            y += UiTheme.Scale(this, 2);
            int errH = Math.Max(UiTheme.Scale(this, 18), MeasureWrappedHeight(this, lblTermsError.Text, lblTermsError.Font, innerWidth));
            lblTermsError.SetBounds(startX, y, innerWidth, errH);
            y += errH;
        }
        y += gapLg;

        btnRegister.SetBounds(startX, y, innerWidth, btnH);
        y += btnH + gapMd;

        // Centered login link.
        int promptGap = UiTheme.Scale(this, 6);
        int promptTotalW = lblHaveAccount.PreferredSize.Width + promptGap + lnkBackToLogin.PreferredSize.Width;
        int promptX = startX + Math.Max(0, (innerWidth - promptTotalW) / 2);
        int promptH = Math.Max(lblHaveAccount.PreferredSize.Height, lnkBackToLogin.PreferredSize.Height);
        lblHaveAccount.Location = new Point(promptX, y + (promptH - lblHaveAccount.PreferredSize.Height) / 2);
        lnkBackToLogin.Location = new Point(promptX + lblHaveAccount.PreferredSize.Width + promptGap, y + (promptH - lnkBackToLogin.PreferredSize.Height) / 2);
        y += promptH + gapMd;

        divider.SetBounds(startX, y, innerWidth, 1);
        y += UiTheme.Scale(this, 12);

        btnBackToStaff.SetBounds(startX, y, innerWidth, UiTheme.Scale(this, 36));
        y += btnBackToStaff.Height;

        return y;
    }

    private int LayoutSingleField(
        Label label,
        HospitalTextBox input,
        Label errorLabel,
        int x,
        int y,
        int width,
        int labelH,
        int inputH,
        int gapSm)
    {
        label.SetBounds(x, y, width, labelH);
        y += labelH + gapSm;
        input.SetBounds(x, y, width, inputH);
        y += inputH;

        if (errorLabel.Visible)
        {
            y += UiTheme.Scale(this, 3);
            int errH = Math.Max(UiTheme.Scale(this, 16), MeasureWrappedHeight(this, errorLabel.Text, errorLabel.Font, width));
            errorLabel.SetBounds(x, y, width, errH);
            y += errH;
        }

        return y;
    }

    private int LayoutBirthDateField(int x, int y, int width, int labelH, int inputH, int gapSm)
    {
        lblBirthDate.SetBounds(x, y, width, labelH);
        y += labelH + gapSm;
        birthDateShell.SetBounds(x, y, width, inputH);

        int padX = UiTheme.Scale(this, 8);
        int dtpH = dtpBirthDate.PreferredHeight;
        dtpBirthDate.SetBounds(padX, Math.Max(2, (inputH - dtpH) / 2), Math.Max(40, width - padX * 2), dtpH);
        y += inputH;

        if (lblBirthDateError.Visible)
        {
            y += UiTheme.Scale(this, 3);
            int errH = Math.Max(UiTheme.Scale(this, 16), MeasureWrappedHeight(this, lblBirthDateError.Text, lblBirthDateError.Font, width));
            lblBirthDateError.SetBounds(x, y, width, errH);
            y += errH;
        }

        return y;
    }

    private void WireValidationEvents()
    {
        txtPhone.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar))
            {
                e.Handled = true;
            }
        };

        txtFullName.Leave += (_, _) => ValidateField("FullName");
        txtPhone.Leave += (_, _) => ValidateField("Phone");
        txtEmail.Leave += (_, _) => ValidateField("Email");
        txtOptionalCode.Leave += (_, _) => ValidateField("OptionalCode");
        txtPassword.Leave += (_, _) => ValidateField("Password");
        txtConfirmPassword.Leave += (_, _) => ValidateField("ConfirmPassword");

        txtFullName.TextChanged += (_, _) => { if (submittedOnce || lblFullNameError.Visible) ValidateField("FullName"); };
        txtPhone.TextChanged += (_, _) => { if (submittedOnce || lblPhoneError.Visible) ValidateField("Phone"); };
        txtEmail.TextChanged += (_, _) => { if (submittedOnce || lblEmailError.Visible) ValidateField("Email"); };
        txtOptionalCode.TextChanged += (_, _) => { if (submittedOnce || lblOptionalCodeError.Visible) ValidateField("OptionalCode"); };
        txtPassword.TextChanged += (_, _) =>
        {
            if (submittedOnce || lblPasswordError.Visible) ValidateField("Password");
            if (lblConfirmPasswordError.Visible) ValidateField("ConfirmPassword");
        };
        txtConfirmPassword.TextChanged += (_, _) => { if (submittedOnce || lblConfirmPasswordError.Visible) ValidateField("ConfirmPassword"); };
        chkTerms.CheckedChanged += (_, _) => { if (submittedOnce || lblTermsError.Visible) ValidateField("Terms"); };
    }

    private bool ValidateField(string field)
    {
        bool wasChanged = false;
        void Apply(Label err, HospitalTextBox? box, string? msg)
        {
            bool prev = err.Visible;
            BindErrorText(err, box, msg);
            if (prev != err.Visible) wasChanged = true;
        }

        bool valid = true;
        switch (field)
        {
            case "FullName":
                string? nameErr = txtFullName.Text.Trim().Length < 2
                    ? "Vui lòng nhập họ và tên (tối thiểu 2 ký tự)."
                    : null;
                Apply(lblFullNameError, txtFullName, nameErr);
                valid = nameErr is null;
                break;

            case "Phone":
                string? phoneErr = PatientPortalAuthService.ValidatePhone(txtPhone.Text);
                Apply(lblPhoneError, txtPhone, phoneErr);
                valid = phoneErr is null;
                break;

            case "Email":
                string? emailErr = PatientPortalAuthService.ValidateEmail(txtEmail.Text);
                Apply(lblEmailError, txtEmail, emailErr);
                valid = emailErr is null;
                break;

            case "BirthDate":
                DateOnly dob = DateOnly.FromDateTime(dtpBirthDate.Value.Date);
                DateOnly today = DateOnly.FromDateTime(DateTime.Today);
                string? dobErr = dob >= today || dob < today.AddYears(-120)
                    ? "Ngày sinh không hợp lệ."
                    : null;
                birthDateHasError = dobErr is not null;
                birthDateShell.Invalidate();
                Apply(lblBirthDateError, null, dobErr);
                valid = dobErr is null;
                break;

            case "OptionalCode":
                string? codeErr = PatientPortalAuthService.ValidateNationalIdOrRecordCode(txtOptionalCode.Text);
                Apply(lblOptionalCodeError, txtOptionalCode, codeErr);
                valid = codeErr is null;
                break;

            case "Password":
                string? pwdErr = PatientPortalAuthService.ValidatePasswordStrength(txtPassword.Text);
                Apply(lblPasswordError, txtPassword, pwdErr);
                valid = pwdErr is null;
                break;

            case "ConfirmPassword":
                string? confirmErr = string.IsNullOrEmpty(txtConfirmPassword.Text)
                    ? "Vui lòng xác nhận lại mật khẩu."
                    : !string.Equals(txtPassword.Text, txtConfirmPassword.Text, StringComparison.Ordinal)
                        ? "Mật khẩu xác nhận không khớp."
                        : null;
                Apply(lblConfirmPasswordError, txtConfirmPassword, confirmErr);
                valid = confirmErr is null;
                break;

            case "Terms":
                string? termsErr = chkTerms.Checked
                    ? null
                    : "Vui lòng đồng ý điều khoản bảo mật thông tin y tế.";
                Apply(lblTermsError, null, termsErr);
                valid = termsErr is null;
                break;
        }

        if (wasChanged)
        {
            UpdateSplitLayout();
        }

        return valid;
    }

    private async Task SubmitAsync()
    {
        if (busy)
        {
            return;
        }

        submittedOnce = true;
        SetBanner(lblBanner, null, isError: false);

        bool valid =
            ValidateField("FullName")
            & ValidateField("Phone")
            & ValidateField("Email")
            & ValidateField("BirthDate")
            & ValidateField("OptionalCode")
            & ValidateField("Password")
            & ValidateField("ConfirmPassword")
            & ValidateField("Terms");

        if (!valid)
        {
            SetBanner(lblBanner, "Vui lòng kiểm tra lại các trường thông tin được đánh dấu đỏ.", isError: true);
            UpdateSplitLayout();
            return;
        }

        var request = new PatientRegisterRequest(
            FullName: txtFullName.Text.Trim(),
            Phone: txtPhone.Text.Trim(),
            Email: txtEmail.Text.Trim(),
            BirthDate: DateOnly.FromDateTime(dtpBirthDate.Value.Date),
            NationalIdOrRecordCode: string.IsNullOrWhiteSpace(txtOptionalCode.Text) ? null : txtOptionalCode.Text.Trim(),
            Password: txtPassword.Text,
            ConfirmPassword: txtConfirmPassword.Text,
            AcceptedTerms: chkTerms.Checked);

        SetBusy(true);
        PatientAuthActionResult result;
        try
        {
            result = await authService.RegisterAsync(request);
        }
        finally
        {
            // Security requirement: always clear password fields after submit.
            txtPassword.Clear();
            txtPassword.PasswordVisible = false;
            txtConfirmPassword.Clear();
            txtConfirmPassword.PasswordVisible = false;
            SetBusy(false);
        }

        if (!result.Success)
        {
            if (result.Errors is not null)
            {
                BindErrorText(lblFullNameError, txtFullName, result.Errors.GetValueOrDefault("FullName"));
                BindErrorText(lblPhoneError, txtPhone, result.Errors.GetValueOrDefault("Phone"));
                BindErrorText(lblEmailError, txtEmail, result.Errors.GetValueOrDefault("Email"));
                string? dobErr = result.Errors.GetValueOrDefault("BirthDate");
                birthDateHasError = !string.IsNullOrEmpty(dobErr);
                birthDateShell.Invalidate();
                BindErrorText(lblBirthDateError, null, dobErr);
                BindErrorText(lblOptionalCodeError, txtOptionalCode, result.Errors.GetValueOrDefault("NationalIdOrRecordCode"));
                BindErrorText(lblPasswordError, txtPassword, result.Errors.GetValueOrDefault("Password"));
                BindErrorText(lblConfirmPasswordError, txtConfirmPassword, result.Errors.GetValueOrDefault("ConfirmPassword"));
                BindErrorText(lblTermsError, null, result.Errors.GetValueOrDefault("AcceptedTerms"));
            }

            SetBanner(lblBanner, result.Message, isError: true);
            UpdateSplitLayout();
            return;
        }

        RegisteredPatientId = result.PatientId;
        RegisteredIdentifier = result.SuggestedLoginIdentifier ?? request.Phone;

        MessageBox.Show(
            this,
            $"Tạo tài khoản bệnh nhân thành công!\n\nMã hồ sơ: {RegisteredPatientId}\nSố điện thoại đăng nhập: {request.Phone}\nEmail: {request.Email}\n\nHệ thống sẽ chuyển bạn về màn hình đăng nhập.",
            "Đăng ký thành công",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);

        DialogResult = DialogResult.OK;
        Close();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        btnRegister.IsLoading = value;
        txtFullName.Enabled = !value;
        txtPhone.Enabled = !value;
        txtEmail.Enabled = !value;
        dtpBirthDate.Enabled = !value;
        txtOptionalCode.Enabled = !value;
        txtPassword.Enabled = !value;
        txtConfirmPassword.Enabled = !value;
        chkTerms.Enabled = !value;
        lnkBackToLogin.Enabled = !value;
        btnBackToStaff.Enabled = !value;
        UseWaitCursor = value;
    }

    private void OnBirthDateShellPaint(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        Color borderColor = !dtpBirthDate.Enabled
            ? UiTheme.DisabledBorder
            : birthDateHasError
                ? UiTheme.DangerText
                : birthDateFocused
                    ? UiTheme.BorderFocus
                    : UiTheme.BorderSubtle;

        float borderWidth = UiTheme.ScaleF(this, birthDateFocused || birthDateHasError ? 1.5f : 1f);
        float inset = Math.Max(0.75f, borderWidth / 2f);
        var rect = new RectangleF(inset, inset, birthDateShell.Width - inset * 2f - 0.5f, birthDateShell.Height - inset * 2f - 0.5f);
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        Color fill = dtpBirthDate.Enabled ? UiTheme.CardBg : UiTheme.DisabledBg;
        using var path = UiTheme.CreateRoundedRectPath(rect, UiTheme.ScaleF(this, 8f));
        using var brush = new SolidBrush(fill);
        using var pen = new Pen(borderColor, borderWidth);
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
    }

    private sealed class RoundedInputShell : Panel
    {
        public RoundedInputShell()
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
        }
    }
}

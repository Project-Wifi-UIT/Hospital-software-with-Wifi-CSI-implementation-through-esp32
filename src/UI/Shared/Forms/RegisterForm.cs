// Doc thong tin dang ky, bao loi tung o va gui yeu cau.
// Vai tro duoc chon chi la de nghi; may chu can duyet truoc khi cho xem CSI.
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class RegisterForm : AppForm
{
    private readonly IAuthService service;
    private readonly Dictionary<string, Control> fields = new();
    private readonly Dictionary<string, Label> errors = new();
    private bool busy;
    public string? RegisteredStaffId { get; private set; }

    public RegisterForm() : this(new HospitalApiClient(Program.StableApiUrl)) { }

    // Khoi tao form dang ky, lien ket thoa thuan bao mat va cac control nhap lieu
    public RegisterForm(IAuthService auth)
    {
        service = auth;
        InitializeComponent();
        cboKhoaPhong.Items.Add(DepartmentChoice.None);
        cboKhoaPhong.Items.AddRange(DepartmentChoice.Registration.ToArray());
        cboKhoaPhong.SelectedIndex = 0;
        lnkThoaThuan.LinkClicked += (_, _) =>
        {
            using var agreement = new ConfidentialityForm();
            agreement.ShowDialog(this);
        };
        fields["FullName"] = txtHoTen;
        errors["FullName"] = lblErrorFullName;
        fields["StaffId"] = txtMaNhanVien;
        errors["StaffId"] = lblErrorStaffId;
        fields["Email"] = txtEmail;
        errors["Email"] = lblErrorEmail;
        fields["Phone"] = txtSoDienThoai;
        errors["Phone"] = lblErrorPhone;
        fields["Department"] = cboKhoaPhong;
        errors["Department"] = lblErrorDepartment;
        fields["Role"] = cboVaiTro;
        errors["Role"] = lblErrorRole;
        fields["Password"] = txtMatKhau;
        errors["Password"] = lblErrorPassword;
        fields["Confirmation"] = txtXacNhanMatKhau;
        errors["Confirmation"] = lblErrorConfirmation;
        fields["Consent"] = chkDongYBaoMat;
        errors["Consent"] = lblErrorConsent;
        btnHuy.Click += (_, _) => Close();
        btnDangKy.Click += async (_, _) => await SubmitAsync();
        foreach (var pair in fields)
            pair.Value.Leave += (_, _) => ValidateField(pair.Key);
        // Tinh diem do manh mat khau theo 5 tieu chi va kiem tra lai o xac nhan
        ((TextBox)fields["Password"]).TextChanged += (_, _) =>
        {
            var p = Value("Password");
            int score = (p.Length >= 12 ? 1 : 0) + (p.Any(char.IsUpper) ? 1 : 0) + (p.Any(char.IsLower) ? 1 : 0)
                + (p.Any(char.IsDigit) ? 1 : 0) + (p.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)) ? 1 : 0);
            lblDoManhMatKhau.Text = $"Yêu cầu mật khẩu: {score}/5 • 12–64 ký tự, không chứa tên hoặc tên email";
            if (Value("Confirmation").Length > 0) ValidateField("Confirmation");
        };
        ((TextBox)fields["Confirmation"]).TextChanged += (_, _) => ValidateField("Confirmation");
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
    }

    // Helpers doc gia tri control, tao model Registration va kiem tra hop le tung truong
    private string Value(string key) => fields[key].Text;
    private Registration Read()
    {
        string? department = (cboKhoaPhong.SelectedItem as DepartmentChoice)?.Name;
        int role = ((ComboBox)fields["Role"]).SelectedIndex;
        return new(Value("StaffId"), Value("FullName"), Value("Email"), department,
            role > 0 ? Validation.Roles[role - 1] : null, Value("Phone"), Value("Password"), Value("Confirmation"), ((CheckBox)fields["Consent"]).Checked);
    }
    private void ValidateField(string key)
    {
        string message = Validation.Register(Read()).GetValueOrDefault(key, "");
        errors[key].Text = message;
        SetInputErrorState(key, message.Length > 0);
    }

    private void SetInputErrorState(string key, bool hasError)
    {
        switch (key)
        {
            case "FullName": boxHoTen.HasError = hasError; break;
            case "StaffId": boxMaNhanVien.HasError = hasError; break;
            case "Email": boxEmail.HasError = hasError; break;
            case "Phone": boxSoDienThoai.HasError = hasError; break;
            case "Password": boxMatKhau.HasError = hasError; break;
            case "Confirmation": boxXacNhanMatKhau.HasError = hasError; break;
        }
    }

    protected override void OnResponsiveLayoutChanged()
    {
        if (Content is null || lblPageTitle is null) return;
        int w = Content.ClientSize.Width;
        int padX = ScalePx(IsNarrowWindow ? 20 : 40);
        int innerW = Math.Max(ScalePx(240), w - padX * 2);
        int colGap = ScalePx(20);
        bool twoCols = innerW >= ScalePx(480);
        int colW = twoCols ? (innerW - colGap) / 2 : innerW;
        int col2X = twoCols ? padX + colW + colGap : padX;

        int y = ScalePx(24);
        lblPageTitle.SetBounds(padX, y, innerW, MeasureTextHeight(lblPageTitle, innerW, ScalePx(38)));
        y = lblPageTitle.Bottom + ScalePx(4);
        lblPageSubtitle.SetBounds(padX, y, innerW, MeasureTextHeight(lblPageSubtitle, innerW, ScalePx(22)));
        y = lblPageSubtitle.Bottom + ScalePx(6);
        lblStep.SetBounds(padX, y, innerW, MeasureTextHeight(lblStep, innerW, ScalePx(22)));
        y = lblStep.Bottom + ScalePx(18);

        int labelH = ScalePx(22);
        int inputH = ScalePx(40);
        int errH = ScalePx(24);

        void PlaceRow(Label l1, Control c1, Label e1, Label l2, Control c2, Label e2)
        {
            l1.SetBounds(padX, y, colW, labelH);
            c1.SetBounds(padX, y + labelH + ScalePx(3), colW, inputH);
            e1.SetBounds(padX, c1.Bottom + ScalePx(2), colW, errH);

            if (twoCols)
            {
                l2.SetBounds(col2X, y, colW, labelH);
                c2.SetBounds(col2X, y + labelH + ScalePx(3), colW, inputH);
                e2.SetBounds(col2X, c2.Bottom + ScalePx(2), colW, errH);
                y = Math.Max(e1.Bottom, e2.Bottom) + ScalePx(6);
            }
            else
            {
                y = e1.Bottom + ScalePx(6);
                l2.SetBounds(padX, y, innerW, labelH);
                c2.SetBounds(padX, y + labelH + ScalePx(3), innerW, inputH);
                e2.SetBounds(padX, c2.Bottom + ScalePx(2), innerW, errH);
                y = e2.Bottom + ScalePx(6);
            }
        }

        PlaceRow(lblFullName, boxHoTen, lblErrorFullName, lblStaffId, boxMaNhanVien, lblErrorStaffId);
        PlaceRow(lblEmail, boxEmail, lblErrorEmail, lblPhone, boxSoDienThoai, lblErrorPhone);
        PlaceRow(lblDepartment, cboKhoaPhong, lblErrorDepartment, lblRole, cboVaiTro, lblErrorRole);
        PlaceRow(lblPassword, boxMatKhau, lblErrorPassword, lblConfirmation, boxXacNhanMatKhau, lblErrorConfirmation);

        lblDoManhMatKhau.SetBounds(padX, y, innerW, ScalePx(22));
        y = lblDoManhMatKhau.Bottom + ScalePx(8);

        if (twoCols)
        {
            int linkW = ScalePx(200);
            chkDongYBaoMat.SetBounds(padX, y, Math.Max(ScalePx(200), innerW - linkW - ScalePx(12)), ScalePx(26));
            lnkThoaThuan.SetBounds(padX + innerW - linkW, y, linkW, ScalePx(26));
            lnkThoaThuan.TextAlign = ContentAlignment.MiddleRight;
        }
        else
        {
            chkDongYBaoMat.SetBounds(padX, y, innerW, ScalePx(26));
            y = chkDongYBaoMat.Bottom + ScalePx(2);
            lnkThoaThuan.SetBounds(padX, y, innerW, ScalePx(24));
            lnkThoaThuan.TextAlign = ContentAlignment.MiddleLeft;
        }
        y = Math.Max(chkDongYBaoMat.Bottom, lnkThoaThuan.Bottom) + ScalePx(2);

        lblErrorConsent.SetBounds(padX, y, innerW, ScalePx(22));
        y = lblErrorConsent.Bottom + ScalePx(10);

        int btnRegW = ScalePx(190);
        int btnCancelW = ScalePx(120);
        int gap = ScalePx(12);
        btnDangKy.SetBounds(padX + innerW - btnRegW, y, btnRegW, ScalePx(44));
        btnHuy.SetBounds(btnDangKy.Left - gap - btnCancelW, y, btnCancelW, ScalePx(44));
        lblThongBao.SetBounds(padX, y, Math.Max(ScalePx(100), btnHuy.Left - padX - gap), ScalePx(44));
    }

    // Gui yeu cau dang ky tai khoan va hoan tat xac thuc OTP neu can
    private async Task SubmitAsync()
    {
        if (busy) return;
        foreach (var label in errors.Values) label.Text = "";
        foreach (var key in fields.Keys) SetInputErrorState(key, false);
        lblThongBao.Text = "";
        Registration input = Read();
        busy = true;
        foreach (var control in fields.Values) control.Enabled = false;
        btnDangKy.Enabled = btnHuy.Enabled = false;
        btnDangKy.IsLoading = true;
        btnDangKy.Text = "Đang xử lý...";
        UseWaitCursor = true;
        var result = service is HospitalApiClient api
            ? await api.RegisterWithDepartmentCheckAsync(input)
            : await service.RegisterAsync(input);
        if (service is IOtpAuthService otp && (result.DeliveryTicket is not null || result.ChallengeId is not null))
            result = OtpForm.Complete(this, otp, result, input.Email);
        busy = false;
        foreach (var control in fields.Values) control.Enabled = true;
        btnDangKy.IsLoading = false;
        btnDangKy.Enabled = btnHuy.Enabled = true;
        btnDangKy.Text = "Đăng ký";
        UseWaitCursor = false;
        if (result.Success)
        {
            RegisteredStaffId = input.StaffId.Trim();
            fields["Password"].Text = fields["Confirmation"].Text = "";
            Close();
            return;
        }
        lblThongBao.Text = result.Message;
        if (result.Errors is not null)
        {
            foreach (var item in result.Errors)
            {
                errors[item.Key].Text = item.Value;
                SetInputErrorState(item.Key, !string.IsNullOrEmpty(item.Value));
            }
            var first = fields.FirstOrDefault(x => result.Errors.ContainsKey(x.Key));
            if (first.Value is not null) ActiveControl = first.Value;
        }
    }

    internal void ShowValidationForTest()
    {
        foreach (var pair in Validation.Register(Read())) errors[pair.Key].Text = pair.Value;
    }
}

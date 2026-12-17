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
    private void ValidateField(string key) => errors[key].Text = Validation.Register(Read()).GetValueOrDefault(key, "");

    // Gui yeu cau dang ky tai khoan va hoan tat xac thuc OTP neu can
    private async Task SubmitAsync()
    {
        if (busy) return;
        foreach (var label in errors.Values) label.Text = "";
        lblThongBao.Text = "";
        Registration input = Read();
        busy = true;
        foreach (var control in fields.Values) control.Enabled = false;
        btnDangKy.Enabled = btnHuy.Enabled = false;
        btnDangKy.Text = "Đang xử lý...";
        UseWaitCursor = true;
        var result = service is HospitalApiClient api
            ? await api.RegisterWithDepartmentCheckAsync(input)
            : await service.RegisterAsync(input);
        if (service is IOtpAuthService otp && (result.DeliveryTicket is not null || result.ChallengeId is not null))
            result = OtpForm.Complete(this, otp, result, input.Email);
        busy = false;
        foreach (var control in fields.Values) control.Enabled = true;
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
            foreach (var item in result.Errors) errors[item.Key].Text = item.Value;
            var first = fields.FirstOrDefault(x => result.Errors.ContainsKey(x.Key));
            if (first.Value is not null) ActiveControl = first.Value;
        }
    }

    internal void ShowValidationForTest()
    {
        foreach (var pair in Validation.Register(Read())) errors[pair.Key].Text = pair.Value;
    }
}

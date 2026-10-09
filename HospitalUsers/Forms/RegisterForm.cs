using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public sealed class RegisterForm : AppForm
{
    private readonly AuthService service;
    private readonly Dictionary<string, Control> fields = new();
    private readonly Dictionary<string, Label> errors = new();
    private readonly Label status;
    private readonly Label strength;
    private readonly Button submit;
    private readonly Button cancel;
    private bool busy;
    public string? RegisteredStaffId { get; private set; }

    public RegisterForm(AuthService auth) : base("Đăng ký")
    {
        service = auth;
        Content.Controls.Add(TextLabel("Đăng ký tài khoản mới", 35, 23, 710, 48, 24, bold: true));
        Content.Controls.Add(TextLabel("Thông tin cá nhân • Vai trò đề nghị không tự cấp quyền giám sát", 35, 78, 710, 30, 10, Muted));
        AddText("FullName", "Họ và tên *", "txtHoTen", 35, 126, 50);
        AddText("StaffId", "Mã nhân viên *", "txtMaNhanVien", 408, 126, 20);
        AddText("Email", "Email nội bộ *", "txtEmail", 35, 225, 100);
        AddText("Phone", "Số điện thoại *", "txtSoDienThoai", 408, 225, 10);
        AddCombo("Department", "Khoa / Phòng", "cboKhoaPhong", 35, 324, ["Không thuộc khoa", .. Validation.Departments]);
        AddCombo("Role", "Vai trò đề nghị *", "cboVaiTro", 408, 324, ["Chọn vai trò", "Bác sĩ", "Điều dưỡng", "Kỹ sư hệ thống"]);
        AddText("Password", "Mật khẩu *", "txtMatKhau", 35, 423, 64, true);
        AddText("Confirmation", "Nhập lại mật khẩu *", "txtXacNhanMatKhau", 408, 423, 64, true);
        strength = TextLabel("12–64 ký tự • chữ hoa, chữ thường, số, ký tự đặc biệt", 35, 520, 710, 23, 9, Muted);
        Content.Controls.Add(strength);
        var consent = new CheckBox { Name = "chkDongYBaoMat", Text = "Tôi đồng ý cam kết bảo mật thông tin nhân viên và dữ liệu y tế.",
            Location = new Point(35, 550), Size = new Size(710, 26) };
        fields["Consent"] = consent;
        errors["Consent"] = ErrorLabel(35, 578, 710, 25);
        Content.Controls.AddRange([consent, errors["Consent"]]);
        submit = ActionButton("Đăng ký", "btnDangKy", 554, 610, 200);
        cancel = ActionButton("Hủy", "btnHuy", 408, 610, 128, false);
        status = ErrorLabel(35, 608, 352, 65);
        Content.Controls.AddRange([submit, cancel, status]);
        string[] order = ["FullName", "StaffId", "Email", "Phone", "Department", "Role", "Password", "Confirmation", "Consent"];
        for (int i = 0; i < order.Length; i++) fields[order[i]].TabIndex = i;
        submit.TabIndex = 9;
        cancel.TabIndex = 10;
        AcceptButton = submit;
        CancelButton = cancel;
        cancel.Click += (_, _) => Close();
        submit.Click += async (_, _) => await SubmitAsync();
        foreach (var pair in fields)
            pair.Value.Leave += (_, _) => ValidateField(pair.Key);
        ((TextBox)fields["Password"]).TextChanged += (_, _) =>
        {
            var p = Value("Password");
            int score = (p.Length >= 12 ? 1 : 0) + (p.Any(char.IsUpper) ? 1 : 0) + (p.Any(char.IsLower) ? 1 : 0)
                + (p.Any(char.IsDigit) ? 1 : 0) + (p.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)) ? 1 : 0);
            strength.Text = $"Yêu cầu mật khẩu: {score}/5 • 12–64 ký tự, không chứa tên hoặc tên email";
            if (Value("Confirmation").Length > 0) ValidateField("Confirmation");
        };
        ((TextBox)fields["Confirmation"]).TextChanged += (_, _) => ValidateField("Confirmation");
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private void AddText(string key, string title, string name, int x, int y, int max, bool password = false)
    {
        Content.Controls.Add(TextLabel(title, x, y, 340, 23, 10, bold: true));
        var input = Input(name, x, y + 28, 340, max, password);
        fields[key] = input;
        errors[key] = ErrorLabel(x, y + 61, 340, 37);
        Content.Controls.AddRange([input, errors[key]]);
    }
    private void AddCombo(string key, string title, string name, int x, int y, string[] choices)
    {
        Content.Controls.Add(TextLabel(title, x, y, 340, 23, 10, bold: true));
        var input = new ComboBox { Name = name, Location = new Point(x, y + 28), Width = 340, DropDownStyle = ComboBoxStyle.DropDownList };
        input.Items.AddRange(choices);
        input.SelectedIndex = 0;
        fields[key] = input;
        errors[key] = ErrorLabel(x, y + 61, 340, 37);
        Content.Controls.AddRange([input, errors[key]]);
    }
    private string Value(string key) => fields[key].Text;
    private Registration Read()
    {
        int department = ((ComboBox)fields["Department"]).SelectedIndex;
        int role = ((ComboBox)fields["Role"]).SelectedIndex;
        return new(Value("StaffId"), Value("FullName"), Value("Email"), department > 0 ? Validation.Departments[department - 1] : null,
            role > 0 ? Validation.Roles[role - 1] : null, Value("Phone"), Value("Password"), Value("Confirmation"), ((CheckBox)fields["Consent"]).Checked);
    }
    private void ValidateField(string key) => errors[key].Text = Validation.Register(Read()).GetValueOrDefault(key, "");

    private async Task SubmitAsync()
    {
        if (busy) return;
        foreach (var label in errors.Values) label.Text = "";
        status.Text = "";
        Registration input = Read();
        busy = true;
        foreach (var control in fields.Values) control.Enabled = false;
        submit.Enabled = cancel.Enabled = false;
        submit.Text = "Đang xử lý...";
        UseWaitCursor = true;
        var result = await service.RegisterAsync(input);
        busy = false;
        foreach (var control in fields.Values) control.Enabled = true;
        submit.Enabled = cancel.Enabled = true;
        submit.Text = "Đăng ký";
        UseWaitCursor = false;
        if (result.Success)
        {
            RegisteredStaffId = input.StaffId.Trim();
            fields["Password"].Text = fields["Confirmation"].Text = "";
            Close();
            return;
        }
        status.Text = result.Message;
        if (result.Errors is not null)
        {
            foreach (var item in result.Errors) errors[item.Key].Text = item.Value;
            var first = fields.FirstOrDefault(x => result.Errors.ContainsKey(x.Key));
            first.Value?.Focus();
        }
    }

    internal void ShowValidationForTest()
    {
        foreach (var pair in Validation.Register(Read())) errors[pair.Key].Text = pair.Value;
    }
}

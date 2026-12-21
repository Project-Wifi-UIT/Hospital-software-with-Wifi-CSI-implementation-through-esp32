// Dat vi tri, mau sac, nut bam va o nhap cho man hinh RegisterForm theo Design System HospitalUsers.UI.
// Giu nguyen ten bien control va thu tu TabIndex de tuong thich hoan toan voi UiWorkflowTest.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class RegisterForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblStep = null!;
    private Label lblFullName = null!;
    private HospitalTextBox boxHoTen = null!;
    private TextBox txtHoTen = null!;
    private Label lblErrorFullName = null!;
    private Label lblStaffId = null!;
    private HospitalTextBox boxMaNhanVien = null!;
    private TextBox txtMaNhanVien = null!;
    private Label lblErrorStaffId = null!;
    private Label lblEmail = null!;
    private HospitalTextBox boxEmail = null!;
    private TextBox txtEmail = null!;
    private Label lblErrorEmail = null!;
    private Label lblPhone = null!;
    private HospitalTextBox boxSoDienThoai = null!;
    private TextBox txtSoDienThoai = null!;
    private Label lblErrorPhone = null!;
    private Label lblDepartment = null!;
    private ComboBox cboKhoaPhong = null!;
    private Label lblErrorDepartment = null!;
    private Label lblRole = null!;
    private ComboBox cboVaiTro = null!;
    private Label lblErrorRole = null!;
    private Label lblPassword = null!;
    private HospitalTextBox boxMatKhau = null!;
    private TextBox txtMatKhau = null!;
    private Label lblErrorPassword = null!;
    private Label lblConfirmation = null!;
    private HospitalTextBox boxXacNhanMatKhau = null!;
    private TextBox txtXacNhanMatKhau = null!;
    private Label lblErrorConfirmation = null!;
    private Label lblDoManhMatKhau = null!;
    private CheckBox chkDongYBaoMat = null!;
    private LinkLabel lnkThoaThuan = null!;
    private Label lblErrorConsent = null!;
    private HospitalButton btnDangKy = null!;
    private HospitalButton btnHuy = null!;
    private Label lblThongBao = null!;

    // Giai phong container components khi dong form
    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();

        // Tieu de trang va chi dan 2 buoc dang ky
        lblPageTitle = new Label
        {
            Name = "lblPageTitle",
            Location = new Point(48, 28),
            Size = new Size(700, 44),
            Font = UiTheme.PageTitle,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Đăng ký tài khoản nhân viên",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblPageTitle);

        lblPageSubtitle = new Label
        {
            Name = "lblPageSubtitle",
            Location = new Point(48, 76),
            Size = new Size(700, 26),
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Text = "Tạo hồ sơ nhân viên và gửi yêu cầu phê duyệt vai trò.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblPageSubtitle);

        lblStep = new Label
        {
            Name = "lblStep",
            Location = new Point(48, 108),
            Size = new Size(700, 26),
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.TealAccent,
            BackColor = Color.Transparent,
            Text = "01  Thông tin cá nhân     →     02  Hoàn tất, chờ quản trị viên duyệt",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblStep);

        // Hang 1: ho ten va ma nhan vien
        lblFullName = new Label { Name = "lblFullName", Text = "Họ và tên *", Font = UiTheme.LabelBold, ForeColor = UiTheme.TextPrimary, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblFullName);
        boxHoTen = new HospitalTextBox { IconKind = HospitalIconKind.User, PlaceholderText = "VD: Nguyễn Văn An", MaxLength = 50 };
        boxHoTen.SetInnerName("txtHoTen");
        txtHoTen = boxHoTen.InnerTextBox;
        txtHoTen.TabIndex = 0;
        Content.Controls.Add(boxHoTen);
        lblErrorFullName = new Label { Name = "lblErrorFullName", Text = "", Font = UiTheme.Caption, ForeColor = UiTheme.DangerText, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblErrorFullName);

        lblStaffId = new Label { Name = "lblStaffId", Text = "Mã nhân viên *", Font = UiTheme.LabelBold, ForeColor = UiTheme.TextPrimary, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblStaffId);
        boxMaNhanVien = new HospitalTextBox { IconKind = HospitalIconKind.Key, PlaceholderText = "VD: BV-1024", MaxLength = 20 };
        boxMaNhanVien.SetInnerName("txtMaNhanVien");
        txtMaNhanVien = boxMaNhanVien.InnerTextBox;
        txtMaNhanVien.TabIndex = 1;
        Content.Controls.Add(boxMaNhanVien);
        lblErrorStaffId = new Label { Name = "lblErrorStaffId", Text = "", Font = UiTheme.Caption, ForeColor = UiTheme.DangerText, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblErrorStaffId);

        // Hang 2: email nhan OTP va so dien thoai
        lblEmail = new Label { Name = "lblEmail", Text = "Email nhận OTP *", Font = UiTheme.LabelBold, ForeColor = UiTheme.TextPrimary, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblEmail);
        boxEmail = new HospitalTextBox { IconKind = HospitalIconKind.Mail, PlaceholderText = "ten@hospitalX.vn", MaxLength = 100 };
        boxEmail.SetInnerName("txtEmail");
        txtEmail = boxEmail.InnerTextBox;
        txtEmail.TabIndex = 2;
        Content.Controls.Add(boxEmail);
        lblErrorEmail = new Label { Name = "lblErrorEmail", Text = "", Font = UiTheme.Caption, ForeColor = UiTheme.DangerText, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblErrorEmail);

        lblPhone = new Label { Name = "lblPhone", Text = "Số điện thoại *", Font = UiTheme.LabelBold, ForeColor = UiTheme.TextPrimary, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblPhone);
        boxSoDienThoai = new HospitalTextBox { IconKind = HospitalIconKind.Phone, PlaceholderText = "0912345678", MaxLength = 10 };
        boxSoDienThoai.SetInnerName("txtSoDienThoai");
        txtSoDienThoai = boxSoDienThoai.InnerTextBox;
        txtSoDienThoai.TabIndex = 3;
        Content.Controls.Add(boxSoDienThoai);
        lblErrorPhone = new Label { Name = "lblErrorPhone", Text = "", Font = UiTheme.Caption, ForeColor = UiTheme.DangerText, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblErrorPhone);

        // Hang 3: danh sach khoa/phong va vai tro de nghi
        lblDepartment = new Label { Name = "lblDepartment", Text = "Khoa / Phòng", Font = UiTheme.LabelBold, ForeColor = UiTheme.TextPrimary, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblDepartment);
        cboKhoaPhong = new ComboBox { Name = "cboKhoaPhong", TabIndex = 4, DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 620 };
        UiTheme.StyleComboBox(cboKhoaPhong);
        Content.Controls.Add(cboKhoaPhong);
        lblErrorDepartment = new Label { Name = "lblErrorDepartment", Text = "", Font = UiTheme.Caption, ForeColor = UiTheme.DangerText, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblErrorDepartment);

        lblRole = new Label { Name = "lblRole", Text = "Vai trò đề nghị *", Font = UiTheme.LabelBold, ForeColor = UiTheme.TextPrimary, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblRole);
        cboVaiTro = new ComboBox { Name = "cboVaiTro", TabIndex = 5, DropDownStyle = ComboBoxStyle.DropDownList };
        UiTheme.StyleComboBox(cboVaiTro);
        cboVaiTro.Items.AddRange(new object[] { "Chọn vai trò", "Bác sĩ", "Điều dưỡng" });
        cboVaiTro.SelectedIndex = 0;
        Content.Controls.Add(cboVaiTro);
        lblErrorRole = new Label { Name = "lblErrorRole", Text = "", Font = UiTheme.Caption, ForeColor = UiTheme.DangerText, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblErrorRole);

        // Hang 4: mat khau va xac nhan mat khau
        lblPassword = new Label { Name = "lblPassword", Text = "Mật khẩu *", Font = UiTheme.LabelBold, ForeColor = UiTheme.TextPrimary, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblPassword);
        boxMatKhau = new HospitalTextBox { IconKind = HospitalIconKind.Lock, IsPassword = true, PlaceholderText = "12–64 ký tự", MaxLength = 64 };
        boxMatKhau.SetInnerName("txtMatKhau");
        txtMatKhau = boxMatKhau.InnerTextBox;
        txtMatKhau.TabIndex = 6;
        Content.Controls.Add(boxMatKhau);
        lblErrorPassword = new Label { Name = "lblErrorPassword", Text = "", Font = UiTheme.Caption, ForeColor = UiTheme.DangerText, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblErrorPassword);

        lblConfirmation = new Label { Name = "lblConfirmation", Text = "Nhập lại mật khẩu *", Font = UiTheme.LabelBold, ForeColor = UiTheme.TextPrimary, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblConfirmation);
        boxXacNhanMatKhau = new HospitalTextBox { IconKind = HospitalIconKind.Lock, IsPassword = true, PlaceholderText = "Nhập lại mật khẩu", MaxLength = 64 };
        boxXacNhanMatKhau.SetInnerName("txtXacNhanMatKhau");
        txtXacNhanMatKhau = boxXacNhanMatKhau.InnerTextBox;
        txtXacNhanMatKhau.TabIndex = 7;
        Content.Controls.Add(boxXacNhanMatKhau);
        lblErrorConfirmation = new Label { Name = "lblErrorConfirmation", Text = "", Font = UiTheme.Caption, ForeColor = UiTheme.DangerText, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblErrorConfirmation);

        lblDoManhMatKhau = new Label
        {
            Name = "lblDoManhMatKhau",
            Font = UiTheme.Caption,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Text = "12–64 ký tự • chữ hoa, chữ thường, số, ký tự đặc biệt",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblDoManhMatKhau);

        // Checkbox dong y thoa thuan bao mat va lien ket mo noi dung thoa thuan
        chkDongYBaoMat = new CheckBox
        {
            Name = "chkDongYBaoMat",
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Text = "Tôi đã đọc và đồng ý thỏa thuận bảo mật.",
            Cursor = Cursors.Hand,
            TabIndex = 8
        };
        Content.Controls.Add(chkDongYBaoMat);

        lnkThoaThuan = new LinkLabel
        {
            Name = "lnkThoaThuan",
            Text = "Đọc thỏa thuận bảo mật",
            Font = UiTheme.LabelBold,
            LinkColor = UiTheme.Primary,
            ActiveLinkColor = UiTheme.PrimaryPressed,
            VisitedLinkColor = UiTheme.Primary,
            LinkBehavior = LinkBehavior.HoverUnderline,
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleLeft,
            TabIndex = 9
        };
        Content.Controls.Add(lnkThoaThuan);

        lblErrorConsent = new Label { Name = "lblErrorConsent", Text = "", Font = UiTheme.Caption, ForeColor = UiTheme.DangerText, BackColor = Color.Transparent, AutoSize = false, TabStop = false };
        Content.Controls.Add(lblErrorConsent);

        // Cum nut dang ky, huy va thong bao
        btnDangKy = new HospitalButton
        {
            Name = "btnDangKy",
            Text = "Đăng ký",
            LoadingText = "Đang xử lý...",
            Variant = HospitalButtonVariant.Primary,
            IconKind = HospitalIconKind.Check,
            TabIndex = 10
        };
        Content.Controls.Add(btnDangKy);

        btnHuy = new HospitalButton
        {
            Name = "btnHuy",
            Text = "Hủy",
            Variant = HospitalButtonVariant.Secondary,
            TabIndex = 11
        };
        Content.Controls.Add(btnHuy);

        lblThongBao = new Label
        {
            Name = "lblThongBao",
            Font = UiTheme.Body,
            ForeColor = UiTheme.DangerText,
            BackColor = Color.Transparent,
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblThongBao);

        AcceptButton = btnDangKy;
        CancelButton = btnHuy;
        Text = "Đăng ký | Quản lý người dùng";
        Name = "RegisterForm";
        ResumeLayout(false);
    }
}

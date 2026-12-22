// Dat vi tri, mau sac, nut bam va o nhap cho man hinh LoginForm theo Design System HospitalUsers.UI.
// Giu nguyen ten bien control va thu tu TabIndex de tuong thich hoan toan voi UiWorkflowTest.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class LoginForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblServerStatus = null!;
    private Label lblIdentifier = null!;
    private HospitalTextBox boxTenDangNhap = null!;
    private TextBox txtTenDangNhap = null!;
    private Label lblLoiTaiKhoan = null!;
    private Label lblPassword = null!;
    private HospitalTextBox boxMatKhau = null!;
    private TextBox txtMatKhau = null!;
    private Label lblLoiMatKhau = null!;
    private CheckBox chkHienMatKhau = null!;
    private HospitalButton btnDangNhap = null!;
    private Label lblDivider = null!;
    private HospitalButton btnDangKy = null!;
    private HospitalButton btnThoat = null!;
    private Label lblThongBao = null!;
    private HospitalButton btnQuenMatKhau = null!;
    private HospitalButton btnCongBenhNhan = null!;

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

        // Nut chuyen sang cong thong tin benh nhan o goc tren ben phai
        btnCongBenhNhan = new HospitalButton
        {
            Name = "btnCongBenhNhan",
            Text = "Cổng bệnh nhân",
            Variant = HospitalButtonVariant.Secondary,
            IconKind = HospitalIconKind.HospitalCross,
            IconSize = 15,
            Location = new Point(594, 20),
            Size = new Size(176, 36),
            TabIndex = 7
        };
        Content.Controls.Add(btnCongBenhNhan);

        // Tieu de va mo ta man hinh dang nhap
        lblPageTitle = new Label
        {
            Name = "lblPageTitle",
            Location = new Point(100, 74),
            Size = new Size(606, 52),
            Font = new Font("Segoe UI", 22F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Đăng nhập nhân viên",
            AutoSize = false,
            TabStop = false,
            TextAlign = ContentAlignment.MiddleCenter
        };
        Content.Controls.Add(lblPageTitle);

        lblPageSubtitle = new Label
        {
            Name = "lblPageSubtitle",
            Location = new Point(100, 130),
            Size = new Size(606, 46),
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Text = "Truy cập hệ thống quản lý bệnh viện\nAn toàn  •  Hiệu quả  •  Đồng hành vì người bệnh",
            AutoSize = false,
            TabStop = false,
            TextAlign = ContentAlignment.MiddleCenter
        };
        Content.Controls.Add(lblPageSubtitle);

        lblServerStatus = new Label
        {
            Name = "lblServerStatus",
            Location = new Point(100, 182),
            Size = new Size(606, 24),
            Font = UiTheme.Caption,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            TabStop = false
        };
        Content.Controls.Add(lblServerStatus);

        // Truong nhap email noi bo hoac ma nhan vien
        lblIdentifier = new Label
        {
            Name = "lblIdentifier",
            Location = new Point(100, 224),
            Size = new Size(606, 24),
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Email nội bộ / Mã nhân viên *",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblIdentifier);

        boxTenDangNhap = new HospitalTextBox
        {
            IconKind = HospitalIconKind.User,
            PlaceholderText = "BV-1024 hoặc ten@hospitalX.vn",
            MaxLength = 100,
            Location = new Point(100, 252),
            Size = new Size(606, 42)
        };
        boxTenDangNhap.SetInnerName("txtTenDangNhap");
        txtTenDangNhap = boxTenDangNhap.InnerTextBox;
        txtTenDangNhap.TabIndex = 0;
        Content.Controls.Add(boxTenDangNhap);

        lblLoiTaiKhoan = new Label
        {
            Name = "lblLoiTaiKhoan",
            Location = new Point(100, 298),
            Size = new Size(606, 26),
            Font = UiTheme.Caption,
            ForeColor = UiTheme.DangerText,
            BackColor = Color.Transparent,
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblLoiTaiKhoan);

        // Truong nhap mat khau, checkbox hien mat khau va nut quen mat khau
        lblPassword = new Label
        {
            Name = "lblPassword",
            Location = new Point(100, 332),
            Size = new Size(606, 24),
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Mật khẩu *",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblPassword);

        boxMatKhau = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Lock,
            IsPassword = true,
            PlaceholderText = "Nhập mật khẩu của bạn",
            MaxLength = 64,
            Location = new Point(100, 360),
            Size = new Size(606, 42)
        };
        boxMatKhau.SetInnerName("txtMatKhau");
        txtMatKhau = boxMatKhau.InnerTextBox;
        txtMatKhau.TabIndex = 1;
        Content.Controls.Add(boxMatKhau);

        lblLoiMatKhau = new Label
        {
            Name = "lblLoiMatKhau",
            Location = new Point(100, 406),
            Size = new Size(606, 26),
            Font = UiTheme.Caption,
            ForeColor = UiTheme.DangerText,
            BackColor = Color.Transparent,
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblLoiMatKhau);

        chkHienMatKhau = new CheckBox
        {
            Name = "chkHienMatKhau",
            Location = new Point(100, 440),
            Size = new Size(220, 28),
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Text = "Hiện mật khẩu",
            Cursor = Cursors.Hand,
            TabIndex = 2
        };
        Content.Controls.Add(chkHienMatKhau);

        btnQuenMatKhau = new HospitalButton
        {
            Name = "btnQuenMatKhau",
            Text = "Quên mật khẩu?",
            Variant = HospitalButtonVariant.Ghost,
            Location = new Point(526, 438),
            Size = new Size(180, 32),
            TabIndex = 3
        };
        Content.Controls.Add(btnQuenMatKhau);

        // Cum nut dang nhap, dang ky tai khoan moi, thoat va nhan thong bao loi
        btnDangNhap = new HospitalButton
        {
            Name = "btnDangNhap",
            Text = "Đăng nhập",
            LoadingText = "Đang xử lý...",
            Variant = HospitalButtonVariant.Primary,
            IconKind = HospitalIconKind.ShieldCheck,
            Location = new Point(100, 490),
            Size = new Size(606, 44),
            TabIndex = 4
        };
        Content.Controls.Add(btnDangNhap);

        lblDivider = new Label
        {
            Name = "lblDivider",
            Location = new Point(100, 550),
            Size = new Size(606, 24),
            Font = UiTheme.Caption,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Text = "──────────────   hoặc   ──────────────",
            AutoSize = false,
            TabStop = false,
            TextAlign = ContentAlignment.MiddleCenter
        };
        Content.Controls.Add(lblDivider);

        btnDangKy = new HospitalButton
        {
            Name = "btnDangKy",
            Text = "Đăng ký tài khoản mới",
            Variant = HospitalButtonVariant.Secondary,
            IconKind = HospitalIconKind.User,
            Location = new Point(100, 586),
            Size = new Size(442, 42),
            TabIndex = 5
        };
        Content.Controls.Add(btnDangKy);

        btnThoat = new HospitalButton
        {
            Name = "btnThoat",
            Text = "Thoát",
            Variant = HospitalButtonVariant.Secondary,
            Location = new Point(558, 586),
            Size = new Size(148, 42),
            TabIndex = 6
        };
        Content.Controls.Add(btnThoat);

        lblThongBao = new Label
        {
            Name = "lblThongBao",
            Location = new Point(100, 644),
            Size = new Size(606, 48),
            Font = UiTheme.Body,
            ForeColor = UiTheme.DangerText,
            BackColor = Color.Transparent,
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblThongBao);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AcceptButton = btnDangNhap;
        CancelButton = btnThoat;
        Text = "Đăng nhập | Quản lý người dùng";
        Name = "LoginForm";
        ResumeLayout(false);
    }
}

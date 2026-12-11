// Dat vi tri, mau sac va o nhap cho man hinh dang nhap cong benh nhan theo chuan DPI.
#nullable enable
namespace HospitalUsers.Forms;

partial class PatientLoginForm
{
    private System.ComponentModel.IContainer? components;
    // InitializeComponent tao cac dieu khien; AlignInputs can chinh, SubmitAsync doc va hien ket qua.
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblIdentifier = null!;
    private TextBox txtMaBenhNhan = null!;
    private Label lblLoiTaiKhoan = null!;
    private Label lblPassword = null!;
    private TextBox txtMatKhauBenhNhan = null!;
    private Label lblLoiMatKhau = null!;
    private CheckBox chkHienMatKhau = null!;
    private Button btnDangNhapBenhNhan = null!;
    private Button btnQuayLaiNhanVien = null!;
    private Label lblHintDemo = null!;
    private Label lblThongBao = null!;

    // Giai phong container components khi dong form.
    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    // Khoi tao giao dien va cau hinh tu dong scale theo DPI cho man hinh benh nhan.
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();

        lblPageTitle = new Label
        {
            Name = "lblPageTitle",
            Location = new Point(100, 36),
            Size = new Size(606, 52),
            Font = new Font("Segoe UI", 26F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 49, 89),
            Text = "Cổng đăng nhập bệnh nhân",
            AutoSize = false,
            TabStop = false,
            TextAlign = ContentAlignment.MiddleCenter
        };
        Content.Controls.Add(lblPageTitle);

        lblPageSubtitle = new Label
        {
            Name = "lblPageSubtitle",
            Location = new Point(100, 96),
            Size = new Size(606, 48),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            ForeColor = Color.FromArgb(104, 123, 150),
            Text = "Tra cứu thông tin điều trị, lịch tái khám và trạng thái phòng bệnh\nBảo mật thông tin y tế cá nhân theo tiêu chuẩn bệnh viện",
            AutoSize = false,
            TabStop = false,
            TextAlign = ContentAlignment.MiddleCenter
        };
        Content.Controls.Add(lblPageSubtitle);

        lblIdentifier = new Label
        {
            Name = "lblIdentifier",
            Location = new Point(100, 168),
            Size = new Size(606, 26),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 49, 89),
            Text = "Mã bệnh nhân / Số điện thoại / Email *",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblIdentifier);

        txtMaBenhNhan = new TextBox
        {
            Name = "txtMaBenhNhan",
            Location = new Point(100, 200),
            Size = new Size(606, 36),
            Font = new Font("Segoe UI", 12F, FontStyle.Regular),
            ForeColor = Color.FromArgb(21, 49, 89),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(250, 252, 255),
            TabIndex = 0,
            MaxLength = 100,
            PlaceholderText = "BN-202601 hoặc 0912345678"
        };
        Content.Controls.Add(txtMaBenhNhan);

        lblLoiTaiKhoan = new Label
        {
            Name = "lblLoiTaiKhoan",
            Location = new Point(100, 240),
            Size = new Size(606, 30),
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            ForeColor = Color.FromArgb(184, 48, 62),
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblLoiTaiKhoan);

        lblPassword = new Label
        {
            Name = "lblPassword",
            Location = new Point(100, 280),
            Size = new Size(606, 26),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 49, 89),
            Text = "Mật khẩu / Mã truy cập hồ sơ *",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblPassword);

        txtMatKhauBenhNhan = new TextBox
        {
            Name = "txtMatKhauBenhNhan",
            Location = new Point(100, 312),
            Size = new Size(606, 36),
            Font = new Font("Segoe UI", 12F, FontStyle.Regular),
            ForeColor = Color.FromArgb(21, 49, 89),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(250, 252, 255),
            TabIndex = 1,
            MaxLength = 64,
            UseSystemPasswordChar = true
        };
        Content.Controls.Add(txtMatKhauBenhNhan);

        lblLoiMatKhau = new Label
        {
            Name = "lblLoiMatKhau",
            Location = new Point(100, 352),
            Size = new Size(606, 30),
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            ForeColor = Color.FromArgb(184, 48, 62),
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblLoiMatKhau);

        chkHienMatKhau = new CheckBox
        {
            Name = "chkHienMatKhau",
            Location = new Point(100, 390),
            Size = new Size(280, 30),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            ForeColor = Color.FromArgb(21, 49, 89),
            Text = "Hiện mật khẩu",
            TabIndex = 2
        };
        Content.Controls.Add(chkHienMatKhau);

        btnDangNhapBenhNhan = new Button
        {
            Name = "btnDangNhapBenhNhan",
            Location = new Point(100, 434),
            Size = new Size(606, 44),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Đăng nhập cổng bệnh nhân",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 108, 239),
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabIndex = 3
        };
        btnDangNhapBenhNhan.FlatAppearance.BorderSize = 0;
        Content.Controls.Add(btnDangNhapBenhNhan);

        btnQuayLaiNhanVien = new Button
        {
            Name = "btnQuayLaiNhanVien",
            Location = new Point(100, 490),
            Size = new Size(606, 44),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Quay lại cổng đăng nhập nhân viên",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(0, 108, 239),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabIndex = 4
        };
        btnQuayLaiNhanVien.FlatAppearance.BorderSize = 1;
        btnQuayLaiNhanVien.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        Content.Controls.Add(btnQuayLaiNhanVien);

        lblHintDemo = new Label
        {
            Name = "lblHintDemo",
            Location = new Point(100, 548),
            Size = new Size(606, 38),
            Font = new Font("Segoe UI", 9F, FontStyle.Italic),
            ForeColor = Color.FromArgb(104, 123, 150),
            Text = "Tài khoản mẫu: BN-202601 (0912345678) hoặc BN-202602 (0987654321) • Mật khẩu: BenhNhan@2026",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblHintDemo);

        lblThongBao = new Label
        {
            Name = "lblThongBao",
            Location = new Point(100, 588),
            Size = new Size(606, 46),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            ForeColor = Color.FromArgb(184, 48, 62),
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblThongBao);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.Sizable;
        AcceptButton = btnDangNhapBenhNhan;
        CancelButton = btnQuayLaiNhanVien;
        Text = "Đăng nhập bệnh nhân | Hệ thống quản lý bệnh viện";
        Name = "PatientLoginForm";
        ResumeLayout(false);
    }
}

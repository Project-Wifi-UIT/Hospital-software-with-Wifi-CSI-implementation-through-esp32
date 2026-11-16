// Dat vi tri, mau sac, nut bam va o nhap cho man hinh LoginForm.
// Xu ly khi bam nut nam trong LoginForm.cs; Dispose don tai nguyen khi dong cua so.
#nullable enable
namespace HospitalUsers.Forms;

partial class LoginForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    // RefreshServerStatusAsync cap nhat nhan trang thai ngay duoi mo ta.
    private Label lblServerStatus = null!;
    private Label lblIdentifier = null!;
    private TextBox txtTenDangNhap = null!;
    private Label lblLoiTaiKhoan = null!;
    private Label lblPassword = null!;
    // InitializeComponent tao o mat khau; SubmitAsync doc va xoa sau khi dang nhap.
    private TextBox txtMatKhau = null!;
    private Label lblLoiMatKhau = null!;
    private CheckBox chkHienMatKhau = null!;
    private Button btnDangNhap = null!;
    private Label lblDivider = null!;
    private Button btnDangKy = null!;
    private Button btnThoat = null!;
    private Label lblThongBao = null!;
    private Button btnQuenMatKhau = null!;
    private Button btnCongBenhNhan = null!;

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
        // Tieu de va mo ta man hinh dang nhap
        lblPageTitle = new Label();
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Location = new Point(100, 72);
        lblPageTitle.Size = new Size(606, 60);
        lblPageTitle.Font = new Font("Segoe UI", 28F, FontStyle.Bold);
        lblPageTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblPageTitle.Text = "Đăng nhập";
        lblPageTitle.AutoSize = false;
        lblPageTitle.TabStop = false;
        lblPageTitle.TextAlign = ContentAlignment.MiddleCenter;
        Content.Controls.Add(lblPageTitle);
        lblPageSubtitle = new Label();
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Location = new Point(100, 141);
        lblPageSubtitle.Size = new Size(606, 56);
        lblPageSubtitle.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblPageSubtitle.ForeColor = Color.FromArgb(104, 123, 150);
        lblPageSubtitle.Text = "Truy cập hệ thống quản lý bệnh viện\nAn toàn  •  Hiệu quả  •  Đồng hành vì người bệnh";
        lblPageSubtitle.AutoSize = false;
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.TextAlign = ContentAlignment.MiddleCenter;
        Content.Controls.Add(lblPageSubtitle);
        lblServerStatus = new Label
        {
            Name = "lblServerStatus",
            Location = new Point(100, 198),
            Size = new Size(606, 26),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(104, 123, 150),
            TabStop = false
        };
        Content.Controls.Add(lblServerStatus);
        // Truong nhap email noi bo hoac ma nhan vien va nhan bao loi
        lblIdentifier = new Label();
        lblIdentifier.Name = "lblIdentifier";
        lblIdentifier.Location = new Point(100, 232);
        lblIdentifier.Size = new Size(606, 30);
        lblIdentifier.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        lblIdentifier.ForeColor = Color.FromArgb(21, 49, 89);
        lblIdentifier.Text = "Email nội bộ / Mã nhân viên *";
        lblIdentifier.AutoSize = false;
        lblIdentifier.TabStop = false;
        Content.Controls.Add(lblIdentifier);
        txtTenDangNhap = new TextBox();
        txtTenDangNhap.Name = "txtTenDangNhap";
        txtTenDangNhap.Location = new Point(100, 268);
        txtTenDangNhap.Size = new Size(606, 36);
        txtTenDangNhap.Font = new Font("Segoe UI", 12F, FontStyle.Regular);
        txtTenDangNhap.ForeColor = Color.FromArgb(21, 49, 89);
        txtTenDangNhap.Text = "";
        txtTenDangNhap.BorderStyle = BorderStyle.FixedSingle;
        txtTenDangNhap.BackColor = Color.FromArgb(250, 252, 255);
        txtTenDangNhap.TabIndex = 0;
        txtTenDangNhap.MaxLength = 100;
        txtTenDangNhap.PlaceholderText = "BV-1024 hoặc ten@hospitalX.vn";
        Content.Controls.Add(txtTenDangNhap);
        lblLoiTaiKhoan = new Label();
        lblLoiTaiKhoan.Name = "lblLoiTaiKhoan";
        lblLoiTaiKhoan.Location = new Point(100, 308);
        lblLoiTaiKhoan.Size = new Size(606, 34);
        lblLoiTaiKhoan.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        lblLoiTaiKhoan.ForeColor = Color.FromArgb(184, 48, 62);
        lblLoiTaiKhoan.Text = "";
        lblLoiTaiKhoan.AutoSize = false;
        lblLoiTaiKhoan.TabStop = false;
        Content.Controls.Add(lblLoiTaiKhoan);
        // Truong nhap mat khau, checkbox hien mat khau va nut quen mat khau
        lblPassword = new Label();
        lblPassword.Name = "lblPassword";
        lblPassword.Location = new Point(100, 352);
        lblPassword.Size = new Size(606, 30);
        lblPassword.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        lblPassword.ForeColor = Color.FromArgb(21, 49, 89);
        lblPassword.Text = "Mật khẩu *";
        lblPassword.AutoSize = false;
        lblPassword.TabStop = false;
        Content.Controls.Add(lblPassword);
        txtMatKhau = new TextBox();
        txtMatKhau.Name = "txtMatKhau";
        txtMatKhau.Location = new Point(100, 388);
        txtMatKhau.Size = new Size(606, 36);
        txtMatKhau.Font = new Font("Segoe UI", 12F, FontStyle.Regular);
        txtMatKhau.ForeColor = Color.FromArgb(21, 49, 89);
        txtMatKhau.Text = "";
        txtMatKhau.BorderStyle = BorderStyle.FixedSingle;
        txtMatKhau.BackColor = Color.FromArgb(250, 252, 255);
        txtMatKhau.TabIndex = 1;
        txtMatKhau.MaxLength = 64;
        txtMatKhau.UseSystemPasswordChar = true;
        Content.Controls.Add(txtMatKhau);
        lblLoiMatKhau = new Label();
        lblLoiMatKhau.Name = "lblLoiMatKhau";
        lblLoiMatKhau.Location = new Point(100, 428);
        lblLoiMatKhau.Size = new Size(606, 34);
        lblLoiMatKhau.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        lblLoiMatKhau.ForeColor = Color.FromArgb(184, 48, 62);
        lblLoiMatKhau.Text = "";
        lblLoiMatKhau.AutoSize = false;
        lblLoiMatKhau.TabStop = false;
        Content.Controls.Add(lblLoiMatKhau);
        chkHienMatKhau = new CheckBox();
        chkHienMatKhau.Name = "chkHienMatKhau";
        chkHienMatKhau.Location = new Point(100, 474);
        chkHienMatKhau.Size = new Size(280, 30);
        chkHienMatKhau.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        chkHienMatKhau.ForeColor = Color.FromArgb(21, 49, 89);
        chkHienMatKhau.Text = "Hiện mật khẩu";
        chkHienMatKhau.TabIndex = 2;
        Content.Controls.Add(chkHienMatKhau);
        btnQuenMatKhau = new Button();
        btnQuenMatKhau.Name = "btnQuenMatKhau";
        btnQuenMatKhau.Text = "Quên mật khẩu?";
        btnQuenMatKhau.Location = new Point(466,474);
        btnQuenMatKhau.Size = new Size(240,32);
        btnQuenMatKhau.Font = new Font("Segoe UI",10F);
        btnQuenMatKhau.FlatStyle = FlatStyle.Flat;
        btnQuenMatKhau.FlatAppearance.BorderSize = 0;
        btnQuenMatKhau.BackColor = Color.White;
        btnQuenMatKhau.ForeColor = Color.FromArgb(0,108,239);
        btnQuenMatKhau.Cursor = Cursors.Hand;
        btnQuenMatKhau.TabIndex = 3;
        Content.Controls.Add(btnQuenMatKhau);
        // Cum nut dang nhap, dang ky tai khoan moi, thoat va nhan thong bao loi
        btnDangNhap = new Button();
        btnDangNhap.Name = "btnDangNhap";
        btnDangNhap.Location = new Point(100, 530);
        btnDangNhap.Size = new Size(606, 44);
        btnDangNhap.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDangNhap.ForeColor = Color.FromArgb(21, 49, 89);
        btnDangNhap.Text = "Đăng nhập";
        btnDangNhap.FlatStyle = FlatStyle.Flat;
        btnDangNhap.FlatAppearance.BorderSize = 1;
        btnDangNhap.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnDangNhap.BackColor = Color.White;
        btnDangNhap.Cursor = Cursors.Hand;
        btnDangNhap.UseVisualStyleBackColor = false;
        btnDangNhap.TabIndex = 4;
        btnDangNhap.BackColor = Color.FromArgb(0, 108, 239);
        btnDangNhap.ForeColor = Color.White;
        btnDangNhap.FlatAppearance.BorderSize = 0;
        Content.Controls.Add(btnDangNhap);
        lblDivider = new Label();
        lblDivider.Name = "lblDivider";
        lblDivider.Location = new Point(100, 592);
        lblDivider.Size = new Size(606, 30);
        lblDivider.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblDivider.ForeColor = Color.FromArgb(133, 153, 178);
        lblDivider.Text = "──────────────   hoặc   ──────────────";
        lblDivider.AutoSize = false;
        lblDivider.TabStop = false;
        lblDivider.TextAlign = ContentAlignment.MiddleCenter;
        Content.Controls.Add(lblDivider);
        btnDangKy = new Button();
        btnDangKy.Name = "btnDangKy";
        btnDangKy.Location = new Point(100, 635);
        btnDangKy.Size = new Size(445, 44);
        btnDangKy.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDangKy.ForeColor = Color.FromArgb(21, 49, 89);
        btnDangKy.Text = "Đăng ký tài khoản mới";
        btnDangKy.FlatStyle = FlatStyle.Flat;
        btnDangKy.FlatAppearance.BorderSize = 1;
        btnDangKy.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnDangKy.BackColor = Color.White;
        btnDangKy.Cursor = Cursors.Hand;
        btnDangKy.UseVisualStyleBackColor = false;
        btnDangKy.TabIndex = 5;
        btnDangKy.ForeColor = Color.FromArgb(0, 108, 239);
        Content.Controls.Add(btnDangKy);
        btnThoat = new Button();
        btnThoat.Name = "btnThoat";
        btnThoat.Location = new Point(560, 635);
        btnThoat.Size = new Size(146, 44);
        btnThoat.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnThoat.ForeColor = Color.FromArgb(21, 49, 89);
        btnThoat.Text = "Thoát";
        btnThoat.FlatStyle = FlatStyle.Flat;
        btnThoat.FlatAppearance.BorderSize = 1;
        btnThoat.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnThoat.BackColor = Color.White;
        btnThoat.Cursor = Cursors.Hand;
        btnThoat.UseVisualStyleBackColor = false;
        btnThoat.TabIndex = 6;
        btnThoat.ForeColor = Color.FromArgb(0, 108, 239);
        Content.Controls.Add(btnThoat);
        lblThongBao = new Label();
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Location = new Point(100, 694);
        lblThongBao.Size = new Size(606, 48);
        lblThongBao.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        lblThongBao.ForeColor = Color.FromArgb(184, 48, 62);
        lblThongBao.Text = "";
        lblThongBao.AutoSize = false;
        lblThongBao.TabStop = false;
        Content.Controls.Add(lblThongBao);
        // Nut chuyen sang cong thong tin benh nhan o goc tren ben phai
        btnCongBenhNhan = new Button();
        btnCongBenhNhan.Name = "btnCongBenhNhan";
        btnCongBenhNhan.Text = "Cổng bệnh nhân →";
        btnCongBenhNhan.Location = new Point(576, 20);
        btnCongBenhNhan.Size = new Size(182, 34);
        btnCongBenhNhan.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnCongBenhNhan.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnCongBenhNhan.FlatStyle = FlatStyle.Flat;
        btnCongBenhNhan.FlatAppearance.BorderSize = 1;
        btnCongBenhNhan.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnCongBenhNhan.BackColor = Color.FromArgb(234, 244, 255);
        btnCongBenhNhan.ForeColor = Color.FromArgb(0, 108, 239);
        btnCongBenhNhan.Cursor = Cursors.Hand;
        btnCongBenhNhan.UseVisualStyleBackColor = false;
        btnCongBenhNhan.TabIndex = 7;
        Content.Controls.Add(btnCongBenhNhan);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AcceptButton = btnDangNhap;
        CancelButton = btnThoat;
        Text = "Đăng nhập | Quản lý người dùng";
        Name = "LoginForm";
        ResumeLayout(false);
    }
}

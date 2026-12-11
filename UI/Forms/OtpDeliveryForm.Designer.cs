// Dat vi tri, mau sac, nut bam va o nhap cho man hinh OtpDeliveryForm.
// Xu ly khi bam nut nam trong OtpDeliveryForm.cs; Dispose don tai nguyen khi dong cua so.
#nullable enable
namespace HospitalUsers.Forms;

partial class OtpDeliveryForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblTitle = null!;
    private Label lblSubtitle = null!;
    private Label lblEmail = null!;
    private TextBox txtEmail = null!;
    private Label lblHint = null!;
    private Button btnGuiMa = null!;
    private Button btnHuy = null!;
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
        // Tieu de va huong dan xac nhan email nhan ma OTP
        lblTitle = new Label();
        lblTitle.Name = "lblTitle";
        lblTitle.Location = new Point(48, 35);
        lblTitle.Size = new Size(710, 62);
        lblTitle.Font = new Font("Segoe UI", 28F, FontStyle.Regular);
        lblTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblTitle.Text = "Nơi nhận mã OTP";
        lblTitle.AutoSize = false;
        lblTitle.TabStop = false;
        Content.Controls.Add(lblTitle);
        lblSubtitle = new Label();
        lblSubtitle.Name = "lblSubtitle";
        lblSubtitle.Location = new Point(48, 112);
        lblSubtitle.Size = new Size(710, 70);
        lblSubtitle.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        lblSubtitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblSubtitle.Text = "Nhập email đã đăng ký của tài khoản.\nEmail này dùng để xác thực đăng nhập hoặc khôi phục mật khẩu.";
        lblSubtitle.AutoSize = false;
        lblSubtitle.TabStop = false;
        Content.Controls.Add(lblSubtitle);
        // Truong nhap dia chi email va ghi chu
        lblEmail = new Label();
        lblEmail.Name = "lblEmail";
        lblEmail.Location = new Point(80, 226);
        lblEmail.Size = new Size(646, 32);
        lblEmail.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        lblEmail.ForeColor = Color.FromArgb(21, 49, 89);
        lblEmail.Text = "Email bệnh viện / email nhận OTP *";
        lblEmail.AutoSize = false;
        lblEmail.TabStop = false;
        Content.Controls.Add(lblEmail);
        txtEmail = new TextBox();
        txtEmail.Name = "txtEmail";
        txtEmail.Location = new Point(80, 269);
        txtEmail.Size = new Size(646, 36);
        txtEmail.Font = new Font("Segoe UI", 13F, FontStyle.Regular);
        txtEmail.ForeColor = Color.FromArgb(21, 49, 89);
        txtEmail.Text = "";
        txtEmail.MaxLength = 100;
        txtEmail.TabIndex = 0;
        Content.Controls.Add(txtEmail);
        lblHint = new Label();
        lblHint.Name = "lblHint";
        lblHint.Location = new Point(80, 331);
        lblHint.Size = new Size(646, 70);
        lblHint.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblHint.ForeColor = Color.FromArgb(21, 49, 89);
        lblHint.Text = "Gmail được hỗ trợ trong bản thử nghiệm. Email phải khớp với hồ sơ tài khoản.";
        lblHint.AutoSize = false;
        lblHint.TabStop = false;
        Content.Controls.Add(lblHint);
        // Cum nut gui ma OTP, huy va nhan thong bao loi
        btnGuiMa = new Button();
        btnGuiMa.Name = "btnGuiMa";
        btnGuiMa.Location = new Point(80, 439);
        btnGuiMa.Size = new Size(445, 48);
        btnGuiMa.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        btnGuiMa.ForeColor = Color.FromArgb(21, 49, 89);
        btnGuiMa.Text = "Gửi mã OTP";
        btnGuiMa.FlatStyle = FlatStyle.Flat;
        btnGuiMa.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnGuiMa.BackColor = Color.White;
        btnGuiMa.Cursor = Cursors.Hand;
        btnGuiMa.BackColor = Color.FromArgb(0,108,239);
        btnGuiMa.ForeColor = Color.White;
        btnGuiMa.FlatAppearance.BorderSize = 0;
        btnGuiMa.TabIndex = 1;
        Content.Controls.Add(btnGuiMa);
        btnHuy = new Button();
        btnHuy.Name = "btnHuy";
        btnHuy.Location = new Point(545, 439);
        btnHuy.Size = new Size(181, 48);
        btnHuy.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        btnHuy.ForeColor = Color.FromArgb(21, 49, 89);
        btnHuy.Text = "Hủy";
        btnHuy.FlatStyle = FlatStyle.Flat;
        btnHuy.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnHuy.BackColor = Color.White;
        btnHuy.Cursor = Cursors.Hand;
        btnHuy.TabIndex = 2;
        btnHuy.DialogResult = DialogResult.Cancel;
        Content.Controls.Add(btnHuy);
        lblThongBao = new Label();
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Location = new Point(80, 525);
        lblThongBao.Size = new Size(646, 110);
        lblThongBao.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblThongBao.ForeColor = Color.FromArgb(21, 49, 89);
        lblThongBao.Text = "";
        lblThongBao.AutoSize = false;
        lblThongBao.TabStop = false;
        lblThongBao.ForeColor = Color.FromArgb(184,48,62);
        Content.Controls.Add(lblThongBao);
        AcceptButton = btnGuiMa;
        CancelButton = btnHuy;
        Name = "OtpDeliveryForm";
        Text = "Nơi nhận mã OTP | Quản lý người dùng";
        ResumeLayout(false);
    }
}

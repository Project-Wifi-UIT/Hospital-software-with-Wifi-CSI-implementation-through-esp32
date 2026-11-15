// Dat vi tri, mau sac, nut bam va o nhap cho man hinh OtpForm.
// Xu ly khi bam nut nam trong OtpForm.cs; Dispose don tai nguyen khi dong cua so.
#nullable enable
namespace HospitalUsers.Forms;

partial class OtpForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblTitle = null!;
    private Label lblSubtitle = null!;
    private Label lblOtp = null!;
    private TextBox txtOtp = null!;
    private Label lblCountdown = null!;
    private Button btnXacThuc = null!;
    private Button btnGuiLai = null!;
    private Button btnHuy = null!;
    private Label lblThongBao = null!;
    private System.Windows.Forms.Timer timerCountdown = null!;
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
        // Tieu de va huong dan nhap ma OTP 6 chu so
        lblTitle = new Label();
        lblTitle.Name = "lblTitle";
        lblTitle.Location = new Point(48, 35);
        lblTitle.Size = new Size(710, 62);
        lblTitle.Font = new Font("Segoe UI", 28F, FontStyle.Regular);
        lblTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblTitle.Text = "Xác thực OTP";
        lblTitle.AutoSize = false;
        lblTitle.TabStop = false;
        Content.Controls.Add(lblTitle);
        lblSubtitle = new Label();
        lblSubtitle.Name = "lblSubtitle";
        lblSubtitle.Location = new Point(48, 112);
        lblSubtitle.Size = new Size(710, 70);
        lblSubtitle.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        lblSubtitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblSubtitle.Text = "Nhập mã gồm 6 chữ số trong email.\nMã chỉ dùng một lần và không tự cấp quyền quản trị.";
        lblSubtitle.AutoSize = false;
        lblSubtitle.TabStop = false;
        Content.Controls.Add(lblSubtitle);
        // O nhap ma OTP va nhan dem nguoc hieu luc
        lblOtp = new Label();
        lblOtp.Name = "lblOtp";
        lblOtp.Location = new Point(80, 224);
        lblOtp.Size = new Size(646, 32);
        lblOtp.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        lblOtp.ForeColor = Color.FromArgb(21, 49, 89);
        lblOtp.Text = "Mã xác thực *";
        lblOtp.AutoSize = false;
        lblOtp.TabStop = false;
        Content.Controls.Add(lblOtp);
        txtOtp = new TextBox();
        txtOtp.Name = "txtOtp";
        txtOtp.Location = new Point(80, 269);
        txtOtp.Size = new Size(646, 44);
        txtOtp.Font = new Font("Segoe UI", 20F, FontStyle.Regular);
        txtOtp.ForeColor = Color.FromArgb(21, 49, 89);
        txtOtp.Text = "";
        txtOtp.MaxLength = 6;
        txtOtp.TabIndex = 0;
        txtOtp.UseSystemPasswordChar = true;
        Content.Controls.Add(txtOtp);
        lblCountdown = new Label();
        lblCountdown.Name = "lblCountdown";
        lblCountdown.Location = new Point(80, 337);
        lblCountdown.Size = new Size(646, 48);
        lblCountdown.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        lblCountdown.ForeColor = Color.FromArgb(21, 49, 89);
        lblCountdown.Text = "Mã có hiệu lực trong 5 phút • Tối đa 5 lần nhập.";
        lblCountdown.AutoSize = false;
        lblCountdown.TabStop = false;
        Content.Controls.Add(lblCountdown);
        // Cum nut xac thuc, gui lai ma, huy, timer dem nguoc va nhan thong bao
        btnXacThuc = new Button();
        btnXacThuc.Name = "btnXacThuc";
        btnXacThuc.Location = new Point(80, 405);
        btnXacThuc.Size = new Size(646, 48);
        btnXacThuc.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        btnXacThuc.ForeColor = Color.FromArgb(21, 49, 89);
        btnXacThuc.Text = "Xác thực";
        btnXacThuc.FlatStyle = FlatStyle.Flat;
        btnXacThuc.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnXacThuc.BackColor = Color.White;
        btnXacThuc.Cursor = Cursors.Hand;
        btnXacThuc.BackColor = Color.FromArgb(0,108,239);
        btnXacThuc.ForeColor = Color.White;
        btnXacThuc.FlatAppearance.BorderSize = 0;
        btnXacThuc.TabIndex = 1;
        Content.Controls.Add(btnXacThuc);
        btnGuiLai = new Button();
        btnGuiLai.Name = "btnGuiLai";
        btnGuiLai.Location = new Point(80, 477);
        btnGuiLai.Size = new Size(445, 44);
        btnGuiLai.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        btnGuiLai.ForeColor = Color.FromArgb(21, 49, 89);
        btnGuiLai.Text = "Gửi lại mã";
        btnGuiLai.FlatStyle = FlatStyle.Flat;
        btnGuiLai.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnGuiLai.BackColor = Color.White;
        btnGuiLai.Cursor = Cursors.Hand;
        btnGuiLai.TabIndex = 2;
        Content.Controls.Add(btnGuiLai);
        btnHuy = new Button();
        btnHuy.Name = "btnHuy";
        btnHuy.Location = new Point(545, 477);
        btnHuy.Size = new Size(181, 44);
        btnHuy.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        btnHuy.ForeColor = Color.FromArgb(21, 49, 89);
        btnHuy.Text = "Hủy";
        btnHuy.FlatStyle = FlatStyle.Flat;
        btnHuy.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnHuy.BackColor = Color.White;
        btnHuy.Cursor = Cursors.Hand;
        btnHuy.TabIndex = 3;
        btnHuy.DialogResult = DialogResult.Cancel;
        Content.Controls.Add(btnHuy);
        lblThongBao = new Label();
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Location = new Point(80, 565);
        lblThongBao.Size = new Size(646, 112);
        lblThongBao.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblThongBao.ForeColor = Color.FromArgb(21, 49, 89);
        lblThongBao.Text = "";
        lblThongBao.AutoSize = false;
        lblThongBao.TabStop = false;
        lblThongBao.ForeColor = Color.FromArgb(184,48,62);
        Content.Controls.Add(lblThongBao);
        timerCountdown = new System.Windows.Forms.Timer(components);
        timerCountdown.Interval = 1000;
        AcceptButton = btnXacThuc;
        CancelButton = btnHuy;
        Name = "OtpForm";
        Text = "Xác thực OTP | Quản lý người dùng";
        ResumeLayout(false);
    }
}

// Dat vi tri, mau sac, nut bam va o nhap cho man hinh AppForm.
// Xu ly khi bam nut nam trong AppForm.cs; Dispose don tai nguyen khi dong cua so.
#nullable enable
namespace HospitalUsers.Forms;

partial class AppForm
{
    private System.ComponentModel.IContainer? components;
    private Panel pnlSidebar = null!;
    protected Panel Content = null!;
    private Label lblBrandMark = null!;
    private Label lblBrand = null!;
    private Label lblTagline = null!;
    private Label lblFeature0 = null!;
    private Label lblFeatureDetail0 = null!;
    private Label lblFeature1 = null!;
    private Label lblFeatureDetail1 = null!;
    private Label lblFeature2 = null!;
    private Label lblFeatureDetail2 = null!;
    private Label lblProject = null!;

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
        // Khung sidebar ben trai va khung noi dung ben phai
        pnlSidebar = new Panel();
        pnlSidebar.Name = "pnlSidebar";
        pnlSidebar.Location = new Point(0, 0);
        pnlSidebar.Size = new Size(310, 800);
        pnlSidebar.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        pnlSidebar.ForeColor = Color.FromArgb(21, 49, 89);
        pnlSidebar.Dock = DockStyle.Left;
        pnlSidebar.BackColor = Color.FromArgb(234, 244, 255);
        Content = new Panel();
        Content.Name = "Content";
        Content.Location = new Point(340, 24);
        Content.Size = new Size(806, 752);
        Content.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        Content.ForeColor = Color.FromArgb(21, 49, 89);
        Content.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Content.BackColor = Color.White;
        Content.AutoScroll = true;
        Content.TabIndex = 0;
        // Tieu de thuong hieu, khau hieu va 3 muc gioi thieu tinh nang
        lblBrandMark = new Label();
        lblBrandMark.Name = "lblBrandMark";
        lblBrandMark.Location = new Point(30, 42);
        lblBrandMark.Size = new Size(80, 75);
        lblBrandMark.Font = new Font("Segoe UI", 46F, FontStyle.Bold);
        lblBrandMark.ForeColor = Color.FromArgb(0, 112, 238);
        lblBrandMark.Text = "✚";
        lblBrandMark.AutoSize = false;
        lblBrandMark.TabStop = false;
        pnlSidebar.Controls.Add(lblBrandMark);
        lblBrand = new Label();
        lblBrand.Name = "lblBrand";
        lblBrand.Location = new Point(30, 126);
        lblBrand.Size = new Size(260, 75);
        lblBrand.Font = new Font("Segoe UI", 16F, FontStyle.Bold);
        lblBrand.ForeColor = Color.FromArgb(21, 49, 89);
        lblBrand.Text = "HỆ THỐNG QUẢN LÝ\nBỆNH VIỆN";
        lblBrand.AutoSize = false;
        lblBrand.TabStop = false;
        pnlSidebar.Controls.Add(lblBrand);
        lblTagline = new Label();
        lblTagline.Name = "lblTagline";
        lblTagline.Location = new Point(30, 217);
        lblTagline.Size = new Size(255, 95);
        lblTagline.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        lblTagline.ForeColor = Color.FromArgb(86, 112, 145);
        lblTagline.Text = "Kết nối con người.\nNâng cao chất lượng chăm sóc.\nVì một cộng đồng khỏe mạnh hơn.";
        lblTagline.AutoSize = false;
        lblTagline.TabStop = false;
        pnlSidebar.Controls.Add(lblTagline);
        lblFeature0 = new Label();
        lblFeature0.Name = "lblFeature0";
        lblFeature0.Location = new Point(30, 340);
        lblFeature0.Size = new Size(260, 30);
        lblFeature0.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
        lblFeature0.ForeColor = Color.FromArgb(21, 49, 89);
        lblFeature0.Text = "01   Quản lý toàn diện";
        lblFeature0.AutoSize = false;
        lblFeature0.TabStop = false;
        pnlSidebar.Controls.Add(lblFeature0);
        lblFeatureDetail0 = new Label();
        lblFeatureDetail0.Name = "lblFeatureDetail0";
        lblFeatureDetail0.Location = new Point(30, 374);
        lblFeatureDetail0.Size = new Size(260, 56);
        lblFeatureDetail0.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblFeatureDetail0.ForeColor = Color.FromArgb(86, 112, 145);
        lblFeatureDetail0.Text = "Hồ sơ nhân viên, khoa phòng\nvà vai trò công tác.";
        lblFeatureDetail0.AutoSize = false;
        lblFeatureDetail0.TabStop = false;
        pnlSidebar.Controls.Add(lblFeatureDetail0);
        lblFeature1 = new Label();
        lblFeature1.Name = "lblFeature1";
        lblFeature1.Location = new Point(30, 452);
        lblFeature1.Size = new Size(260, 30);
        lblFeature1.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
        lblFeature1.ForeColor = Color.FromArgb(21, 49, 89);
        lblFeature1.Text = "02   An toàn thông tin";
        lblFeature1.AutoSize = false;
        lblFeature1.TabStop = false;
        pnlSidebar.Controls.Add(lblFeature1);
        lblFeatureDetail1 = new Label();
        lblFeatureDetail1.Name = "lblFeatureDetail1";
        lblFeatureDetail1.Location = new Point(30, 486);
        lblFeatureDetail1.Size = new Size(260, 56);
        lblFeatureDetail1.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblFeatureDetail1.ForeColor = Color.FromArgb(86, 112, 145);
        lblFeatureDetail1.Text = "Bảo vệ tài khoản bằng mật khẩu\nđược băm riêng với salt.";
        lblFeatureDetail1.AutoSize = false;
        lblFeatureDetail1.TabStop = false;
        pnlSidebar.Controls.Add(lblFeatureDetail1);
        lblFeature2 = new Label();
        lblFeature2.Name = "lblFeature2";
        lblFeature2.Location = new Point(30, 564);
        lblFeature2.Size = new Size(260, 30);
        lblFeature2.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
        lblFeature2.ForeColor = Color.FromArgb(21, 49, 89);
        lblFeature2.Text = "03   Kết nối và chăm sóc";
        lblFeature2.AutoSize = false;
        lblFeature2.TabStop = false;
        pnlSidebar.Controls.Add(lblFeature2);
        lblFeatureDetail2 = new Label();
        lblFeatureDetail2.Name = "lblFeatureDetail2";
        lblFeatureDetail2.Location = new Point(30, 598);
        lblFeatureDetail2.Size = new Size(260, 56);
        lblFeatureDetail2.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblFeatureDetail2.ForeColor = Color.FromArgb(86, 112, 145);
        lblFeatureDetail2.Text = "Đồng hành cùng nhân viên y tế\ntrong từng ca trực.";
        lblFeatureDetail2.AutoSize = false;
        lblFeatureDetail2.TabStop = false;
        pnlSidebar.Controls.Add(lblFeatureDetail2);
        // Thong tin nhom phat trien va thiet lap chung cho form co so
        lblProject = new Label();
        lblProject.Name = "lblProject";
        lblProject.Location = new Point(30, 720);
        lblProject.Size = new Size(260, 60);
        lblProject.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        lblProject.ForeColor = Color.FromArgb(86, 112, 145);
        lblProject.Text = "NHÓM 1  •  LẬP TRÌNH MẠNG\nBài tập 2.2 — Quản lý người dùng";
        lblProject.AutoSize = false;
        lblProject.TabStop = false;
        pnlSidebar.Controls.Add(lblProject);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1170, 800);
        Font = new Font("Segoe UI", 10F);
        BackColor = Color.FromArgb(245, 249, 255);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        Controls.Add(Content);
        Controls.Add(pnlSidebar);
        Text = "Hệ thống quản lý bệnh viện | Quản lý người dùng";
        Name = "AppForm";
        ResumeLayout(false);
    }
}

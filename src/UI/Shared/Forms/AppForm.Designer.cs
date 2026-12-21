// Dat vi tri, mau sac, nut bam va o nhap cho man hinh AppForm.
// Xu ly bo cuc va ve vector nam trong AppForm.cs; Dispose don tai nguyen khi dong cua so.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class AppForm
{
    private System.ComponentModel.IContainer? components;
    protected Panel pnlSidebar = null!;
    private Panel pnlStage = null!;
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

        // Sidebar ben trai nen xanh dam y te #0F2942
        pnlSidebar = new Panel();
        pnlSidebar.Name = "pnlSidebar";
        pnlSidebar.Location = new Point(0, 0);
        pnlSidebar.Size = new Size(296, 824);
        pnlSidebar.Font = UiTheme.Body;
        pnlSidebar.ForeColor = UiTheme.SidebarText;
        pnlSidebar.Dock = DockStyle.Left;
        pnlSidebar.BackColor = UiTheme.SidebarBg;
        pnlSidebar.AutoScroll = true;

        // San khau ben phai nen xam xanh diu #F4F7FA
        pnlStage = new Panel();
        pnlStage.Name = "pnlStage";
        pnlStage.Dock = DockStyle.Fill;
        pnlStage.BackColor = UiTheme.CanvasBg;

        Content = new Panel();
        Content.Name = "Content";
        Content.Location = new Point(24, 24);
        Content.Size = new Size(806, 772);
        Content.Font = UiTheme.Body;
        Content.ForeColor = UiTheme.TextPrimary;
        Content.BackColor = UiTheme.CardBg;
        Content.AutoScroll = true;
        Content.TabIndex = 0;
        pnlStage.Controls.Add(Content);

        // Anchor an (logo duoc ve vector GDI+ bang HospitalIcons.HospitalCross trong AppForm.cs)
        lblBrandMark = new Label();
        lblBrandMark.Name = "lblBrandMark";
        lblBrandMark.Location = new Point(28, 32);
        lblBrandMark.Size = new Size(44, 44);
        lblBrandMark.Visible = false;
        lblBrandMark.TabStop = false;
        pnlSidebar.Controls.Add(lblBrandMark);

        lblBrand = new Label();
        lblBrand.Name = "lblBrand";
        lblBrand.Location = new Point(28, 96);
        lblBrand.Size = new Size(240, 62);
        lblBrand.Font = new Font("Segoe UI", 14.5F, FontStyle.Bold, GraphicsUnit.Point);
        lblBrand.ForeColor = Color.White;
        lblBrand.BackColor = Color.Transparent;
        lblBrand.Text = "HỆ THỐNG QUẢN LÝ\nBỆNH VIỆN";
        lblBrand.AutoSize = false;
        lblBrand.TabStop = false;
        pnlSidebar.Controls.Add(lblBrand);

        lblTagline = new Label();
        lblTagline.Name = "lblTagline";
        lblTagline.Location = new Point(28, 178);
        lblTagline.Size = new Size(240, 74);
        lblTagline.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
        lblTagline.ForeColor = Color.FromArgb(0xCB, 0xD5, 0xE1);
        lblTagline.BackColor = Color.Transparent;
        lblTagline.Text = "Kết nối nhân sự y tế.\nNâng cao chất lượng chăm sóc.\nAn toàn và minh bạch dữ liệu.";
        lblTagline.AutoSize = false;
        lblTagline.TabStop = false;
        pnlSidebar.Controls.Add(lblTagline);

        lblFeature0 = new Label();
        lblFeature0.Name = "lblFeature0";
        lblFeature0.Location = new Point(72, 286);
        lblFeature0.Size = new Size(196, 24);
        lblFeature0.Font = UiTheme.LabelBold;
        lblFeature0.ForeColor = Color.White;
        lblFeature0.BackColor = Color.Transparent;
        lblFeature0.Text = "Quản lý toàn diện";
        lblFeature0.AutoSize = false;
        lblFeature0.TabStop = false;
        pnlSidebar.Controls.Add(lblFeature0);

        lblFeatureDetail0 = new Label();
        lblFeatureDetail0.Name = "lblFeatureDetail0";
        lblFeatureDetail0.Location = new Point(72, 312);
        lblFeatureDetail0.Size = new Size(196, 40);
        lblFeatureDetail0.Font = UiTheme.Caption;
        lblFeatureDetail0.ForeColor = Color.FromArgb(0x94, 0xA3, 0xB8);
        lblFeatureDetail0.BackColor = Color.Transparent;
        lblFeatureDetail0.Text = "Hồ sơ nhân viên, khoa phòng\nvà phân quyền theo vai trò.";
        lblFeatureDetail0.AutoSize = false;
        lblFeatureDetail0.TabStop = false;
        pnlSidebar.Controls.Add(lblFeatureDetail0);

        lblFeature1 = new Label();
        lblFeature1.Name = "lblFeature1";
        lblFeature1.Location = new Point(72, 380);
        lblFeature1.Size = new Size(196, 24);
        lblFeature1.Font = UiTheme.LabelBold;
        lblFeature1.ForeColor = Color.White;
        lblFeature1.BackColor = Color.Transparent;
        lblFeature1.Text = "An toàn thông tin";
        lblFeature1.AutoSize = false;
        lblFeature1.TabStop = false;
        pnlSidebar.Controls.Add(lblFeature1);

        lblFeatureDetail1 = new Label();
        lblFeatureDetail1.Name = "lblFeatureDetail1";
        lblFeatureDetail1.Location = new Point(72, 406);
        lblFeatureDetail1.Size = new Size(196, 40);
        lblFeatureDetail1.Font = UiTheme.Caption;
        lblFeatureDetail1.ForeColor = Color.FromArgb(0x94, 0xA3, 0xB8);
        lblFeatureDetail1.BackColor = Color.Transparent;
        lblFeatureDetail1.Text = "Xác thực đa lớp & bảo vệ phiên\nđăng nhập chuẩn bệnh viện.";
        lblFeatureDetail1.AutoSize = false;
        lblFeatureDetail1.TabStop = false;
        pnlSidebar.Controls.Add(lblFeatureDetail1);

        lblFeature2 = new Label();
        lblFeature2.Name = "lblFeature2";
        lblFeature2.Location = new Point(72, 474);
        lblFeature2.Size = new Size(196, 24);
        lblFeature2.Font = UiTheme.LabelBold;
        lblFeature2.ForeColor = Color.White;
        lblFeature2.BackColor = Color.Transparent;
        lblFeature2.Text = "Giám sát WiFi CSI";
        lblFeature2.AutoSize = false;
        lblFeature2.TabStop = false;
        pnlSidebar.Controls.Add(lblFeature2);

        lblFeatureDetail2 = new Label();
        lblFeatureDetail2.Name = "lblFeatureDetail2";
        lblFeatureDetail2.Location = new Point(72, 500);
        lblFeatureDetail2.Size = new Size(196, 40);
        lblFeatureDetail2.Font = UiTheme.Caption;
        lblFeatureDetail2.ForeColor = Color.FromArgb(0x94, 0xA3, 0xB8);
        lblFeatureDetail2.BackColor = Color.Transparent;
        lblFeatureDetail2.Text = "Theo dõi cảnh báo phòng bệnh\nvà hỗ trợ ca trực kịp thời.";
        lblFeatureDetail2.AutoSize = false;
        lblFeatureDetail2.TabStop = false;
        pnlSidebar.Controls.Add(lblFeatureDetail2);

        // Thong tin nhom phat trien o chan sidebar
        lblProject = new Label();
        lblProject.Name = "lblProject";
        lblProject.Location = new Point(28, 744);
        lblProject.Size = new Size(240, 48);
        lblProject.Font = UiTheme.Caption;
        lblProject.ForeColor = Color.FromArgb(0x94, 0xA3, 0xB8);
        lblProject.BackColor = Color.Transparent;
        lblProject.Text = "NHÓM 1  •  LẬP TRÌNH MẠNG\nHệ thống Quản lý & WiFi CSI";
        lblProject.AutoSize = false;
        lblProject.TabStop = false;
        pnlSidebar.Controls.Add(lblProject);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1180, 824);
        Font = UiTheme.Body;
        BackColor = UiTheme.CanvasBg;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = true;
        Controls.Add(pnlStage);
        Controls.Add(pnlSidebar);
        Text = "Hệ thống quản lý bệnh viện | Quản lý người dùng";
        Name = "AppForm";
        ResumeLayout(false);
    }
}

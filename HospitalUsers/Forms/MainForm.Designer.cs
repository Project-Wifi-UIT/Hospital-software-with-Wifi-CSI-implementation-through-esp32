// Thiet ke giao dien bang dieu khien ho so nhan vien va nut thao tac theo vai tro
namespace HospitalUsers.Forms;

partial class MainForm
{
    private System.ComponentModel.IContainer components = null;
    private Panel pnlHeader = null!;
    private Panel pnlHeaderDivider = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblGreeting = null!;
    private Button btnTaiLai = null!;
    private Label lblReloadStatus = null!;
    private Panel pnlBody = null!;
    private Panel pnlProfileCard = null!;
    private TableLayoutPanel tblProfile = null!;
    private Label lblField0 = null!, lblField1 = null!, lblField2 = null!, lblField3 = null!, lblField4 = null!, lblField5 = null!, lblField6 = null!, lblField7 = null!;
    private Label lblValue0 = null!, lblValue1 = null!, lblValue2 = null!, lblValue3 = null!, lblValue4 = null!, lblValue5 = null!, lblValue6 = null!, lblValue7 = null!;
    private Panel pnlBottom = null!;
    private Panel pnlAccessBanner = null!;
    private Label lblAccessNotice = null!;
    private Button btnDangXuat = null!;
    private Button btnQuanTri = null!;
    private Button btnGuiQuanSat = null!;

    // Giai phong tai nguyen control khi dong form
    protected override void Dispose(bool disposing)
    {
        if (disposing && components != null) components.Dispose();
        base.Dispose(disposing);
    }

    // Khoi tao bo cuc co gian theo DPI va vung lam viec cho trang ho so
    private void InitializeComponent()
    {
        pnlHeader = new Panel();
        pnlHeaderDivider = new Panel();
        lblPageTitle = new Label();
        lblPageSubtitle = new Label();
        lblGreeting = new Label();
        btnTaiLai = new Button();
        lblReloadStatus = new Label();
        pnlBody = new Panel();
        pnlProfileCard = new Panel();
        tblProfile = new TableLayoutPanel();
        lblField0 = new Label();
        lblField1 = new Label();
        lblField2 = new Label();
        lblField3 = new Label();
        lblField4 = new Label();
        lblField5 = new Label();
        lblField6 = new Label();
        lblField7 = new Label();
        lblValue0 = new Label();
        lblValue1 = new Label();
        lblValue2 = new Label();
        lblValue3 = new Label();
        lblValue4 = new Label();
        lblValue5 = new Label();
        lblValue6 = new Label();
        lblValue7 = new Label();
        pnlBottom = new Panel();
        pnlAccessBanner = new Panel();
        lblAccessNotice = new Label();
        btnDangXuat = new Button();
        btnQuanTri = new Button();
        btnGuiQuanSat = new Button();

        Content.SuspendLayout();
        pnlHeader.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlProfileCard.SuspendLayout();
        tblProfile.SuspendLayout();
        pnlBottom.SuspendLayout();
        pnlAccessBanner.SuspendLayout();
        SuspendLayout();

        // Phan dau trang chua tieu de, loi chao va nut tai lai trang thai duyet
        pnlHeader.BackColor = Color.White;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Location = new Point(0, 0);
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 162);

        lblPageTitle.AutoSize = true;
        lblPageTitle.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblPageTitle.ForeColor = Color.FromArgb(14, 98, 214);
        lblPageTitle.Location = new Point(44, 28);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(216, 21);
        lblPageTitle.Text = "HỒ SƠ NHÂN VIÊN BỆNH VIỆN";

        btnTaiLai.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnTaiLai.BackColor = Color.FromArgb(241, 246, 255);
        btnTaiLai.Cursor = Cursors.Hand;
        btnTaiLai.FlatAppearance.BorderColor = Color.FromArgb(176, 204, 244);
        btnTaiLai.FlatAppearance.MouseOverBackColor = Color.FromArgb(228, 238, 253);
        btnTaiLai.FlatStyle = FlatStyle.Flat;
        btnTaiLai.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnTaiLai.ForeColor = Color.FromArgb(14, 98, 214);
        btnTaiLai.Location = new Point(608, 24);
        btnTaiLai.Name = "btnTaiLai";
        btnTaiLai.Size = new Size(188, 38);
        btnTaiLai.TabIndex = 10;
        btnTaiLai.TabStop = false; // Giu nguyen thu tu Tab cua btnDangXuat trong UiWorkflowTest
        btnTaiLai.Text = "Tải lại trạng thái";
        btnTaiLai.UseVisualStyleBackColor = false;

        lblGreeting.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblGreeting.AutoEllipsis = true;
        lblGreeting.Font = new Font("Segoe UI", 20F, FontStyle.Bold);
        lblGreeting.ForeColor = Color.FromArgb(19, 41, 75);
        lblGreeting.Location = new Point(44, 56);
        lblGreeting.Name = "lblGreeting";
        lblGreeting.Size = new Size(432, 46);
        lblGreeting.Text = "Xin chào";

        lblReloadStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        lblReloadStatus.AutoEllipsis = true;
        lblReloadStatus.Font = new Font("Segoe UI", 8.75F);
        lblReloadStatus.ForeColor = Color.FromArgb(88, 102, 122);
        lblReloadStatus.Location = new Point(484, 68);
        lblReloadStatus.Name = "lblReloadStatus";
        lblReloadStatus.Size = new Size(312, 38);
        lblReloadStatus.Text = "Nhấn tải lại để xem trạng thái duyệt mới nhất.";
        lblReloadStatus.TextAlign = ContentAlignment.TopRight;

        lblPageSubtitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = new Font("Segoe UI", 10F);
        lblPageSubtitle.ForeColor = Color.FromArgb(88, 102, 122);
        lblPageSubtitle.Location = new Point(44, 108);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(752, 28);
        lblPageSubtitle.Text = "Thông tin tài khoản, vai trò công tác và trạng thái phê duyệt hiện tại.";

        pnlHeaderDivider.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        pnlHeaderDivider.BackColor = Color.FromArgb(224, 232, 243);
        pnlHeaderDivider.Location = new Point(44, 150);
        pnlHeaderDivider.Name = "pnlHeaderDivider";
        pnlHeaderDivider.Size = new Size(752, 1);

        pnlHeader.Controls.Add(lblPageTitle);
        pnlHeader.Controls.Add(btnTaiLai);
        pnlHeader.Controls.Add(lblGreeting);
        pnlHeader.Controls.Add(lblReloadStatus);
        pnlHeader.Controls.Add(lblPageSubtitle);
        pnlHeader.Controls.Add(pnlHeaderDivider);

        // Bang thong tin ho so tu co gian theo kich thuoc cua so
        tblProfile.ColumnCount = 2;
        tblProfile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
        tblProfile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64F));
        tblProfile.Dock = DockStyle.Fill;
        tblProfile.Location = new Point(22, 12);
        tblProfile.Name = "tblProfile";
        tblProfile.RowCount = 8;
        tblProfile.Size = new Size(708, 352);

        Label[] fieldLabels = [lblField0, lblField1, lblField2, lblField3, lblField4, lblField5, lblField6, lblField7];
        Label[] valueLabels = [lblValue0, lblValue1, lblValue2, lblValue3, lblValue4, lblValue5, lblValue6, lblValue7];
        string[] fieldTitles =
        [
            "Mã nhân viên",
            "Email",
            "Số điện thoại",
            "Khoa / Phòng ban",
            "Vai trò đăng ký",
            "Trạng thái tài khoản",
            "Ngày tạo tài khoản",
            "Đăng nhập gần nhất"
        ];

        for (int i = 0; i < 8; i++)
        {
            tblProfile.RowStyles.Add(new RowStyle(SizeType.Percent, 12.5F));

            var fieldLabel = fieldLabels[i];
            fieldLabel.Dock = DockStyle.Fill;
            fieldLabel.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            fieldLabel.ForeColor = Color.FromArgb(88, 102, 122);
            fieldLabel.Margin = new Padding(0);
            fieldLabel.Name = "lblField" + i;
            fieldLabel.Text = fieldTitles[i];
            fieldLabel.TextAlign = ContentAlignment.MiddleLeft;

            var valueLabel = valueLabels[i];
            valueLabel.AutoEllipsis = true;
            valueLabel.Dock = DockStyle.Fill;
            valueLabel.Font = i == 5 ? new Font("Segoe UI", 10.5F, FontStyle.Bold) : new Font("Segoe UI", 10.5F);
            valueLabel.ForeColor = Color.FromArgb(19, 41, 75);
            valueLabel.Margin = new Padding(6, 0, 0, 0);
            valueLabel.Name = "lblValue" + i;
            valueLabel.Text = "-";
            valueLabel.TextAlign = ContentAlignment.MiddleLeft;

            tblProfile.Controls.Add(fieldLabel, 0, i);
            tblProfile.Controls.Add(valueLabel, 1, i);
        }

        // Ve duong ke ngan giua cac dong thong tin trong the ho so
        tblProfile.CellPaint += (_, e) =>
        {
            if (e.Row >= 7) return;
            using var pen = new Pen(Color.FromArgb(236, 241, 248));
            int y = e.CellBounds.Bottom - 1;
            e.Graphics.DrawLine(pen, e.CellBounds.Left, y, e.CellBounds.Right, y);
        };

        pnlProfileCard.BackColor = Color.FromArgb(249, 251, 255);
        pnlProfileCard.Dock = DockStyle.Top;
        pnlProfileCard.Location = new Point(44, 12);
        pnlProfileCard.Name = "pnlProfileCard";
        pnlProfileCard.Padding = new Padding(22, 12, 22, 12);
        pnlProfileCard.Size = new Size(752, 376);
        pnlProfileCard.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(222, 230, 242));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlProfileCard.Width - 1, pnlProfileCard.Height - 1);
        };
        pnlProfileCard.Controls.Add(tblProfile);

        pnlBody.AutoScroll = true;
        pnlBody.BackColor = Color.White;
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Location = new Point(0, 162);
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(44, 12, 44, 12);
        pnlBody.Size = new Size(840, 480);
        pnlBody.Controls.Add(pnlProfileCard);

        // Vung thong bao quyen va cac nut chuc nang o chan trang
        pnlAccessBanner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        pnlAccessBanner.BackColor = Color.FromArgb(242, 247, 255);
        pnlAccessBanner.Location = new Point(44, 8);
        pnlAccessBanner.Name = "pnlAccessBanner";
        pnlAccessBanner.Padding = new Padding(16, 10, 16, 10);
        pnlAccessBanner.Size = new Size(752, 66);
        pnlAccessBanner.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(207, 224, 248));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlAccessBanner.Width - 1, pnlAccessBanner.Height - 1);
        };

        lblAccessNotice.AutoEllipsis = true;
        lblAccessNotice.Dock = DockStyle.Fill;
        lblAccessNotice.Font = new Font("Segoe UI", 9.75F);
        lblAccessNotice.ForeColor = Color.FromArgb(46, 68, 98);
        lblAccessNotice.Location = new Point(16, 10);
        lblAccessNotice.Name = "lblAccessNotice";
        lblAccessNotice.Size = new Size(720, 46);
        lblAccessNotice.TextAlign = ContentAlignment.MiddleLeft;
        pnlAccessBanner.Controls.Add(lblAccessNotice);

        btnDangXuat.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        btnDangXuat.BackColor = Color.White;
        btnDangXuat.Cursor = Cursors.Hand;
        btnDangXuat.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 230);
        btnDangXuat.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 253);
        btnDangXuat.FlatStyle = FlatStyle.Flat;
        btnDangXuat.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDangXuat.ForeColor = Color.FromArgb(60, 74, 94);
        btnDangXuat.Location = new Point(44, 92);
        btnDangXuat.Name = "btnDangXuat";
        btnDangXuat.Size = new Size(148, 44);
        btnDangXuat.TabIndex = 0;
        btnDangXuat.Text = "Đăng xuất";
        btnDangXuat.UseVisualStyleBackColor = false;

        btnQuanTri.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        btnQuanTri.BackColor = Color.FromArgb(14, 98, 214);
        btnQuanTri.Cursor = Cursors.Hand;
        btnQuanTri.FlatAppearance.BorderSize = 0;
        btnQuanTri.FlatAppearance.MouseOverBackColor = Color.FromArgb(10, 82, 184);
        btnQuanTri.FlatStyle = FlatStyle.Flat;
        btnQuanTri.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnQuanTri.ForeColor = Color.White;
        btnQuanTri.Location = new Point(208, 92);
        btnQuanTri.Name = "btnQuanTri";
        btnQuanTri.Size = new Size(196, 44);
        btnQuanTri.TabIndex = 1;
        btnQuanTri.Text = "Quản trị yêu cầu";
        btnQuanTri.UseVisualStyleBackColor = false;
        btnQuanTri.Visible = false;

        btnGuiQuanSat.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        btnGuiQuanSat.BackColor = Color.FromArgb(14, 98, 214);
        btnGuiQuanSat.Cursor = Cursors.Hand;
        btnGuiQuanSat.FlatAppearance.BorderSize = 0;
        btnGuiQuanSat.FlatAppearance.MouseOverBackColor = Color.FromArgb(10, 82, 184);
        btnGuiQuanSat.FlatStyle = FlatStyle.Flat;
        btnGuiQuanSat.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnGuiQuanSat.ForeColor = Color.White;
        btnGuiQuanSat.Location = new Point(508, 92);
        btnGuiQuanSat.Name = "btnGuiQuanSat";
        btnGuiQuanSat.Size = new Size(288, 44);
        btnGuiQuanSat.TabIndex = 2;
        btnGuiQuanSat.Text = "Gửi quan sát bệnh nhân (FHIR)";
        btnGuiQuanSat.UseVisualStyleBackColor = false;
        btnGuiQuanSat.Visible = false;

        pnlBottom.BackColor = Color.White;
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Location = new Point(0, 642);
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 158);
        pnlBottom.Controls.Add(pnlAccessBanner);
        pnlBottom.Controls.Add(btnDangXuat);
        pnlBottom.Controls.Add(btnQuanTri);
        pnlBottom.Controls.Add(btnGuiQuanSat);

        // Thu tu Add: Fill truoc, sau do Bottom va Top de bo cuc dock khong de len nhau
        Content.Controls.Add(pnlBody);
        Content.Controls.Add(pnlBottom);
        Content.Controls.Add(pnlHeader);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Name = "MainForm";
        Text = "Bảng điều khiển | Quản lý người dùng";

        pnlAccessBanner.ResumeLayout(false);
        pnlBottom.ResumeLayout(false);
        tblProfile.ResumeLayout(false);
        pnlProfileCard.ResumeLayout(false);
        pnlBody.ResumeLayout(false);
        pnlHeader.ResumeLayout(false);
        pnlHeader.PerformLayout();
        Content.ResumeLayout(false);
        ResumeLayout(false);
    }
}

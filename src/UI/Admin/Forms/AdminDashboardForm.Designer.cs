// Thiet ke giao dien AdminDashboardForm theo Design System HospitalUsers.UI.
// Bao toan toan bo ten control va rang buoc layout cua UiWorkflowTest.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class AdminDashboardForm
{
    private System.ComponentModel.IContainer? components;
    private Panel pnlHeader = null!;
    private Label lblKicker = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private HospitalButton btnDangXuat = null!;
    private HospitalCardPanel pnlAdminInfoCard = null!;
    private TableLayoutPanel tblAdminInfo = null!;
    private Panel pnlInfoName = null!;
    private Label lblAdminNameCaption = null!;
    private Label lblAdminNameValue = null!;
    private Panel pnlInfoStaffId = null!;
    private Label lblAdminStaffIdCaption = null!;
    private Label lblAdminStaffIdValue = null!;
    private Panel pnlInfoPhone = null!;
    private Label lblAdminPhoneCaption = null!;
    private Label lblAdminPhoneValue = null!;
    private TableLayoutPanel tblLogFilters = null!;
    private ComboBox cboNguonLog = null!;
    private HospitalTextBox boxTimKiemLog = null!;
    private TextBox txtTimKiemLog = null!;
    private ComboBox cboLocMucDo = null!;
    private ComboBox cboLocTrangThai = null!;
    private HospitalButton btnLamMoiLog = null!;
    private Panel pnlBody = null!;
    private Label lblLogSummary = null!;
    private DataGridView grdLogs = null!;
    private DataGridViewTextBoxColumn colLogId = null!;
    private DataGridViewTextBoxColumn colTimestamp = null!;
    private DataGridViewTextBoxColumn colActor = null!;
    private DataGridViewTextBoxColumn colAction = null!;
    private DataGridViewTextBoxColumn colSeverity = null!;
    private DataGridViewTextBoxColumn colStatus = null!;
    private Panel pnlBottom = null!;
    private FlowLayoutPanel flpActions = null!;
    private HospitalButton btnKiemTraLog = null!;
    private HospitalButton btnDuyetTaiKhoan = null!;
    private HospitalButton btnQuanLyTaiKhoan = null!;
    private Label lblThongBao = null!;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            boldRowFont.Dispose();
            components?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        pnlHeader = new Panel();
        lblKicker = new Label();
        lblPageTitle = new Label();
        btnDangXuat = new HospitalButton();
        lblPageSubtitle = new Label();
        pnlAdminInfoCard = new HospitalCardPanel();
        tblAdminInfo = new TableLayoutPanel();
        pnlInfoName = new Panel();
        lblAdminNameCaption = new Label();
        lblAdminNameValue = new Label();
        pnlInfoStaffId = new Panel();
        lblAdminStaffIdCaption = new Label();
        lblAdminStaffIdValue = new Label();
        pnlInfoPhone = new Panel();
        lblAdminPhoneCaption = new Label();
        lblAdminPhoneValue = new Label();
        tblLogFilters = new TableLayoutPanel();
        cboNguonLog = new ComboBox();
        boxTimKiemLog = new HospitalTextBox();
        cboLocMucDo = new ComboBox();
        cboLocTrangThai = new ComboBox();
        btnLamMoiLog = new HospitalButton();
        pnlBody = new Panel();
        lblLogSummary = new Label();
        grdLogs = new DataGridView();
        colLogId = new DataGridViewTextBoxColumn();
        colTimestamp = new DataGridViewTextBoxColumn();
        colActor = new DataGridViewTextBoxColumn();
        colAction = new DataGridViewTextBoxColumn();
        colSeverity = new DataGridViewTextBoxColumn();
        colStatus = new DataGridViewTextBoxColumn();
        pnlBottom = new Panel();
        flpActions = new FlowLayoutPanel();
        btnKiemTraLog = new HospitalButton();
        btnDuyetTaiKhoan = new HospitalButton();
        btnQuanLyTaiKhoan = new HospitalButton();
        lblThongBao = new Label();

        Content.SuspendLayout();
        pnlHeader.SuspendLayout();
        pnlAdminInfoCard.SuspendLayout();
        tblAdminInfo.SuspendLayout();
        pnlInfoName.SuspendLayout();
        pnlInfoStaffId.SuspendLayout();
        pnlInfoPhone.SuspendLayout();
        tblLogFilters.SuspendLayout();
        pnlBody.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)grdLogs).BeginInit();
        pnlBottom.SuspendLayout();
        flpActions.SuspendLayout();
        SuspendLayout();

        Content.BackColor = UiTheme.CanvasBg;

        // Phan dau trang: tieu de, nut Dang xuat, khoi thong tin Admin va thanh tim kiem/loc log.
        pnlHeader.BackColor = UiTheme.CardBg;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 224);
        pnlHeader.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 0, pnlHeader.Height - 1, pnlHeader.Width, pnlHeader.Height - 1);
        };

        lblKicker.AutoSize = true;
        lblKicker.Font = new Font("Segoe UI", 8.75F, FontStyle.Bold, GraphicsUnit.Point);
        lblKicker.ForeColor = UiTheme.TealAccent;
        lblKicker.BackColor = Color.Transparent;
        lblKicker.Location = new Point(36, 14);
        lblKicker.Name = "lblKicker";
        lblKicker.TabStop = false;
        lblKicker.Text = "TRUNG TÂM ĐIỀU HÀNH QUẢN TRỊ";

        lblPageTitle.AutoEllipsis = true;
        lblPageTitle.Font = UiTheme.PageTitle;
        lblPageTitle.ForeColor = UiTheme.TextPrimary;
        lblPageTitle.BackColor = Color.Transparent;
        lblPageTitle.Location = new Point(36, 34);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(600, 40);
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "Bảng điều khiển Quản trị viên";

        btnDangXuat.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnDangXuat.Name = "btnDangXuat";
        btnDangXuat.Text = "Đăng xuất";
        btnDangXuat.Variant = HospitalButtonVariant.Secondary;
        btnDangXuat.IconKind = HospitalIconKind.LogOut;
        btnDangXuat.IconSize = 15;
        btnDangXuat.Location = new Point(664, 20);
        btnDangXuat.Size = new Size(140, 40);
        btnDangXuat.TabIndex = 8;

        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = UiTheme.Body;
        lblPageSubtitle.ForeColor = UiTheme.TextSecondary;
        lblPageSubtitle.BackColor = Color.Transparent;
        lblPageSubtitle.Location = new Point(36, 74);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(768, 22);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Trung tâm điều hành quản trị • Giám sát nhật ký hệ thống, phê duyệt nhân sự và quản lý tài khoản.";

        // Khoi Thong tin co ban Admin (HospitalCardPanel nen SurfaceSubtle).
        pnlAdminInfoCard.CornerRadius = 10;
        pnlAdminInfoCard.CardBackColor = UiTheme.SurfaceSubtle;
        pnlAdminInfoCard.BorderColor = UiTheme.BorderSubtle;
        pnlAdminInfoCard.Location = new Point(36, 104);
        pnlAdminInfoCard.Name = "pnlAdminInfoCard";
        pnlAdminInfoCard.Padding = new Padding(16, 8, 16, 8);
        pnlAdminInfoCard.Size = new Size(768, 56);

        tblAdminInfo.ColumnCount = 3;
        tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
        tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        tblAdminInfo.Dock = DockStyle.Fill;
        tblAdminInfo.BackColor = Color.Transparent;
        tblAdminInfo.Name = "tblAdminInfo";
        tblAdminInfo.RowCount = 1;
        tblAdminInfo.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        pnlInfoName.BackColor = Color.Transparent;
        pnlInfoName.Dock = DockStyle.Fill;
        pnlInfoName.Name = "pnlInfoName";

        lblAdminNameCaption.Dock = DockStyle.Top;
        lblAdminNameCaption.Font = new Font("Segoe UI", 8.25F, FontStyle.Bold, GraphicsUnit.Point);
        lblAdminNameCaption.ForeColor = UiTheme.TextMuted;
        lblAdminNameCaption.Height = 18;
        lblAdminNameCaption.Name = "lblAdminNameCaption";
        lblAdminNameCaption.TabStop = false;
        lblAdminNameCaption.Text = "HỌ VÀ TÊN QUẢN TRỊ VIÊN";

        lblAdminNameValue.AutoEllipsis = true;
        lblAdminNameValue.Dock = DockStyle.Fill;
        lblAdminNameValue.Font = UiTheme.LabelBold;
        lblAdminNameValue.ForeColor = UiTheme.TextPrimary;
        lblAdminNameValue.Name = "lblAdminNameValue";
        lblAdminNameValue.TabStop = false;
        lblAdminNameValue.Text = "-";
        lblAdminNameValue.TextAlign = ContentAlignment.MiddleLeft;

        pnlInfoName.Controls.Add(lblAdminNameValue);
        pnlInfoName.Controls.Add(lblAdminNameCaption);

        pnlInfoStaffId.BackColor = Color.Transparent;
        pnlInfoStaffId.Dock = DockStyle.Fill;
        pnlInfoStaffId.Name = "pnlInfoStaffId";

        lblAdminStaffIdCaption.Dock = DockStyle.Top;
        lblAdminStaffIdCaption.Font = new Font("Segoe UI", 8.25F, FontStyle.Bold, GraphicsUnit.Point);
        lblAdminStaffIdCaption.ForeColor = UiTheme.TextMuted;
        lblAdminStaffIdCaption.Height = 18;
        lblAdminStaffIdCaption.Name = "lblAdminStaffIdCaption";
        lblAdminStaffIdCaption.TabStop = false;
        lblAdminStaffIdCaption.Text = "MÃ SỐ (STAFF ID)";

        lblAdminStaffIdValue.AutoEllipsis = true;
        lblAdminStaffIdValue.Dock = DockStyle.Fill;
        lblAdminStaffIdValue.Font = UiTheme.LabelBold;
        lblAdminStaffIdValue.ForeColor = UiTheme.Primary;
        lblAdminStaffIdValue.Name = "lblAdminStaffIdValue";
        lblAdminStaffIdValue.TabStop = false;
        lblAdminStaffIdValue.Text = "-";
        lblAdminStaffIdValue.TextAlign = ContentAlignment.MiddleLeft;

        pnlInfoStaffId.Controls.Add(lblAdminStaffIdValue);
        pnlInfoStaffId.Controls.Add(lblAdminStaffIdCaption);

        pnlInfoPhone.BackColor = Color.Transparent;
        pnlInfoPhone.Dock = DockStyle.Fill;
        pnlInfoPhone.Name = "pnlInfoPhone";

        lblAdminPhoneCaption.Dock = DockStyle.Top;
        lblAdminPhoneCaption.Font = new Font("Segoe UI", 8.25F, FontStyle.Bold, GraphicsUnit.Point);
        lblAdminPhoneCaption.ForeColor = UiTheme.TextMuted;
        lblAdminPhoneCaption.Height = 18;
        lblAdminPhoneCaption.Name = "lblAdminPhoneCaption";
        lblAdminPhoneCaption.TabStop = false;
        lblAdminPhoneCaption.Text = "SỐ ĐIỆN THOẠI";

        lblAdminPhoneValue.AutoEllipsis = true;
        lblAdminPhoneValue.Dock = DockStyle.Fill;
        lblAdminPhoneValue.Font = UiTheme.LabelBold;
        lblAdminPhoneValue.ForeColor = UiTheme.TextPrimary;
        lblAdminPhoneValue.Name = "lblAdminPhoneValue";
        lblAdminPhoneValue.TabStop = false;
        lblAdminPhoneValue.Text = "-";
        lblAdminPhoneValue.TextAlign = ContentAlignment.MiddleLeft;

        pnlInfoPhone.Controls.Add(lblAdminPhoneValue);
        pnlInfoPhone.Controls.Add(lblAdminPhoneCaption);

        tblAdminInfo.Controls.Add(pnlInfoName, 0, 0);
        tblAdminInfo.Controls.Add(pnlInfoStaffId, 1, 0);
        tblAdminInfo.Controls.Add(pnlInfoPhone, 2, 0);
        pnlAdminInfoCard.Controls.Add(tblAdminInfo);

        // Thanh tim kiem va loc danh sach Log he thong (chua dung 5 direct child control cho UiWorkflowTest).
        tblLogFilters.BackColor = Color.Transparent;
        tblLogFilters.ColumnCount = 5;
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18F));
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16F));
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14F));
        tblLogFilters.Location = new Point(36, 170);
        tblLogFilters.Name = "tblLogFilters";
        tblLogFilters.RowCount = 1;
        tblLogFilters.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        tblLogFilters.Size = new Size(768, 42);

        boxTimKiemLog.IconKind = HospitalIconKind.Search;
        boxTimKiemLog.PlaceholderText = "Tìm nhật ký...";
        boxTimKiemLog.Height = 36;
        boxTimKiemLog.Margin = new Padding(0, 2, 8, 2);
        boxTimKiemLog.SetInnerName("txtTimKiemLog");
        txtTimKiemLog = boxTimKiemLog.InnerTextBox;
        txtTimKiemLog.TabIndex = 0;

        cboNguonLog.DropDownStyle = ComboBoxStyle.DropDownList;
        cboNguonLog.Items.AddRange(["Tất cả nhật ký", "Nhật ký tài khoản", "Nhật ký Trợ lý bệnh nhân"]);
        cboNguonLog.Name = "cboNguonLog";
        cboNguonLog.SelectedIndex = 0;
        cboNguonLog.TabIndex = 1;
        UiTheme.StyleComboBox(cboNguonLog);

        cboLocMucDo.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocMucDo.Items.AddRange(["Tất cả mức độ", "Thông tin", "Cảnh báo", "Nghiêm trọng"]);
        cboLocMucDo.Margin = new Padding(0, 2, 8, 2);
        cboLocMucDo.Name = "cboLocMucDo";
        cboLocMucDo.SelectedIndex = 0;
        cboLocMucDo.TabIndex = 2;
        UiTheme.StyleComboBox(cboLocMucDo);

        cboLocTrangThai.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocTrangThai.Items.AddRange(["Tất cả trạng thái", "Thành công", "Từ chối", "Thất bại"]);
        cboLocTrangThai.Margin = new Padding(0, 2, 8, 2);
        cboLocTrangThai.Name = "cboLocTrangThai";
        cboLocTrangThai.SelectedIndex = 0;
        cboLocTrangThai.TabIndex = 3;
        UiTheme.StyleComboBox(cboLocTrangThai);

        btnLamMoiLog.Name = "btnLamMoiLog";
        btnLamMoiLog.Text = "Làm mới";
        btnLamMoiLog.Variant = HospitalButtonVariant.Secondary;
        btnLamMoiLog.IconKind = HospitalIconKind.Refresh;
        btnLamMoiLog.IconSize = 15;
        btnLamMoiLog.Margin = new Padding(0, 2, 0, 2);
        btnLamMoiLog.TabIndex = 4;

        tblLogFilters.Controls.Add(boxTimKiemLog, 0, 0);
        tblLogFilters.Controls.Add(cboNguonLog, 1, 0);
        tblLogFilters.Controls.Add(cboLocMucDo, 2, 0);
        tblLogFilters.Controls.Add(cboLocTrangThai, 3, 0);
        tblLogFilters.Controls.Add(btnLamMoiLog, 4, 0);

        pnlHeader.Controls.Add(lblKicker);
        pnlHeader.Controls.Add(lblPageTitle);
        pnlHeader.Controls.Add(btnDangXuat);
        pnlHeader.Controls.Add(lblPageSubtitle);
        pnlHeader.Controls.Add(pnlAdminInfoCard);
        pnlHeader.Controls.Add(tblLogFilters);

        // Khu vuc than trang: chua truc tiep lblLogSummary va grdLogs (invariant cua UiWorkflowTest).
        lblLogSummary.AutoEllipsis = true;
        lblLogSummary.Dock = DockStyle.Top;
        lblLogSummary.Font = UiTheme.LabelBold;
        lblLogSummary.ForeColor = UiTheme.TextPrimary;
        lblLogSummary.BackColor = Color.Transparent;
        lblLogSummary.Height = 28;
        lblLogSummary.Name = "lblLogSummary";
        lblLogSummary.TabStop = false;
        lblLogSummary.Text = "Nhật ký hệ thống: Đang tải...";

        grdLogs.AllowUserToAddRows = false;
        grdLogs.AllowUserToDeleteRows = false;
        grdLogs.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdLogs.Dock = DockStyle.Fill;
        grdLogs.MultiSelect = false;
        grdLogs.Name = "grdLogs";
        grdLogs.ReadOnly = true;
        grdLogs.TabIndex = 4;

        colLogId.Name = "colLogId";
        colLogId.HeaderText = "Mã log";
        colLogId.FillWeight = 82;
        colTimestamp.Name = "colTimestamp";
        colTimestamp.HeaderText = "Thời gian";
        colTimestamp.FillWeight = 95;
        colActor.Name = "colActor";
        colActor.HeaderText = "Người thực hiện";
        colActor.FillWeight = 115;
        colAction.Name = "colAction";
        colAction.HeaderText = "Hành động";
        colAction.FillWeight = 135;
        colSeverity.Name = "colSeverity";
        colSeverity.HeaderText = "Mức độ";
        colSeverity.FillWeight = 76;
        colStatus.Name = "colStatus";
        colStatus.HeaderText = "Trạng thái";
        colStatus.FillWeight = 74;
        grdLogs.Columns.AddRange(colLogId, colTimestamp, colActor, colAction, colSeverity, colStatus);
        UiTheme.StyleDataGridView(grdLogs);

        pnlBody.BackColor = UiTheme.CardBg;
        pnlBody.Controls.Add(grdLogs);
        pnlBody.Controls.Add(lblLogSummary);
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(36, 10, 36, 10);

        // Chan trang: nut Kiem tra chi tiet log, Duyet tai khoan, Quan ly / Chan / Xoa tai khoan.
        pnlBottom.BackColor = UiTheme.CardBg;
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 96);
        pnlBottom.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 0, 0, pnlBottom.Width, 0);
        };

        flpActions.FlowDirection = FlowDirection.LeftToRight;
        flpActions.BackColor = Color.Transparent;
        flpActions.Location = new Point(36, 12);
        flpActions.Name = "flpActions";
        flpActions.Size = new Size(768, 46);
        flpActions.WrapContents = true;

        btnKiemTraLog.Name = "btnKiemTraLog";
        btnKiemTraLog.Text = "Kiểm tra";
        btnKiemTraLog.Variant = HospitalButtonVariant.Secondary;
        btnKiemTraLog.IconKind = HospitalIconKind.Search;
        btnKiemTraLog.IconSize = 15;
        btnKiemTraLog.Enabled = false;
        btnKiemTraLog.Margin = new Padding(0, 0, 12, 6);
        btnKiemTraLog.Size = new Size(164, 40);
        btnKiemTraLog.TabIndex = 5;

        btnDuyetTaiKhoan.Name = "btnDuyetTaiKhoan";
        btnDuyetTaiKhoan.Text = "Duyệt";
        btnDuyetTaiKhoan.Variant = HospitalButtonVariant.Primary;
        btnDuyetTaiKhoan.IconKind = HospitalIconKind.Check;
        btnDuyetTaiKhoan.IconSize = 15;
        btnDuyetTaiKhoan.Margin = new Padding(0, 0, 12, 6);
        btnDuyetTaiKhoan.Size = new Size(188, 40);
        btnDuyetTaiKhoan.TabIndex = 6;

        btnQuanLyTaiKhoan.Name = "btnQuanLyTaiKhoan";
        btnQuanLyTaiKhoan.Text = "Chặn / Xóa tài khoản";
        btnQuanLyTaiKhoan.Variant = HospitalButtonVariant.Secondary;
        btnQuanLyTaiKhoan.IconKind = HospitalIconKind.Users;
        btnQuanLyTaiKhoan.IconSize = 15;
        btnQuanLyTaiKhoan.Margin = new Padding(0, 0, 12, 6);
        btnQuanLyTaiKhoan.Size = new Size(236, 40);
        btnQuanLyTaiKhoan.TabIndex = 7;

        flpActions.Controls.Add(btnKiemTraLog);
        flpActions.Controls.Add(btnDuyetTaiKhoan);
        flpActions.Controls.Add(btnQuanLyTaiKhoan);

        lblThongBao.AutoEllipsis = true;
        lblThongBao.Font = UiTheme.Body;
        lblThongBao.ForeColor = UiTheme.SuccessText;
        lblThongBao.BackColor = Color.Transparent;
        lblThongBao.Location = new Point(36, 62);
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Size = new Size(768, 22);
        lblThongBao.TabStop = false;
        lblThongBao.Text = "";

        pnlBottom.Controls.Add(flpActions);
        pnlBottom.Controls.Add(lblThongBao);

        Content.Controls.Add(pnlBody);
        Content.Controls.Add(pnlBottom);
        Content.Controls.Add(pnlHeader);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AcceptButton = btnKiemTraLog;
        CancelButton = btnDangXuat;
        Name = "AdminDashboardForm";
        Text = "Bảng điều khiển Quản trị viên | Hệ thống quản lý bệnh viện";

        flpActions.ResumeLayout(false);
        pnlBottom.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)grdLogs).EndInit();
        pnlBody.ResumeLayout(false);
        tblLogFilters.ResumeLayout(false);
        tblLogFilters.PerformLayout();
        pnlInfoPhone.ResumeLayout(false);
        pnlInfoStaffId.ResumeLayout(false);
        pnlInfoName.ResumeLayout(false);
        tblAdminInfo.ResumeLayout(false);
        pnlAdminInfoCard.ResumeLayout(false);
        pnlHeader.ResumeLayout(false);
        pnlHeader.PerformLayout();
        Content.ResumeLayout(false);
        ResumeLayout(false);
    }
}

// Thiet ke giao dien AdminDashboardForm gom Khoi thong tin co ban Admin, Danh sach Log he thong, thanh tim kiem/loc va cac nut dieu huong.
// Dong bo bang mau xanh-trang, font Segoe UI va bo cuc tu dong co gian tren moi do phan giai.
#nullable enable
namespace HospitalUsers.Forms;

partial class AdminDashboardForm
{
    private System.ComponentModel.IContainer? components;
    private Panel pnlHeader = null!;
    private Label lblKicker = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Button btnDangXuat = null!;
    private Panel pnlAdminInfoCard = null!;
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
    private TextBox txtTimKiemLog = null!;
    private ComboBox cboLocMucDo = null!;
    private ComboBox cboLocTrangThai = null!;
    private Button btnLamMoiLog = null!;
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
    private Button btnKiemTraLog = null!;
    private Button btnDuyetTaiKhoan = null!;
    private Button btnQuanLyTaiKhoan = null!;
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
        btnDangXuat = new Button();
        lblPageSubtitle = new Label();
        pnlAdminInfoCard = new Panel();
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
        txtTimKiemLog = new TextBox();
        cboLocMucDo = new ComboBox();
        cboLocTrangThai = new ComboBox();
        btnLamMoiLog = new Button();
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
        btnKiemTraLog = new Button();
        btnDuyetTaiKhoan = new Button();
        btnQuanLyTaiKhoan = new Button();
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

        // Phan dau trang: tieu de, nut Dang xuat, khoi thong tin Admin va thanh tim kiem/loc log.
        pnlHeader.BackColor = Color.White;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 218);

        lblKicker.AutoSize = true;
        lblKicker.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblKicker.ForeColor = Color.FromArgb(14, 98, 214);
        lblKicker.Location = new Point(36, 14);
        lblKicker.Name = "lblKicker";
        lblKicker.TabStop = false;
        lblKicker.Text = "TRUNG TÂM ĐIỀU HÀNH QUẢN TRỊ";

        lblPageTitle.AutoEllipsis = true;
        lblPageTitle.Font = new Font("Segoe UI", 20F, FontStyle.Bold);
        lblPageTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblPageTitle.Location = new Point(36, 34);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(600, 40);
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "Bảng điều khiển Quản trị viên";

        btnDangXuat.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnDangXuat.BackColor = Color.White;
        btnDangXuat.Cursor = Cursors.Hand;
        btnDangXuat.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 230);
        btnDangXuat.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 253);
        btnDangXuat.FlatStyle = FlatStyle.Flat;
        btnDangXuat.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDangXuat.ForeColor = Color.FromArgb(60, 74, 94);
        btnDangXuat.Location = new Point(664, 20);
        btnDangXuat.Name = "btnDangXuat";
        btnDangXuat.Size = new Size(140, 40);
        btnDangXuat.TabIndex = 8;
        btnDangXuat.Text = "Đăng xuất";
        btnDangXuat.UseVisualStyleBackColor = false;

        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        lblPageSubtitle.ForeColor = Color.FromArgb(104, 123, 150);
        lblPageSubtitle.Location = new Point(36, 74);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(768, 22);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Trung tâm điều hành quản trị • Giám sát nhật ký hệ thống, phê duyệt nhân sự và quản lý tài khoản.";

        // Khoi Thong tin co ban Admin (Ho va ten, Ma so, So dien thoai).
        pnlAdminInfoCard.BackColor = Color.FromArgb(245, 249, 255);
        pnlAdminInfoCard.Location = new Point(36, 104);
        pnlAdminInfoCard.Name = "pnlAdminInfoCard";
        pnlAdminInfoCard.Padding = new Padding(14, 6, 14, 6);
        pnlAdminInfoCard.Size = new Size(768, 56);
        pnlAdminInfoCard.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(214, 229, 247));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlAdminInfoCard.Width - 1, pnlAdminInfoCard.Height - 1);
        };

        tblAdminInfo.ColumnCount = 3;
        tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
        tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        tblAdminInfo.Dock = DockStyle.Fill;
        tblAdminInfo.Name = "tblAdminInfo";
        tblAdminInfo.RowCount = 1;
        tblAdminInfo.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // Cot 1: Ho va ten Admin
        pnlInfoName.BackColor = Color.Transparent;
        pnlInfoName.Dock = DockStyle.Fill;
        pnlInfoName.Name = "pnlInfoName";

        lblAdminNameCaption.Dock = DockStyle.Top;
        lblAdminNameCaption.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        lblAdminNameCaption.ForeColor = Color.FromArgb(104, 123, 150);
        lblAdminNameCaption.Height = 18;
        lblAdminNameCaption.Name = "lblAdminNameCaption";
        lblAdminNameCaption.TabStop = false;
        lblAdminNameCaption.Text = "HỌ VÀ TÊN QUẢN TRỊ VIÊN";

        lblAdminNameValue.AutoEllipsis = true;
        lblAdminNameValue.Dock = DockStyle.Fill;
        lblAdminNameValue.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);
        lblAdminNameValue.ForeColor = Color.FromArgb(21, 49, 89);
        lblAdminNameValue.Name = "lblAdminNameValue";
        lblAdminNameValue.TabStop = false;
        lblAdminNameValue.Text = "-";
        lblAdminNameValue.TextAlign = ContentAlignment.MiddleLeft;

        pnlInfoName.Controls.Add(lblAdminNameValue);
        pnlInfoName.Controls.Add(lblAdminNameCaption);

        // Cot 2: Ma so (StaffId)
        pnlInfoStaffId.BackColor = Color.Transparent;
        pnlInfoStaffId.Dock = DockStyle.Fill;
        pnlInfoStaffId.Name = "pnlInfoStaffId";

        lblAdminStaffIdCaption.Dock = DockStyle.Top;
        lblAdminStaffIdCaption.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        lblAdminStaffIdCaption.ForeColor = Color.FromArgb(104, 123, 150);
        lblAdminStaffIdCaption.Height = 18;
        lblAdminStaffIdCaption.Name = "lblAdminStaffIdCaption";
        lblAdminStaffIdCaption.TabStop = false;
        lblAdminStaffIdCaption.Text = "MÃ SỐ (STAFF ID)";

        lblAdminStaffIdValue.AutoEllipsis = true;
        lblAdminStaffIdValue.Dock = DockStyle.Fill;
        lblAdminStaffIdValue.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);
        lblAdminStaffIdValue.ForeColor = Color.FromArgb(14, 98, 214);
        lblAdminStaffIdValue.Name = "lblAdminStaffIdValue";
        lblAdminStaffIdValue.TabStop = false;
        lblAdminStaffIdValue.Text = "-";
        lblAdminStaffIdValue.TextAlign = ContentAlignment.MiddleLeft;

        pnlInfoStaffId.Controls.Add(lblAdminStaffIdValue);
        pnlInfoStaffId.Controls.Add(lblAdminStaffIdCaption);

        // Cot 3: So dien thoai (Phone)
        pnlInfoPhone.BackColor = Color.Transparent;
        pnlInfoPhone.Dock = DockStyle.Fill;
        pnlInfoPhone.Name = "pnlInfoPhone";

        lblAdminPhoneCaption.Dock = DockStyle.Top;
        lblAdminPhoneCaption.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        lblAdminPhoneCaption.ForeColor = Color.FromArgb(104, 123, 150);
        lblAdminPhoneCaption.Height = 18;
        lblAdminPhoneCaption.Name = "lblAdminPhoneCaption";
        lblAdminPhoneCaption.TabStop = false;
        lblAdminPhoneCaption.Text = "SỐ ĐIỆN THOẠI";

        lblAdminPhoneValue.AutoEllipsis = true;
        lblAdminPhoneValue.Dock = DockStyle.Fill;
        lblAdminPhoneValue.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);
        lblAdminPhoneValue.ForeColor = Color.FromArgb(21, 49, 89);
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

        // Thanh tim kiem va loc danh sach Log he thong.
        tblLogFilters.ColumnCount = 5;
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16F));
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 21F));
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
        tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15F));
        tblLogFilters.Location = new Point(36, 170);
        tblLogFilters.Name = "tblLogFilters";
        tblLogFilters.RowCount = 1;
        tblLogFilters.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        tblLogFilters.Size = new Size(768, 38);

        txtTimKiemLog.BackColor = Color.FromArgb(250, 252, 255);
        txtTimKiemLog.BorderStyle = BorderStyle.FixedSingle;
        txtTimKiemLog.Dock = DockStyle.Fill;
        txtTimKiemLog.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        txtTimKiemLog.ForeColor = Color.FromArgb(21, 49, 89);
        txtTimKiemLog.Margin = new Padding(0, 2, 10, 2);
        txtTimKiemLog.Name = "txtTimKiemLog";
        txtTimKiemLog.PlaceholderText = "Tìm nhật ký";
        txtTimKiemLog.TabIndex = 0;

        cboNguonLog.Dock = DockStyle.Fill;
        cboNguonLog.DropDownStyle = ComboBoxStyle.DropDownList;
        cboNguonLog.Font = new Font("Segoe UI", 9.75F, FontStyle.Regular);
        cboNguonLog.ForeColor = Color.FromArgb(21, 49, 89);
        cboNguonLog.Items.AddRange(["Tất cả nhật ký", "Nhật ký tài khoản", "Nhật ký Trợ lý bệnh nhân"]);
        cboNguonLog.Name = "cboNguonLog";
        cboNguonLog.SelectedIndex = 0;
        cboNguonLog.TabIndex = 1;

        cboLocMucDo.Dock = DockStyle.Fill;
        cboLocMucDo.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocMucDo.Font = new Font("Segoe UI", 9.75F, FontStyle.Regular);
        cboLocMucDo.ForeColor = Color.FromArgb(21, 49, 89);
        cboLocMucDo.Items.AddRange(["Tất cả mức độ", "Thông tin", "Cảnh báo", "Nghiêm trọng"]);
        cboLocMucDo.Margin = new Padding(0, 2, 10, 2);
        cboLocMucDo.Name = "cboLocMucDo";
        cboLocMucDo.SelectedIndex = 0;
        cboLocMucDo.TabIndex = 2;

        cboLocTrangThai.Dock = DockStyle.Fill;
        cboLocTrangThai.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocTrangThai.Font = new Font("Segoe UI", 9.75F, FontStyle.Regular);
        cboLocTrangThai.ForeColor = Color.FromArgb(21, 49, 89);
        cboLocTrangThai.Items.AddRange(["Tất cả trạng thái", "Thành công", "Từ chối", "Thất bại"]);
        cboLocTrangThai.Margin = new Padding(0, 2, 10, 2);
        cboLocTrangThai.Name = "cboLocTrangThai";
        cboLocTrangThai.SelectedIndex = 0;
        cboLocTrangThai.TabIndex = 3;

        btnLamMoiLog.BackColor = Color.FromArgb(241, 246, 255);
        btnLamMoiLog.Cursor = Cursors.Hand;
        btnLamMoiLog.Dock = DockStyle.Fill;
        btnLamMoiLog.FlatAppearance.BorderColor = Color.FromArgb(176, 204, 244);
        btnLamMoiLog.FlatStyle = FlatStyle.Flat;
        btnLamMoiLog.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnLamMoiLog.ForeColor = Color.FromArgb(14, 98, 214);
        btnLamMoiLog.Margin = new Padding(0, 2, 0, 2);
        btnLamMoiLog.Name = "btnLamMoiLog";
        btnLamMoiLog.TabIndex = 4;
        btnLamMoiLog.Text = "Làm mới";
        btnLamMoiLog.UseVisualStyleBackColor = false;

        tblLogFilters.Controls.Add(txtTimKiemLog, 0, 0);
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

        // Khu vuc than trang: tong ket log va DataGridView danh sach log he thong.
        lblLogSummary.AutoEllipsis = true;
        lblLogSummary.Dock = DockStyle.Top;
        lblLogSummary.Font = new Font("Segoe UI", 9.25F, FontStyle.Bold);
        lblLogSummary.ForeColor = Color.FromArgb(21, 49, 89);
        lblLogSummary.Height = 26;
        lblLogSummary.Name = "lblLogSummary";
        lblLogSummary.TabStop = false;
        lblLogSummary.Text = "Nhật ký hệ thống: Đang tải...";

        grdLogs.AllowUserToAddRows = false;
        grdLogs.AllowUserToDeleteRows = false;
        grdLogs.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 251, 255);
        grdLogs.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdLogs.BackgroundColor = Color.White;
        grdLogs.BorderStyle = BorderStyle.FixedSingle;
        grdLogs.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 244, 255);
        grdLogs.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        grdLogs.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(21, 49, 89);
        grdLogs.ColumnHeadersHeight = 40;
        grdLogs.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grdLogs.DefaultCellStyle.SelectionBackColor = Color.FromArgb(221, 237, 255);
        grdLogs.DefaultCellStyle.SelectionForeColor = Color.FromArgb(21, 49, 89);
        grdLogs.Dock = DockStyle.Fill;
        grdLogs.EnableHeadersVisualStyles = false;
        grdLogs.Font = new Font("Segoe UI", 9.25F, FontStyle.Regular);
        grdLogs.ForeColor = Color.FromArgb(21, 49, 89);
        grdLogs.MultiSelect = false;
        grdLogs.Name = "grdLogs";
        grdLogs.ReadOnly = true;
        grdLogs.RowHeadersVisible = false;
        grdLogs.RowTemplate.Height = 36;
        grdLogs.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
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
        colAction.FillWeight = 178;
        colAction.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        grdLogs.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders;
        colSeverity.Name = "colSeverity";
        colSeverity.HeaderText = "Mức độ";
        colSeverity.FillWeight = 76;
        colStatus.Name = "colStatus";
        colStatus.HeaderText = "Trạng thái";
        colStatus.FillWeight = 74;
        grdLogs.Columns.AddRange(colLogId, colTimestamp, colActor, colAction, colSeverity, colStatus);

        pnlBody.BackColor = Color.White;
        pnlBody.Controls.Add(grdLogs);
        pnlBody.Controls.Add(lblLogSummary);
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(36, 6, 36, 6);

        // Chan trang: nut Kiem tra chi tiet log, nut Duyet tai khoan va nut Chan / Xoa tai khoan.
        pnlBottom.BackColor = Color.White;
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 96);

        flpActions.FlowDirection = FlowDirection.LeftToRight;
        flpActions.Location = new Point(36, 10);
        flpActions.Name = "flpActions";
        flpActions.Size = new Size(768, 46);
        flpActions.WrapContents = true;

        btnKiemTraLog.BackColor = Color.FromArgb(0, 108, 239);
        btnKiemTraLog.Cursor = Cursors.Hand;
        btnKiemTraLog.Enabled = false;
        btnKiemTraLog.FlatAppearance.BorderSize = 0;
        btnKiemTraLog.FlatStyle = FlatStyle.Flat;
        btnKiemTraLog.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnKiemTraLog.ForeColor = Color.White;
        btnKiemTraLog.Margin = new Padding(0, 0, 12, 6);
        btnKiemTraLog.Name = "btnKiemTraLog";
        btnKiemTraLog.Size = new Size(164, 40);
        btnKiemTraLog.TabIndex = 5;
        btnKiemTraLog.Text = "Kiểm tra";
        btnKiemTraLog.UseVisualStyleBackColor = false;

        btnDuyetTaiKhoan.BackColor = Color.FromArgb(241, 246, 255);
        btnDuyetTaiKhoan.Cursor = Cursors.Hand;
        btnDuyetTaiKhoan.FlatAppearance.BorderColor = Color.FromArgb(176, 204, 244);
        btnDuyetTaiKhoan.FlatStyle = FlatStyle.Flat;
        btnDuyetTaiKhoan.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDuyetTaiKhoan.ForeColor = Color.FromArgb(14, 98, 214);
        btnDuyetTaiKhoan.Margin = new Padding(0, 0, 12, 6);
        btnDuyetTaiKhoan.Name = "btnDuyetTaiKhoan";
        btnDuyetTaiKhoan.Size = new Size(188, 40);
        btnDuyetTaiKhoan.TabIndex = 6;
        btnDuyetTaiKhoan.Text = "Duyệt";
        btnDuyetTaiKhoan.UseVisualStyleBackColor = false;

        btnQuanLyTaiKhoan.BackColor = Color.White;
        btnQuanLyTaiKhoan.Cursor = Cursors.Hand;
        btnQuanLyTaiKhoan.FlatAppearance.BorderColor = Color.FromArgb(236, 197, 202);
        btnQuanLyTaiKhoan.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 240, 242);
        btnQuanLyTaiKhoan.FlatStyle = FlatStyle.Flat;
        btnQuanLyTaiKhoan.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnQuanLyTaiKhoan.ForeColor = Color.FromArgb(184, 48, 62);
        btnQuanLyTaiKhoan.Margin = new Padding(0, 0, 12, 6);
        btnQuanLyTaiKhoan.Name = "btnQuanLyTaiKhoan";
        btnQuanLyTaiKhoan.Size = new Size(236, 40);
        btnQuanLyTaiKhoan.TabIndex = 7;
        btnQuanLyTaiKhoan.Text = "Chặn / Xóa tài khoản";
        btnQuanLyTaiKhoan.UseVisualStyleBackColor = false;

        flpActions.Controls.Add(btnKiemTraLog);
        flpActions.Controls.Add(btnDuyetTaiKhoan);
        flpActions.Controls.Add(btnQuanLyTaiKhoan);

        lblThongBao.AutoEllipsis = true;
        lblThongBao.Font = new Font("Segoe UI", 9.25F, FontStyle.Regular);
        lblThongBao.ForeColor = Color.FromArgb(24, 114, 76);
        lblThongBao.Location = new Point(36, 62);
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Size = new Size(768, 22);
        lblThongBao.TabStop = false;
        lblThongBao.Text = "";

        pnlBottom.Controls.Add(flpActions);
        pnlBottom.Controls.Add(lblThongBao);

        // Thu tu Add: Fill truoc, sau do Bottom va Top.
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

// Thiet ke giao dien bang dieu khien ho so nhan vien, luong giam sat WiFi CSI va nut thao tac theo vai tro.
// Ho tro tu dong co gian theo DPI (PerMonitorV2) va bao toan thu tu Tab cho tai khoan cho duyet.
#nullable enable
namespace HospitalUsers.Forms;

partial class MainForm
{
    private System.ComponentModel.IContainer components = null!;
    private Panel pnlHeader = null!;
    private Panel pnlHeaderDivider = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblGreeting = null!;
    private Button btnTaiLai = null!;
    private Label lblReloadStatus = null!;
    private Panel pnlBody = null!;
    private Panel pnlImagingAction = null!;
    private Button btnImagingStudies = null!;
    private Panel pnlProfileCard = null!;
    private TableLayoutPanel tblProfile = null!;
    private Label lblField0 = null!, lblField1 = null!, lblField2 = null!, lblField3 = null!, lblField4 = null!, lblField5 = null!, lblField6 = null!, lblField7 = null!;
    private Label lblValue0 = null!, lblValue1 = null!, lblValue2 = null!, lblValue3 = null!, lblValue4 = null!, lblValue5 = null!, lblValue6 = null!, lblValue7 = null!;
    private Panel pnlMonitoringSpacer = null!;
    private Panel pnlMonitoring = null!;
    private Panel pnlMonitoringHeader = null!;
    private Label lblMonitoringTitle = null!;
    private Label lblMonitoringSummary = null!;
    private Panel pnlMonitoringActions = null!;
    private DataGridView grdSuKienPhong = null!;
    private DataGridViewTextBoxColumn colEventId = null!;
    private DataGridViewTextBoxColumn colRoomId = null!;
    private DataGridViewTextBoxColumn colEventDept = null!;
    private DataGridViewTextBoxColumn colEventType = null!;
    private DataGridViewTextBoxColumn colConfidence = null!;
    private DataGridViewTextBoxColumn colOccurredAt = null!;
    private DataGridViewTextBoxColumn colEventStatus = null!;
    private Button btnLamMoiSuKien = null!;
    private Button btnXacNhanCanhBao = null!;
    private Button btnTruyCapKhanCap = null!;
    private Panel pnlBottom = null!;
    private Panel pnlAccessBanner = null!;
    private Label lblAccessNotice = null!;
    private Button btnDangXuat = null!;
    private Button btnQuanTri = null!;
    private Button btnGuiQuanSat = null!;

    // Giai phong tai nguyen control khi dong form.
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            fallHighlightFont?.Dispose();
            components?.Dispose();
        }
        base.Dispose(disposing);
    }

    // Khoi tao bo cuc co gian theo DPI va vung lam viec cho trang ho so + giam sat WiFi CSI.
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        pnlHeader = new Panel();
        pnlHeaderDivider = new Panel();
        lblPageTitle = new Label();
        lblPageSubtitle = new Label();
        lblGreeting = new Label();
        btnTaiLai = new Button();
        lblReloadStatus = new Label();
        pnlBody = new Panel();
        pnlImagingAction = new Panel();
        btnImagingStudies = new Button();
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
        pnlMonitoringSpacer = new Panel();
        pnlMonitoring = new Panel();
        pnlMonitoringHeader = new Panel();
        lblMonitoringTitle = new Label();
        lblMonitoringSummary = new Label();
        pnlMonitoringActions = new Panel();
        grdSuKienPhong = new DataGridView();
        colEventId = new DataGridViewTextBoxColumn();
        colRoomId = new DataGridViewTextBoxColumn();
        colEventDept = new DataGridViewTextBoxColumn();
        colEventType = new DataGridViewTextBoxColumn();
        colConfidence = new DataGridViewTextBoxColumn();
        colOccurredAt = new DataGridViewTextBoxColumn();
        colEventStatus = new DataGridViewTextBoxColumn();
        btnLamMoiSuKien = new Button();
        btnXacNhanCanhBao = new Button();
        btnTruyCapKhanCap = new Button();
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
        pnlMonitoring.SuspendLayout();
        pnlMonitoringHeader.SuspendLayout();
        pnlMonitoringActions.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)grdSuKienPhong).BeginInit();
        pnlBottom.SuspendLayout();
        pnlAccessBanner.SuspendLayout();
        SuspendLayout();

        // Phan dau trang chua tieu de, loi chao va nut tai lai trang thai phe duyet.
        pnlHeader.BackColor = Color.White;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Location = new Point(0, 0);
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 118);

        lblPageTitle.AutoSize = true;
        lblPageTitle.Font = new Font("Segoe UI", 9.25F, FontStyle.Bold);
        lblPageTitle.ForeColor = Color.FromArgb(14, 98, 214);
        lblPageTitle.Location = new Point(40, 14);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(216, 20);
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "TRANG CHỦ & HỒ SƠ NHÂN VIÊN";
        lblPageTitle.UseMnemonic = false;

        btnTaiLai.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnTaiLai.BackColor = Color.FromArgb(241, 246, 255);
        btnTaiLai.Cursor = Cursors.Hand;
        btnTaiLai.FlatAppearance.BorderColor = Color.FromArgb(176, 204, 244);
        btnTaiLai.FlatAppearance.MouseOverBackColor = Color.FromArgb(228, 238, 253);
        btnTaiLai.FlatStyle = FlatStyle.Flat;
        btnTaiLai.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnTaiLai.ForeColor = Color.FromArgb(14, 98, 214);
        btnTaiLai.Location = new Point(612, 14);
        btnTaiLai.Name = "btnTaiLai";
        btnTaiLai.Size = new Size(188, 36);
        btnTaiLai.TabIndex = 10;
        btnTaiLai.TabStop = false; // Giu nguyen thu tu Tab cua btnDangXuat trong UiWorkflowTest
        btnTaiLai.Text = "Tải lại trạng thái";
        btnTaiLai.UseVisualStyleBackColor = false;

        lblGreeting.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblGreeting.AutoEllipsis = true;
        lblGreeting.Font = new Font("Segoe UI", 19F, FontStyle.Bold);
        lblGreeting.ForeColor = Color.FromArgb(19, 41, 75);
        lblGreeting.Location = new Point(40, 40);
        lblGreeting.Name = "lblGreeting";
        lblGreeting.Size = new Size(440, 40);
        lblGreeting.TabStop = false;
        lblGreeting.Text = "Xin chào";

        lblReloadStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        lblReloadStatus.AutoEllipsis = true;
        lblReloadStatus.Font = new Font("Segoe UI", 8.5F);
        lblReloadStatus.ForeColor = Color.FromArgb(88, 102, 122);
        lblReloadStatus.Location = new Point(488, 54);
        lblReloadStatus.Name = "lblReloadStatus";
        lblReloadStatus.Size = new Size(312, 30);
        lblReloadStatus.TabStop = false;
        lblReloadStatus.Text = "Nhấn tải lại để xem trạng thái duyệt mới nhất.";
        lblReloadStatus.TextAlign = ContentAlignment.TopRight;

        lblPageSubtitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = new Font("Segoe UI", 9.75F);
        lblPageSubtitle.ForeColor = Color.FromArgb(88, 102, 122);
        lblPageSubtitle.Location = new Point(40, 82);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(760, 24);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Thông tin tài khoản, phân quyền ABAC và giám sát cảnh báo phòng bệnh.";

        pnlHeaderDivider.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        pnlHeaderDivider.BackColor = Color.FromArgb(224, 232, 243);
        pnlHeaderDivider.Location = new Point(40, 112);
        pnlHeaderDivider.Name = "pnlHeaderDivider";
        pnlHeaderDivider.Size = new Size(760, 1);

        pnlHeader.Controls.Add(lblPageTitle);
        pnlHeader.Controls.Add(btnTaiLai);
        pnlHeader.Controls.Add(lblGreeting);
        pnlHeader.Controls.Add(lblReloadStatus);
        pnlHeader.Controls.Add(lblPageSubtitle);
        pnlHeader.Controls.Add(pnlHeaderDivider);

        // The ho so 8 dong tu co gian theo chieu rong cua so.
        tblProfile.ColumnCount = 2;
        tblProfile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
        tblProfile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64F));
        tblProfile.Dock = DockStyle.Fill;
        tblProfile.Location = new Point(20, 8);
        tblProfile.Name = "tblProfile";
        tblProfile.RowCount = 8;
        tblProfile.Size = new Size(720, 220);

        Label[] fieldLabels = [lblField0, lblField1, lblField2, lblField3, lblField4, lblField5, lblField6, lblField7];
        Label[] valueLabels = [lblValue0, lblValue1, lblValue2, lblValue3, lblValue4, lblValue5, lblValue6, lblValue7];
        string[] fieldTitles =
        [
            "Mã nhân viên",
            "Email nội bộ",
            "Số điện thoại",
            "Khoa / Phòng",
            "Vai trò đề nghị",
            "Trạng thái phê duyệt",
            "Ngày tạo (giờ máy chủ)",
            "Đăng nhập gần nhất"
        ];

        for (int i = 0; i < 8; i++)
        {
            tblProfile.RowStyles.Add(new RowStyle(SizeType.Percent, 12.5F));

            var fieldLabel = fieldLabels[i];
            fieldLabel.Dock = DockStyle.Fill;
            fieldLabel.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            fieldLabel.ForeColor = Color.FromArgb(88, 102, 122);
            fieldLabel.Margin = new Padding(0);
            fieldLabel.Name = "lblField" + i;
            fieldLabel.TabStop = false;
            fieldLabel.Text = fieldTitles[i];
            fieldLabel.TextAlign = ContentAlignment.MiddleLeft;

            var valueLabel = valueLabels[i];
            valueLabel.AutoEllipsis = true;
            valueLabel.Dock = DockStyle.Fill;
            valueLabel.Font = i == 5 ? new Font("Segoe UI", 9.75F, FontStyle.Bold) : new Font("Segoe UI", 9.75F);
            valueLabel.ForeColor = Color.FromArgb(19, 41, 75);
            valueLabel.Margin = new Padding(6, 0, 0, 0);
            valueLabel.Name = "lblValue" + i;
            valueLabel.TabStop = false;
            valueLabel.Text = "-";
            valueLabel.TextAlign = ContentAlignment.MiddleLeft;

            tblProfile.Controls.Add(fieldLabel, 0, i);
            tblProfile.Controls.Add(valueLabel, 1, i);
        }

        tblProfile.CellPaint += (_, e) =>
        {
            if (e.Row >= 7) return;
            using var pen = new Pen(Color.FromArgb(236, 241, 248));
            int y = e.CellBounds.Bottom - 1;
            e.Graphics.DrawLine(pen, e.CellBounds.Left, y, e.CellBounds.Right, y);
        };

        pnlProfileCard.BackColor = Color.FromArgb(249, 251, 255);
        pnlProfileCard.Dock = DockStyle.Top;
        pnlProfileCard.Location = new Point(40, 8);
        pnlProfileCard.Name = "pnlProfileCard";
        pnlProfileCard.Padding = new Padding(20, 6, 20, 6);
        pnlProfileCard.Size = new Size(760, 220);
        pnlProfileCard.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(222, 230, 242));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlProfileCard.Width - 1, pnlProfileCard.Height - 1);
        };
        pnlProfileCard.Controls.Add(tblProfile);

        // Khoang cach giua the ho so va khung giam sat WiFi CSI.
        pnlMonitoringSpacer.BackColor = Color.White;
        pnlMonitoringSpacer.Dock = DockStyle.Top;
        pnlMonitoringSpacer.Name = "pnlMonitoringSpacer";
        pnlMonitoringSpacer.Size = new Size(760, 8);
        pnlMonitoringSpacer.Visible = false;

        // Khu vuc giam sat cam bien WiFi Sensing (chi bat cho tai khoan da duoc duyet hoac Admin).
        pnlMonitoring.BackColor = Color.FromArgb(248, 251, 255);
        pnlMonitoring.Dock = DockStyle.Top;
        pnlMonitoring.Name = "pnlMonitoring";
        pnlMonitoring.Padding = new Padding(14, 8, 14, 8);
        pnlMonitoring.Size = new Size(760, 236);
        pnlMonitoring.Visible = false;
        pnlMonitoring.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(214, 229, 247));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlMonitoring.Width - 1, pnlMonitoring.Height - 1);
        };

        pnlMonitoringHeader.BackColor = Color.Transparent;
        pnlMonitoringHeader.Dock = DockStyle.Top;
        pnlMonitoringHeader.Name = "pnlMonitoringHeader";
        pnlMonitoringHeader.Size = new Size(732, 46);

        lblMonitoringTitle.AutoEllipsis = true;
        lblMonitoringTitle.Dock = DockStyle.Top;
        lblMonitoringTitle.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);
        lblMonitoringTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblMonitoringTitle.Height = 24;
        lblMonitoringTitle.Name = "lblMonitoringTitle";
        lblMonitoringTitle.TabStop = false;
        lblMonitoringTitle.Text = "Giám sát sự kiện WiFi Sensing (ESP32 CSI — Dữ liệu minh họa)";

        lblMonitoringSummary.AutoEllipsis = true;
        lblMonitoringSummary.Dock = DockStyle.Fill;
        lblMonitoringSummary.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        lblMonitoringSummary.ForeColor = Color.FromArgb(24, 114, 76);
        lblMonitoringSummary.Name = "lblMonitoringSummary";
        lblMonitoringSummary.TabStop = false;
        lblMonitoringSummary.Text = "Đang tải dữ liệu giám sát...";

        pnlMonitoringHeader.Controls.Add(lblMonitoringSummary);
        pnlMonitoringHeader.Controls.Add(lblMonitoringTitle);

        grdSuKienPhong.AllowUserToAddRows = false;
        grdSuKienPhong.AllowUserToDeleteRows = false;
        grdSuKienPhong.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 251, 255);
        grdSuKienPhong.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdSuKienPhong.BackgroundColor = Color.White;
        grdSuKienPhong.BorderStyle = BorderStyle.FixedSingle;
        grdSuKienPhong.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 244, 255);
        grdSuKienPhong.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        grdSuKienPhong.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(21, 49, 89);
        grdSuKienPhong.ColumnHeadersHeight = 32;
        grdSuKienPhong.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grdSuKienPhong.DefaultCellStyle.SelectionBackColor = Color.FromArgb(221, 237, 255);
        grdSuKienPhong.DefaultCellStyle.SelectionForeColor = Color.FromArgb(21, 49, 89);
        grdSuKienPhong.Dock = DockStyle.Fill;
        grdSuKienPhong.EnableHeadersVisualStyles = false;
        grdSuKienPhong.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        grdSuKienPhong.ForeColor = Color.FromArgb(21, 49, 89);
        grdSuKienPhong.MultiSelect = false;
        grdSuKienPhong.Name = "grdSuKienPhong";
        grdSuKienPhong.ReadOnly = true;
        grdSuKienPhong.RowHeadersVisible = false;
        grdSuKienPhong.RowTemplate.Height = 30;
        grdSuKienPhong.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grdSuKienPhong.TabStop = false;

        colEventId.Name = "colEventId";
        colEventId.HeaderText = "Mã sự kiện";
        colEventId.Visible = false;
        colRoomId.Name = "colRoomId";
        colRoomId.HeaderText = "Phòng";
        colRoomId.FillWeight = 70;
        colEventDept.Name = "colEventDept";
        colEventDept.HeaderText = "Khoa";
        colEventDept.FillWeight = 95;
        colEventType.Name = "colEventType";
        colEventType.HeaderText = "Sự kiện";
        colEventType.FillWeight = 130;
        colConfidence.Name = "colConfidence";
        colConfidence.HeaderText = "Độ tin cậy";
        colConfidence.FillWeight = 70;
        colOccurredAt.Name = "colOccurredAt";
        colOccurredAt.HeaderText = "Thời điểm";
        colOccurredAt.FillWeight = 95;
        colEventStatus.Name = "colEventStatus";
        colEventStatus.HeaderText = "Trạng thái";
        colEventStatus.FillWeight = 115;
        grdSuKienPhong.Columns.AddRange(colEventId, colRoomId, colEventDept, colEventType, colConfidence, colOccurredAt, colEventStatus);

        pnlMonitoringActions.BackColor = Color.Transparent;
        pnlMonitoringActions.Dock = DockStyle.Bottom;
        pnlMonitoringActions.Name = "pnlMonitoringActions";
        pnlMonitoringActions.Size = new Size(732, 44);

        btnLamMoiSuKien.BackColor = Color.White;
        btnLamMoiSuKien.Cursor = Cursors.Hand;
        btnLamMoiSuKien.Enabled = false;
        btnLamMoiSuKien.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnLamMoiSuKien.FlatStyle = FlatStyle.Flat;
        btnLamMoiSuKien.Font = new Font("Segoe UI", 9.25F, FontStyle.Bold);
        btnLamMoiSuKien.ForeColor = Color.FromArgb(0, 108, 239);
        btnLamMoiSuKien.Location = new Point(0, 8);
        btnLamMoiSuKien.Name = "btnLamMoiSuKien";
        btnLamMoiSuKien.Size = new Size(132, 34);
        btnLamMoiSuKien.TabIndex = 3;
        btnLamMoiSuKien.TabStop = false;
        btnLamMoiSuKien.Text = "Làm mới";
        btnLamMoiSuKien.UseVisualStyleBackColor = false;

        btnXacNhanCanhBao.BackColor = Color.FromArgb(0, 108, 239);
        btnXacNhanCanhBao.Cursor = Cursors.Hand;
        btnXacNhanCanhBao.Enabled = false;
        btnXacNhanCanhBao.FlatAppearance.BorderSize = 0;
        btnXacNhanCanhBao.FlatStyle = FlatStyle.Flat;
        btnXacNhanCanhBao.Font = new Font("Segoe UI", 9.25F, FontStyle.Bold);
        btnXacNhanCanhBao.ForeColor = Color.White;
        btnXacNhanCanhBao.Location = new Point(144, 8);
        btnXacNhanCanhBao.Name = "btnXacNhanCanhBao";
        btnXacNhanCanhBao.Size = new Size(192, 34);
        btnXacNhanCanhBao.TabIndex = 4;
        btnXacNhanCanhBao.TabStop = false;
        btnXacNhanCanhBao.Text = "Xác nhận tiếp nhận";
        btnXacNhanCanhBao.UseVisualStyleBackColor = false;

        btnTruyCapKhanCap.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnTruyCapKhanCap.BackColor = Color.White;
        btnTruyCapKhanCap.Cursor = Cursors.Hand;
        btnTruyCapKhanCap.Enabled = false;
        btnTruyCapKhanCap.FlatAppearance.BorderColor = Color.FromArgb(184, 48, 62);
        btnTruyCapKhanCap.FlatStyle = FlatStyle.Flat;
        btnTruyCapKhanCap.Font = new Font("Segoe UI", 9.25F, FontStyle.Bold);
        btnTruyCapKhanCap.ForeColor = Color.FromArgb(184, 48, 62);
        btnTruyCapKhanCap.Location = new Point(544, 8);
        btnTruyCapKhanCap.Name = "btnTruyCapKhanCap";
        btnTruyCapKhanCap.Size = new Size(188, 34);
        btnTruyCapKhanCap.TabIndex = 5;
        btnTruyCapKhanCap.TabStop = false;
        btnTruyCapKhanCap.Text = "Truy cập khẩn cấp";
        btnTruyCapKhanCap.UseVisualStyleBackColor = false;
        btnTruyCapKhanCap.Visible = false;

        pnlMonitoringActions.Controls.Add(btnLamMoiSuKien);
        pnlMonitoringActions.Controls.Add(btnXacNhanCanhBao);
        pnlMonitoringActions.Controls.Add(btnTruyCapKhanCap);

        pnlMonitoring.Controls.Add(grdSuKienPhong);
        pnlMonitoring.Controls.Add(pnlMonitoringActions);
        pnlMonitoring.Controls.Add(pnlMonitoringHeader);

        // Đặt lối mở riêng ở đầu nội dung để luôn nhìn thấy khi mở trang chủ.
        pnlImagingAction.Dock = DockStyle.Top;
        pnlImagingAction.Height = 52;
        pnlImagingAction.TabIndex = 0;
        pnlImagingAction.Visible = false;
        pnlImagingAction.Controls.Add(btnImagingStudies);

        btnImagingStudies.AutoSize = true;
        btnImagingStudies.BackColor = Color.FromArgb(14, 98, 214);
        btnImagingStudies.Cursor = Cursors.Hand;
        btnImagingStudies.FlatAppearance.BorderSize = 0;
        btnImagingStudies.FlatStyle = FlatStyle.Flat;
        btnImagingStudies.ForeColor = Color.White;
        btnImagingStudies.Name = "btnImagingStudies";
        btnImagingStudies.Padding = new Padding(16, 8, 16, 8);
        btnImagingStudies.TabStop = false;
        btnImagingStudies.Text = "Imaging Studies";
        btnImagingStudies.UseVisualStyleBackColor = false;

        // Xếp ngược thứ tự Dock=Top để nút hình ảnh nằm trên hồ sơ và bảng giám sát.
        pnlBody.AutoScroll = true;
        pnlBody.BackColor = Color.White;
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Location = new Point(0, 122);
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(40, 8, 40, 8);
        pnlBody.Size = new Size(840, 514);
        pnlBody.Controls.Add(pnlMonitoring);
        pnlBody.Controls.Add(pnlMonitoringSpacer);
        pnlBody.Controls.Add(pnlProfileCard);
        pnlBody.Controls.Add(pnlImagingAction);

        // Vung thong bao quyen va cac nut chuc nang o chan trang.
        pnlAccessBanner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        pnlAccessBanner.BackColor = Color.FromArgb(242, 247, 255);
        pnlAccessBanner.Location = new Point(40, 6);
        pnlAccessBanner.Name = "pnlAccessBanner";
        pnlAccessBanner.Padding = new Padding(14, 6, 14, 6);
        pnlAccessBanner.Size = new Size(760, 52);
        pnlAccessBanner.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(207, 224, 248));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlAccessBanner.Width - 1, pnlAccessBanner.Height - 1);
        };

        lblAccessNotice.AutoEllipsis = true;
        lblAccessNotice.Dock = DockStyle.Fill;
        lblAccessNotice.Font = new Font("Segoe UI", 9.5F);
        lblAccessNotice.ForeColor = Color.FromArgb(46, 68, 98);
        lblAccessNotice.Name = "lblAccessNotice";
        lblAccessNotice.TabStop = false;
        lblAccessNotice.TextAlign = ContentAlignment.MiddleLeft;
        lblAccessNotice.UseMnemonic = false;
        pnlAccessBanner.Controls.Add(lblAccessNotice);

        btnDangXuat.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        btnDangXuat.BackColor = Color.White;
        btnDangXuat.Cursor = Cursors.Hand;
        btnDangXuat.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 230);
        btnDangXuat.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 253);
        btnDangXuat.FlatStyle = FlatStyle.Flat;
        btnDangXuat.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDangXuat.ForeColor = Color.FromArgb(60, 74, 94);
        btnDangXuat.Location = new Point(40, 68);
        btnDangXuat.Name = "btnDangXuat";
        btnDangXuat.Size = new Size(148, 42);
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
        btnQuanTri.Location = new Point(204, 68);
        btnQuanTri.Name = "btnQuanTri";
        btnQuanTri.Size = new Size(196, 42);
        btnQuanTri.TabIndex = 1;
        btnQuanTri.TabStop = false;
        btnQuanTri.Text = "Quản trị hệ thống";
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
        btnGuiQuanSat.Location = new Point(512, 68);
        btnGuiQuanSat.Name = "btnGuiQuanSat";
        btnGuiQuanSat.Size = new Size(288, 42);
        btnGuiQuanSat.TabIndex = 2;
        btnGuiQuanSat.TabStop = false;
        btnGuiQuanSat.Text = "Gửi quan sát bệnh nhân (FHIR)";
        btnGuiQuanSat.UseVisualStyleBackColor = false;
        btnGuiQuanSat.Visible = false;

        pnlBottom.BackColor = Color.White;
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Location = new Point(0, 636);
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 124);
        pnlBottom.Controls.Add(pnlAccessBanner);
        pnlBottom.Controls.Add(btnDangXuat);
        pnlBottom.Controls.Add(btnQuanTri);
        pnlBottom.Controls.Add(btnGuiQuanSat);

        // Thu tu Add: Fill truoc, sau do Bottom va Top de bo cuc Dock khong de len nhau.
        Content.Controls.Add(pnlBody);
        Content.Controls.Add(pnlBottom);
        Content.Controls.Add(pnlHeader);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AcceptButton = btnDangXuat;
        CancelButton = btnDangXuat;
        Name = "MainForm";
        Text = "Trang chủ | Hệ thống quản lý bệnh viện";

        pnlAccessBanner.ResumeLayout(false);
        pnlBottom.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)grdSuKienPhong).EndInit();
        pnlMonitoringActions.ResumeLayout(false);
        pnlMonitoringHeader.ResumeLayout(false);
        pnlMonitoring.ResumeLayout(false);
        tblProfile.ResumeLayout(false);
        pnlProfileCard.ResumeLayout(false);
        pnlBody.ResumeLayout(false);
        pnlHeader.ResumeLayout(false);
        pnlHeader.PerformLayout();
        Content.ResumeLayout(false);
        ResumeLayout(false);
    }
}

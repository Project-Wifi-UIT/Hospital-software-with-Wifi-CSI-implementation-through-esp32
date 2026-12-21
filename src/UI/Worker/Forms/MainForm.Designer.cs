// Thiet ke giao dien bang dieu khien ho so nhan vien, luong giam sat WiFi CSI va nut thao tac theo vai tro.
// Ap dung dong bo Design System HospitalUsers.UI va bao toan thu tu Tab cho tai khoan cho duyet.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class MainForm
{
    private System.ComponentModel.IContainer components = null!;
    private Panel pnlHeader = null!;
    private Panel pnlHeaderDivider = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblGreeting = null!;
    private StatusBadge badgeApprovalStatus = null!;
    private HospitalButton btnTaiLai = null!;
    private Label lblReloadStatus = null!;
    private Panel pnlBody = null!;
    private Panel pnlImagingAction = null!;
    private HospitalButton btnImagingStudies = null!;
    private HospitalCardPanel pnlProfileCard = null!;
    private TableLayoutPanel tblProfile = null!;
    private Label lblField0 = null!, lblField1 = null!, lblField2 = null!, lblField3 = null!, lblField4 = null!, lblField5 = null!, lblField6 = null!, lblField7 = null!;
    private Label lblValue0 = null!, lblValue1 = null!, lblValue2 = null!, lblValue3 = null!, lblValue4 = null!, lblValue5 = null!, lblValue6 = null!, lblValue7 = null!;
    private Panel pnlMonitoringSpacer = null!;
    private HospitalCardPanel pnlMonitoring = null!;
    private Panel pnlMonitoringHeader = null!;
    private Label lblMonitoringTitle = null!;
    private StatusBadge badgeMonitoringState = null!;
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
    private HospitalButton btnLamMoiSuKien = null!;
    private HospitalButton btnXacNhanCanhBao = null!;
    private HospitalButton btnTruyCapKhanCap = null!;
    private Panel pnlBottom = null!;
    private HospitalCardPanel pnlAccessBanner = null!;
    private Label lblAccessNotice = null!;
    private HospitalButton btnDangXuat = null!;
    private HospitalButton btnQuanTri = null!;
    private HospitalButton btnGuiQuanSat = null!;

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

    // Khoi tao bo cuc Dashboard nhan vien + giam sat WiFi CSI theo Design System HospitalUsers.UI.
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        pnlHeader = new Panel();
        pnlHeaderDivider = new Panel();
        lblPageTitle = new Label();
        lblPageSubtitle = new Label();
        lblGreeting = new Label();
        badgeApprovalStatus = new StatusBadge();
        btnTaiLai = new HospitalButton();
        lblReloadStatus = new Label();
        pnlBody = new Panel();
        pnlImagingAction = new Panel();
        btnImagingStudies = new HospitalButton();
        pnlProfileCard = new HospitalCardPanel();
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
        pnlMonitoring = new HospitalCardPanel();
        pnlMonitoringHeader = new Panel();
        lblMonitoringTitle = new Label();
        badgeMonitoringState = new StatusBadge();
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
        btnLamMoiSuKien = new HospitalButton();
        btnXacNhanCanhBao = new HospitalButton();
        btnTruyCapKhanCap = new HospitalButton();
        pnlBottom = new Panel();
        pnlAccessBanner = new HospitalCardPanel();
        lblAccessNotice = new Label();
        btnDangXuat = new HospitalButton();
        btnQuanTri = new HospitalButton();
        btnGuiQuanSat = new HospitalButton();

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

        Content.BackColor = UiTheme.CanvasBg;

        // Phan dau trang trang sach se voi tieu de, loi chao, StatusBadge va nut tai lai.
        pnlHeader.BackColor = UiTheme.CardBg;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Location = new Point(0, 0);
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 118);

        lblPageTitle.AutoSize = true;
        lblPageTitle.Font = new Font("Segoe UI", 8.75F, FontStyle.Bold, GraphicsUnit.Point);
        lblPageTitle.ForeColor = UiTheme.TealAccent;
        lblPageTitle.BackColor = Color.Transparent;
        lblPageTitle.Location = new Point(28, 14);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "TRANG CHỦ & HỒ SƠ NHÂN VIÊN";
        lblPageTitle.UseMnemonic = false;

        btnTaiLai.Name = "btnTaiLai";
        btnTaiLai.Text = "Tải lại trạng thái";
        btnTaiLai.Variant = HospitalButtonVariant.Secondary;
        btnTaiLai.IconKind = HospitalIconKind.Refresh;
        btnTaiLai.IconSize = 15;
        btnTaiLai.Location = new Point(612, 14);
        btnTaiLai.Size = new Size(184, 36);
        btnTaiLai.TabIndex = 10;
        btnTaiLai.TabStop = false; // Giu nguyen thu tu Tab cua btnDangXuat trong UiWorkflowTest

        lblGreeting.AutoEllipsis = true;
        lblGreeting.Font = UiTheme.PageTitle;
        lblGreeting.ForeColor = UiTheme.TextPrimary;
        lblGreeting.BackColor = Color.Transparent;
        lblGreeting.Location = new Point(28, 38);
        lblGreeting.Name = "lblGreeting";
        lblGreeting.Size = new Size(340, 38);
        lblGreeting.TabStop = false;
        lblGreeting.Text = "Xin chào";

        badgeApprovalStatus.Name = "badgeApprovalStatus";
        badgeApprovalStatus.Tone = StatusBadgeTone.Pending;
        badgeApprovalStatus.Text = "Chờ duyệt";
        badgeApprovalStatus.Location = new Point(380, 44);

        lblReloadStatus.AutoEllipsis = true;
        lblReloadStatus.Font = UiTheme.Caption;
        lblReloadStatus.ForeColor = UiTheme.TextMuted;
        lblReloadStatus.BackColor = Color.Transparent;
        lblReloadStatus.Location = new Point(488, 54);
        lblReloadStatus.Name = "lblReloadStatus";
        lblReloadStatus.Size = new Size(312, 24);
        lblReloadStatus.TabStop = false;
        lblReloadStatus.Text = "Nhấn tải lại để xem trạng thái duyệt mới nhất.";
        lblReloadStatus.TextAlign = ContentAlignment.TopRight;

        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = UiTheme.Body;
        lblPageSubtitle.ForeColor = UiTheme.TextSecondary;
        lblPageSubtitle.BackColor = Color.Transparent;
        lblPageSubtitle.Location = new Point(28, 82);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(760, 22);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Thông tin tài khoản, phân quyền ABAC và giám sát cảnh báo phòng bệnh.";

        pnlHeaderDivider.BackColor = UiTheme.BorderSubtle;
        pnlHeaderDivider.Location = new Point(0, 117);
        pnlHeaderDivider.Name = "pnlHeaderDivider";
        pnlHeaderDivider.Size = new Size(840, 1);

        pnlHeader.Controls.Add(lblPageTitle);
        pnlHeader.Controls.Add(btnTaiLai);
        pnlHeader.Controls.Add(lblGreeting);
        pnlHeader.Controls.Add(badgeApprovalStatus);
        pnlHeader.Controls.Add(lblReloadStatus);
        pnlHeader.Controls.Add(lblPageSubtitle);
        pnlHeader.Controls.Add(pnlHeaderDivider);

        // The ho so nhan vien 8 dong dang HospitalCardPanel trang sach.
        tblProfile.ColumnCount = 2;
        tblProfile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
        tblProfile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64F));
        tblProfile.Dock = DockStyle.Fill;
        tblProfile.BackColor = Color.Transparent;
        tblProfile.Name = "tblProfile";
        tblProfile.RowCount = 8;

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
            fieldLabel.Font = UiTheme.LabelBold;
            fieldLabel.ForeColor = UiTheme.TextSecondary;
            fieldLabel.BackColor = Color.Transparent;
            fieldLabel.Margin = new Padding(0);
            fieldLabel.Name = "lblField" + i;
            fieldLabel.TabStop = false;
            fieldLabel.Text = fieldTitles[i];
            fieldLabel.TextAlign = ContentAlignment.MiddleLeft;

            var valueLabel = valueLabels[i];
            valueLabel.AutoEllipsis = true;
            valueLabel.Dock = DockStyle.Fill;
            valueLabel.Font = i == 5 ? UiTheme.LabelBold : UiTheme.Body;
            valueLabel.ForeColor = UiTheme.TextPrimary;
            valueLabel.BackColor = Color.Transparent;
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
            using var pen = new Pen(UiTheme.GridLineHorizontal);
            int y = e.CellBounds.Bottom - 1;
            e.Graphics.DrawLine(pen, e.CellBounds.Left, y, e.CellBounds.Right, y);
        };

        pnlProfileCard.CornerRadius = 10;
        pnlProfileCard.CardBackColor = UiTheme.CardBg;
        pnlProfileCard.BorderColor = UiTheme.BorderSubtle;
        pnlProfileCard.Dock = DockStyle.Top;
        pnlProfileCard.Name = "pnlProfileCard";
        pnlProfileCard.Padding = new Padding(20, 8, 20, 8);
        pnlProfileCard.Size = new Size(760, 224);
        pnlProfileCard.Controls.Add(tblProfile);

        // Khoang cach giua hai the Card tren nen CanvasBg.
        pnlMonitoringSpacer.BackColor = UiTheme.CanvasBg;
        pnlMonitoringSpacer.Dock = DockStyle.Top;
        pnlMonitoringSpacer.Name = "pnlMonitoringSpacer";
        pnlMonitoringSpacer.Size = new Size(760, 14);
        pnlMonitoringSpacer.Visible = false;

        // The giam sat su kien WiFi Sensing (ESP32 CSI) dang HospitalCardPanel.
        pnlMonitoring.CornerRadius = 10;
        pnlMonitoring.CardBackColor = UiTheme.CardBg;
        pnlMonitoring.BorderColor = UiTheme.BorderSubtle;
        pnlMonitoring.Dock = DockStyle.Top;
        pnlMonitoring.Name = "pnlMonitoring";
        pnlMonitoring.Padding = new Padding(18, 12, 18, 12);
        pnlMonitoring.Size = new Size(760, 280);
        pnlMonitoring.Visible = false;

        pnlMonitoringHeader.BackColor = Color.Transparent;
        pnlMonitoringHeader.Dock = DockStyle.Top;
        pnlMonitoringHeader.Name = "pnlMonitoringHeader";
        pnlMonitoringHeader.Size = new Size(732, 50);

        lblMonitoringTitle.AutoEllipsis = true;
        lblMonitoringTitle.Font = UiTheme.SectionTitle;
        lblMonitoringTitle.ForeColor = UiTheme.TextPrimary;
        lblMonitoringTitle.BackColor = Color.Transparent;
        lblMonitoringTitle.Name = "lblMonitoringTitle";
        lblMonitoringTitle.TabStop = false;
        lblMonitoringTitle.Text = "Giám sát sự kiện WiFi Sensing (ESP32 CSI — Dữ liệu minh họa)";

        badgeMonitoringState.Name = "badgeMonitoringState";
        badgeMonitoringState.Tone = StatusBadgeTone.Approved;
        badgeMonitoringState.Text = "Ổn định";

        lblMonitoringSummary.AutoEllipsis = true;
        lblMonitoringSummary.Font = UiTheme.Body;
        lblMonitoringSummary.ForeColor = UiTheme.SuccessText;
        lblMonitoringSummary.BackColor = Color.Transparent;
        lblMonitoringSummary.Name = "lblMonitoringSummary";
        lblMonitoringSummary.TabStop = false;
        lblMonitoringSummary.Text = "Đang tải dữ liệu giám sát...";

        pnlMonitoringHeader.Controls.Add(lblMonitoringTitle);
        pnlMonitoringHeader.Controls.Add(badgeMonitoringState);
        pnlMonitoringHeader.Controls.Add(lblMonitoringSummary);

        grdSuKienPhong.AllowUserToAddRows = false;
        grdSuKienPhong.AllowUserToDeleteRows = false;
        grdSuKienPhong.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdSuKienPhong.Dock = DockStyle.Fill;
        grdSuKienPhong.MultiSelect = false;
        grdSuKienPhong.Name = "grdSuKienPhong";
        grdSuKienPhong.ReadOnly = true;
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
        colEventType.FillWeight = 135;
        colConfidence.Name = "colConfidence";
        colConfidence.HeaderText = "Độ tin cậy";
        colConfidence.FillWeight = 72;
        colOccurredAt.Name = "colOccurredAt";
        colOccurredAt.HeaderText = "Thời điểm";
        colOccurredAt.FillWeight = 95;
        colEventStatus.Name = "colEventStatus";
        colEventStatus.HeaderText = "Trạng thái";
        colEventStatus.FillWeight = 115;
        grdSuKienPhong.Columns.AddRange(colEventId, colRoomId, colEventDept, colEventType, colConfidence, colOccurredAt, colEventStatus);
        UiTheme.StyleDataGridView(grdSuKienPhong);

        pnlMonitoringActions.BackColor = Color.Transparent;
        pnlMonitoringActions.Dock = DockStyle.Bottom;
        pnlMonitoringActions.Name = "pnlMonitoringActions";
        pnlMonitoringActions.Size = new Size(732, 48);

        btnLamMoiSuKien.Name = "btnLamMoiSuKien";
        btnLamMoiSuKien.Text = "Làm mới";
        btnLamMoiSuKien.Variant = HospitalButtonVariant.Secondary;
        btnLamMoiSuKien.IconKind = HospitalIconKind.Refresh;
        btnLamMoiSuKien.IconSize = 15;
        btnLamMoiSuKien.Enabled = false;
        btnLamMoiSuKien.Location = new Point(0, 10);
        btnLamMoiSuKien.Size = new Size(132, 36);
        btnLamMoiSuKien.TabIndex = 3;
        btnLamMoiSuKien.TabStop = false;

        btnXacNhanCanhBao.Name = "btnXacNhanCanhBao";
        btnXacNhanCanhBao.Text = "Xác nhận tiếp nhận";
        btnXacNhanCanhBao.Variant = HospitalButtonVariant.Primary;
        btnXacNhanCanhBao.IconKind = HospitalIconKind.Check;
        btnXacNhanCanhBao.IconSize = 15;
        btnXacNhanCanhBao.Enabled = false;
        btnXacNhanCanhBao.Location = new Point(144, 10);
        btnXacNhanCanhBao.Size = new Size(192, 36);
        btnXacNhanCanhBao.TabIndex = 4;
        btnXacNhanCanhBao.TabStop = false;

        btnTruyCapKhanCap.Name = "btnTruyCapKhanCap";
        btnTruyCapKhanCap.Text = "Truy cập khẩn cấp";
        btnTruyCapKhanCap.Variant = HospitalButtonVariant.Secondary;
        btnTruyCapKhanCap.IconKind = HospitalIconKind.AlertTriangle;
        btnTruyCapKhanCap.IconSize = 15;
        btnTruyCapKhanCap.Enabled = false;
        btnTruyCapKhanCap.Location = new Point(544, 10);
        btnTruyCapKhanCap.Size = new Size(188, 36);
        btnTruyCapKhanCap.TabIndex = 5;
        btnTruyCapKhanCap.TabStop = false;
        btnTruyCapKhanCap.Visible = false;

        pnlMonitoringActions.Controls.Add(btnLamMoiSuKien);
        pnlMonitoringActions.Controls.Add(btnXacNhanCanhBao);
        pnlMonitoringActions.Controls.Add(btnTruyCapKhanCap);

        pnlMonitoring.Controls.Add(grdSuKienPhong);
        pnlMonitoring.Controls.Add(pnlMonitoringActions);
        pnlMonitoring.Controls.Add(pnlMonitoringHeader);

        // Loi mo Imaging Studies danh cho Bac si.
        pnlImagingAction.BackColor = UiTheme.CanvasBg;
        pnlImagingAction.Dock = DockStyle.Top;
        pnlImagingAction.Height = 50;
        pnlImagingAction.TabIndex = 0;
        pnlImagingAction.Visible = false;

        btnImagingStudies.Name = "btnImagingStudies";
        btnImagingStudies.Text = "Imaging Studies";
        btnImagingStudies.Variant = HospitalButtonVariant.Primary;
        btnImagingStudies.IconKind = HospitalIconKind.Search;
        btnImagingStudies.IconSize = 15;
        btnImagingStudies.Size = new Size(180, 38);
        btnImagingStudies.Location = new Point(0, 4);
        btnImagingStudies.TabStop = false;
        pnlImagingAction.Controls.Add(btnImagingStudies);

        pnlBody.AutoScroll = true;
        pnlBody.BackColor = UiTheme.CanvasBg;
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(28, 14, 28, 14);
        pnlBody.Controls.Add(pnlMonitoring);
        pnlBody.Controls.Add(pnlMonitoringSpacer);
        pnlBody.Controls.Add(pnlProfileCard);
        pnlBody.Controls.Add(pnlImagingAction);

        // Vung thong bao quyen va cac nut chuc nang o chan trang.
        pnlAccessBanner.CornerRadius = 8;
        pnlAccessBanner.CardBackColor = UiTheme.InfoBg;
        pnlAccessBanner.BorderColor = Color.FromArgb(0xBF, 0xDB, 0xFE);
        pnlAccessBanner.Name = "pnlAccessBanner";
        pnlAccessBanner.Padding = new Padding(14, 6, 14, 6);
        pnlAccessBanner.Size = new Size(760, 48);

        lblAccessNotice.AutoEllipsis = true;
        lblAccessNotice.Dock = DockStyle.Fill;
        lblAccessNotice.Font = UiTheme.Body;
        lblAccessNotice.ForeColor = UiTheme.TextPrimary;
        lblAccessNotice.BackColor = Color.Transparent;
        lblAccessNotice.Name = "lblAccessNotice";
        lblAccessNotice.TabStop = false;
        lblAccessNotice.TextAlign = ContentAlignment.MiddleLeft;
        lblAccessNotice.UseMnemonic = false;
        pnlAccessBanner.Controls.Add(lblAccessNotice);

        btnDangXuat.Name = "btnDangXuat";
        btnDangXuat.Text = "Đăng xuất";
        btnDangXuat.Variant = HospitalButtonVariant.Secondary;
        btnDangXuat.IconKind = HospitalIconKind.LogOut;
        btnDangXuat.IconSize = 15;
        btnDangXuat.Size = new Size(148, 40);
        btnDangXuat.TabIndex = 0;

        btnQuanTri.Name = "btnQuanTri";
        btnQuanTri.Text = "Quản trị hệ thống";
        btnQuanTri.Variant = HospitalButtonVariant.Primary;
        btnQuanTri.IconKind = HospitalIconKind.Dashboard;
        btnQuanTri.IconSize = 15;
        btnQuanTri.Size = new Size(196, 40);
        btnQuanTri.TabIndex = 1;
        btnQuanTri.TabStop = false;
        btnQuanTri.Visible = false;

        btnGuiQuanSat.Name = "btnGuiQuanSat";
        btnGuiQuanSat.Text = "Gửi quan sát bệnh nhân (FHIR)";
        btnGuiQuanSat.Variant = HospitalButtonVariant.Primary;
        btnGuiQuanSat.IconKind = HospitalIconKind.FileLog;
        btnGuiQuanSat.IconSize = 15;
        btnGuiQuanSat.Size = new Size(288, 40);
        btnGuiQuanSat.TabIndex = 2;
        btnGuiQuanSat.TabStop = false;
        btnGuiQuanSat.Visible = false;

        pnlBottom.BackColor = UiTheme.CardBg;
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 118);
        pnlBottom.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 0, 0, pnlBottom.Width, 0);
        };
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

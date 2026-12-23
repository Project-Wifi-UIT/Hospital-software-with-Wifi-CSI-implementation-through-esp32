// Hien thi ho so nhan vien, nut tai lai trang thai duyet, bang giam sat WiFi CSI (ABAC) va chuc nang gui quan sat FHIR cho Bac si.
// v0.9.0 - Admin path API-only: da xoa using HospitalUsers.Data vi khong con su dung UserRepository truc tiep
using HospitalUsers.Models;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

public partial class MainForm : AppForm
{
    private User? currentUser;
    private IAdminService? adminService;
    private IAuthService? authService;
    // LoadEventsAsync va AcknowledgeSelectedAsync dung dich vu nay de doc va xac nhan su kien.
    private IMonitoringService monitoringService;
    // ToggleBreakGlassAsync thay doi co nay, LoadEventsAsync truyen no vao truy van.
    private bool breakGlassActive;
    // LoadEventsAsync dung font de danh dau su kien nghi ngo te chua duoc xu ly.
    private Font? fallHighlightFont;
    private readonly bool initialized;
    private bool applyingLayout;

    // Cho phep vung noi dung co gian theo kich thuoc cua so o cac do phan giai khac nhau.
    protected override bool StretchContent => true;

    // Khoi tao form chinh va gan su kien cho cac nut chuc nang.
    private readonly HospitalButton handoffs = new()
    {
        Text = "Bàn giao ca",
        Variant = HospitalButtonVariant.Secondary,
        IconKind = HospitalIconKind.FileLog,
        IconSize = 15,
        Visible = false
    };

    public MainForm()
    {
        monitoringService = new SimulatedMonitoringService();
        InitializeComponent();
        initialized = true;
        fallHighlightFont = new Font("Segoe UI", 9F, FontStyle.Bold);
        btnDangXuat.Click += (_, _) => Close();
        btnQuanTri.Click += async (_, _) => await OpenAdminAsync();
        btnTaiLai.Click += async (_, _) => await ReloadProfileAsync();
        btnGuiQuanSat.Click += (_, _) => OpenPatientObservation();
        btnImagingStudies.Click += (_, _) => OpenImagingStudies();
        handoffs.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        pnlBottom.Controls.Add(handoffs);
        handoffs.Click += (_, _) =>
        {
            if (authService is not HospitalApiClient api || currentUser is not { ManagedRoom.Length: > 0 } nurse) return;
            using var form = new HandoffForm(api, nurse.ManagedRoom);
            form.ShowDialog(this);
        };
        btnLamMoiSuKien.Click += async (_, _) => await LoadEventsAsync();
        btnXacNhanCanhBao.Click += async (_, _) => await AcknowledgeSelectedAsync();
        btnTruyCapKhanCap.Click += async (_, _) => await ToggleBreakGlassAsync();
    }

    // Khoi tao form chinh voi nguoi dung va cac dich vu quan tri/xac thuc/giam sat tuy chon.
    public MainForm(User user, IAdminService? service = null, IAuthService? authService = null, IMonitoringService? monitoring = null) : this()
    {
        adminService = service;
        this.authService = authService;
        if (authService is HospitalApiClient client)
            CsiNavigation.Attach(this, pnlBottom, console, client, ApplyResponsiveLayout);
        monitoringService = monitoring ?? new SimulatedMonitoringService();
        BindUser(user);
        if (IsAuthorized(user))
            Shown += async (_, _) => await LoadEventsAsync();
    }

    // Can chuan kich thuoc cua so theo vung lam viec hien tai khi mo form.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1240, 880, 680, 560, enlargeOnHiRes: true);
        ApplyResponsiveLayout();
    }

    // Scale chieu cao dong bang su kien WiFi CSI va bo cuc khi DPI thay doi.
    protected override void ApplyDpiScale()
    {
        base.ApplyDpiScale();
        ScaleDataGridView(grdSuKienPhong, Math.Max(1f, DeviceDpi / 96f), header96: 42, row96: 40);
        ApplyResponsiveLayout();
    }

    protected override void OnResponsiveLayoutChanged() => ApplyResponsiveLayout();

    // Xac dinh tai khoan da co quyen truy cap luong du lieu (Admin hoac da duoc duyet).
    private static bool IsAuthorized(User? user) =>
        user is not null && (user.IsAdmin || user.ApprovalStatus == "APPROVED");

    // Xac dinh tai khoan co phai Bac si da duoc duyet hay khong.
    private static bool IsApprovedDoctor(User? user) =>
        user is { IsAdmin: false, ApprovalStatus: "APPROVED", ApprovedRole: "Doctor" };

    // Do du lieu ho so nguoi dung va cap nhat trang thai hien thi cac nut, bang giam sat theo quyen.
    private void BindUser(User user)
    {
        currentUser = user;
        lblGreeting.Text = "Xin chào, " + user.FullName;

        string requestedRoleLabel = FormatRole(user.RequestedRole);
        string statusText = user.IsAdmin
            ? "Quản trị viên hệ thống"
            : user.ApprovalStatus == "APPROVED"
                ? "Đã duyệt: " + FormatRole(user.ApprovedRole)
                : user.ApprovalStatus == "REJECTED"
                    ? "Đã từ chối phê duyệt"
                    : "Đang chờ admin duyệt";

        Label[] values = [lblValue0, lblValue1, lblValue2, lblValue3, lblValue4, lblValue5, lblValue6, lblValue7];
        string[] data =
        [
            user.StaffId,
            user.Email,
            string.IsNullOrWhiteSpace(user.Phone) ? "Chưa cập nhật" : user.Phone,
            string.IsNullOrWhiteSpace(user.Department) ? "Không thuộc khoa" : user.Department,
            user.IsAdmin ? "Quản trị viên" : requestedRoleLabel,
            statusText,
            user.CreatedAt.ToString("dd/MM/yyyy HH:mm"),
            user.LastLogin?.ToString("dd/MM/yyyy HH:mm") ?? "Chưa có"
        ];
        for (int i = 0; i < values.Length; i++)
            values[i].Text = data[i];

        bool authorized = IsAuthorized(user);
        lblValue5.ForeColor = authorized
            ? UiTheme.SuccessText
            : user.ApprovalStatus == "REJECTED"
                ? UiTheme.DangerText
                : UiTheme.WarningText;

        if (user.IsAdmin)
        {
            badgeApprovalStatus.Tone = StatusBadgeTone.Info;
            badgeApprovalStatus.Text = "Quản trị viên";
        }
        else if (user.ApprovalStatus == "APPROVED")
        {
            badgeApprovalStatus.Tone = StatusBadgeTone.Approved;
            badgeApprovalStatus.Text = "Đã duyệt";
        }
        else if (user.ApprovalStatus == "REJECTED")
        {
            badgeApprovalStatus.Tone = StatusBadgeTone.Rejected;
            badgeApprovalStatus.Text = "Từ chối";
        }
        else
        {
            badgeApprovalStatus.Tone = StatusBadgeTone.Pending;
            badgeApprovalStatus.Text = "Chờ duyệt";
        }

        lblAccessNotice.Text = user.IsAdmin
            ? "Tài khoản Quản trị viên: Phê duyệt yêu cầu nhân sự, quản lý phiên và giám sát cảnh báo toàn viện."
            : IsApprovedDoctor(user)
                ? $"Vai trò Bác sĩ đã kích hoạt (Phạm vi mặc định: {user.Department ?? "Toàn viện"}). Có thể gửi quan sát bệnh nhân chuẩn FHIR R4."
                : user.ApprovalStatus == "APPROVED"
                    ? $"Vai trò {FormatRole(user.ApprovedRole)} đã kích hoạt. Phạm vi mặc định: {user.Department ?? "Toàn viện"}" +
                      (string.IsNullOrWhiteSpace(user.ManagedRoom) ? "." : $" • Phòng phụ trách: {user.ManagedRoom}.")
                    : user.ApprovalStatus == "REJECTED"
                        ? "Yêu cầu tài khoản đã bị từ chối. Hãy liên hệ quản trị viên bệnh viện để được hỗ trợ."
                        : "Quyền truy cập luồng dữ liệu bệnh nhân và cảm biến WiFi CSI chưa được cấp. Hãy nhấn \"Tải lại trạng thái\" sau khi Admin duyệt.";

        btnQuanTri.Visible = user.IsAdmin;
        btnQuanTri.TabStop = user.IsAdmin;
        btnGuiQuanSat.Visible = IsApprovedDoctor(user);
        btnGuiQuanSat.TabStop = IsApprovedDoctor(user);
        pnlImagingAction.Visible = btnImagingStudies.TabStop = IsApprovedDoctor(user) && authService is HospitalApiClient;
        handoffs.Visible = authService is HospitalApiClient && user is { IsAdmin: false, ApprovedRole: "Nurse", ApprovalStatus: "APPROVED", ManagedRoom.Length: > 0 };
        handoffs.TabStop = handoffs.Visible;

        // Chi bat TabStop va bang giam sat cho tai khoan da duoc duyet hoac Admin (giu Tab-order khi PENDING).
        pnlMonitoringSpacer.Visible = pnlMonitoring.Visible = authorized;
        btnLamMoiSuKien.Enabled = btnLamMoiSuKien.TabStop = authorized;
        btnXacNhanCanhBao.Enabled = btnXacNhanCanhBao.TabStop = authorized;

        bool canBreakGlass = !user.IsAdmin && user.ApprovalStatus == "APPROVED" && user.ApprovedRole is "Doctor" or "Nurse";
        btnTruyCapKhanCap.Visible = canBreakGlass;
        btnTruyCapKhanCap.Enabled = btnTruyCapKhanCap.TabStop = canBreakGlass;
        if (!canBreakGlass) ResetBreakGlassButton();
        ApplyResponsiveLayout();
        pnlBody.AutoScrollPosition = Point.Empty;
    }

    // Tinh toan lai chieu cao va vi tri cac khoi tren MainForm theo muc Windows Display Scaling hien tai.
    private void ApplyResponsiveLayout()
    {
        if (!initialized || applyingLayout) return;
        applyingLayout = true;

        bool narrow = IsNarrowWindow;
        int padX = ScalePx(narrow ? 14 : 40);
        int availW = Math.Max(ScalePx(260), Content.ClientSize.Width - padX * 2);

        pnlHeader.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlProfileCard.SuspendLayout();
        tblProfile.SuspendLayout();
        pnlMonitoring.SuspendLayout();
        pnlMonitoringHeader.SuspendLayout();
        pnlMonitoringActions.SuspendLayout();
        pnlBottom.SuspendLayout();
        pnlAccessBanner.SuspendLayout();
        try
        {
            SizeButtonToText(btnTaiLai, 184, 36);
            lblPageTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            lblGreeting.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            lblReloadStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            lblPageSubtitle.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            pnlHeaderDivider.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            if (narrow)
            {
                lblPageTitle.Location = new Point(padX, ScalePx(12));
                lblPageTitle.Size = new Size(availW, MeasureTextHeight(lblPageTitle, availW, ScalePx(20)));

                lblGreeting.Location = new Point(padX, lblPageTitle.Bottom + ScalePx(4));
                lblGreeting.Size = new Size(availW, MeasureTextHeight(lblGreeting, availW, ScalePx(36), multiLine: true));

                badgeApprovalStatus.Location = new Point(padX, lblGreeting.Bottom + ScalePx(4));

                btnTaiLai.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                btnTaiLai.Location = new Point(padX, badgeApprovalStatus.Bottom + ScalePx(8));

                lblReloadStatus.TextAlign = ContentAlignment.TopLeft;
                lblReloadStatus.Location = new Point(padX, btnTaiLai.Bottom + ScalePx(4));
                lblReloadStatus.Size = new Size(availW, MeasureTextHeight(lblReloadStatus, availW, ScalePx(22), multiLine: true));

                lblPageSubtitle.Location = new Point(padX, lblReloadStatus.Bottom + ScalePx(4));
                lblPageSubtitle.Size = new Size(availW, MeasureTextHeight(lblPageSubtitle, availW, ScalePx(22), multiLine: true));
            }
            else
            {
                btnTaiLai.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                btnTaiLai.Location = new Point(Content.ClientSize.Width - padX - btnTaiLai.Width, ScalePx(14));

                int leftHeaderW = Math.Max(ScalePx(220), btnTaiLai.Left - padX - ScalePx(14));
                lblPageTitle.Location = new Point(padX, ScalePx(14));
                lblPageTitle.Size = new Size(leftHeaderW, MeasureTextHeight(lblPageTitle, leftHeaderW, ScalePx(20)));

                int greetingTextW = TextRenderer.MeasureText(lblGreeting.Text, lblGreeting.Font, new Size(leftHeaderW, ScalePx(42)), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + ScalePx(8);
                int greetingW = Math.Min(Math.Max(ScalePx(120), greetingTextW), Math.Max(ScalePx(120), leftHeaderW - badgeApprovalStatus.Width - ScalePx(12)));
                lblGreeting.Location = new Point(padX, lblPageTitle.Bottom + ScalePx(4));
                lblGreeting.Size = new Size(greetingW, MeasureTextHeight(lblGreeting, greetingW, ScalePx(36)));
                badgeApprovalStatus.Location = new Point(lblGreeting.Right + ScalePx(10), lblGreeting.Top + Math.Max(0, (lblGreeting.Height - badgeApprovalStatus.Height) / 2));

                int statusW = Math.Clamp(availW - leftHeaderW - ScalePx(12), 1, ScalePx(360));
                lblReloadStatus.TextAlign = ContentAlignment.TopRight;
                if (statusW < ScalePx(240))
                {
                    statusW = availW;
                    lblReloadStatus.Location = new Point(padX, Math.Max(lblGreeting.Bottom, btnTaiLai.Bottom) + ScalePx(4));
                }
                else
                {
                    lblReloadStatus.Location = new Point(Content.ClientSize.Width - padX - statusW, btnTaiLai.Bottom + ScalePx(4));
                }
                lblReloadStatus.Size = new Size(statusW, MeasureTextHeight(lblReloadStatus, statusW, ScalePx(22), multiLine: true));

                int subtitleY = Math.Max(lblGreeting.Bottom, lblReloadStatus.Bottom) + ScalePx(4);
                lblPageSubtitle.Location = new Point(padX, subtitleY);
                lblPageSubtitle.Size = new Size(availW, MeasureTextHeight(lblPageSubtitle, availW, ScalePx(22), multiLine: true));
            }

            pnlHeaderDivider.Location = new Point(0, lblPageSubtitle.Bottom + ScalePx(10));
            pnlHeaderDivider.Size = new Size(Content.ClientSize.Width, Math.Max(1, ScalePx(1)));
            pnlHeader.Height = pnlHeaderDivider.Bottom;

            // Khoi ho so nhan vien 8 dong: tinh chieu cao moi dong theo font va DPI thuc te.
            pnlBody.Padding = ScalePadding(narrow ? 14 : 40, 8, narrow ? 14 : 40, 8);
            pnlProfileCard.Padding = ScalePadding(narrow ? 12 : 20, 8, narrow ? 12 : 20, 8);
            float fieldPct = narrow ? 42F : 36F;
            tblProfile.ColumnStyles[0].Width = fieldPct;
            tblProfile.ColumnStyles[1].Width = 100F - fieldPct;

            int cardInnerW = Math.Max(ScalePx(200), availW - pnlProfileCard.Padding.Horizontal);
            int col0W = (int)(cardInnerW * fieldPct / 100F) - ScalePx(4);
            int col1W = Math.Max(ScalePx(120), cardInnerW - col0W - ScalePx(10));
            Label[] fieldLabels = [lblField0, lblField1, lblField2, lblField3, lblField4, lblField5, lblField6, lblField7];
            Label[] valueLabels = [lblValue0, lblValue1, lblValue2, lblValue3, lblValue4, lblValue5, lblValue6, lblValue7];
            int rowH = ScalePx(30);
            for (int i = 0; i < 8; i++)
            {
                int h0 = MeasureTextHeight(fieldLabels[i], col0W, ScalePx(22));
                int h1 = MeasureTextHeight(valueLabels[i], col1W, ScalePx(22));
                rowH = Math.Max(rowH, Math.Max(h0, h1) + ScalePx(8));
            }
            tblProfile.RowStyles.Clear();
            for (int i = 0; i < 8; i++)
                tblProfile.RowStyles.Add(new RowStyle(SizeType.Absolute, rowH));
            pnlProfileCard.Height = rowH * 8 + pnlProfileCard.Padding.Vertical + ScalePx(6);

            // Khoi giam sat cam bien WiFi CSI.
            pnlMonitoringSpacer.Height = ScalePx(10);
            pnlMonitoring.Padding = ScalePadding(14, 10, 14, 10);
            int monInnerW = Math.Max(ScalePx(200), availW - pnlMonitoring.Padding.Horizontal);

            int monTitleH = MeasureTextHeight(lblMonitoringTitle, Math.Max(120, monInnerW - badgeMonitoringState.Width - ScalePx(12)), ScalePx(24));
            lblMonitoringTitle.SetBounds(0, 0, Math.Max(120, monInnerW - badgeMonitoringState.Width - ScalePx(12)), monTitleH);
            badgeMonitoringState.Location = new Point(monInnerW - badgeMonitoringState.Width, Math.Max(0, (monTitleH - badgeMonitoringState.Height) / 2));
            int monSumH = MeasureTextHeight(lblMonitoringSummary, monInnerW, ScalePx(22), multiLine: true);
            lblMonitoringSummary.SetBounds(0, monTitleH + ScalePx(4), monInnerW, monSumH);
            pnlMonitoringHeader.Height = lblMonitoringSummary.Bottom + ScalePx(8);

            SizeButtonToText(btnLamMoiSuKien, 128, 34);
            SizeButtonToText(btnXacNhanCanhBao, 188, 34);
            SizeButtonToText(btnTruyCapKhanCap, 184, 34);

            int monBtnY = ScalePx(8);
            int monBtnGap = ScalePx(10);
            btnLamMoiSuKien.Location = new Point(0, monBtnY);
            if (btnLamMoiSuKien.Right + monBtnGap + btnXacNhanCanhBao.Width <= monInnerW)
            {
                btnXacNhanCanhBao.Location = new Point(btnLamMoiSuKien.Right + monBtnGap, monBtnY);
            }
            else
            {
                monBtnY = btnLamMoiSuKien.Bottom + ScalePx(8);
                btnXacNhanCanhBao.Location = new Point(0, monBtnY);
            }

            int maxMonBottom = Math.Max(btnLamMoiSuKien.Bottom, btnXacNhanCanhBao.Bottom);
            if (btnTruyCapKhanCap.Visible)
            {
                btnTruyCapKhanCap.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                if (monBtnY == ScalePx(8) && btnXacNhanCanhBao.Right + monBtnGap + btnTruyCapKhanCap.Width <= monInnerW)
                    btnTruyCapKhanCap.Location = new Point(monInnerW - btnTruyCapKhanCap.Width, monBtnY);
                else
                    btnTruyCapKhanCap.Location = new Point(0, maxMonBottom + ScalePx(8));
                maxMonBottom = Math.Max(maxMonBottom, btnTruyCapKhanCap.Bottom);
            }
            pnlMonitoringActions.Height = maxMonBottom + ScalePx(6);

            int minGridBodyH = grdSuKienPhong.ColumnHeadersHeight + grdSuKienPhong.RowTemplate.Height * 4 + ScalePx(8);
            pnlMonitoring.Height = Math.Max(
                ScalePx(270),
                pnlMonitoringHeader.Height + pnlMonitoringActions.Height + minGridBodyH + pnlMonitoring.Padding.Vertical + ScalePx(8));

            // Vung thong bao quyen va cac nut chuc nang chan trang.
            pnlAccessBanner.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            pnlAccessBanner.Padding = ScalePadding(14, 8, 14, 8);
            int bannerInnerW = Math.Max(ScalePx(200), availW - pnlAccessBanner.Padding.Horizontal);
            int noticeH = MeasureTextHeight(lblAccessNotice, bannerInnerW, ScalePx(24), multiLine: true);
            pnlAccessBanner.Location = new Point(padX, ScalePx(6));
            pnlAccessBanner.Size = new Size(availW, Math.Max(ScalePx(48), noticeH + pnlAccessBanner.Padding.Vertical + ScalePx(4)));

            SizeButtonToText(btnDangXuat, 144, 42);
            SizeButtonToText(btnQuanTri, 192, 42);
            SizeButtonToText(btnGuiQuanSat, 260, 42);
            SizeButtonToText(handoffs, 144, 42);
            SizeButtonToText(console, 128, 42);

            btnDangXuat.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            btnQuanTri.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            btnGuiQuanSat.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            int btnY = pnlAccessBanner.Bottom + ScalePx(10);
            int btnGap = ScalePx(12);
            btnDangXuat.Location = new Point(padX, btnY);
            int cursorX = btnDangXuat.Right + btnGap;
            int maxBottom = btnDangXuat.Bottom;

            if (btnQuanTri.Visible)
            {
                if (cursorX + btnQuanTri.Width <= padX + availW)
                {
                    btnQuanTri.Location = new Point(cursorX, btnY);
                    cursorX = btnQuanTri.Right + btnGap;
                }
                else
                {
                    btnY = maxBottom + ScalePx(8);
                    btnQuanTri.Location = new Point(padX, btnY);
                    cursorX = btnQuanTri.Right + btnGap;
                }
                maxBottom = Math.Max(maxBottom, btnQuanTri.Bottom);
            }

            if (btnGuiQuanSat.Visible)
            {
                if (cursorX + btnGuiQuanSat.Width <= padX + availW)
                {
                    btnGuiQuanSat.Location = new Point(padX + availW - btnGuiQuanSat.Width, btnY);
                }
                else
                {
                    btnY = maxBottom + ScalePx(8);
                    btnGuiQuanSat.Location = new Point(padX, btnY);
                }
                maxBottom = Math.Max(maxBottom, btnGuiQuanSat.Bottom);
            }

            if (handoffs.Visible)
            {
                int handoffX = btnGuiQuanSat.Visible ? btnGuiQuanSat.Right + btnGap : cursorX;
                if (handoffX + handoffs.Width > padX + availW)
                {
                    handoffX = padX;
                    btnY = maxBottom + ScalePx(8);
                }
                handoffs.Location = new Point(handoffX, btnY);
                maxBottom = Math.Max(maxBottom, handoffs.Bottom);
            }

            if (console.Visible)
            {
                int x = handoffs.Visible ? handoffs.Right + btnGap : cursorX;
                if (x + console.Width > padX + availW ||
                    btnGuiQuanSat.Visible && btnGuiQuanSat.Top == btnY && x + console.Width > btnGuiQuanSat.Left)
                {
                    x = padX;
                    btnY = maxBottom + ScalePx(8);
                }
                console.Location = new Point(x, btnY);
                maxBottom = Math.Max(maxBottom, console.Bottom);
            }
            pnlBottom.Height = maxBottom + ScalePx(14);
        }
        finally
        {
            pnlAccessBanner.ResumeLayout(true);
            pnlBottom.ResumeLayout(true);
            pnlMonitoringActions.ResumeLayout(true);
            pnlMonitoringHeader.ResumeLayout(true);
            pnlMonitoring.ResumeLayout(true);
            tblProfile.ResumeLayout(true);
            pnlProfileCard.ResumeLayout(true);
            pnlBody.ResumeLayout(true);
            pnlHeader.ResumeLayout(true);
            applyingLayout = false;
        }
    }

    // Tai danh sach su kien WiFi CSI moi nhat theo khoa cua nguoi dung (hoac toan vien khi bat Break-glass).
    private async Task LoadEventsAsync()
    {
        if (currentUser is null || !IsAuthorized(currentUser)) return;
        btnLamMoiSuKien.Enabled = false;
        try
        {
            // events la danh sach ma LoadEventsAsync dua vao bang va tong ket.
            var events = await monitoringService.GetLatestEventsAsync(currentUser, breakGlassActive);
            grdSuKienPhong.Rows.Clear();

            // fallCount dem cac su kien nghi ngo te chua duoc tiep nhan trong LoadEventsAsync.
            int fallCount = 0;
            foreach (var ev in events)
            {
                if (ev.EventType == "possible-fall" && !ev.Acknowledged) fallCount++;
                // typeLabel va stateLabel la noi dung hien thi cho dong su kien hien tai.
                string typeLabel = ev.EventType switch
                {
                    "possible-fall" => "CẢNH BÁO TÉ NGÃ",
                    "sensor-offline" => "Mất kết nối cảm biến",
                    "normal-motion" => "Chuyển động bình thường",
                    _ => ev.EventType
                };
                string stateLabel = ev.Acknowledged ? $"Đã tiếp nhận ({ev.AcknowledgedBy})" : "Chưa xử lý";
                // rowIndex giup LoadEventsAsync dinh dang dung dong vua them.
                int rowIndex = grdSuKienPhong.Rows.Add(
                    ev.EventId,
                    ev.RoomId,
                    ev.Department,
                    typeLabel,
                    $"{ev.Confidence:P0}",
                    ev.OccurredAt.LocalDateTime.ToString("HH:mm:ss dd/MM"),
                    stateLabel);
                grdSuKienPhong.Rows[rowIndex].Height = grdSuKienPhong.RowTemplate.Height;

                if (ev.EventType == "possible-fall" && !ev.Acknowledged)
                {
                    grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.BackColor = UiTheme.DangerBg;
                    grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.ForeColor = UiTheme.DangerText;
                    grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.SelectionBackColor = Color.FromArgb(0xFE, 0xCA, 0xCA);
                    grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.SelectionForeColor = UiTheme.DangerPressed;
                    grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.Font = fallHighlightFont;
                }
            }

            badgeMonitoringState.Tone = fallCount > 0 ? StatusBadgeTone.Alert : StatusBadgeTone.Approved;
            badgeMonitoringState.Text = fallCount > 0 ? $"{fallCount} cảnh báo" : "Ổn định";
            lblMonitoringSummary.ForeColor = fallCount > 0 ? UiTheme.DangerText : UiTheme.SuccessText;
            lblMonitoringSummary.Text = fallCount > 0
                ? $"Cảnh báo khẩn: Phát hiện {fallCount} sự kiện nghi ngờ té ngã chưa tiếp nhận!"
                : $"Hệ thống ổn định • Đang hiển thị {events.Count} bản ghi cảm biến WiFi CSI.";
        }
        finally
        {
            btnLamMoiSuKien.Enabled = IsAuthorized(currentUser);
            pnlBody.AutoScrollPosition = Point.Empty;
        }
    }

    // Xac nhan da tiep nhan xu ly su kien dang chon tren bang giam sat.
    private async Task AcknowledgeSelectedAsync()
    {
        if (currentUser is null || grdSuKienPhong.CurrentRow is null) return;
        // AcknowledgeSelectedAsync dung eventId de gui xac nhan va roomId de hoi nguoi dung.
        string eventId = Convert.ToString(grdSuKienPhong.CurrentRow.Cells["colEventId"].Value) ?? "";
        string roomId = Convert.ToString(grdSuKienPhong.CurrentRow.Cells["colRoomId"].Value) ?? "";
        if (string.IsNullOrEmpty(eventId)) return;

        if (MessageBox.Show(this, $"Xác nhận đã tiếp nhận kiểm tra sự kiện tại {roomId} ({eventId})?",
                "Xác nhận tiếp nhận cảnh báo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        if (await monitoringService.AcknowledgeEventAsync(eventId, currentUser))
            await LoadEventsAsync();
    }

    // Bat/tat che do truy cap khan cap Break-glass de xem canh bao lien khoa (kem canh bao kiem toan).
    private async Task ToggleBreakGlassAsync()
    {
        if (currentUser is null) return;
        if (!breakGlassActive)
        {
            var confirm = MessageBox.Show(this,
                "Kích hoạt chế độ Truy cập khẩn cấp (Break-glass) sẽ mở rộng phạm vi xem cảnh báo sang các khoa khác và ghi nhận vào nhật ký kiểm toán.\n\nBạn có chắc chắn muốn kích hoạt?",
                "Cảnh báo kiểm toán Break-glass", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;
            breakGlassActive = true;
            btnTruyCapKhanCap.Text = "Tắt Break-glass";
            btnTruyCapKhanCap.Variant = HospitalButtonVariant.Danger;
        }
        else
        {
            ResetBreakGlassButton();
        }
        await LoadEventsAsync();
    }

    // Dua nut Break-glass ve trang thai mac dinh.
    private void ResetBreakGlassButton()
    {
        breakGlassActive = false;
        btnTruyCapKhanCap.Text = "Truy cập khẩn cấp";
        btnTruyCapKhanCap.Variant = HospitalButtonVariant.Secondary;
    }

    // Tai lai ho so tu API/CSDL de nguoi dung biet ngay khi tai khoan vua duoc admin duyet.
    private async Task ReloadProfileAsync()
    {
        if (currentUser is null) return;
        if (authService is null)
        {
            lblReloadStatus.ForeColor = Color.FromArgb(169, 110, 22);
            lblReloadStatus.Text = "Chế độ ngoại tuyến không thể tải lại từ máy chủ.";
            return;
        }

        btnTaiLai.Enabled = false;
        UseWaitCursor = true;
        lblReloadStatus.ForeColor = Color.FromArgb(88, 102, 122);
        lblReloadStatus.Text = "Đang kiểm tra trạng thái mới nhất...";

        try
        {
            var result = await authService.RefreshProfileAsync(currentUser);
            if (result.Success && result.User is not null)
            {
#if Worker_CLIENT
                if (!Program.CanOpenWorker(result.User))
                {
                    Close();
                    return;
                }
#endif
                BindUser(result.User);
                if (IsAuthorized(result.User))
                    await LoadEventsAsync();

                string summary = IsApprovedDoctor(result.User)
                    ? "Đã duyệt Bác sĩ"
                    : result.User.ApprovalStatus == "APPROVED"
                        ? "Đã duyệt"
                        : result.User.ApprovalStatus == "REJECTED"
                            ? "Đã từ chối"
                            : "Đang chờ duyệt";
                lblReloadStatus.ForeColor = Green;
                lblReloadStatus.Text = $"Đã cập nhật lúc {DateTime.Now:HH:mm:ss} ({summary}).";
            }
            else
            {
                lblReloadStatus.ForeColor = Red;
                lblReloadStatus.Text = result.Message;
            }
        }
        finally
        {
            btnTaiLai.Enabled = true;
            UseWaitCursor = false;
        }
    }

    // Mo cua so quan tri (AdminDashboardForm) neu nguoi dung hien tai la admin.
    // v0.9.0 - Admin path API-only: khong tao AdminService voi UserRepository truc tiep, chi su dung adminService da inject
    private async Task OpenAdminAsync()
    {
        if (currentUser is not { IsAdmin: true } admin) return;
        if (adminService is not { } service)
        {
            MessageBox.Show(this, "Dịch vụ quản trị chưa sẵn sàng.", "Quản trị", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (service is HospitalApiClient api && !await AdminDashboardForm.SelectAppointmentAsync(this, api)) return;
        using var form = new AdminDashboardForm(admin, service, standaloneSession: false);
        form.ShowDialog(this);
        if (form.LogoutRequested)
            Close();
    }

    // Mo cua so gui thong tin va quan sat benh nhan danh cho Bac si da duoc duyet.
    private void OpenPatientObservation()
    {
        if (!IsApprovedDoctor(currentUser)) return;
        var observationService = (authService as IDoctorObservationService)
            ?? (adminService as IDoctorObservationService);
        if (observationService is null) return;

        using var form = new PatientObservationForm(currentUser!, observationService, authService as HospitalApiClient);
        form.ShowDialog(this);
    }

    private void OpenImagingStudies()
    {
        if (!IsApprovedDoctor(currentUser) || authService is not HospitalApiClient api) return;
        using var form = new ImagingStudiesForm(api, ClinicalKeyFile.Choose);
        form.ShowDialog(this);
    }

    // Chuyen ma vai tro noi bo sang ten tieng Viet de hien thi tren giao dien.
    private static string FormatRole(string? role) => role switch
    {
        "Doctor" => "Bác sĩ",
        "Nurse" => "Điều dưỡng",
        _ => "Chưa chọn"
    };
}

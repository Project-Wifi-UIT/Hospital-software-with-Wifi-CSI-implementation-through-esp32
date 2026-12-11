// Man hinh chinh Quan tri vien (AdminDashboardForm): thong tin co ban Admin, danh sach log he thong, kiem tra chi tiet, duyet va quan ly tai khoan.
// Ke thua AppForm, dong bo bang mau xanh-trang, font Segoe UI va tu dong sap xep lai bo cuc khi thu nho duoi 800px.
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class AdminDashboardForm : AppForm
{
    private readonly User admin;
    private readonly IAdminService? adminService;
    private readonly IAdminLogService? logService;
    private readonly IUserManagementService? userManagementService;
    private readonly bool standaloneSession;
    private readonly Font boldRowFont;
    private readonly bool initialized;
    private bool applyingLayout;
    private bool loadingLogs;
    private bool reloadLogsRequested;
    private IReadOnlyList<AdminSystemLogEntry> allLogs = [];
    private IReadOnlyList<AdminSystemLogEntry> displayedLogs = [];

    // Cho phep kiem tra tu ben ngoai xem Admin da chon Dang xuat hay chua.
    public bool LogoutRequested { get; private set; }

    internal static async Task<bool> SelectAppointmentAsync(Form parent, HospitalApiClient client)
    {
        try
        {
            var access = await client.GetAccountAccessAsync();
            if (!access.Scoped) return true;
            if (access.Appointments.Length == 0)
                throw new InvalidOperationException("Tài khoản chưa được bổ nhiệm quyền quản lý tài khoản.");
            var selected = access.Appointments[0];
            if (access.Appointments.Length > 1)
            {
                using var dialog = new Form { Text = "Chọn bổ nhiệm quản lý tài khoản", StartPosition = FormStartPosition.CenterParent,
                    ClientSize = new Size(420, 100), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
                var options = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = access.Appointments };
                var accept = new Button { Text = "Chọn", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
                dialog.Controls.Add(options);
                dialog.Controls.Add(accept);
                dialog.AcceptButton = accept;
                if (dialog.ShowDialog(parent) != DialogResult.OK || options.SelectedItem is not AccountAppointment appointment) return false;
                selected = appointment;
            }
            client.AccountAppointmentId = selected.Id;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(parent, ex.Message, "Quản lý tài khoản");
            return false;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Admin appointment lookup failed: {0}", ex);
            if (!parent.IsDisposed)
                MessageBox.Show(parent, "Không thể tải bổ nhiệm quản lý tài khoản. Vui lòng thử lại.", "Quản lý tài khoản");
            return false;
        }
    }

    protected override bool StretchContent => true;

    public AdminDashboardForm(
        User admin,
        IAdminService? adminService = null,
        IAdminLogService? logService = null,
        IUserManagementService? userManagementService = null,
        bool standaloneSession = false)
    {
        this.admin = admin ?? throw new ArgumentNullException(nameof(admin));
        this.adminService = adminService;
        this.logService = logService;
        this.userManagementService = userManagementService ?? adminService as IUserManagementService;
        this.standaloneSession = standaloneSession;
        boldRowFont = new Font("Segoe UI", 9.25F, FontStyle.Bold);

        InitializeComponent();
        initialized = true;

        // An account-management appointment does not grant access to system audit logs.
        tblLogFilters.Visible = grdLogs.Visible = btnKiemTraLog.Visible = logService is not null;
        btnLamMoiLog.Enabled = logService is not null;
        btnQuanLyTaiKhoan.Enabled = this.userManagementService is not null;
        BindAdminProfile();

        btnLamMoiLog.Click += async (_, _) => await LoadLogsAsync();
        btnKiemTraLog.Click += async (_, _) => await InspectSelectedLogAsync();
        btnDuyetTaiKhoan.Click += async (_, _) => await OpenApprovalQueueAsync();
        btnQuanLyTaiKhoan.Click += async (_, _) => await OpenAccountManagementAsync();
        btnDangXuat.Click += (_, _) => ConfirmLogout();

        txtTimKiemLog.TextChanged += (_, _) => ApplyFilter();
        cboLocMucDo.SelectedIndexChanged += (_, _) => ApplyFilter();
        cboLocTrangThai.SelectedIndexChanged += (_, _) => ApplyFilter();
        grdLogs.SelectionChanged += (_, _) => SyncSelectionButtons();
        grdLogs.CellDoubleClick += async (_, e) => { if (e.RowIndex >= 0) await InspectSelectedLogAsync(); };
        Shown += async (_, _) => await LoadLogsAsync();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1260, 860, 640, 560, enlargeOnHiRes: true);
        ApplyResponsiveLayout();
    }

    protected override void ApplyDpiScale()
    {
        base.ApplyDpiScale();
        ScaleDataGridView(grdLogs, Math.Max(1f, DeviceDpi / 96f), header96: 40, row96: 36);
        ApplyResponsiveLayout();
    }

    protected override void OnResponsiveLayoutChanged() => ApplyResponsiveLayout();

    // Do thong tin co ban cua Admin dang dang nhap: Ho va ten, Ma so (StaffId) va So dien thoai (Phone).
    private void BindAdminProfile()
    {
        lblAdminNameValue.Text = string.IsNullOrWhiteSpace(admin.FullName) ? "Quản trị viên" : admin.FullName;
        lblAdminStaffIdValue.Text = string.IsNullOrWhiteSpace(admin.StaffId) ? "N/A" : admin.StaffId;
        lblAdminPhoneValue.Text = string.IsNullOrWhiteSpace(admin.Phone) ? "Chưa cập nhật" : admin.Phone;
        lblPageSubtitle.Text = standaloneSession
            ? "Phiên quản trị độc lập (Tailscale) • Giám sát nhật ký hệ thống, phê duyệt nhân sự và quản lý tài khoản."
            : "Trung tâm điều hành quản trị • Giám sát nhật ký hệ thống, phê duyệt nhân sự và quản lý tài khoản.";
    }

    // Tai danh sach log he thong tu dich vu (hien dang dung SimulatedAdminLogService, san sang thay bang HTTP API).
    internal async Task LoadLogsAsync()
    {
        const string refreshFailure = "Không thể tải nhật ký. Vui lòng thử lại.";
        if (IsDisposed) return;
        if (loadingLogs)
        {
            reloadLogsRequested = true;
            return;
        }
        if (logService is null)
        {
            lblLogSummary.ForeColor = Navy;
            lblLogSummary.Text = "Nhật ký máy chủ chưa khả dụng trong bảng quản trị này.";
            return;
        }
        loadingLogs = true;
        btnLamMoiLog.Enabled = false;
        UseWaitCursor = true;
        try
        {
            do
            {
                reloadLogsRequested = false;
                try
                {
                    var logs = await logService.GetLogsAsync(admin);
                    if (IsDisposed) return;
                    allLogs = logs;
                    ApplyFilter();
                    if (lblThongBao.Text == refreshFailure)
                        ShowStatus("", isError: false);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceError("Admin log refresh failed: {0}", ex);
                    if (!IsDisposed)
                        ShowStatus(refreshFailure, isError: true);
                }
            } while (reloadLogsRequested && !IsDisposed);
        }
        finally
        {
            loadingLogs = false;
            if (!IsDisposed)
            {
                btnLamMoiLog.Enabled = true;
                UseWaitCursor = false;
            }
        }
    }

    // Loc danh sach log theo tu khoa, muc do va trang thai roi hien thi len DataGridView.
    private void ApplyFilter()
    {
        string keyword = txtTimKiemLog.Text.Trim();
        string? severityFilter = cboLocMucDo.SelectedIndex switch
        {
            1 => "INFO",
            2 => "WARNING",
            3 => "CRITICAL",
            _ => null
        };
        string? statusFilter = cboLocTrangThai.SelectedIndex switch
        {
            1 => "SUCCESS",
            2 => "DENIED",
            3 => "FAILED",
            _ => null
        };

        displayedLogs = allLogs.Where(log =>
        {
            if (!string.IsNullOrEmpty(keyword))
            {
                bool match = log.LogId.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || log.ActorStaffId.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || log.ActorName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || log.Action.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || log.IpAddress?.Contains(keyword, StringComparison.OrdinalIgnoreCase) == true
                             || log.Endpoint.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || log.Summary.Contains(keyword, StringComparison.OrdinalIgnoreCase);
                if (!match) return false;
            }
            if (severityFilter is not null && !string.Equals(log.Severity, severityFilter, StringComparison.OrdinalIgnoreCase))
                return false;
            if (statusFilter is not null && !string.Equals(log.Status, statusFilter, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }).ToList();

        grdLogs.Rows.Clear();
        foreach (var log in displayedLogs)
        {
            string actorText = $"{log.ActorName} ({log.ActorStaffId})";
            string severityText = LogDetailForm.FormatSeverity(log.Severity);
            string statusText = LogDetailForm.FormatStatus(log.Status);

            int rowIndex = grdLogs.Rows.Add(
                log.LogId,
                log.Timestamp.LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss"),
                actorText,
                log.Action,
                severityText,
                statusText);

            var row = grdLogs.Rows[rowIndex];
            row.Height = grdLogs.RowTemplate.Height;
            row.Tag = log;

            bool critical = string.Equals(log.Severity, "CRITICAL", StringComparison.OrdinalIgnoreCase);
            if (critical)
            {
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 238, 240);
                row.DefaultCellStyle.ForeColor = Red;
                row.DefaultCellStyle.Font = boldRowFont;
            }
            else if (string.Equals(log.Severity, "WARNING", StringComparison.OrdinalIgnoreCase))
            {
                row.Cells["colSeverity"].Style.ForeColor = Color.FromArgb(169, 110, 22);
                row.Cells["colSeverity"].Style.Font = boldRowFont;
            }
            else
            {
                row.Cells["colSeverity"].Style.ForeColor = Color.FromArgb(14, 98, 214);
            }

            if (critical || string.Equals(log.Status, "DENIED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(log.Status, "FAILED", StringComparison.OrdinalIgnoreCase))
            {
                row.Cells["colStatus"].Style.ForeColor = Red;
                row.Cells["colStatus"].Style.Font = boldRowFont;
            }
            else if (string.Equals(log.Status, "SUCCESS", StringComparison.OrdinalIgnoreCase))
            {
                row.Cells["colStatus"].Style.ForeColor = Green;
            }
        }

        int criticalCount = allLogs.Count(l => string.Equals(l.Severity, "CRITICAL", StringComparison.OrdinalIgnoreCase));
        lblLogSummary.ForeColor = criticalCount > 0 ? Navy : Green;
        lblLogSummary.Text =
            $"Nhật ký hệ thống: Tổng {allLogs.Count} bản ghi  •  Đang hiển thị: {displayedLogs.Count}  •  Cảnh báo nghiêm trọng: {criticalCount}";

        SyncSelectionButtons();
    }

    private void SyncSelectionButtons()
    {
        bool hasSelection = grdLogs.CurrentRow?.Tag is AdminSystemLogEntry;
        btnKiemTraLog.Enabled = hasSelection;
    }

    // Mo cua so LogDetailForm de kiem tra toan bo thong tin chi tiet cua dong log dang chon.
    private async Task InspectSelectedLogAsync()
    {
        if (logService is null || grdLogs.CurrentRow?.Tag is not AdminSystemLogEntry selected)
        {
            ShowStatus("Vui lòng chọn một dòng nhật ký trong bảng trước khi bấm Kiểm tra.", isError: true);
            return;
        }

        AdminSystemLogEntry latest;
        try
        {
            latest = await logService.GetLogByIdAsync(admin, selected.LogId) ?? selected;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Admin log lookup failed: {0}", ex);
            if (!IsDisposed)
                ShowStatus("Không thể tải chi tiết nhật ký. Vui lòng thử lại.", isError: true);
            return;
        }
        if (IsDisposed) return;
        using var detailForm = new LogDetailForm(latest);
        detailForm.ShowDialog(this);
    }

    // Mo man hinh Duyet tai khoan cho duyet (AdminForm hien co) va ghi nhan ket qua vao log phien.
    private async Task OpenApprovalQueueAsync()
    {
        if (adminService is null)
        {
            ShowStatus("Dịch vụ phê duyệt yêu cầu (Admin API) chưa sẵn sàng ở chế độ hiện tại.", isError: true);
            return;
        }

        var decisions = new List<ApprovalSessionLog>();
        using var approvalForm = new AdminForm(admin, adminService, standaloneSession: false);
        if (logService is not null)
            approvalForm.DecisionRecorded += decisions.Add;
        approvalForm.ShowDialog(this);

        if (logService is not null)
        {
            bool logWriteFailed = false;
            foreach (var decisionLog in decisions)
            {
                try
                {
                    await logService.RecordActionAsync(
                        admin,
                        decisionLog.Decision == "APPROVED" ? "Phê duyệt tài khoản nhân sự" : "Từ chối hồ sơ đăng ký",
                        "INFO",
                        "SUCCESS",
                        $"POST /api/admin/users/{decisionLog.TargetUserId}/decision",
                        $"Quản trị viên {decisionLog.AdminStaffId} xử lý {decisionLog.Decision} cho {decisionLog.TargetStaffId} ({decisionLog.TargetName}).",
                        System.Text.Json.JsonSerializer.Serialize(new
                        {
                            targetUserId = decisionLog.TargetUserId,
                            targetStaffId = decisionLog.TargetStaffId,
                            targetName = decisionLog.TargetName,
                            decision = decisionLog.Decision,
                            approvedRole = string.IsNullOrWhiteSpace(decisionLog.ApprovedRole) ? "N/A" : decisionLog.ApprovedRole
                        }),
                        "Đã cập nhật trạng thái phê duyệt qua AdminForm.");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceError("Admin approval log write failed: {0}", ex);
                    logWriteFailed = true;
                }
            }
            if (logWriteFailed && !IsDisposed)
                ShowStatus("Không thể ghi nhật ký phê duyệt.", isError: true);
        }

        await LoadLogsAsync();

    }

    // Mo trang UI rieng Quan ly, Chan & Xoa tai khoan (AccountManagementForm).
    private async Task OpenAccountManagementAsync()
    {
        if (userManagementService is null) return;
        using var accountForm = new AccountManagementForm(admin, userManagementService);
        accountForm.ShowDialog(this);
        await LoadLogsAsync();

    }

    // Xac nhan va thuc hien dang xuat an toan ve man hinh dang nhap.
    private void ConfirmLogout()
    {
        var confirm = MessageBox.Show(this,
            "Bạn có chắc chắn muốn đăng xuất khỏi phiên Quản trị hệ thống?",
            "Xác nhận đăng xuất",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes) return;

        LogoutRequested = true;
        Close();
    }

    // Sap xep lai khoi thong tin Admin, thanh loc log va cum nut chuc nang theo DPI hien tai va chieu rong cua so.
    private void ApplyResponsiveLayout()
    {
        if (!initialized || applyingLayout) return;
        applyingLayout = true;

        bool narrow = IsNarrowWindow;
        int padX = ScalePx(narrow ? 14 : 36);
        int availW = Math.Max(ScalePx(260), Content.ClientSize.Width - padX * 2);

        pnlHeader.SuspendLayout();
        tblAdminInfo.SuspendLayout();
        tblLogFilters.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlBottom.SuspendLayout();
        try
        {
            SizeButtonToText(btnDangXuat, 136, 40);
            btnDangXuat.Location = new Point(Content.ClientSize.Width - padX - btnDangXuat.Width, ScalePx(16));

            int titleWidth = Math.Max(ScalePx(200), btnDangXuat.Left - padX - ScalePx(12));
            lblKicker.Location = new Point(padX, ScalePx(14));
            lblKicker.Size = new Size(titleWidth, MeasureTextHeight(lblKicker, titleWidth, ScalePx(18)));

            lblPageTitle.Location = new Point(padX, lblKicker.Bottom + ScalePx(2));
            lblPageTitle.Size = new Size(titleWidth, MeasureTextHeight(lblPageTitle, titleWidth, ScalePx(36)));

            int subtitleTop = Math.Max(lblPageTitle.Bottom, btnDangXuat.Bottom) + ScalePx(4);
            lblPageSubtitle.Location = new Point(padX, subtitleTop);
            lblPageSubtitle.Size = new Size(availW, MeasureTextHeight(lblPageSubtitle, availW, ScalePx(22), multiLine: true));

            // Khoi thong tin co ban Admin: do chieu cao chu thuc te theo DPI de khong bao gio bi cat dong tieu de hoac gia tri.
            pnlAdminInfoCard.Padding = ScalePadding(14, 10, 14, 10);
            int infoInnerW = Math.Max(ScalePx(180), availW - pnlAdminInfoCard.Padding.Horizontal);
            int colInnerW = Math.Max(1, narrow ? infoInnerW : infoInnerW * 30 / 100 - ScalePx(12));

            int capH = Math.Max(MeasureTextHeight(lblAdminNameCaption, colInnerW, ScalePx(18), multiLine: true),
                Math.Max(MeasureTextHeight(lblAdminStaffIdCaption, colInnerW, ScalePx(18), multiLine: true),
                    MeasureTextHeight(lblAdminPhoneCaption, colInnerW, ScalePx(18), multiLine: true)));
            int valH = Math.Max(MeasureTextHeight(lblAdminNameValue, colInnerW, ScalePx(24), multiLine: true),
                Math.Max(MeasureTextHeight(lblAdminStaffIdValue, colInnerW, ScalePx(24), multiLine: true),
                    MeasureTextHeight(lblAdminPhoneValue, colInnerW, ScalePx(24), multiLine: true)));
            lblAdminNameCaption.Height = lblAdminStaffIdCaption.Height = lblAdminPhoneCaption.Height = capH;

            Padding infoCellPad = narrow ? ScalePadding(0, 2, 0, 2) : ScalePadding(0, 0, 12, 0);
            pnlInfoName.Padding = infoCellPad;
            pnlInfoStaffId.Padding = infoCellPad;
            pnlInfoPhone.Padding = narrow ? ScalePadding(0, 2, 0, 2) : Padding.Empty;

            int infoCellH = capH + valH + ScalePx(10);

            tblAdminInfo.Controls.Clear();
            tblAdminInfo.ColumnStyles.Clear();
            tblAdminInfo.RowStyles.Clear();

            if (narrow)
            {
                tblAdminInfo.ColumnCount = 1;
                tblAdminInfo.RowCount = 3;
                tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                tblAdminInfo.RowStyles.Add(new RowStyle(SizeType.Absolute, infoCellH));
                tblAdminInfo.RowStyles.Add(new RowStyle(SizeType.Absolute, infoCellH));
                tblAdminInfo.RowStyles.Add(new RowStyle(SizeType.Absolute, infoCellH));

                tblAdminInfo.Controls.Add(pnlInfoName, 0, 0);
                tblAdminInfo.Controls.Add(pnlInfoStaffId, 0, 1);
                tblAdminInfo.Controls.Add(pnlInfoPhone, 0, 2);

                pnlAdminInfoCard.Location = new Point(padX, lblPageSubtitle.Bottom + ScalePx(10));
                pnlAdminInfoCard.Size = new Size(availW, infoCellH * 3 + pnlAdminInfoCard.Padding.Vertical + ScalePx(4));
            }
            else
            {
                tblAdminInfo.ColumnCount = 3;
                tblAdminInfo.RowCount = 1;
                tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
                tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
                tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
                tblAdminInfo.RowStyles.Add(new RowStyle(SizeType.Absolute, infoCellH));

                tblAdminInfo.Controls.Add(pnlInfoName, 0, 0);
                tblAdminInfo.Controls.Add(pnlInfoStaffId, 1, 0);
                tblAdminInfo.Controls.Add(pnlInfoPhone, 2, 0);

                pnlAdminInfoCard.Location = new Point(padX, lblPageSubtitle.Bottom + ScalePx(10));
                pnlAdminInfoCard.Size = new Size(availW, infoCellH + pnlAdminInfoCard.Padding.Vertical + ScalePx(4));
            }

            // Thanh tim kiem & loc Log: dung PreferredHeight va SizeButtonToText + Anchor Left|Right de can giua khong cat chu.
            SizeButtonToText(btnLamMoiLog, 112, 36, horizontalPad96: 22, verticalPad96: 12);
            int filterControlH = Math.Max(
                ScalePx(38),
                Math.Max(btnLamMoiLog.Height, Math.Max(txtTimKiemLog.PreferredHeight, Math.Max(cboLocMucDo.PreferredHeight, cboLocTrangThai.PreferredHeight))) + ScalePx(6));
            int filterRowH = filterControlH + ScalePx(6);

            txtTimKiemLog.Dock = DockStyle.None;
            cboLocMucDo.Dock = DockStyle.None;
            cboLocTrangThai.Dock = DockStyle.None;
            btnLamMoiLog.Dock = DockStyle.None;
            txtTimKiemLog.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            cboLocMucDo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            cboLocTrangThai.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            btnLamMoiLog.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            btnLamMoiLog.Height = filterControlH;

            tblLogFilters.Controls.Clear();
            tblLogFilters.ColumnStyles.Clear();
            tblLogFilters.RowStyles.Clear();

            if (narrow)
            {
                tblLogFilters.ColumnCount = 2;
                tblLogFilters.RowCount = 2;
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
                tblLogFilters.RowStyles.Add(new RowStyle(SizeType.Absolute, filterRowH));
                tblLogFilters.RowStyles.Add(new RowStyle(SizeType.Absolute, filterRowH));

                txtTimKiemLog.Margin = ScalePadding(0, 2, 8, 2);
                cboLocMucDo.Margin = ScalePadding(0, 2, 0, 2);
                cboLocTrangThai.Margin = ScalePadding(0, 2, 8, 2);
                btnLamMoiLog.Margin = ScalePadding(0, 2, 0, 2);

                tblLogFilters.Controls.Add(txtTimKiemLog, 0, 0);
                tblLogFilters.Controls.Add(cboLocMucDo, 1, 0);
                tblLogFilters.Controls.Add(cboLocTrangThai, 0, 1);
                tblLogFilters.Controls.Add(btnLamMoiLog, 1, 1);

                tblLogFilters.Location = new Point(padX, pnlAdminInfoCard.Bottom + ScalePx(10));
                tblLogFilters.Size = new Size(availW, filterRowH * 2 + ScalePx(4));
            }
            else
            {
                tblLogFilters.ColumnCount = 4;
                tblLogFilters.RowCount = 1;
                int refreshColW = btnLamMoiLog.Width + ScalePx(4);
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, refreshColW));
                tblLogFilters.RowStyles.Add(new RowStyle(SizeType.Absolute, filterRowH));

                txtTimKiemLog.Margin = ScalePadding(0, 2, 10, 2);
                cboLocMucDo.Margin = ScalePadding(0, 2, 10, 2);
                cboLocTrangThai.Margin = ScalePadding(0, 2, 10, 2);
                btnLamMoiLog.Margin = ScalePadding(0, 2, 0, 2);

                tblLogFilters.Controls.Add(txtTimKiemLog, 0, 0);
                tblLogFilters.Controls.Add(cboLocMucDo, 1, 0);
                tblLogFilters.Controls.Add(cboLocTrangThai, 2, 0);
                tblLogFilters.Controls.Add(btnLamMoiLog, 3, 0);

                tblLogFilters.Location = new Point(padX, pnlAdminInfoCard.Bottom + ScalePx(10));
                tblLogFilters.Size = new Size(availW, filterRowH);
            }

            pnlHeader.Height = (logService is null ? pnlAdminInfoCard.Bottom : tblLogFilters.Bottom) + ScalePx(10);
            pnlBody.Padding = ScalePadding(narrow ? 14 : 36, 6, narrow ? 14 : 36, 6);
            lblLogSummary.Height = MeasureTextHeight(lblLogSummary, availW, ScalePx(26));

            SizeButtonToText(btnKiemTraLog, 156, 40);
            SizeButtonToText(btnDuyetTaiKhoan, 172, 40);
            SizeButtonToText(btnQuanLyTaiKhoan, 224, 40);
            Padding actionMargin = ScalePadding(0, 0, 12, 6);
            btnKiemTraLog.Margin = actionMargin;
            btnDuyetTaiKhoan.Margin = actionMargin;
            btnQuanLyTaiKhoan.Margin = actionMargin;

            flpActions.Location = new Point(padX, ScalePx(10));
            flpActions.Width = availW;
            var prefActions = flpActions.GetPreferredSize(new Size(availW, 0));
            flpActions.Height = Math.Max(btnKiemTraLog.Height + ScalePx(6), prefActions.Height);

            lblThongBao.Location = new Point(padX, flpActions.Bottom + ScalePx(6));
            lblThongBao.Size = new Size(availW, MeasureTextHeight(lblThongBao, availW, ScalePx(22)));
            pnlBottom.Height = lblThongBao.Bottom + ScalePx(12);
        }
        finally
        {
            pnlBottom.ResumeLayout(true);
            pnlBody.ResumeLayout(true);
            tblLogFilters.ResumeLayout(true);
            tblAdminInfo.ResumeLayout(true);
            pnlHeader.ResumeLayout(true);
            applyingLayout = false;
        }
    }

    private void ShowStatus(string message, bool isError)
    {
        lblThongBao.ForeColor = isError ? Red : Green;
        lblThongBao.Text = message;
    }
}

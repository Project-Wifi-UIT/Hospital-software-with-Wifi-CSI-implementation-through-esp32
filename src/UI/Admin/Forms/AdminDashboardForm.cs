// Man hinh chinh Quan tri vien (AdminDashboardForm): thong tin co ban Admin, danh sach log he thong, kiem tra chi tiet, duyet va quan ly tai khoan.
// Ke thua AppForm, dong bo bang mau xanh-trang, font Segoe UI va tu dong sap xep lai bo cuc khi thu nho duoi 800px.
using System.Text.Json;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class AdminDashboardForm : AppForm
{
    private readonly User admin;
    private readonly IAdminService? adminService;
    private readonly IAdminLogReader? logService;
    private readonly ISessionAuditReader? sessionReader;
    private readonly HashSet<AdminSystemLogEntry> sessionLogs = new(ReferenceEqualityComparer.Instance);
    private readonly IPatientAssistantAuditReader? assistantReader;
    private bool HasLogs => logService is not null || assistantReader is not null;
    private readonly Dictionary<AdminSystemLogEntry, Guid> assistantRequests = new(ReferenceEqualityComparer.Instance);
    private static readonly JsonSerializerOptions DetailJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private string storageSummary = "";
    private int selectionVersion;
    private readonly IUserManagementService? userManagementService;
    private readonly bool standaloneSession;
    private readonly Font boldRowFont;
    private readonly bool initialized;
    private bool applyingLayout;
    private bool loadingLogs;
    private bool reloadLogsRequested;
    private const string LogDetailsUnavailable = "Không thể tải chi tiết nhật ký. Vui lòng thử lại.";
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
                throw new InvalidOperationException("Tài khoản chưa được bổ nhiệm quyền quản trị hoặc kiểm tra nhật ký.");
            var selected = access.Appointments[0];
            if (access.Appointments.Length > 1)
            {
                using var dialog = new Form { Text = "Chọn bổ nhiệm quản trị hoặc kiểm tra nhật ký", StartPosition = FormStartPosition.CenterParent,
                    ClientSize = new Size(620, 100), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
                var options = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, DataSource = access.Appointments };
                var accept = new Button { Text = "Chọn", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
                dialog.Controls.Add(options);
                dialog.Controls.Add(accept);
                dialog.AcceptButton = accept;
                if (dialog.ShowDialog(parent) != DialogResult.OK || options.SelectedItem is not AccountAppointment appointment) return false;
                selected = appointment;
            }
            client.AccountAppointmentId = selected.Id;
            client.AuditOnly = selected.Role == "AccessAuditor";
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
        IAdminLogReader? logService = null,
        IUserManagementService? userManagementService = null,
        bool standaloneSession = false)
    {
        this.admin = admin ?? throw new ArgumentNullException(nameof(admin));
        bool auditOnly = adminService is HospitalApiClient { AuditOnly: true };
        this.adminService = auditOnly ? null : adminService;
        this.logService = auditOnly ? null : logService ?? adminService as IAdminLogReader;
        sessionReader = this.logService as ISessionAuditReader ?? adminService as ISessionAuditReader;
        assistantReader = this.logService as IPatientAssistantAuditReader ?? adminService as IPatientAssistantAuditReader;
        this.userManagementService = auditOnly ? null : userManagementService ?? adminService as IUserManagementService;
        this.standaloneSession = standaloneSession;
        boldRowFont = new Font("Segoe UI", 9.25F, FontStyle.Bold);

        InitializeComponent();
        initialized = true;

        tblLogFilters.Visible = grdLogs.Visible = btnKiemTraLog.Visible = HasLogs;
        btnLamMoiLog.Enabled = HasLogs;
        cboNguonLog.Enabled = assistantReader is not null && (this.logService is not null || sessionReader is not null);
        if (this.logService is null && sessionReader is null && assistantReader is not null) cboNguonLog.SelectedIndex = 2;
        btnDuyetTaiKhoan.Enabled = !auditOnly;
        btnQuanLyTaiKhoan.Enabled = this.userManagementService is not null;
        BindAdminProfile();
        if (adminService is HospitalApiClient client)
            CsiNavigation.Attach(this, flpActions, new Button { Text = "Bảng CSI", AutoSize = true, Visible = false },
                client, ApplyResponsiveLayout);

        btnLamMoiLog.Click += async (_, _) => await LoadLogsAsync();
        btnKiemTraLog.Click += async (_, _) => await InspectSelectedLogAsync();
        btnDuyetTaiKhoan.Click += async (_, _) => await OpenApprovalQueueAsync();
        btnQuanLyTaiKhoan.Click += async (_, _) => await OpenAccountManagementAsync();
        btnDangXuat.Click += (_, _) => ConfirmLogout();

        cboNguonLog.SelectedIndexChanged += (_, _) => ApplyFilter();
        txtTimKiemLog.TextChanged += (_, _) => ApplyFilter();
        cboLocMucDo.SelectedIndexChanged += (_, _) => ApplyFilter();
        cboLocTrangThai.SelectedIndexChanged += (_, _) => ApplyFilter();
        grdLogs.SelectionChanged += (_, _) =>
        {
            selectionVersion++;
            SyncSelectionButtons();
        };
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
            ? "Phiên quản trị độc lập (Tailscale) • Nhật ký thao tác, phê duyệt nhân sự và quản lý tài khoản."
            : "Nhật ký thao tác, phê duyệt nhân sự và quản lý tài khoản.";
    }

    private static AdminSystemLogEntry MapSessionLog(SessionAuditEntry entry)
    {
        string role = entry.Patient ? "Bệnh nhân" : "Nhân viên";
        string action = entry.Login ? "Đăng nhập" : "Đăng xuất";
        string path = entry.Patient ? "/api/patient/auth/" : "/api/auth/";
        return new(entry.EventId.ToString("D"), entry.RecordedAtUtc, entry.Patient ? "BN" : "NV",
            role, "Hệ thống", action, "INFO", "SUCCESS", null,
            "POST " + path + (entry.Login ? entry.Patient ? "login" : "otp/verify" : "logout"),
            $"{role} • {action}", "", entry.Login ? "Đã mở phiên" : "Đã kết thúc phiên");
    }

    internal static AdminSystemLogEntry MapAssistantLog(string storageMode, PatientAssistantAdminAuditEntry entry)
    {
        var display = AssistantLogDisplay.From(entry);
        var payload = JsonSerializer.Serialize(new
        {
            storageMode, entry.RequestId, entry.RecordedAtUtc, entry.ResourceId, entry.PromptTopicClass,
            entry.GuardVerdict, entry.HttpStatus, entry.ResponseId, entry.Paired, entry.EvidenceAcknowledged,
            entry.ReplayProofValid, entry.Severity, entry.Status, entry.Decision, entry.Outcome
        }, DetailJson);
        return new AdminSystemLogEntry(entry.RequestId.ToString("D"), entry.RecordedAtUtc,
            "PA", "Trợ lý bệnh nhân", "Hệ thống", display.Action,
            entry.Severity, entry.Status, null, "GET /api/admin/patient-assistant/audit",
            display.Topic, payload, display.Reason);
    }

    private static async Task<T?> TryReadAsync<T>(Func<Task<T>> read) where T : class
    {
        try { return await read(); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Admin log refresh failed: {0}", ex.GetType().Name);
            return null;
        }
    }

    internal async Task LoadLogsAsync()
    {
        const string accountFailure = "Không thể tải nhật ký tài khoản.";
        const string assistantFailure = "Không thể tải nhật ký Trợ lý bệnh nhân.";
        const string refreshFailure = "Không thể tải nhật ký. Vui lòng thử lại.";
        if (IsDisposed) return;
        if (loadingLogs)
        {
            reloadLogsRequested = true;
            return;
        }
        if (!HasLogs)
        {
            lblLogSummary.ForeColor = Navy;
            lblLogSummary.Text = "Nhật ký máy chủ chưa khả dụng trong bảng quản trị này.";
            return;
        }
        loadingLogs = true;
        selectionVersion++;
        SyncSelectionButtons();
        btnLamMoiLog.Enabled = false;
        UseWaitCursor = true;
        try
        {
            do
            {
                reloadLogsRequested = false;
                var sessionsTask = sessionReader is null ? null : TryReadAsync(sessionReader.GetSessionAuditAsync);
                var accountsTask = logService is null ? null : TryReadAsync(() => logService.GetLogsAsync(admin));
                var assistantTask = assistantReader is null ? null : TryReadAsync(() => assistantReader.GetPatientAssistantAuditAsync(admin));
                var sessions = sessionsTask is null ? null : await sessionsTask;
                var accounts = accountsTask is null ? null : await accountsTask;
                var audit = assistantTask is null ? null : await assistantTask;
                if (IsDisposed) return;
                if (reloadLogsRequested) continue;

                if (audit is not null && (audit.Entries is null || audit.Entries.Any(entry => entry is null)))
                    audit = null;
                assistantRequests.Clear();
                if (audit is not null)
                {
                    foreach (var entry in audit.Entries)
                        assistantRequests.Add(MapAssistantLog(audit.StorageMode, entry), entry.RequestId);
                }
                sessionLogs.Clear();
                foreach (var session in sessions ?? []) sessionLogs.Add(MapSessionLog(session));
                allLogs = (accounts ?? []).Concat(sessionLogs).Concat(assistantRequests.Keys).OrderByDescending(log => log.Timestamp).ToArray();
                storageSummary = audit?.StorageMode switch
                {
                    "sql" => "Trợ lý: sql",
                    "memory" => "Trợ lý: memory (không lưu lâu dài)",
                    "disabled" => "Trợ lý: disabled (đã tắt)",
                    _ when assistantReader is null => "",
                    _ => "Trợ lý: không xác định"
                };
                ApplyFilter();
                bool accountsFailed = (accountsTask is not null && accounts is null) || (sessionsTask is not null && sessions is null);
                bool assistantFailed = assistantTask is not null && audit is null;
                if (accountsFailed || assistantFailed)
                    ShowStatus(accountsFailed && assistantFailed ? refreshFailure :
                        accountsFailed ? accountFailure : assistantFailure, isError: true);
                else if (lblThongBao.Text is refreshFailure or accountFailure or assistantFailure or LogDetailsUnavailable)
                    ShowStatus("", isError: false);
            } while (reloadLogsRequested && !IsDisposed);
        }
        finally
        {
            loadingLogs = false;
            if (!IsDisposed)
            {
                SyncSelectionButtons();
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

        selectionVersion++;
        displayedLogs = allLogs.Where(log =>
        {
            bool assistant = assistantRequests.ContainsKey(log);
            if ((cboNguonLog.SelectedIndex == 1 && assistant) || (cboNguonLog.SelectedIndex == 2 && !assistant))
                return false;
            if (!string.IsNullOrEmpty(keyword))
            {
                bool match = log.LogId.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || log.ActorStaffId.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || log.ActorName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || log.Action.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || log.IpAddress?.Contains(keyword, StringComparison.OrdinalIgnoreCase) == true
                             || (assistant && log.DetailPayload.Contains(keyword, StringComparison.OrdinalIgnoreCase))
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
            row.Cells[colAction.Index].ToolTipText = log.Action;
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

        int criticalCount = displayedLogs.Count(l => string.Equals(l.Severity, "CRITICAL", StringComparison.OrdinalIgnoreCase));
        lblLogSummary.ForeColor = criticalCount > 0 ? Navy : Green;
        lblLogSummary.Text = $"Hiển thị: {displayedLogs.Count}/{allLogs.Count}  •  Nghiêm trọng: {criticalCount}"
            + (storageSummary.Length == 0 ? "" : $"  •  {storageSummary}");
        lblLogSummary.Height = MeasureTextHeight(lblLogSummary, pnlBody.DisplayRectangle.Width, ScalePx(26), multiLine: true);
        UpdateLogScrollHeight();

        SyncSelectionButtons();
    }

    private void SyncSelectionButtons()
    {
        bool hasSelection = !loadingLogs && grdLogs.CurrentRow is { Selected: true, Tag: AdminSystemLogEntry };
        btnKiemTraLog.Enabled = hasSelection;
    }

    // Mo cua so LogDetailForm de kiem tra toan bo thong tin chi tiet cua dong log dang chon.
    private async Task InspectSelectedLogAsync()
    {
        if (loadingLogs || IsDisposed) return;
        if (grdLogs.CurrentRow is not { Selected: true, Tag: AdminSystemLogEntry selected })
        {
            ShowStatus("Vui lòng chọn một dòng nhật ký trong bảng trước khi bấm Kiểm tra.", isError: true);
            return;
        }

        int version = ++selectionVersion;
        bool IsCurrent() => !IsDisposed && version == selectionVersion &&
            ReferenceEquals(grdLogs.CurrentRow?.Tag, selected);
        try
        {
            AdminSystemLogEntry? latest = null;
            AssistantLogDisplay? display = null;
            if (assistantRequests.TryGetValue(selected, out var requestId))
            {
                var audit = await assistantReader!.GetPatientAssistantAuditAsync(admin, requestId);
                var entry = audit.Entries.SingleOrDefault(item => item.RequestId == requestId);
                if (entry is not null)
                {
                    latest = MapAssistantLog(audit.StorageMode, entry);
                    display = AssistantLogDisplay.From(entry);
                }
            }
            else if (sessionLogs.Contains(selected))
                latest = selected;
            else if (logService is not null)
                latest = await logService.GetLogByIdAsync(admin, selected.LogId);
            if (!IsCurrent()) return;
            if (latest is null)
            {
                ShowStatus(LogDetailsUnavailable, isError: true);
                return;
            }
            using var detailForm = new LogDetailForm(latest, display, sessionLogs.Contains(selected));
            detailForm.ShowDialog(this);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Admin log lookup failed: {0}", ex.GetType().Name);
            if (IsCurrent())
                ShowStatus(LogDetailsUnavailable, isError: true);
            return;
        }
    }

    // Mo man hinh Duyet tai khoan cho duyet (AdminForm hien co) va ghi nhan ket qua vao log phien.
    private async Task OpenApprovalQueueAsync()
    {
        if (adminService is null)
        {
            ShowStatus("Dịch vụ phê duyệt yêu cầu (Admin API) chưa sẵn sàng ở chế độ hiện tại.", isError: true);
            return;
        }

        // The approval queue is a child dialog. The dashboard owns the session.
        using var approvalForm = new AdminForm(admin, adminService);
        approvalForm.ShowDialog(this);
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
        int contentWidth = Content.ClientSize.Width + (Content.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0);
        int availW = Math.Max(ScalePx(260), contentWidth - padX * 2 - ScalePx(20));

        pnlHeader.SuspendLayout();
        tblAdminInfo.SuspendLayout();
        tblLogFilters.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlBottom.SuspendLayout();
        try
        {
            SizeButtonToText(btnDangXuat, 136, 40);
            btnDangXuat.Location = new Point(padX + availW - btnDangXuat.Width, ScalePx(16));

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
            const int nameColumnPercent = 40;
            const int detailColumnPercent = 30;
            int nameWidth = Math.Max(1, narrow ? infoInnerW : infoInnerW * nameColumnPercent / 100 - ScalePx(12));
            int staffIdWidth = Math.Max(1, narrow ? infoInnerW : infoInnerW * detailColumnPercent / 100 - ScalePx(12));
            int phoneWidth = Math.Max(1, narrow ? infoInnerW : infoInnerW * detailColumnPercent / 100);

            int capH = Math.Max(MeasureTextHeight(lblAdminNameCaption, nameWidth, ScalePx(18), multiLine: true),
                Math.Max(MeasureTextHeight(lblAdminStaffIdCaption, staffIdWidth, ScalePx(18), multiLine: true),
                    MeasureTextHeight(lblAdminPhoneCaption, phoneWidth, ScalePx(18), multiLine: true)));
            int valH = Math.Max(MeasureTextHeight(lblAdminNameValue, nameWidth, ScalePx(24), multiLine: true),
                Math.Max(MeasureTextHeight(lblAdminStaffIdValue, staffIdWidth, ScalePx(24), multiLine: true),
                    MeasureTextHeight(lblAdminPhoneValue, phoneWidth, ScalePx(24), multiLine: true)));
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
                tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, nameColumnPercent));
                tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, detailColumnPercent));
                tblAdminInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, detailColumnPercent));
                tblAdminInfo.RowStyles.Add(new RowStyle(SizeType.Absolute, infoCellH));

                tblAdminInfo.Controls.Add(pnlInfoName, 0, 0);
                tblAdminInfo.Controls.Add(pnlInfoStaffId, 1, 0);
                tblAdminInfo.Controls.Add(pnlInfoPhone, 2, 0);

                pnlAdminInfoCard.Location = new Point(padX, lblPageSubtitle.Bottom + ScalePx(10));
                pnlAdminInfoCard.Size = new Size(availW, infoCellH + pnlAdminInfoCard.Padding.Vertical + ScalePx(4));
            }

            // Thanh tim kiem & loc Log: dung PreferredHeight va SizeButtonToText + Anchor Left|Right de can giua khong cat chu.
            SizeButtonToText(btnLamMoiLog, 112, 36, horizontalPad96: 22, verticalPad96: 12);
            Control[] filters = [txtTimKiemLog, cboNguonLog, cboLocMucDo, cboLocTrangThai, btnLamMoiLog];
            int filterRowH = Math.Max(ScalePx(44), filters.Max(c => c.PreferredSize.Height) + ScalePx(10));
            btnLamMoiLog.Height = filterRowH - ScalePx(6);
            foreach (var control in filters)
            {
                control.Dock = DockStyle.None;
                control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                control.Margin = ScalePadding(3, 2, 3, 2);
            }

            int ComboWidth(ComboBox combo) => combo.Items.Cast<string>()
                .Max(item => TextRenderer.MeasureText(item, combo.Font).Width) + ScalePx(38);
            int sourceW = ComboWidth(cboNguonLog);
            int severityW = ComboWidth(cboLocMucDo);
            int statusW = ComboWidth(cboLocTrangThai);
            int refreshW = btnLamMoiLog.Width + ScalePx(8);
            tblLogFilters.Controls.Clear();
            tblLogFilters.ColumnStyles.Clear();
            tblLogFilters.RowStyles.Clear();
            tblLogFilters.SetColumnSpan(txtTimKiemLog, 1);
            tblLogFilters.SetColumnSpan(cboNguonLog, 1);
            if (!narrow && availW >= sourceW + severityW + statusW + refreshW + ScalePx(112))
            {
                tblLogFilters.ColumnCount = 5;
                tblLogFilters.RowCount = 1;
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                foreach (int width in new[] { sourceW, severityW, statusW, refreshW })
                    tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
                for (int i = 0; i < filters.Length; i++)
                    tblLogFilters.Controls.Add(filters[i], i, 0);
            }
            else if (availW >= sourceW + severityW + Math.Max(statusW, refreshW))
            {
                tblLogFilters.ColumnCount = 3;
                tblLogFilters.RowCount = 2;
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, severityW));
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Math.Max(statusW, refreshW)));
                tblLogFilters.Controls.Add(txtTimKiemLog, 0, 0);
                tblLogFilters.SetColumnSpan(txtTimKiemLog, 2);
                tblLogFilters.Controls.Add(btnLamMoiLog, 2, 0);
                tblLogFilters.Controls.Add(cboNguonLog, 0, 1);
                tblLogFilters.Controls.Add(cboLocMucDo, 1, 1);
                tblLogFilters.Controls.Add(cboLocTrangThai, 2, 1);
            }
            else
            {
                tblLogFilters.ColumnCount = 2;
                tblLogFilters.RowCount = 3;
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
                tblLogFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
                tblLogFilters.Controls.Add(txtTimKiemLog, 0, 0);
                tblLogFilters.Controls.Add(btnLamMoiLog, 1, 0);
                tblLogFilters.Controls.Add(cboNguonLog, 0, 1);
                tblLogFilters.SetColumnSpan(cboNguonLog, 2);
                tblLogFilters.Controls.Add(cboLocMucDo, 0, 2);
                tblLogFilters.Controls.Add(cboLocTrangThai, 1, 2);
            }
            for (int i = 0; i < tblLogFilters.RowCount; i++)
                tblLogFilters.RowStyles.Add(new RowStyle(SizeType.Absolute, filterRowH));
            tblLogFilters.Location = new Point(padX, pnlAdminInfoCard.Bottom + ScalePx(10));
            tblLogFilters.Size = new Size(availW, filterRowH * tblLogFilters.RowCount);
            pnlHeader.Height = (HasLogs ? tblLogFilters.Bottom : pnlAdminInfoCard.Bottom) + ScalePx(10);
            pnlBody.Padding = ScalePadding(narrow ? 14 : 36, 6, narrow ? 14 : 36, 6);
            lblLogSummary.Height = MeasureTextHeight(lblLogSummary, availW, ScalePx(26), multiLine: true);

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
            UpdateLogScrollHeight();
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

    private void UpdateLogScrollHeight()
    {
        int gridHeight = HasLogs ? grdLogs.ColumnHeadersHeight + 2 * grdLogs.RowTemplate.Height : 0;
        Content.AutoScrollMinSize = new Size(0, pnlHeader.Height + pnlBottom.Height +
            pnlBody.Padding.Vertical + lblLogSummary.Height + gridHeight);
    }

    private void ShowStatus(string message, bool isError)
    {
        lblThongBao.ForeColor = isError ? Red : Green;
        lblThongBao.Text = message;
    }
}

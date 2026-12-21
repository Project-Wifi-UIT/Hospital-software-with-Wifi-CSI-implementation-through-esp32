// Trang quan ly, chan/bo chan va xoa tai khoan tren he thong (AccountManagementForm).
// Ho tro tim kiem, loc trang thai, xac nhan MessageBox bat buoc, chan tu khoa/tu xoa chinh minh va bo cuc responsive duoi 800px.
using HospitalUsers.Models;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

public partial class AccountManagementForm : AppForm
{
    private readonly User admin;
    private readonly IUserManagementService userManagementService;
    private readonly Font boldRowFont;
    private readonly bool initialized;
    private bool applyingLayout;
    private IReadOnlyList<ManagedAccountSummary> allAccounts = [];
    private IReadOnlyList<ManagedAccountSummary> displayedAccounts = [];
    private bool busy;

    protected override bool StretchContent => true;

    public AccountManagementForm(User admin, IUserManagementService userManagementService)
    {
        this.admin = admin ?? throw new ArgumentNullException(nameof(admin));
        this.userManagementService = userManagementService ?? throw new ArgumentNullException(nameof(userManagementService));
        boldRowFont = new Font("Segoe UI", 9.5F, FontStyle.Bold);

        InitializeComponent();
        initialized = true;

        btnQuayLai.Click += (_, _) => Close();
        btnTaiLai.Click += async (_, _) => await ReloadAccountsAsync();
        btnChanBoChan.Click += async (_, _) => await ToggleBlockSelectedAsync();
        btnXoaTaiKhoan.Click += async (_, _) => await DeleteSelectedAsync();
        txtTimKiem.TextChanged += (_, _) => ApplyFilter();
        cboLocTrangThai.SelectedIndexChanged += (_, _) => ApplyFilter();
        grdAccounts.SelectionChanged += (_, _) => SyncSelectionState();
        Shown += async (_, _) => await ReloadAccountsAsync();
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1240, 840, 640, 540, enlargeOnHiRes: true);
        ApplyResponsiveLayout();
    }

    protected override void ApplyDpiScale()
    {
        base.ApplyDpiScale();
        ScaleDataGridView(grdAccounts, Math.Max(1f, DeviceDpi / 96f), header96: 42, row96: 40);
        ApplyResponsiveLayout();
    }

    protected override void OnResponsiveLayoutChanged() => ApplyResponsiveLayout();

    // Tai lai danh sach toan bo tai khoan tu dich vu quan ly tai khoan.
    private async Task ReloadAccountsAsync(string? selectStaffId = null)
    {
        const string loadError = "Không thể tải danh sách tài khoản. Vui lòng thử lại.";
        SetBusy(true);
        try
        {
            var accounts = await userManagementService.GetAllAccountsAsync(admin);
            allAccounts = accounts.Select(account => account with { Status = account.Status.ToUpperInvariant() }).ToArray();
            ApplyFilter(selectStaffId);
            if (lblThongBao.Text == loadError)
                ShowStatus("", isError: false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Admin account list refresh failed: {0}", ex);
            ShowStatus(loadError, isError: true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    // Loc tai khoan theo tu khoa tim kiem va trang thai (Hoat dong / Da chan / Cho duyet).
    private void ApplyFilter(string? selectStaffId = null)
    {
        string keyword = txtTimKiem.Text.Trim();
        string? statusFilter = cboLocTrangThai.SelectedIndex switch
        {
            1 => "ACTIVE",
            2 => "BLOCKED",
            3 => "PENDING",
            _ => null
        };

        displayedAccounts = allAccounts.Where(a =>
        {
            if (!string.IsNullOrEmpty(keyword))
            {
                bool match = a.StaffId.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || a.FullName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || a.Email.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || a.Department?.Contains(keyword, StringComparison.OrdinalIgnoreCase) == true
                             || DepartmentChoice.Label(a.Department).Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || FormatRole(a.Role).Contains(keyword, StringComparison.OrdinalIgnoreCase);
                if (!match) return false;
            }
            if (statusFilter is not null && !string.Equals(a.Status, statusFilter, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }).ToList();

        grdAccounts.Rows.Clear();
        int rowToSelect = -1;
        foreach (var acc in displayedAccounts)
        {
            string statusText = FormatStatus(acc.Status);
            int rowIndex = grdAccounts.Rows.Add(
                acc.StaffId,
                acc.FullName,
                acc.Email,
                DepartmentChoice.Label(acc.Department),
                FormatRole(acc.Role),
                statusText);

            var row = grdAccounts.Rows[rowIndex];
            row.Height = grdAccounts.RowTemplate.Height;
            row.Tag = acc;

            if (acc.Status is "BLOCKED" or "REJECTED")
            {
                row.DefaultCellStyle.BackColor = UiTheme.DangerBg;
                row.DefaultCellStyle.ForeColor = UiTheme.DangerText;
                row.Cells["colStatus"].Style.Font = boldRowFont;
            }
            else if (acc.Status == "PENDING")
            {
                row.Cells["colStatus"].Style.ForeColor = UiTheme.WarningText;
                row.Cells["colStatus"].Style.Font = boldRowFont;
            }
            else if (acc.Status == "ACTIVE")
            {
                row.Cells["colStatus"].Style.ForeColor = UiTheme.SuccessText;
                row.Cells["colStatus"].Style.Font = boldRowFont;
            }

            if (!string.IsNullOrEmpty(selectStaffId) &&
                string.Equals(acc.StaffId, selectStaffId, StringComparison.OrdinalIgnoreCase))
            {
                rowToSelect = rowIndex;
            }
        }

        if (rowToSelect >= 0 && rowToSelect < grdAccounts.Rows.Count)
        {
            grdAccounts.ClearSelection();
            grdAccounts.Rows[rowToSelect].Selected = true;
            grdAccounts.CurrentCell = grdAccounts.Rows[rowToSelect].Cells[0];
        }

        int activeCount = allAccounts.Count(a => a.Status == "ACTIVE");
        int blockedCount = allAccounts.Count(a => a.Status == "BLOCKED");
        int pendingCount = allAccounts.Count(a => a.Status == "PENDING");
        lblSummary.Text =
            $"Tổng tài khoản: {allAccounts.Count}  •  Hoạt động: {activeCount}  •  Đã chặn: {blockedCount}  •  Chờ duyệt: {pendingCount}  •  Đang hiển thị: {displayedAccounts.Count}";

        SyncSelectionState();
    }

    private ManagedAccountSummary? GetSelectedAccount() =>
        grdAccounts.SelectedRows.Count == 1
            ? grdAccounts.SelectedRows[0].Tag as ManagedAccountSummary
            : null;

    private bool IsSelfAccount(ManagedAccountSummary acc) =>
        string.Equals(acc.StaffId, admin.StaffId, StringComparison.OrdinalIgnoreCase);

    // Dong bo trang thai nut Chan/Bo chan, nut Xoa va thong tin tai khoan dang chon.
    private void SyncSelectionState()
    {
        var selected = GetSelectedAccount();
        bool isBlocked = selected?.Status == "BLOCKED";
        btnChanBoChan.BackColor = isBlocked ? Color.FromArgb(24, 114, 76) : Color.FromArgb(0, 108, 239);
        if (selected is null)
        {
            lblSelectedInfo.Text = "Chọn một tài khoản trong danh sách để xem thông tin và thực hiện Chặn / Bỏ chặn hoặc Xóa.";
            btnChanBoChan.Text = "Chặn tài khoản";
            btnChanBoChan.Enabled = false;
            btnXoaTaiKhoan.Enabled = false;
            ApplyResponsiveLayout();
            return;
        }

        bool isSelf = IsSelfAccount(selected);
        string lastLoginText = selected.LastLogin?.ToString("dd/MM/yyyy HH:mm") ?? "Chưa đăng nhập";
        string deleteNotice = userManagementService is HospitalApiClient { ScopedAccounts: false }
            ? "  [Xóa tài khoản yêu cầu bật quản trị theo phạm vi.]" : "";
        string selfNotice = isSelf ? "  [Tài khoản đang đăng nhập — Không thể tự chặn hoặc tự xóa]" : "";

        lblSelectedInfo.Text =
            $"Đang chọn: {selected.FullName} ({selected.StaffId})  |  Khoa: {DepartmentChoice.Label(selected.Department)}  |  Vai trò: {FormatRole(selected.Role)}  |  SĐT: {selected.Phone}  |  Đăng nhập gần nhất: {lastLoginText}{selfNotice}{deleteNotice}";

        btnChanBoChan.Text = isBlocked ? "Bỏ chặn tài khoản" : "Chặn tài khoản";

        btnChanBoChan.Enabled = !busy && !isSelf && selected.CanSuspend && selected.Status is "ACTIVE" or "BLOCKED";
        btnXoaTaiKhoan.Enabled = !busy && !isSelf && selected.CanDelete;
        ApplyResponsiveLayout();
    }

    // Chan hoac bo chan tai khoan dang chon sau khi xac nhan ro rang qua MessageBox.
    private async Task ToggleBlockSelectedAsync()
    {
        var selected = GetSelectedAccount();
        if (selected is null)
        {
            ShowStatus("Vui lòng chọn một tài khoản trong danh sách.", isError: true);
            return;
        }

        if (IsSelfAccount(selected))
        {
            MessageBox.Show(this,
                "Quản trị viên không thể tự chặn tài khoản của chính mình.",
                "Không được phép",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        bool block = selected.Status != "BLOCKED";
        string actionTitle = block ? "Xác nhận chặn tài khoản" : "Xác nhận bỏ chặn tài khoản";
        string prompt = block
            ? $"Bạn có chắc chắn muốn CHẶN tài khoản {selected.FullName} ({selected.StaffId})?\n\nTài khoản bị chặn sẽ không thể đăng nhập và mọi phiên làm việc hiện tại sẽ bị thu hồi."
            : $"Bạn có chắc chắn muốn BỎ CHẶN tài khoản {selected.FullName} ({selected.StaffId})?";

        var confirm = MessageBox.Show(this,
            prompt,
            actionTitle,
            MessageBoxButtons.YesNo,
            block ? MessageBoxIcon.Warning : MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes) return;

        await RunAccountActionAsync(
            () => userManagementService.SetBlockedAsync(admin, selected.StaffId, block), selected.StaffId);
    }

    // Xoa vinh vien tai khoan dang chon khoi danh sach sau khi xac nhan qua MessageBox.
    private async Task DeleteSelectedAsync()
    {
        var selected = GetSelectedAccount();
        if (selected is null)
        {
            ShowStatus("Vui lòng chọn một tài khoản trong danh sách.", isError: true);
            return;
        }

        if (IsSelfAccount(selected))
        {
            MessageBox.Show(this,
                "Quản trị viên không thể tự xóa tài khoản của chính mình.",
                "Không được phép",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        var confirm = MessageBox.Show(this,
            $"CẢNH BÁO: Bạn có chắc chắn muốn XÓA tài khoản {selected.FullName} ({selected.StaffId}) khỏi hệ thống?\n\nEmail: {selected.Email}\nKhoa: {DepartmentChoice.Label(selected.Department)}\n\nThao tác này không thể hoàn tác.",
            "Xác nhận xóa tài khoản",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes) return;

        await RunAccountActionAsync(() => userManagementService.DeleteAccountAsync(admin, selected.StaffId));
    }

    private async Task RunAccountActionAsync(Func<Task<AdminActionResult>> action, string? selectStaffId = null)
    {
        SetBusy(true);
        try
        {
            var result = await action();
            ShowStatus(result.Message, isError: !result.Success);
            if (result.Success)
                await ReloadAccountsAsync(selectStaffId);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Admin account action failed: {0}", ex);
            ShowStatus("Không thể xác nhận kết quả thao tác. Vui lòng tải lại danh sách trước khi thử lại.", isError: true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    // Dieu chinh bo cuc thanh loc va cum nut thao tac theo DPI hien tai va chieu rong cua so.
    private void ApplyResponsiveLayout()
    {
        if (!initialized || applyingLayout) return;
        applyingLayout = true;

        bool narrow = IsNarrowWindow;
        int padX = ScalePx(narrow ? 14 : 36);
        int availW = Math.Max(ScalePx(260), Content.ClientSize.Width - padX * 2);

        pnlHeader.SuspendLayout();
        tblFilters.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlBottom.SuspendLayout();
        try
        {
            SizeButtonToText(btnQuayLai, 136, 40);
            btnQuayLai.Location = new Point(Content.ClientSize.Width - padX - btnQuayLai.Width, ScalePx(18));

            int titleWidth = Math.Max(ScalePx(200), btnQuayLai.Left - padX - ScalePx(12));
            lblKicker.Location = new Point(padX, ScalePx(14));
            lblKicker.Size = new Size(titleWidth, MeasureTextHeight(lblKicker, titleWidth, ScalePx(18)));

            lblPageTitle.Location = new Point(padX, lblKicker.Bottom + ScalePx(2));
            lblPageTitle.Size = new Size(titleWidth, MeasureTextHeight(lblPageTitle, titleWidth, ScalePx(36)));

            int subtitleTop = Math.Max(lblPageTitle.Bottom, btnQuayLai.Bottom) + ScalePx(4);
            lblPageSubtitle.Location = new Point(padX, subtitleTop);
            lblPageSubtitle.Size = new Size(availW, MeasureTextHeight(lblPageSubtitle, availW, ScalePx(22), multiLine: true));

            lblSummary.Location = new Point(padX, lblPageSubtitle.Bottom + ScalePx(4));
            lblSummary.Size = new Size(availW, MeasureTextHeight(lblSummary, availW, ScalePx(22), multiLine: true));

            SizeButtonToText(btnTaiLai, 112, 36, horizontalPad96: 22, verticalPad96: 12);
            int filterControlH = Math.Max(
                ScalePx(38),
                Math.Max(btnTaiLai.Height, Math.Max(boxTimKiem.Height, cboLocTrangThai.PreferredHeight)) + ScalePx(4));
            int filterRowH = filterControlH + ScalePx(6);

            boxTimKiem.Dock = DockStyle.None;
            boxTimKiem.Height = filterControlH;
            cboLocTrangThai.Dock = DockStyle.None;
            btnTaiLai.Dock = DockStyle.None;
            boxTimKiem.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            cboLocTrangThai.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            btnTaiLai.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            btnTaiLai.Height = filterControlH;

            tblFilters.Controls.Clear();
            tblFilters.ColumnStyles.Clear();
            tblFilters.RowStyles.Clear();

            if (narrow)
            {
                tblFilters.ColumnCount = 2;
                tblFilters.RowCount = 2;
                tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62F));
                tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
                tblFilters.RowStyles.Add(new RowStyle(SizeType.Absolute, filterRowH));
                tblFilters.RowStyles.Add(new RowStyle(SizeType.Absolute, filterRowH));

                boxTimKiem.Margin = ScalePadding(0, 2, 0, 2);
                cboLocTrangThai.Margin = ScalePadding(0, 2, 8, 2);
                btnTaiLai.Margin = ScalePadding(0, 2, 0, 2);

                tblFilters.Controls.Add(boxTimKiem, 0, 0);
                tblFilters.SetColumnSpan(boxTimKiem, 2);
                tblFilters.Controls.Add(cboLocTrangThai, 0, 1);
                tblFilters.Controls.Add(btnTaiLai, 1, 1);

                tblFilters.Location = new Point(padX, lblSummary.Bottom + ScalePx(8));
                tblFilters.Size = new Size(availW, filterRowH * 2 + ScalePx(4));
            }
            else
            {
                tblFilters.ColumnCount = 3;
                tblFilters.RowCount = 1;
                int reloadColW = btnTaiLai.Width + ScalePx(4);
                tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64F));
                tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
                tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, reloadColW));
                tblFilters.RowStyles.Add(new RowStyle(SizeType.Absolute, filterRowH));

                boxTimKiem.Margin = ScalePadding(0, 2, 10, 2);
                cboLocTrangThai.Margin = ScalePadding(0, 2, 10, 2);
                btnTaiLai.Margin = ScalePadding(0, 2, 0, 2);

                tblFilters.Controls.Add(boxTimKiem, 0, 0);
                tblFilters.Controls.Add(cboLocTrangThai, 1, 0);
                tblFilters.Controls.Add(btnTaiLai, 2, 0);

                tblFilters.Location = new Point(padX, lblSummary.Bottom + ScalePx(8));
                tblFilters.Size = new Size(availW, filterRowH);
            }

            pnlHeader.Height = tblFilters.Bottom + ScalePx(10);
            pnlBody.Padding = ScalePadding(narrow ? 14 : 36, 6, narrow ? 14 : 36, 6);

            pnlSelectedCard.Padding = ScalePadding(12, 8, 12, 8);
            int selectedInnerW = Math.Max(ScalePx(180), availW - pnlSelectedCard.Padding.Horizontal);
            int selectedTextH = MeasureTextHeight(lblSelectedInfo, selectedInnerW, ScalePx(24), multiLine: true);
            pnlSelectedCard.Location = new Point(padX, ScalePx(8));
            pnlSelectedCard.Size = new Size(availW, selectedTextH + pnlSelectedCard.Padding.Vertical + ScalePx(4));

            SizeButtonToText(btnChanBoChan, 200, 40);
            int unblockW = TextRenderer.MeasureText(
                "Bỏ chặn tài khoản",
                btnChanBoChan.Font,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + ScalePx(28);
            if (btnChanBoChan.Width < unblockW)
                btnChanBoChan.Width = unblockW;

            SizeButtonToText(btnXoaTaiKhoan, 180, 40);
            Padding actionMargin = ScalePadding(0, 0, 12, 6);
            btnChanBoChan.Margin = actionMargin;
            btnXoaTaiKhoan.Margin = actionMargin;

            flpActions.Location = new Point(padX, pnlSelectedCard.Bottom + ScalePx(10));
            flpActions.Width = availW;
            var preferredActionsSize = flpActions.GetPreferredSize(new Size(availW, 0));
            flpActions.Height = Math.Max(btnChanBoChan.Height + ScalePx(6), preferredActionsSize.Height);

            lblThongBao.Location = new Point(padX, flpActions.Bottom + ScalePx(6));
            lblThongBao.Size = new Size(availW, MeasureTextHeight(lblThongBao, availW, ScalePx(22)));
            pnlBottom.Height = lblThongBao.Bottom + ScalePx(12);
        }
        finally
        {
            pnlBottom.ResumeLayout(true);
            pnlBody.ResumeLayout(true);
            tblFilters.ResumeLayout(true);
            pnlHeader.ResumeLayout(true);
            applyingLayout = false;
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        txtTimKiem.Enabled = cboLocTrangThai.Enabled = btnTaiLai.Enabled = btnQuayLai.Enabled = !value;
        grdAccounts.Enabled = !value;
        UseWaitCursor = value;
        SyncSelectionState();
    }

    private void ShowStatus(string message, bool isError)
    {
        lblThongBao.ForeColor = isError ? Red : Green;
        lblThongBao.Text = message;
    }

    private static string FormatStatus(string status) => status switch
    {
        "ACTIVE" => "Hoạt động",
        "BLOCKED" => "Đã chặn",
        "PENDING" => "Chờ duyệt",
        "REJECTED" => "Từ chối",
        _ => status
    };

    private static string FormatRole(string role) => role switch
    {
        "Admin" => "Quản trị viên",
        "Doctor" => "Bác sĩ",
        "Nurse" => "Điều dưỡng",
        "Edge_Engineer" => "Kỹ sư Edge",
        _ => role
    };
}

// Hien thi danh sach cho duyet kem tim kiem/loc theo khoa va vai tro, xem chi tiet ho so va phe duyet an toan.
// Giu nguyen nut Quay lai/Dang xuat va ty le DPI chuan tren moi do phan giai man hinh.
using HospitalUsers.Models;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

public partial class AdminForm : AppForm
{
    // admin va service duoc ReloadAsync va DecideAsync dung de tai va xu ly yeu cau.
    private readonly User admin;
    private readonly IAdminService service;
    // ReloadAsync luu danh sach day du de ApplyFilter loc ma khong goi lai dich vu.
    private IReadOnlyList<User> allPendingUsers = [];
    // DecideAsync ghi cac quyet dinh cua phien de hien thi trong form.
    private readonly List<ApprovalSessionLog> sessionLogs = [];
    // Thong bao cho AdminDashboardForm khi Admin vua duyet/tu choi mot yeu cau de ghi nhan log phien.

    // Cho phep vung quan tri gian rong theo kich thuoc cua so.
    protected override bool StretchContent => true;

    // Khoi tao man hinh quan tri va gan su kien tai lai, loc, duyet, tu choi, quay lai/dang xuat.
    // v0.9.0 - Admin path API-only: da xoa parameterless constructor vi khong con su dung direct SQL fallback
    public AdminForm(User admin, IAdminService service, bool standaloneSession = false)
    {
        this.admin = admin;
        this.service = service;
        InitializeComponent();
        cboLocKhoa.Items.Add(DepartmentChoice.None);
        cboLocKhoa.Items.AddRange(DepartmentChoice.Registration.ToArray());
        if (service is HospitalApiClient api)
        {
            var clinical = new HospitalButton
            {
                Text = "Quyền hồ sơ và phòng",
                Variant = HospitalButtonVariant.Secondary,
                IconKind = HospitalIconKind.ShieldCheck,
                IconSize = 15,
                Size = new Size(216, 38),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            pnlHeader.Controls.Add(clinical);
            clinical.Location = new Point(btnDangXuat.Left - clinical.Width - 12, btnDangXuat.Top);
            clinical.BringToFront();
            clinical.Click += (_, _) =>
            {
                using var form = new ClinicalPermissionsForm(api);
                form.ShowDialog(this);
            };
        }
        btnDangXuat.Text = standaloneSession ? "Đăng xuất" : "Quay lại";
        btnTaiLai.Click += async (_, _) => await ReloadAsync();
        btnDuyet.Click += async (_, _) => await DecideAsync("APPROVED");
        btnTuChoi.Click += async (_, _) => await DecideAsync("REJECTED");
        btnDangXuat.Click += (_, _) => Close();
        txtTimKiem.TextChanged += (_, _) => ApplyFilter();
        cboLocKhoa.SelectedIndexChanged += (_, _) => ApplyFilter();
        cboLocVaiTro.SelectedIndexChanged += (_, _) => ApplyFilter();
        grdYeuCauChoDuyet.SelectionChanged += (_, _) => SyncSelectedUserDetails();
        Shown += async (_, _) => await ReloadAsync();
        FormClosing += (_, e) => { if (btnDuyet.Text == "Đang xử lý...") e.Cancel = true; };
        AcceptButton = btnTaiLai;
        CancelButton = btnDangXuat;
    }

    // Can chuan kich thuoc form quan tri theo vung lam viec hien tai.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1220, 840, 860, 640, enlargeOnHiRes: true);
    }

    // Cap nhat chieu cao tieu de va dong bang du lieu theo ty le DPI.
    protected override void ApplyDpiScale()
    {
        base.ApplyDpiScale();
        ScaleDataGridView(grdYeuCauChoDuyet, Math.Max(1f, DeviceDpi / 96f), header96: 42, row96: 38);
    }

    // Tai danh sach tai khoan dang cho duyet tu dich vu va ap dung bo loc hien tai.
    private async Task ReloadAsync()
    {
        SetBusy(true);
        lblThongBao.Text = "";
        var (users, error) = await service.LoadPendingAsync(admin);
        allPendingUsers = users ?? [];
        // Older values remain filterable without becoming registration options.
        var known = cboLocKhoa.Items.OfType<DepartmentChoice>().Select(d => d.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var user in allPendingUsers)
            if (!string.IsNullOrWhiteSpace(user.Department) && known.Add(user.Department))
                cboLocKhoa.Items.Add(new DepartmentChoice(user.Department, user.Department));
        ApplyFilter();

        lblThongBao.ForeColor = error is null ? Color.FromArgb(24, 114, 76) : Red;
        lblThongBao.Text = error ?? (allPendingUsers.Count == 0
            ? "Hiện không có yêu cầu đăng ký nào đang chờ duyệt."
            : $"Đã tải {allPendingUsers.Count} yêu cầu đang chờ xử lý.");
        SetBusy(false);
    }

    // Loc danh sach yeu cau theo tu khoa, khoa/phong va vai tro, sau do do lai vao bang.
    private void ApplyFilter()
    {
        string keyword = txtTimKiem.Text.Trim();
        var selectedDept = cboLocKhoa.SelectedItem as DepartmentChoice;
        string selectedRole = cboLocVaiTro.SelectedIndex > 0 ? Convert.ToString(cboLocVaiTro.SelectedItem) ?? "" : "";

        var filtered = allPendingUsers.Where(u =>
        {
            if (!string.IsNullOrEmpty(keyword))
            {
                bool match = u.StaffId.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || u.FullName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                             || u.Email.Contains(keyword, StringComparison.OrdinalIgnoreCase);
                if (!match) return false;
            }
            if (selectedDept is not null && !string.Equals(
                string.IsNullOrWhiteSpace(u.Department) ? null : u.Department, selectedDept.Name, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.IsNullOrEmpty(selectedRole) && !string.Equals(u.RequestedRole, selectedRole, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }).ToList();

        grdYeuCauChoDuyet.Rows.Clear();
        foreach (var u in filtered)
        {
            int rowIndex = grdYeuCauChoDuyet.Rows.Add(
                u.UserId,
                u.StaffId,
                u.FullName,
                u.Email,
                DepartmentChoice.Label(u.Department),
                u.RequestedRole ?? "Chưa chọn",
                u.CreatedAt.ToString("dd/MM/yyyy"));
            grdYeuCauChoDuyet.Rows[rowIndex].Height = grdYeuCauChoDuyet.RowTemplate.Height;
        }

        lblTongQuan.Text = $"Tổng chờ duyệt: {allPendingUsers.Count}  •  Đang hiển thị: {filtered.Count}  •  Đã xử lý trong phiên: {sessionLogs.Count}";
        SyncSelectedUserDetails();
    }

    // Dong bo chi tiet ho so dang chon va tu dong chon dung vai tro de nghi vao o cap vai tro.
    private void SyncSelectedUserDetails()
    {
        if (grdYeuCauChoDuyet.CurrentRow is null)
        {
            lblChiTietHoSo.Text = "Chọn một dòng trong danh sách để xem chi tiết hồ sơ và cam kết bảo mật.";
            return;
        }

        int id = Convert.ToInt32(grdYeuCauChoDuyet.CurrentRow.Cells["UserId"].Value);
        var user = allPendingUsers.FirstOrDefault(x => x.UserId == id);
        if (user is null) return;

        if (!string.IsNullOrEmpty(user.RequestedRole) && cboCapVaiTro.Items.Contains(user.RequestedRole))
            cboCapVaiTro.SelectedItem = user.RequestedRole;

        lblChiTietHoSo.Text =
            $"Hồ sơ đang chọn: {user.FullName} ({user.StaffId})  |  SĐT: {user.Phone ?? "N/A"}  |  " +
            $"Khoa: {DepartmentChoice.Label(user.Department)}  |  Đề nghị: {user.RequestedRole}  |  " +
            $"Cam kết bảo mật: {(user.Consent ? "Đã đồng ý" : "Chưa đồng ý")}";
    }

    // Xac nhan voi quan tri vien va gui quyet dinh duyet hoac tu choi xuong dich vu quan tri.
    private async Task DecideAsync(string decision)
    {
        if (grdYeuCauChoDuyet.CurrentRow is null)
        {
            lblThongBao.ForeColor = Red;
            lblThongBao.Text = "Hãy chọn một nhân viên trong danh sách.";
            return;
        }

        string label = decision == "APPROVED" ? "duyệt vai trò cho" : "từ chối yêu cầu của";
        string staff = Convert.ToString(grdYeuCauChoDuyet.CurrentRow.Cells["StaffId"].Value) ?? "nhân viên này";
        string fullName = Convert.ToString(grdYeuCauChoDuyet.CurrentRow.Cells["Name"].Value) ?? "";

        if (MessageBox.Show(this, $"Bạn muốn {label} {staff} ({fullName})?", "Xác nhận phê duyệt", MessageBoxButtons.YesNo,
                decision == "APPROVED" ? MessageBoxIcon.Question : MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        int id = Convert.ToInt32(grdYeuCauChoDuyet.CurrentRow.Cells["UserId"].Value);
        string? role = decision == "APPROVED" ? Convert.ToString(cboCapVaiTro.SelectedItem) : null;
        string requestedRole = Convert.ToString(grdYeuCauChoDuyet.CurrentRow.Cells["RequestedRole"].Value) ?? "";

        if (decision == "APPROVED" && role != requestedRole)
        {
            lblThongBao.ForeColor = Red;
            lblThongBao.Text = "Chỉ được duyệt đúng vai trò nhân viên đã đề nghị.";
            return;
        }

        SetBusy(true);
        try
        {
            var result = await service.DecideAsync(admin, id, decision, role);
            if (result.Success)
            {
                sessionLogs.Insert(0, new ApprovalSessionLog(DateTime.Now, admin.StaffId, staff, fullName, decision, role));
                await ReloadAsync();
            }
            lblThongBao.ForeColor = result.Success ? Color.FromArgb(24, 114, 76) : Red;
            lblThongBao.Text = result.Message;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Admin approval action failed: {0}", ex);
            lblThongBao.ForeColor = Red;
            lblThongBao.Text = "Không thể xác nhận quyết định. Vui lòng tải lại danh sách trước khi thử lại.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    // Khoa tam thoi cac control trong thoi gian cho may chu xu ly.
    private void SetBusy(bool busy)
    {
        grdYeuCauChoDuyet.Enabled = !busy;
        txtTimKiem.Enabled = cboLocKhoa.Enabled = cboLocVaiTro.Enabled = !busy;
        cboCapVaiTro.Enabled = btnTaiLai.Enabled = btnDuyet.Enabled = btnTuChoi.Enabled = btnDangXuat.Enabled = !busy;
        btnDuyet.IsLoading = busy;
        btnDuyet.Text = busy ? "Đang xử lý..." : "Duyệt";
        UseWaitCursor = busy;
    }

    // v0.9.0 - Phuong thuc noi bo phuc vu kiem thu tai danh sach cho duyet.
    internal Task<(IReadOnlyList<User>? Users, string? Error)> TestLoadAsync() => service.LoadPendingAsync(admin);
}

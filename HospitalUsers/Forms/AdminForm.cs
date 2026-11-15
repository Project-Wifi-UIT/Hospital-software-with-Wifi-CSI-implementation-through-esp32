using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class AdminForm : AppForm
{
    private readonly User admin;
    private readonly IAdminService service;
    private IReadOnlyList<User> allPendingUsers = [];
    private readonly List<ApprovalSessionLog> sessionLogs = [];

    public AdminForm() : this(new User(0, "", "", "", null, null, null, false,
        DateTime.Now, null, "", ""), new AdminService(new HospitalUsers.Data.UserRepository(
            () => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? "")))
    { }

    public AdminForm(User admin, IAdminService service)
    {
        this.admin = admin;
        this.service = service;
        InitializeComponent();

        btnTaiLai.Click += async (_, _) => await ReloadAsync();
        btnDuyet.Click += async (_, _) => await DecideAsync("APPROVED");
        btnTuChoi.Click += async (_, _) => await DecideAsync("REJECTED");
        txtTimKiem.TextChanged += (_, _) => ApplyFilter();
        cboLocKhoa.SelectedIndexChanged += (_, _) => ApplyFilter();
        cboLocVaiTro.SelectedIndexChanged += (_, _) => ApplyFilter();
        grdYeuCauChoDuyet.SelectionChanged += (_, _) => SyncSelectedUserDetails();
        Resize += (_, _) => ApplyResponsiveLayout();

        Shown += async (_, _) => await ReloadAsync();
        FormClosing += (_, e) => { if (btnDuyet.Text == "Đang xử lý...") e.Cancel = true; };
        AcceptButton = btnTaiLai;
        ApplyResponsiveLayout();
    }

    private async Task ReloadAsync()
    {
        SetBusy(true);
        lblThongBao.Text = "";
        var (users, error) = await service.LoadPendingAsync(admin);
        allPendingUsers = users ?? [];
        ApplyFilter();

        lblThongBao.ForeColor = error is null ? Color.FromArgb(24, 114, 76) : Red;
        lblThongBao.Text = error ?? (allPendingUsers.Count == 0
            ? "Hiện không có yêu cầu đăng ký nào đang chờ duyệt."
            : $"Đã tải {allPendingUsers.Count} yêu cầu đang chờ xử lý.");
        SetBusy(false);
    }

    private void ApplyFilter()
    {
        string keyword = txtTimKiem.Text.Trim();
        string selectedDept = cboLocKhoa.SelectedIndex > 0 ? Convert.ToString(cboLocKhoa.SelectedItem) ?? "" : "";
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
            if (!string.IsNullOrEmpty(selectedDept) && !string.Equals(u.Department, selectedDept, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.IsNullOrEmpty(selectedRole) && !string.Equals(u.RequestedRole, selectedRole, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }).ToList();

        grdYeuCauChoDuyet.Rows.Clear();
        foreach (var u in filtered)
        {
            grdYeuCauChoDuyet.Rows.Add(
                u.UserId,
                u.StaffId,
                u.FullName,
                u.Email,
                u.Department ?? "Không thuộc khoa",
                u.RequestedRole ?? "Chưa chọn",
                u.CreatedAt.ToString("dd/MM/yyyy"));
        }

        lblTongQuan.Text = $"Tổng chờ duyệt: {allPendingUsers.Count}  •  Đang hiển thị: {filtered.Count}  •  Đã xử lý trong phiên: {sessionLogs.Count}";
        SyncSelectedUserDetails();
    }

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
            $"Khoa: {user.Department ?? "Không thuộc khoa"}  |  Đề nghị: {user.RequestedRole}  |  " +
            $"Cam kết bảo mật: {(user.Consent ? "Đã đồng ý" : "Chưa đồng ý")}";
    }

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
        var result = await service.DecideAsync(admin, id, decision, role);
        lblThongBao.ForeColor = result.Success ? Color.FromArgb(24, 114, 76) : Red;
        lblThongBao.Text = result.Message;

        if (result.Success)
        {
            sessionLogs.Insert(0, new ApprovalSessionLog(DateTime.Now, admin.StaffId, staff, fullName, decision, role));
            await ReloadAsync();
        }
        else
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        grdYeuCauChoDuyet.Enabled = !busy;
        txtTimKiem.Enabled = cboLocKhoa.Enabled = cboLocVaiTro.Enabled = !busy;
        cboCapVaiTro.Enabled = btnTaiLai.Enabled = btnDuyet.Enabled = btnTuChoi.Enabled = !busy;
        btnDuyet.Text = busy ? "Đang xử lý..." : "Duyệt";
        UseWaitCursor = busy;
    }

    private void ApplyResponsiveLayout()
    {
        bool compact = ClientSize.Width < 800;
        pnlSidebar.Visible = !compact;
        Content.Location = compact ? new Point(12, 12) : new Point(340, 24);
        Content.Size = compact
            ? new Size(Math.Max(320, ClientSize.Width - 24), Math.Max(400, ClientSize.Height - 24))
            : new Size(Math.Max(420, ClientSize.Width - 364), Math.Max(400, ClientSize.Height - 48));

        int innerWidth = Math.Max(300, Content.ClientSize.Width - 96);
        lblPageTitle.Width = lblPageSubtitle.Width = lblTongQuan.Width = lblChiTietHoSo.Width = lblThongBao.Width = innerWidth;
        grdYeuCauChoDuyet.Width = innerWidth;
    }

    internal Task<(IReadOnlyList<User>? Users, string? Error)> TestLoadAsync() => service.LoadPendingAsync(admin);
}
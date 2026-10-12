using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class AdminForm : AppForm
{
    private readonly User admin;
    private readonly IAdminService service;

    public AdminForm() : this(new User(0, "", "", "", null, null, null, false,
        DateTime.Now, null, "", ""), new AdminService(new HospitalUsers.Data.UserRepository(
            () => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? ""))) { }

    public AdminForm(User admin, IAdminService service)
    {
        this.admin = admin;
        this.service = service;
        InitializeComponent();
        btnTaiLai.Click += async (_, _) => await ReloadAsync();
        btnDuyet.Click += async (_, _) => await DecideAsync("APPROVED");
        btnTuChoi.Click += async (_, _) => await DecideAsync("REJECTED");
        Shown += async (_, _) => await ReloadAsync();
        FormClosing += (_, e) => { if (btnDuyet.Text == "Đang xử lý...") e.Cancel = true; };
        AcceptButton = btnTaiLai;
    }

    private async Task ReloadAsync()
    {
        SetBusy(true);
        lblThongBao.Text = "";
        var (users, error) = await service.LoadPendingAsync(admin);
        grdYeuCauChoDuyet.Rows.Clear();
        if (users is not null)
            foreach (var u in users)
                grdYeuCauChoDuyet.Rows.Add(u.UserId, u.StaffId, u.FullName, u.Email,
                    u.Department ?? "Không thuộc khoa", u.RequestedRole ?? "Chưa chọn", u.CreatedAt.ToString("dd/MM/yyyy"));
        lblThongBao.ForeColor = error is null ? Color.FromArgb(24, 114, 76) : Red;
        lblThongBao.Text = error ?? (users!.Count == 0 ? "Hiện không có yêu cầu đang chờ." : $"Có {users!.Count} yêu cầu chờ xử lý.");
        SetBusy(false);
    }

    private async Task DecideAsync(string decision)
    {
        if (grdYeuCauChoDuyet.CurrentRow is null) { lblThongBao.Text = "Hãy chọn một nhân viên trong danh sách."; return; }
        string label = decision == "APPROVED" ? "duyệt vai trò cho" : "từ chối yêu cầu của";
        string staff = Convert.ToString(grdYeuCauChoDuyet.CurrentRow.Cells["StaffId"].Value) ?? "nhân viên này";
        if (MessageBox.Show($"Bạn muốn {label} {staff}?", "Xác nhận", MessageBoxButtons.YesNo,
                decision == "APPROVED" ? MessageBoxIcon.Question : MessageBoxIcon.Warning) != DialogResult.Yes) return;
        int id = Convert.ToInt32(grdYeuCauChoDuyet.CurrentRow.Cells["UserId"].Value);
        string? role = decision == "APPROVED" ? Convert.ToString(cboCapVaiTro.SelectedItem) : null;
        string requestedRole = Convert.ToString(grdYeuCauChoDuyet.CurrentRow.Cells["RequestedRole"].Value) ?? "";
        if (decision == "APPROVED" && role != requestedRole)
        {
            lblThongBao.Text = "Chỉ được duyệt đúng vai trò nhân viên đã đề nghị.";
            return;
        }
        SetBusy(true);
        var result = await service.DecideAsync(admin, id, decision, role);
        lblThongBao.ForeColor = result.Success ? Color.FromArgb(24, 114, 76) : Red;
        lblThongBao.Text = result.Message;
        if (result.Success) await ReloadAsync(); else SetBusy(false);
    }

    private void SetBusy(bool busy)
    {
        grdYeuCauChoDuyet.Enabled = !busy;
        cboCapVaiTro.Enabled = btnTaiLai.Enabled = btnDuyet.Enabled = btnTuChoi.Enabled = !busy;
        btnDuyet.Text = busy ? "Đang xử lý..." : "Duyệt";
        UseWaitCursor = busy;
    }

    internal Task<(IReadOnlyList<User>? Users, string? Error)> TestLoadAsync() => service.LoadPendingAsync(admin);
}

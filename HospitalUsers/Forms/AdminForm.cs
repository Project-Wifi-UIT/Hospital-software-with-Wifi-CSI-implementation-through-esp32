// Hien thi danh sach nhan vien cho duyet va gui quyet dinh len dich vu.
// An nut tren giao dien khong thay the kiem tra quyen tren may chu.
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class AdminForm : AppForm
{
    private readonly User admin;
    private readonly IAdminService service;

    // Cho phep gian rong khung quan tri khi nguoi dung mo to cua so.
    protected override bool StretchContent => true;

    public AdminForm() : this(new User(0, "", "", "", null, null, null, false,
        DateTime.Now, null, "", ""), new AdminService(new HospitalUsers.Data.UserRepository(
            () => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? ""))) { }

    // Cap nhat chieu cao dong bang va chieu cao cac panel neo theo ty le DPI hien tai.
    protected override void ApplyDpiScale()
    {
        base.ApplyDpiScale();
        float scale = Math.Max(1f, DeviceDpi / 96f);
        ScaleDataGridView(grdYeuCauChoDuyet, scale, header96: 48, row96: 42);
    }

    // Khoi tao man hinh quan tri va gan su kien tai lai, duyet, tu choi, roi trang/dang xuat.
    public AdminForm(User admin, IAdminService service, bool standaloneSession = false)
    {
        this.admin = admin;
        this.service = service;
        InitializeComponent();
        btnDangXuat.Text = standaloneSession ? "Đăng xuất" : "Quay lại";
        btnTaiLai.Click += async (_, _) => await ReloadAsync();
        btnDuyet.Click += async (_, _) => await DecideAsync("APPROVED");
        btnTuChoi.Click += async (_, _) => await DecideAsync("REJECTED");
        btnDangXuat.Click += (_, _) => Close();
        Shown += async (_, _) => await ReloadAsync();
        FormClosing += (_, e) => { if (btnDuyet.Text == "Đang xử lý...") e.Cancel = true; };
        AcceptButton = btnTaiLai;
        CancelButton = btnDangXuat;
    }

    // Tai danh sach nhan vien dang cho duyet va do vao bang hien thi.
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

    // Xac nhan voi quan tri vien, kiem tra khop vai tro de nghi roi gui quyet dinh duyet/tu choi.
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

    // Khoa tam cac nut dieu khien trong khi cho API/DB phan hoi.
    private void SetBusy(bool busy)
    {
        grdYeuCauChoDuyet.Enabled = !busy;
        cboCapVaiTro.Enabled = btnTaiLai.Enabled = btnDuyet.Enabled = btnTuChoi.Enabled = btnDangXuat.Enabled = !busy;
        btnDuyet.Text = busy ? "Đang xử lý..." : "Duyệt";
        UseWaitCursor = busy;
    }

    internal Task<(IReadOnlyList<User>? Users, string? Error)> TestLoadAsync() => service.LoadPendingAsync(admin);
}

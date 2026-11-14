// Hien thi ho so nhan vien va nut dang xuat.
// Trang thai tren giao dien la ban chup luc dang nhap; API van kiem tra quyen moi nhat.
using HospitalUsers.Models;
using HospitalUsers.Data;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class MainForm : AppForm
{
    private User? currentUser;
    private IAdminService? adminService;

    // Khoi tao form chinh va gan su kien dang xuat / mo quan tri
    public MainForm()
    {
        InitializeComponent();
        btnDangXuat.Click += (_, _) => Close();
        btnQuanTri.Click += (_, _) => OpenAdmin();
    }

    // Nap thong tin ho so nguoi dung, trang thai duyet va quyen truy cap len giao dien
    public MainForm(User user, IAdminService? service = null) : this()
    {
        currentUser = user;
        adminService = service;
        lblGreeting.Text = "Xin chào, " + user.FullName;
        string role = user.IsAdmin ? "Quản trị viên" : user.RequestedRole switch { "Doctor" => "Bác sĩ", "Nurse" => "Điều dưỡng", _ => "Chưa chọn" };
        Label[] values = [lblValue0, lblValue1, lblValue2, lblValue3, lblValue4, lblValue5, lblValue6, lblValue7];
        string[] data = [user.StaffId, user.Email, user.Phone ?? "Chưa cập nhật", user.Department ?? "Không thuộc khoa", role,
            user.IsAdmin ? "Quản trị viên" : user.ApprovalStatus == "APPROVED" ? "Đã duyệt: " + (user.ApprovedRole ?? "") :
                user.ApprovalStatus == "REJECTED" ? "Đã từ chối" : "Đang chờ admin duyệt",
            user.CreatedAt.ToString("dd/MM/yyyy HH:mm"), user.LastLogin?.ToString("dd/MM/yyyy HH:mm") ?? "Chưa có"];
        for (int i = 0; i < values.Length; i++) values[i].Text = data[i];
        lblValue5.ForeColor = user.IsAdmin || user.ApprovalStatus == "APPROVED" ? Color.FromArgb(24, 114, 76) : Color.FromArgb(169, 110, 22);
        lblAccessNotice.Text = user.IsAdmin ? "Quyền quản trị dùng để duyệt yêu cầu tài khoản trong bài tập." :
            user.ApprovalStatus == "APPROVED" ? "Vai trò đã được admin duyệt. Ứng dụng chưa kết nối dữ liệu bệnh nhân hoặc luồng CSI." :
            "Quyền truy cập luồng dữ liệu chưa được cấp. Hãy liên hệ admin bệnh viện.";
        btnQuanTri.Visible = user.IsAdmin;
    }

    // Mo cua so quan tri neu nguoi dung hien tai la admin
    private void OpenAdmin()
    {
        if (currentUser is not { IsAdmin: true }) return;
        using var form = new AdminForm(currentUser, adminService ?? new AdminService(new UserRepository(
            () => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? "")));
        form.ShowDialog(this);
    }
}

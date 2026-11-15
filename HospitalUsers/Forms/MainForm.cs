// Hien thi ho so nhan vien, nut tai lai trang thai duyet va chuc nang gui quan sat FHIR cho Bac si
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class MainForm : AppForm
{
    private User? currentUser;
    private IAdminService? adminService;
    private IAuthService? authService;

    // Cho phep vung noi dung co gian theo kich thuoc cua so o cac do phan giai khac nhau
    protected override bool StretchContent => true;

    // Khoi tao form chinh va gan su kien cho cac nut chuc nang
    public MainForm()
    {
        InitializeComponent();
        btnDangXuat.Click += (_, _) => Close();
        btnQuanTri.Click += (_, _) => OpenAdmin();
        btnTaiLai.Click += async (_, _) => await ReloadProfileAsync();
        btnGuiQuanSat.Click += (_, _) => OpenPatientObservation();
    }

    // Khoi tao form chinh voi thong tin nguoi dung va cac dich vu quan tri/xac thuc tuy chon
    public MainForm(User user, IAdminService? service = null, IAuthService? authService = null) : this()
    {
        adminService = service;
        this.authService = authService;
        BindUser(user);
    }

    // Can chuan kich thuoc cua so theo vung lam viec hien tai khi mo form
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1180, 800, 840, 600, enlargeOnHiRes: true);
    }

    // Xac dinh tai khoan co phai Bac si da duoc duyet hay khong
    private static bool IsApprovedDoctor(User? user) =>
        user is { IsAdmin: false, ApprovalStatus: "APPROVED", ApprovedRole: "Doctor" };

    // Do du lieu ho so nguoi dung va cap nhat trang thai hien thi cac nut theo quyen
    private void BindUser(User user)
    {
        currentUser = user;
        lblGreeting.Text = "Xin chào, " + user.FullName;

        string role = user.IsAdmin
            ? "Quản trị viên"
            : user.RequestedRole switch
            {
                "Doctor" => "Bác sĩ",
                "Nurse" => "Điều dưỡng",
                _ => "Chưa chọn"
            };

        string approvalText = user.IsAdmin
            ? "Quản trị viên"
            : user.ApprovalStatus == "APPROVED"
                ? "Đã duyệt: " + (user.ApprovedRole ?? "")
                : user.ApprovalStatus == "REJECTED"
                    ? "Đã từ chối"
                    : "Đang chờ admin duyệt";

        Label[] values = [lblValue0, lblValue1, lblValue2, lblValue3, lblValue4, lblValue5, lblValue6, lblValue7];
        string[] data =
        [
            user.StaffId,
            user.Email,
            string.IsNullOrWhiteSpace(user.Phone) ? "Chưa cập nhật" : user.Phone,
            string.IsNullOrWhiteSpace(user.Department) ? "Không thuộc khoa" : user.Department,
            role,
            approvalText,
            user.CreatedAt.ToString("dd/MM/yyyy HH:mm"),
            user.LastLogin?.ToString("dd/MM/yyyy HH:mm") ?? "Chưa có"
        ];

        for (int i = 0; i < values.Length; i++)
            values[i].Text = data[i];

        lblValue5.ForeColor = user.IsAdmin || user.ApprovalStatus == "APPROVED"
            ? Color.FromArgb(24, 114, 76)
            : user.ApprovalStatus == "REJECTED"
                ? Color.FromArgb(180, 35, 24)
                : Color.FromArgb(169, 110, 22);

        lblAccessNotice.Text = user.IsAdmin
            ? "Quyền quản trị dùng để duyệt yêu cầu tài khoản, phân phòng và quản lý phiên."
            : IsApprovedDoctor(user)
                ? "Tài khoản Bác sĩ đã được duyệt. Bạn có thể gửi thông tin/quan sát bệnh nhân theo chuẩn FHIR R4."
                : user.ApprovalStatus == "APPROVED"
                    ? "Vai trò đã được admin duyệt." + (string.IsNullOrWhiteSpace(user.ManagedRoom) ? "" : $" Phòng phụ trách: {user.ManagedRoom}.")
                    : user.ApprovalStatus == "REJECTED"
                        ? "Yêu cầu tài khoản đã bị từ chối. Hãy liên hệ admin bệnh viện để được hỗ trợ."
                        : "Quyền truy cập luồng dữ liệu chưa được cấp. Hãy nhấn \"Tải lại trạng thái\" sau khi admin phê duyệt.";

        btnQuanTri.Visible = user.IsAdmin;
        btnGuiQuanSat.Visible = IsApprovedDoctor(user);
    }

    // Tai lai ho so tu API/CSDL de nguoi dung biet ngay khi tai khoan vua duoc admin duyet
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
                BindUser(result.User);
                string summary = IsApprovedDoctor(result.User)
                    ? "Đã duyệt Bác sĩ"
                    : result.User.ApprovalStatus == "APPROVED"
                        ? "Đã duyệt"
                        : result.User.ApprovalStatus == "REJECTED"
                            ? "Đã từ chối"
                            : "Đang chờ duyệt";
                lblReloadStatus.ForeColor = Color.FromArgb(24, 114, 76);
                lblReloadStatus.Text = $"Đã cập nhật lúc {DateTime.Now:HH:mm:ss} ({summary}).";
            }
            else
            {
                lblReloadStatus.ForeColor = Color.FromArgb(180, 35, 24);
                lblReloadStatus.Text = result.Message;
            }
        }
        finally
        {
            btnTaiLai.Enabled = true;
            UseWaitCursor = false;
        }
    }

    // Mo cua so quan tri neu nguoi dung hien tai la admin
    private void OpenAdmin()
    {
        if (currentUser is not { IsAdmin: true }) return;
        using var form = new AdminForm(currentUser, adminService ?? new AdminService(new UserRepository(
            () => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? "")));
        form.ShowDialog(this);
    }

    // Mo cua so gui thong tin va quan sat benh nhan danh cho Bac si da duoc duyet
    private void OpenPatientObservation()
    {
        if (!IsApprovedDoctor(currentUser)) return;
        var observationService = (authService as IDoctorObservationService)
            ?? (adminService as IDoctorObservationService)
            ?? new AuthService(new UserRepository(
                () => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? ""));

        using var form = new PatientObservationForm(currentUser!, observationService, authService as HospitalApiClient);
        form.ShowDialog(this);
    }
}

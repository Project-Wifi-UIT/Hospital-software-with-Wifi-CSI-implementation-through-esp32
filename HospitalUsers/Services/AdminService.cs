// Doc danh sach cho duyet va xu ly duyet hoac tu choi vai tro.
// Chi quan tri vien duoc xu ly; khong cap vai tro khac vai tro da de nghi.
using HospitalUsers.Data;
using HospitalUsers.Models;
using Microsoft.Data.SqlClient;

namespace HospitalUsers.Services;

// Dich vu quan tri duyet hoac tu choi vai tro nhan vien, chi cho phep tai khoan co IsAdmin=true.
public sealed class AdminService(IUserRepository repository) : IAdminService
{
    private static bool IsActiveAdmin(User? admin) =>
        admin is { IsAdmin: true } && admin.ApprovalStatus is not ("SUSPENDED" or "REJECTED");

    // Tai danh sach tai khoan dang cho duyet sau khi kiem tra quyen quan tri.
    public async Task<(IReadOnlyList<User>? Users, string? Error)> LoadPendingAsync(User admin)
    {
        if (!IsActiveAdmin(admin)) return (null, "Tài khoản này không có quyền quản trị.");
        try { return (await repository.GetPendingUsersAsync(), null); }
        catch (Exception ex) { return (null, SafeError(ex)); }
    }

    // Kiem tra quyen quan tri, tinh hop le cua quyet dinh/vai tro roi cap nhat DB va ghi nhat ky.
    public async Task<(bool Success, string Message)> DecideAsync(User admin, int staffUserId,
        string decision, string? approvedRole)
    {
        if (!IsActiveAdmin(admin)) return (false, "Tài khoản này không có quyền quản trị.");
        if (decision is not ("APPROVED" or "REJECTED")) return (false, "Lựa chọn xử lý không hợp lệ.");
        if (decision == "APPROVED" && !Validation.Roles.Contains(approvedRole))
            return (false, "Chỉ được cấp một trong các vai trò đã đăng ký.");
        if (decision == "REJECTED") approvedRole = null;
        try
        {
            bool changed = await repository.DecideRequestAsync(staffUserId, admin.UserId, decision, approvedRole);
            return changed
                ? (true, decision == "APPROVED" ? "Đã duyệt vai trò." : "Đã từ chối yêu cầu.")
                : (false, "Yêu cầu không còn chờ duyệt hoặc tài khoản quản trị chưa được bật.");
        }
        catch (Exception ex) { return (false, SafeError(ex)); }
    }

    public async Task<(bool Success, string Message)> RevokeSessionsAsync(User admin, string targetStaffId)
    {
        if (!IsActiveAdmin(admin)) return (false, "Tài khoản này không có quyền quản trị.");
        string target = (targetStaffId ?? "").Trim().ToUpperInvariant();
        if (!Validation.IsStaffId(target)) return (false, "Mã nhân viên không hợp lệ.");
        try
        {
            bool ok = await repository.RevokeSessionsAsync(target, admin.StaffId);
            return ok
                ? (true, "Đã tăng TokenVersion, thu hồi toàn bộ JWT và ghi nhận vào SecurityAuditLogs.")
                : (false, "Không tìm thấy nhân viên hoặc không thể tăng TokenVersion.");
        }
        catch (Exception ex) { return (false, SafeError(ex)); }
    }

    public async Task<(bool Success, string Message)> SuspendUserAsync(User admin, string targetStaffId)
    {
        if (!IsActiveAdmin(admin)) return (false, "Tài khoản này không có quyền quản trị.");
        string target = (targetStaffId ?? "").Trim().ToUpperInvariant();
        if (!Validation.IsStaffId(target)) return (false, "Mã nhân viên không hợp lệ.");
        if (string.Equals(admin.StaffId, target, StringComparison.OrdinalIgnoreCase))
            return (false, "Admin không thể tự khóa tài khoản của chính mình.");

        try
        {
            bool ok = await repository.SuspendUserAsync(target, admin.StaffId);
            return ok
                ? (true, "Đã khóa tài khoản (SUSPENDED), thu hồi JWT và ghi nhận vào SecurityAuditLogs.")
                : (false, "Chỉ có thể khóa tài khoản nhân viên đang APPROVED (không khóa Admin).");
        }
        catch (Exception ex) { return (false, SafeError(ex)); }
    }

    public async Task<(bool Success, string Message)> UnsuspendUserAsync(User admin, string targetStaffId)
    {
        if (!IsActiveAdmin(admin)) return (false, "Tài khoản này không có quyền quản trị.");
        string target = (targetStaffId ?? "").Trim().ToUpperInvariant();
        if (!Validation.IsStaffId(target)) return (false, "Mã nhân viên không hợp lệ.");
        try
        {
            bool ok = await repository.UnsuspendUserAsync(target, admin.StaffId);
            return ok
                ? (true, "Đã mở khóa tài khoản (APPROVED), làm mới TokenVersion và ghi nhận vào SecurityAuditLogs.")
                : (false, "Chỉ có thể mở khóa tài khoản đang ở trạng thái SUSPENDED.");
        }
        catch (Exception ex) { return (false, SafeError(ex)); }
    }

    public async Task<(bool Success, string Message)> AssignNurseRoomAsync(User admin, string nurseStaffId, string roomNumber)
    {
        if (!IsActiveAdmin(admin)) return (false, "Tài khoản này không có quyền quản trị.");
        string target = (nurseStaffId ?? "").Trim().ToUpperInvariant();
        if (!Validation.IsStaffId(target)) return (false, "Mã nhân viên không hợp lệ.");
        string room = (roomNumber ?? "").Trim();
        if (string.IsNullOrWhiteSpace(room) || room.Length > 50)
            return (false, "Mã phòng trực không được để trống hoặc quá 50 ký tự.");

        try
        {
            bool ok = await repository.AssignNurseRoomAsync(target, room, admin.StaffId);
            return ok
                ? (true, $"Đã phân công phòng {room} cho điều dưỡng {target}.")
                : (false, "Không tìm thấy điều dưỡng đã được duyệt với mã này.");
        }
        catch (Exception ex) { return (false, SafeError(ex)); }
    }

    // Quy doi loi SQL/ket noi thanh thong bao an toan cho nguoi dung, khong lo chi tiet DB.
    private static string SafeError(Exception ex) => ex switch
    {
        SqlException sql when sql.Number is 207 or 208 => "Cơ sở dữ liệu chưa được cập nhật. Hãy chạy script cập nhật trên Ubuntu.",
        SqlException or TimeoutException or System.IO.IOException => AuthService.ConnectionError,
        _ => "Không thể hoàn tất thao tác quản trị. Vui lòng thử lại."
    };
}

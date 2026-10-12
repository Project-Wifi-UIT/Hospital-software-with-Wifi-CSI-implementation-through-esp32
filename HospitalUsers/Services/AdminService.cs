using HospitalUsers.Data;
using HospitalUsers.Models;
using Microsoft.Data.SqlClient;

namespace HospitalUsers.Services;

public sealed class AdminService(IUserRepository repository) : IAdminService
{
    public async Task<(IReadOnlyList<User>? Users, string? Error)> LoadPendingAsync(User admin)
    {
        if (!admin.IsAdmin) return (null, "Tài khoản này không có quyền quản trị.");
        try { return (await repository.GetPendingUsersAsync(), null); }
        catch (Exception ex) { return (null, SafeError(ex)); }
    }

    public async Task<(bool Success, string Message)> DecideAsync(User admin, int staffUserId,
        string decision, string? approvedRole)
    {
        if (!admin.IsAdmin) return (false, "Tài khoản này không có quyền quản trị.");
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

    private static string SafeError(Exception ex) => ex switch
    {
        SqlException sql when sql.Number is 207 or 208 => "Cơ sở dữ liệu chưa được cập nhật. Hãy chạy script cập nhật trên Ubuntu.",
        SqlException or TimeoutException or System.IO.IOException => AuthService.ConnectionError,
        _ => "Không thể hoàn tất thao tác quản trị. Vui lòng thử lại."
    };
}

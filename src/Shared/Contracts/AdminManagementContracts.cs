// Dinh nghia cac hop dong du lieu cho giao dien Quan tri he thong (Nhat ky, Quan ly tai khoan, Ket qua thao tac).
// Thuan .NET de tuong thich bien dich chia se voi HospitalApi; khong chua thong tin nhay cam hay mat khau.
namespace HospitalUsers.Models;

// Ban ghi nhat ky he thong phuc vu hien thi danh sach va kiem tra chi tiet tai AdminDashboardForm / LogDetailForm.
public sealed record AdminSystemLogEntry(
    string LogId,
    DateTimeOffset Timestamp,
    string ActorStaffId,
    string ActorName,
    string ActorRole,
    string Action,
    string Severity,
    string Status,
    string? IpAddress,
    string Endpoint,
    string Summary,
    string DetailPayload,
    string ExecutionResult);

// Ho so tom tat tai khoan phuc vu trang Quan ly, Chan va Xoa tai khoan (AccountManagementForm).
public sealed record ManagedAccountSummary(
    int UserId,
    string StaffId,
    string FullName,
    string Email,
    string Phone,
    string Department,
    string Role,
    string Status,
    bool IsAdmin,
    DateTime CreatedAt,
    DateTime? LastLogin,
    string? StatusNote = null,
    bool CanSuspend = true,
    bool CanDelete = true);

public sealed record AccountAppointment(Guid Id, string Role, string Scope)
{
    public override string ToString() => DepartmentCatalog.Find(Scope) is { } department
        ? $"{Role} — {department.Summary.DisplayName} ({Scope})"
        : $"{Role} ({Scope})";
}

public sealed record AccountAccess(bool Scoped, AccountAppointment[] Appointments);

// Ket qua thuc thi thao tac quan tri (Chan, Bo chan, Xoa tai khoan).
public sealed record AdminActionResult(bool Success, string Message);

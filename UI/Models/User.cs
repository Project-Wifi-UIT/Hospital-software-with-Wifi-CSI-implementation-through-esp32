// Khai bao thong tin tai khoan, dang ky va ket qua xu ly.
// Salt va PasswordHash chi phuc vu kiem tra mat khau; khong dua len giao dien.
namespace HospitalUsers.Models;

// Ho so tai khoan noi bo (gom Salt va PasswordHash de kiem tra phia may chu/kho).
public sealed record User(int UserId, string StaffId, string FullName, string Email,
    string? Department, string? RequestedRole, string? Phone, bool Consent,
    DateTime CreatedAt, DateTime? LastLogin, string Salt, string PasswordHash,
    bool IsAdmin = false, string ApprovalStatus = "PENDING", string? ApprovedRole = null, string ManagedRoom = "", int TokenVersion = 1);

// Du lieu dau vao khi nhan vien dien bieu mau dang ky.
public sealed record Registration(string StaffId, string FullName, string Email,
    string? Department, string? RequestedRole, string Phone, string Password,
    string Confirmation, bool Consent);

// Ket qua tra ve cho tang giao dien, kem thong tin thu thach MFA hoac loi tung o nhap.
public sealed record OperationResult(bool Success, string Message,
    IReadOnlyDictionary<string, string>? Errors = null, User? User = null,
    string? ChallengeId = null, string? OtpPurpose = null, DateTimeOffset? ExpiresAt = null,
    string? RecoveryToken = null, string? DeliveryTicket = null,
    string? AuthenticatorSecret = null, string? AuthenticatorUri = null, IReadOnlyList<string>? RecoveryCodes = null,
    // BlockedUntil duoc LoginForm va AuthenticatorForm dung de chan nhap.
    string? AccessToken = null, DateTimeOffset? BlockedUntil = null);

// Nhat ky bao mat khong chua mat khau hay token.
public sealed record SecurityAuditLogEntry(long Id, string ActorStaffId, string? TargetStaffId,
    string? TargetDepartmentId, string Action, string Result, DateTime CreatedAtUtc);

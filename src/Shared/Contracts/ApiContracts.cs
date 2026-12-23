// Khai bao mau yeu cau va ket qua trao doi voi API.
// UserProfile khong chua mat khau hay ban bam; giu cac truong xac thuc hien co.
namespace HospitalUsers.Models;

// Public responses deliberately have no password hash or salt properties.
// Phan hoi cong khai cho client khong bao gio chua ban bam mat khau hay salt.
public sealed record UserProfile(int UserId, string StaffId, string FullName, string Email,
    string? Department, string? RequestedRole, string? Phone, bool Consent,
    DateTime CreatedAt, DateTime? LastLogin, bool IsAdmin, string ApprovalStatus, string? ApprovedRole, string ManagedRoom = "", int TokenVersion = 1)
{
    public static UserProfile From(User u) => new(u.UserId, u.StaffId, u.FullName, u.Email,
        u.Department, u.RequestedRole, u.Phone, u.Consent, u.CreatedAt, u.LastLogin,
        u.IsAdmin, u.ApprovalStatus, u.ApprovedRole, u.ManagedRoom, u.TokenVersion);
    public User ToUser() => new(UserId, StaffId, FullName, Email, Department, RequestedRole,
        Phone, Consent, CreatedAt, LastLogin, "", "", IsAdmin, ApprovalStatus, ApprovedRole, ManagedRoom, TokenVersion);
}

// Cac ban ghi yeu cau/phan hoi JSON cho dang nhap, duyet vai tro, TOTP va dat lai mat khau.
public sealed record LoginRequest(string? Identifier, string? Password);
public sealed record DecisionRequest(string? Decision, string? ApprovedRole, string? ManagedRoom = null);
public sealed record ApiResult(bool Success, string Message,
    IReadOnlyDictionary<string, string>? Errors = null, UserProfile? User = null,
    string? AccessToken = null, DateTimeOffset? ExpiresAt = null,
    string? ChallengeId = null, string? OtpPurpose = null, string? RecoveryToken = null, string? DeliveryTicket = null,
    string? AuthenticatorSecret = null, string? AuthenticatorUri = null, IReadOnlyList<string>? RecoveryCodes = null,
    // Thoi diem het khoa duoc AuthenticatorService tra ve va HospitalApiClient doc.
    DateTimeOffset? BlockedUntil = null, string? LoginIdentifier = null);
public sealed record PendingResponse(bool Success, string Message, IReadOnlyList<UserProfile>? Users = null);
public sealed record OtpRequest(string? ChallengeId, string? Code, string? Purpose);
public sealed record ResendRequest(string? ChallengeId);
public sealed record RecoveryRequest(string? Identifier);
public sealed record PasswordResetRequest(string? RecoveryToken, string? Password, string? Confirmation);
public sealed record OtpDeliveryRequest(string? DeliveryTicket, string? Email);
public sealed record AuthenticatorSetupRequest(string? ChallengeId, string? EnrollmentToken);

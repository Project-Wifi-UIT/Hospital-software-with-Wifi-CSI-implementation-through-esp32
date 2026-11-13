namespace HospitalUsers.Models;

// Public responses deliberately have no password hash or salt properties.
public sealed record UserProfile(int UserId, string StaffId, string FullName, string Email,
    string? Department, string? RequestedRole, string? Phone, bool Consent,
    DateTime CreatedAt, DateTime? LastLogin, bool IsAdmin, string ApprovalStatus, string? ApprovedRole)
{
    public static UserProfile From(User u) => new(u.UserId, u.StaffId, u.FullName, u.Email,
        u.Department, u.RequestedRole, u.Phone, u.Consent, u.CreatedAt, u.LastLogin,
        u.IsAdmin, u.ApprovalStatus, u.ApprovedRole);
    public User ToUser() => new(UserId, StaffId, FullName, Email, Department, RequestedRole,
        Phone, Consent, CreatedAt, LastLogin, "", "", IsAdmin, ApprovalStatus, ApprovedRole);
}

public sealed record LoginRequest(string? Identifier, string? Password);
public sealed record DecisionRequest(string? Decision, string? ApprovedRole);
public sealed record ApiResult(bool Success, string Message,
    IReadOnlyDictionary<string, string>? Errors = null, UserProfile? User = null,
    string? AccessToken = null, DateTimeOffset? ExpiresAt = null,
    string? ChallengeId = null, string? OtpPurpose = null, string? RecoveryToken = null, string? DeliveryTicket = null,
    string? AuthenticatorSecret = null, string? AuthenticatorUri = null, IReadOnlyList<string>? RecoveryCodes = null);
public sealed record PendingResponse(bool Success, string Message, IReadOnlyList<UserProfile>? Users = null);
public sealed record OtpRequest(string? ChallengeId, string? Code, string? Purpose);
public sealed record ResendRequest(string? ChallengeId);
public sealed record RecoveryRequest(string? Identifier);
public sealed record PasswordResetRequest(string? RecoveryToken, string? Password, string? Confirmation);
public sealed record OtpDeliveryRequest(string? DeliveryTicket, string? Email);
public sealed record AuthenticatorSetupRequest(string? ChallengeId, string? EnrollmentToken);

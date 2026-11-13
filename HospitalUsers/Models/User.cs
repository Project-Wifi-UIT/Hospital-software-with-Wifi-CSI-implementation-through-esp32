namespace HospitalUsers.Models;

public sealed record User(int UserId, string StaffId, string FullName, string Email,
    string? Department, string? RequestedRole, string? Phone, bool Consent,
    DateTime CreatedAt, DateTime? LastLogin, string Salt, string PasswordHash,
    bool IsAdmin = false, string ApprovalStatus = "PENDING", string? ApprovedRole = null);

public sealed record Registration(string StaffId, string FullName, string Email,
    string? Department, string? RequestedRole, string Phone, string Password,
    string Confirmation, bool Consent);

public sealed record OperationResult(bool Success, string Message,
    IReadOnlyDictionary<string, string>? Errors = null, User? User = null,
    string? ChallengeId = null, string? OtpPurpose = null, DateTimeOffset? ExpiresAt = null,
    string? RecoveryToken = null, string? DeliveryTicket = null,
    string? AuthenticatorSecret = null, string? AuthenticatorUri = null, IReadOnlyList<string>? RecoveryCodes = null);

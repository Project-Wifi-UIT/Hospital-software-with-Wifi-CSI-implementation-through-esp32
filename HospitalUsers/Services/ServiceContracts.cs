using HospitalUsers.Models;

namespace HospitalUsers.Services;

public interface IAuthService
{
    Task<OperationResult> RegisterAsync(Registration input);
    Task<OperationResult> LoginAsync(string identifier, string password);
    Task LogoutAsync();
}

public interface IAdminService
{
    Task<(IReadOnlyList<User>? Users, string? Error)> LoadPendingAsync(User admin);
    Task<(bool Success, string Message)> DecideAsync(User admin, int staffUserId, string decision, string? approvedRole);
}

public interface IOtpAuthService : IAuthService
{
    Task<OperationResult> SendOtpAsync(string deliveryTicket, string email);
    Task<OperationResult> VerifyOtpAsync(string challengeId, string code, string purpose);
    Task<OperationResult> ResendOtpAsync(string challengeId);
    Task<OperationResult> BeginRecoveryAsync(string identifier);
    Task<OperationResult> ResetPasswordAsync(string recoveryToken, string password, string confirmation);
}

public interface IAuthenticatorAuthService : IOtpAuthService
{
    Task<OperationResult> BeginAuthenticatorSetupAsync(string challengeId, string enrollmentToken);
}

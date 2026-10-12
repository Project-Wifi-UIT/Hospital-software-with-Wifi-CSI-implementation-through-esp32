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

using System.Net.Http.Json;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

public sealed partial class HospitalApiClient
{
    internal async Task<OperationResult> BeginMailAsync(string identifier)
    {
        var response = await AuthRequestAsync("api/auth/recovery/send", new RecoveryRequest(identifier), false);
        return response with { OtpPurpose = "totp-mail-review" };
    }

    private async Task<OperationResult> VerifyMailAsync(string id, string code)
    {
        var response = await AuthRequestAsync("api/auth/recovery/verify", new OtpRequest(id, code, null), false);
        return response with { Success = response.DeliveryTicket != null };
    }

    internal Task<OperationResult> CheckReviewAsync(string ticket) =>
        AuthRequestAsync("api/auth/recovery/claim", new ResendRequest(ticket), false);

    internal async Task<ResetReview[]?> PendingResetsAsync()
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Get, "api/admin/users/recovery");
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ResetReview[]>() : null;
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return null; }
    }

    internal async Task<bool> ReviewResetAsync(Guid id, bool approve)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Post, $"api/admin/users/recovery/{id}", new ResetDecision(approve));
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return false; }
    }
}

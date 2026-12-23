using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

public sealed class PatientPortalApiService : IPatientAuthService, IPatientPortalService, IPatientAssistantService, IPatientAssistantResetService, IDisposable
{
    private readonly HttpClient http;
    private string? patientToken;
    public DateTimeOffset? BlockedUntil { get; private set; }
    public bool EndpointUnavailable { get; private set; }

    public PatientPortalApiService(string baseUrl)
    {
        var uri = new Uri(baseUrl, UriKind.Absolute);
        if (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback))
            throw new ArgumentException("Patient API requires HTTPS or loopback HTTP.", nameof(baseUrl));
        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new ArgumentException("Use a base URL without credentials, query or fragment.", nameof(baseUrl));

        http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(45)
        };
    }

    public async Task<PatientLoginResult> LoginAsync(string identifier, string password)
    {
        patientToken = null;
        EndpointUnavailable = false;
        var (status, login, _) = await SendAsync<PatientLoginResponse>(HttpMethod.Post, "api/patient/auth/login",
            JsonContent.Create(new PatientLoginRequest(identifier.Trim(), password)));
        EndpointUnavailable = status == 404;
        BlockedUntil = login?.BlockedUntil;
        if (status == 200 && login is { Success: true, Patient: not null } && !string.IsNullOrWhiteSpace(login.AccessToken))
        {
            patientToken = login.AccessToken;
            return new(true, login.Message, Patient: login.Patient);
        }

        string message = login?.Message ?? HospitalApiClient.Unavailable;
        if (BlockedUntil is { } until)
            message += $" Thử lại lúc {until.ToLocalTime():HH:mm:ss dd/MM/yyyy}.";
        return new(false, message, login?.Errors);
    }

    public async Task LogoutAsync()
    {
        try
        {
            await SendAsync<PatientProfileResponse>(HttpMethod.Post, "api/patient/auth/logout");
        }
        finally
        {
            patientToken = null;
        }
    }

#if CLIENT_DISTRIBUTION
    private const string unavailableMessage = "Tính năng này chưa được kích hoạt trên máy chủ hiện tại.";

    public Task<PatientAuthActionResult> RegisterAsync(PatientRegisterRequest request)
        => Task.FromResult(new PatientAuthActionResult(false, unavailableMessage));

#else
    public Task<PatientAuthActionResult> RegisterAsync(PatientRegisterRequest request)
        => PatientPortalAuthService.Shared.RegisterAsync(request);
#endif

    private string? resetChallenge, resetToken, resetContact;
    internal void ClearRecovery() => resetChallenge = resetToken = resetContact = null;

    private async Task<ApiResult> RecoveryAsync(string action, HttpContent content)
    {
        var (status, body, _) = await SendAsync<ApiResult>(HttpMethod.Post, "api/patient/auth/recovery/" + action, content);
        if (status == 429) return new(false, "Vui lòng đợi một phút trước khi thử lại.");
        return status == 200 && body != null ? body : new(false, HospitalApiClient.Unavailable);
    }

    public async Task<PatientPasswordResetOtpResult> RequestPasswordResetAsync(string contact)
    {
        ClearRecovery();
        var response = await RecoveryAsync("send", JsonContent.Create(new RecoveryRequest(contact)));
        if (!response.Success || response.ChallengeId == null) return new(false, response.Message);
        resetChallenge = response.ChallengeId;
        resetContact = contact;
        return new(true, response.Message);
    }

    public async Task<PatientAuthActionResult> VerifyResetOtpAsync(string contact, string otpCode)
    {
        if (contact != resetContact || resetChallenge == null) return new(false, "Hãy yêu cầu mã mới.");
        var response = await RecoveryAsync("verify", JsonContent.Create(new OtpRequest(resetChallenge, otpCode, null)));
        if (!response.Success || response.RecoveryToken == null) return new(false, response.Message);
        resetToken = response.RecoveryToken;
        resetChallenge = null;
        return new(true, response.Message);
    }

    public async Task<PatientAuthActionResult> ResetPasswordAsync(string contact, string otpCode, string newPassword, string confirmPassword)
    {
        if (contact != resetContact || resetToken == null) return new(false, "Hãy xác minh lại email.");
        var result = await RecoveryAsync("reset", JsonContent.Create(new PasswordResetRequest(resetToken, newPassword, confirmPassword)));
        if (result.Success) ClearRecovery();
        return new(result.Success, result.Message, SuggestedLoginIdentifier: result.LoginIdentifier);
    }

    public Task<PatientProfile?> GetProfileAsync(string patientId) =>
        ReadProfileAsync(patientId, HttpMethod.Get, "api/patient/me");

    public Task<PatientProfile?> UpdateConsentAsync(string patientId, string consentId, bool granted) =>
        ReadProfileAsync(patientId, HttpMethod.Put, $"api/patient/me/consents/{Uri.EscapeDataString(consentId)}",
            JsonContent.Create(new PatientConsentUpdateRequest(granted)));

    private async Task<PatientProfile?> ReadProfileAsync(string patientId, HttpMethod method, string path, HttpContent? content = null)
    {
        var (status, result, _) = await SendAsync<PatientProfileResponse>(method, path, content);
        return status == 200 && result is { Success: true, Patient: not null } && result.Patient.PatientId == patientId
            ? result.Patient : null;
    }

    public async Task<IReadOnlyList<PatientConsentItem>> GetConsentsAsync(string patientId) =>
        (await GetProfileAsync(patientId))?.Consents ?? [];

    public async Task<IReadOnlyList<PatientAccessHistoryEntry>> GetAccessHistoryAsync(string patientId) =>
        (await GetProfileAsync(patientId))?.AccessHistory ?? [];

    public async Task<string> ExportFhirPatientJsonAsync(string patientId) =>
        await GetProfileAsync(patientId) is { } profile ? FhirPatientJsonSerializer.ToFhirR4Json(profile) : "{}";

    public async Task<int> ResetConversationAsync(string conversationId, CancellationToken cancellationToken = default)
    {
        if (conversationId.Length is < 1 or > 64 ||
            conversationId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))) return 400;
        var (status, _, _) = await SendAsync<PatientAssistantApiResponse>(HttpMethod.Delete,
            $"api/patient-assistant/conversations/{conversationId}", cancellationToken: cancellationToken);
        return status;
    }

    public async Task<PatientAssistantResponse> AskAsync(string message, string? conversationId,
        CancellationToken cancellationToken = default)
    {
        var (status, body, requestId) = await SendAsync<PatientAssistantApiResponse>(HttpMethod.Post,
            "api/patient-assistant", JsonContent.Create(new PatientAssistantRequest(message, conversationId)), cancellationToken);
        return new(status, status == 200 && body?.Success == true, body?.Message ?? HospitalApiClient.Unavailable,
            body is not null && body.RequestId != Guid.Empty ? body.RequestId.ToString() : requestId,
            body?.ConversationId, body?.GuardVerdict ?? PatientAssistantVerdicts.NotEvaluated,
            body?.PromptTopicClass ?? PatientAssistantPromptTopics.Unclassified, body?.ResponseId,
            body?.Disclaimer, body?.IsEmergency ?? false,
            body?.GuidanceCard, body?.Clarification, body?.QuickActions);
    }

    // Read error envelopes too, including emergency instructions during a service outage.
    private async Task<(int Status, T? Body, string? RequestId)> SendAsync<T>(HttpMethod method, string path,
        HttpContent? content = null, CancellationToken cancellationToken = default) where T : class
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        var token = patientToken;
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        int status = 503;
        string? requestId = null;
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            status = (int)response.StatusCode;
            if (status == 401) Interlocked.CompareExchange(ref patientToken, null, token);
            if (method == HttpMethod.Delete) return (status, null, null);
            if (response.Headers.TryGetValues("X-Request-ID", out var ids))
                requestId = ids.FirstOrDefault();
            return (status, await response.Content.ReadFromJsonAsync<T>(cancellationToken), requestId);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException ||
            ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return (status == 200 ? 503 : status, null, requestId);
        }
    }

    public void Dispose()
    {
        patientToken = null;
        http.Dispose();
    }
}

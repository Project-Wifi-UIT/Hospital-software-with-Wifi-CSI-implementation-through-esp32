// Gui yeu cau tu ung dung Windows den may chu va doc ket qua.
// Giu ve dang nhap trong bo nho; khoa JWT cua API va mat khau database o may chu.
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

public interface ISessionAuditReader
{
    Task<SessionAuditEntry[]> GetSessionAuditAsync();
}

public interface IPatientAssistantAuditReader
{
    Task<PatientAssistantAdminAuditResponse> GetPatientAssistantAuditAsync(User admin, Guid? requestId = null);
}

public sealed partial class HospitalApiClient : IAuthenticatorAuthService, IAdminService, IUserManagementService, IAdminLogReader, ISessionAuditReader, IPatientAssistantAuditReader, IDoctorObservationService, IDisposable
{
    public const string Unavailable = "Không thể kết nối máy chủ bệnh viện. Hãy kiểm tra Internet và thử lại.";
    private readonly HttpClient http;
    internal string BaseUrl => http.BaseAddress!.AbsoluteUri;
    private string? token;
    internal Guid? AccountAppointmentId { get; set; }
    internal bool AuditOnly { get; set; }
    internal bool ScopedAccounts { get; private set; }

    async Task<IReadOnlyList<AdminSystemLogEntry>> IAdminLogReader.GetLogsAsync(User admin, string? keyword,
        string? severity, string? status)
    {
        var logs = await ReadAccountActivityAsync("");
        return logs.Where(log =>
            (string.IsNullOrWhiteSpace(keyword) || log.Summary.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase)
                || log.Action.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase)
                || log.LogId.Equals(keyword.Trim(), StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(severity) || string.Equals(log.Severity, severity, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(status) || string.Equals(log.Status, status, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    async Task<AdminSystemLogEntry?> IAdminLogReader.GetLogByIdAsync(User admin, string logId)
    {
        if (!long.TryParse(logId, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0)
            return null;
        return (await ReadAccountActivityAsync(FormattableString.Invariant($"?id={id}"))).SingleOrDefault();
    }

    public async Task<PatientAssistantAdminAuditResponse> GetPatientAssistantAuditAsync(User admin, Guid? requestId = null)
    {
        var query = requestId is Guid id ? $"?requestId={id:D}" : "";
        using var response = await SendAsync(HttpMethod.Get, "api/admin/patient-assistant/audit" + query);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(ErrorFor(response.StatusCode));
        var audit = await response.Content.ReadFromJsonAsync<PatientAssistantAdminAuditResponse>();
        return audit?.Entries is not null ? audit : throw new InvalidOperationException(Unavailable);
    }

    public async Task<SessionAuditEntry[]> GetSessionAuditAsync()
    {
        using var response = await SendAsync(HttpMethod.Get, "api/admin/session-audit");
        if (response.StatusCode == HttpStatusCode.NotFound) return []; // Older server.
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<SessionAuditEntry[]>() ?? throw new InvalidOperationException(Unavailable);
    }

    private async Task<AdminSystemLogEntry[]> ReadAccountActivityAsync(string query)
    {
        using var response = await SendAsync(HttpMethod.Get, "api/admin/users/activity" + query);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(ErrorFor(response.StatusCode));
        return await response.Content.ReadFromJsonAsync<AdminSystemLogEntry[]>() ?? throw new InvalidOperationException(Unavailable);
    }

    internal async Task<AccountAccess> GetAccountAccessAsync()
    {
        AccountAppointmentId = null;
        AuditOnly = false;
        ScopedAccounts = false;
        try
        {
            using var response = await SendAsync(HttpMethod.Get, "api/admin/account-access?includeAssistantAudit=true");
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(ErrorFor(response.StatusCode));
            var access = await response.Content.ReadFromJsonAsync<AccountAccess>() ?? throw new InvalidOperationException(Unavailable);
            ScopedAccounts = access.Scoped;
            return access;
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { throw new InvalidOperationException(Unavailable, ex); }
    }


    // Kiem tra URL may chu: bat buoc HTTPS (hoac HTTP rieng tren Tailscale/loopback khi thu) va tat tu chuyen huong.
    public HospitalApiClient(string baseUrl, bool privateAdmin = false)
    {
        var uri = new Uri(baseUrl, UriKind.Absolute);
        bool tailnet = IPAddress.TryParse(uri.Host, out var ip) && ip.GetAddressBytes() is var bytes
            && bytes.Length == 4 && bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127;
        if (privateAdmin && (!tailnet || uri.Port != 18082 || uri.AbsolutePath != "/"))
            throw new ArgumentException("Admin access requires the server Tailscale IPv4 address on port 18082.");
        if (uri.Scheme != "https" && !(uri.Scheme == "http" && (uri.IsLoopback || privateAdmin && tailnet)))
            throw new ArgumentException("API requires HTTPS (HTTP allowed only on loopback for tests).");
        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new ArgumentException("Use an API base URL without credentials, query, or fragment.");
        http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = !privateAdmin && !uri.IsLoopback })
            { BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(15) };
    }

    // LoginForm goi endpoint health de kiem tra API qua cung dia chi dang nhap.
    public async Task<bool> CheckServerAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            var health = await http.GetFromJsonAsync<ServerHealth>("health", timeout.Token);
            return health?.Status == "ok";
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return false; }
    }

    private sealed record ServerHealth(string Status);

    // Kiem tra bieu mau dang ky truoc o client roi gui len /api/auth/register.
    public async Task<OperationResult> RegisterAsync(Registration input)
    {
        var errors = Validation.Register(input);
        if (errors.Count > 0) return new(false, "Vui lòng kiểm tra các ô được đánh dấu.", errors);
        return await AuthRequestAsync("api/auth/register", input, false);
    }

    // Xoa token cu trong bo nho roi gui thong tin dang nhap len /api/auth/login.
    public async Task<OperationResult> LoginAsync(string identifier, string password)
    {
        var errors = Validation.Login(identifier, password);
        if (errors.Count > 0) return new(false, "Vui lòng kiểm tra thông tin đăng nhập.", errors);
        token = null;
        return await AuthRequestAsync("api/auth/login", new LoginRequest(identifier, password), true);
    }

    // Ham dung chung gui yeu cau xac thuc POST, xu ly gioi han toc do/5xx va luu AccessToken khi hoan tat.
    private async Task<OperationResult> AuthRequestAsync<T>(string path, T body, bool login)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(path, body);
            // AuthRequestAsync doc JSON 429 de giu BlockedUntil cho man hinh dang nhap.
            if (response.StatusCode == HttpStatusCode.TooManyRequests &&
                response.Content.Headers.ContentType?.MediaType != "application/json")
                return new(false, "Bạn thao tác quá nhanh. Vui lòng chờ một phút rồi thử lại.");
            if ((int)response.StatusCode >= 500) return new(false, Unavailable);
            var result = await response.Content.ReadFromJsonAsync<ApiResult>();
            if (result is null) return new(false, Unavailable);
            if (result.Success && !response.IsSuccessStatusCode) return new(false, Unavailable);
            if (login && result.Success && result.ChallengeId is null && result.DeliveryTicket is null)
            {
                if (result.User is null || string.IsNullOrWhiteSpace(result.AccessToken)) return new(false, Unavailable);
                token = result.AccessToken;
            }
            return new(result.Success && result.ChallengeId is null && result.DeliveryTicket is null, result.Message, result.Errors, result.User?.ToUser(), result.ChallengeId, result.OtpPurpose, result.ExpiresAt, result.RecoveryToken, result.DeliveryTicket,
                result.AuthenticatorSecret,result.AuthenticatorUri,result.RecoveryCodes,
                AccessToken: result.AccessToken, BlockedUntil: result.BlockedUntil);
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return new(false, Unavailable); }
    }

    // Cac ham goi API xac thuc TOTP, thiet lap ung dung, khoi phuc mat khau va lay ho so /api/me.
    public Task<OperationResult> SendOtpAsync(string ticket, string email) => AuthRequestAsync("api/auth/otp/send", new OtpDeliveryRequest(ticket, email), false);
    public Task<OperationResult> VerifyOtpAsync(string id, string code, string purpose) => AuthRequestAsync("api/auth/otp/verify", new OtpRequest(id, code, purpose), purpose is "login" or "totp-login");
    public Task<OperationResult> BeginAuthenticatorSetupAsync(string id,string enrollmentToken) => AuthRequestAsync("api/auth/authenticator/setup",new AuthenticatorSetupRequest(id,enrollmentToken),false);
    public Task<OperationResult> ResendOtpAsync(string id) => AuthRequestAsync("api/auth/otp/resend", new ResendRequest(id), false);
    public Task<OperationResult> BeginRecoveryAsync(string identifier) => AuthRequestAsync("api/auth/forgot-password", new RecoveryRequest(identifier), false);
    public Task<OperationResult> ResetPasswordAsync(string ticket, string password, string confirmation) => AuthRequestAsync("api/auth/reset-password", new PasswordResetRequest(ticket, password, confirmation), false);
    public async Task<User?> GetProfileAsync()
    {
        using var response = await SendAsync(HttpMethod.Get, "api/me");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ApiResult>())?.User?.ToUser();
    }

    // Tai danh sach cho duyet va gui quyet dinh duyet/tu choi qua duong quan tri rieng.
    public async Task<(IReadOnlyList<User>? Users, string? Error)> LoadPendingAsync(User admin)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Get, "api/admin/pending");
            if (!response.IsSuccessStatusCode) return (null, ErrorFor(response.StatusCode));
            var result = await response.Content.ReadFromJsonAsync<PendingResponse>();
            return result is { Success: true, Users: not null }
                ? (result.Users.Select(x => x.ToUser()).ToArray(), null) : (null, result?.Message ?? Unavailable);
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return (null, Unavailable); }
    }

    public async Task<(bool Success, string Message)> DecideAsync(User admin, int staffUserId, string decision, string? approvedRole)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Post, $"api/admin/users/{staffUserId}/decision",
                new DecisionRequest(decision, approvedRole));
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                return (false, ErrorFor(response.StatusCode));
            if ((int)response.StatusCode >= 500) return (false, Unavailable);
            var result = await response.Content.ReadFromJsonAsync<ApiResult>();
            return (result?.Success ?? false, result?.Message ?? Unavailable);
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return (false, Unavailable); }
    }

    // Bao may chu thu hoi phien va luon xoa token trong bo nho client du mang co loi.
    public async Task LogoutAsync()
    {
        try { using var response = await SendAsync(HttpMethod.Post, "api/auth/logout"); }
        catch (Exception ex) when (IsNetworkFailure(ex)) { }
        finally { token = null; AuditOnly = false; AccountAppointmentId = null; ScopedAccounts = false; }
    }

    // Ung dung gui JWT de may chu giai ma va kiem tra.
    // Goi lenh quan tri tai khoan (thu hoi phien, khoa tam, mo khoa, phan phong).
    public async Task<(bool Success, string Message)> ChangeAccountAsync(string staffId, string action, string? room = null)
    {
        if (action is not ("revoke-sessions" or "suspend" or "unsuspend" or "room"))
            return (false, "Thao tác không hợp lệ.");
        try
        {
            using var response = await SendAsync(HttpMethod.Put, $"api/admin/users/{Uri.EscapeDataString(staffId)}/{action}",
                action == "room" ? new RoomAssignment(room) : null);
            if (!response.IsSuccessStatusCode) return (false, ErrorFor(response.StatusCode));
            var result = await response.Content.ReadFromJsonAsync<ApiResult>();
            return (result?.Success == true, result?.Message ?? Unavailable);
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return (false, Unavailable); }
    }

    public async Task<IReadOnlyList<ManagedAccountSummary>> GetAllAccountsAsync(
        User admin, string? keyword = null, string? status = null)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Get, "api/admin/users");
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(ErrorFor(response.StatusCode));
            var accounts = await response.Content.ReadFromJsonAsync<ManagedAccountSummary[]>()
                ?? throw new InvalidOperationException(Unavailable);
            var search = keyword?.Trim();
            return accounts.Where(a => (string.IsNullOrWhiteSpace(status) || string.Equals(a.Status, status, StringComparison.OrdinalIgnoreCase))
                && (string.IsNullOrEmpty(search) || new[] { a.StaffId, a.FullName, a.Email, a.Department, a.Role }
                    .Any(field => field.Contains(search, StringComparison.OrdinalIgnoreCase)))).ToArray();
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { throw new InvalidOperationException(Unavailable, ex); }
    }

    public async Task<AdminActionResult> SetBlockedAsync(User admin, string targetStaffId, bool block, string? reason = null)
    {
        var result = await ChangeAccountAsync(targetStaffId, block ? "suspend" : "unsuspend");
        return new(result.Success, result.Message);
    }

    public async Task<AdminActionResult> DeleteAccountAsync(User admin, string targetStaffId, string? reason = null)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Delete, $"api/admin/users/{Uri.EscapeDataString(targetStaffId)}");
            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Conflict)
                return new(false, ErrorFor(response.StatusCode));
            var result = await response.Content.ReadFromJsonAsync<ApiResult>();
            return new(response.IsSuccessStatusCode && result?.Success == true, result?.Message ?? Unavailable);
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return new(false, Unavailable); }
    }

    // Doc cac ban ghi CSI gan nhat cua mot phong theo quyen cua tai khoan dang dang nhap.
    public async Task<CsiResponse> GetRoomCsiAsync(string room, int limit = 20)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Get, $"api/csi/rooms/{Uri.EscapeDataString(room)}?limit={limit}");
            if (!response.IsSuccessStatusCode) return new(false, ErrorFor(response.StatusCode));
            return await response.Content.ReadFromJsonAsync<CsiResponse>() ?? new(false, Unavailable);
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return new(false, Unavailable); }
    }

    // Xac thuc phien dang nhap qua GET api/me tren may chu thay vi kiem tra cuc bo.
    public async Task<OperationResult> ValidateSessionTokenAsync(string? jwtToken)
    {
        string? effectiveToken = string.IsNullOrWhiteSpace(jwtToken) ? token : jwtToken.Trim();
        if (string.IsNullOrWhiteSpace(effectiveToken))
            return new(false, "Thiếu JWT token.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/me");
            try { request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", effectiveToken); }
            catch (FormatException) { return new(false, "Định dạng JWT không hợp lệ."); }

            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode) return new(false, ErrorFor(response.StatusCode));

            var result = await response.Content.ReadFromJsonAsync<ApiResult>();
            if (result is not { Success: true, User: not null }) return new(false, Unavailable);

            string message = string.IsNullOrWhiteSpace(result.Message) ? "Phiên hợp lệ." : result.Message;
            return new(true, message, User: result.User.ToUser(), AccessToken: effectiveToken);
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return new(false, Unavailable); }
    }

    // Tai lai ho so nguoi dung qua GET api/me de cap nhat trang thai phe duyet sau khi dang nhap.
    public async Task<OperationResult> RefreshProfileAsync(User currentUser)
    {
        var result = await ValidateSessionTokenAsync(null);
        if (!result.Success || result.User is null) return result;
        string msg = result.User.ApprovalStatus == "APPROVED" && currentUser.ApprovalStatus != "APPROVED"
            ? "Tài khoản đã được quản trị viên phê duyệt."
            : "Đã cập nhật trạng thái hồ sơ mới nhất.";
        return result with { Message = msg };
    }

    // Gui thong tin va quan sat benh nhan cua Bac si len POST api/fhir/observations de dong goi chuan FHIR R4.
    public async Task<DoctorObservationResult> SendPatientObservationAsync(User doctor, DoctorObservationInputDto input)
    {
        if (string.IsNullOrWhiteSpace(token))
            return new(false, "Phiên đăng nhập đã hết hạn. Vui lòng đăng xuất và đăng nhập lại.");

        try
        {
            using var response = await SendAsync(HttpMethod.Post, "api/fhir/observations", input);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return new(false, ErrorFor(HttpStatusCode.Unauthorized));
            if (response.StatusCode == HttpStatusCode.Forbidden)
                return new(false, "Chỉ Bác sĩ (Doctor) đã được duyệt mới được phép gửi quan sát bệnh nhân.");
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new(false, "Máy chủ API chưa hỗ trợ tuyến /api/fhir/observations. Hãy cập nhật và khởi động lại HospitalApi.");
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
                return new(false, "Dữ liệu quan sát vượt quá dung lượng cho phép.");
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return new(false, ErrorFor(HttpStatusCode.TooManyRequests));
            if ((int)response.StatusCode >= 500)
                return new(false, Unavailable);

            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                string? msg = await TryReadErrorMessageAsync(response);
                return new(false, string.IsNullOrWhiteSpace(msg) ? "Thông tin bệnh nhân hoặc quan sát không hợp lệ." : msg);
            }

            if (!response.IsSuccessStatusCode)
                return new(false, Unavailable);

            var payload = await response.Content.ReadFromJsonAsync<FhirObservationResponseDto>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Data))
                return new(false, Unavailable);

            return new(true, string.IsNullOrWhiteSpace(payload.Message) ? "Đã gửi quan sát bệnh nhân." : payload.Message, payload.Data);
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return new(false, Unavailable); }
    }

    public Task<(ClinicalSaved? Value, string? Error)> SaveClinicalObservationAsync(DoctorObservationInputDto input) =>
        ClinicalRequestAsync<ClinicalSaved>(HttpMethod.Post, "api/clinical/observations", input);

    public Task<(ClinicalSaved? Value, string? Error)> LinkImagingStudyAsync(ClinicalImagingRequest input) =>
        ClinicalRequestAsync<ClinicalSaved>(HttpMethod.Post, "api/clinical/imaging-studies", input);

    public Task<(ClinicalEnvelope? Value, string? Error)> GetClinicalRecordAsync(Guid id) =>
        ClinicalRequestAsync<ClinicalEnvelope>(HttpMethod.Get, $"api/clinical/records/{id:N}");

    internal Task<(ClinicalEnvelope? Value, string? Error)> GetClinicalRecordAsync(Guid id, Action<ClinicalSupportDetails> onFailure) =>
        ClinicalRequestAsync<ClinicalEnvelope>(HttpMethod.Get, $"api/clinical/records/{id:N}", onFailure: onFailure);

    public Task<(ClinicalEnvelope? Value, string? Error)> GetDicomAsync(Guid id, string instanceUid) =>
        ClinicalRequestAsync<ClinicalEnvelope>(HttpMethod.Get, $"api/clinical/imaging-studies/{id:N}/instances/{Uri.EscapeDataString(instanceUid)}");

    public Task<(ClinicalRecordHead? Value, string? Error)> GetClinicalHeadAsync(Guid id) =>
        ClinicalRequestAsync<ClinicalRecordHead>(HttpMethod.Get, $"api/clinical/records/{id:N}/head");

    internal Task<(ClinicalRecordHead? Value, string? Error)> GetClinicalHeadAsync(Guid id, Action<ClinicalSupportDetails> onFailure) =>
        ClinicalRequestAsync<ClinicalRecordHead>(HttpMethod.Get, $"api/clinical/records/{id:N}/head", onFailure: onFailure);

    public Task<(ClinicalVersion[]? Value, string? Error)> GetClinicalHistoryAsync(Guid id) =>
        ClinicalRequestAsync<ClinicalVersion[]>(HttpMethod.Get, $"api/clinical/records/{id:N}/versions");

    public Task<(ClinicalEnvelope? Value, string? Error)> GetClinicalVersionAsync(Guid id, int version) =>
        ClinicalRequestAsync<ClinicalEnvelope>(HttpMethod.Get, $"api/clinical/records/{id:N}/versions/{version}");

    internal Task<(ClinicalEnvelope? Value, string? Error)> GetClinicalVersionAsync(Guid id, int version,
        Action<ClinicalSupportDetails> onFailure) =>
        ClinicalRequestAsync<ClinicalEnvelope>(HttpMethod.Get, $"api/clinical/records/{id:N}/versions/{version}", onFailure: onFailure);

    public Task<(ClinicalVersion? Value, string? Error)> CorrectClinicalRecordAsync(Guid id, ClinicalCorrection correction) =>
        ClinicalRequestAsync<ClinicalVersion>(HttpMethod.Post, $"api/clinical/records/{id:N}/versions", correction);

    public Task<(ClinicalGrantView? Value, string? Error)> GetClinicalGrantAsync(string patient, string staff) =>
        ClinicalRequestAsync<ClinicalGrantView>(HttpMethod.Get, GrantPath(patient, staff));

    public Task<(ClinicalGrantView? Value, string? Error)> SaveClinicalGrantAsync(string patient, string staff, ClinicalGrantUpdate grant) =>
        ClinicalRequestAsync<ClinicalGrantView>(HttpMethod.Put, GrantPath(patient, staff), grant);

    public Task<(ClinicalGrantView? Value, string? Error)> RevokeClinicalGrantAsync(string patient, string staff, ClinicalRevocation request) =>
        ClinicalRequestAsync<ClinicalGrantView>(HttpMethod.Post, GrantPath(patient, staff) + "/revoke", request);

    public Task<(ClinicalKeyPlan? Value, string? Error)> GetClinicalKeyPlanAsync(string staff) =>
        ClinicalRequestAsync<ClinicalKeyPlan>(HttpMethod.Get, $"api/admin/clinical/key-plan/{Uri.EscapeDataString(staff)}");

    public Task<(ApiResult? Value, string? Error)> UnassignNurseRoomAsync(string staff) =>
        ClinicalRequestAsync<ApiResult>(HttpMethod.Delete, $"api/admin/users/{Uri.EscapeDataString(staff)}/room");

    public Task<(HandoffNote[]? Value, string? Error)> GetHandoffsAsync(string room) =>
        ClinicalRequestAsync<HandoffNote[]>(HttpMethod.Get, HandoffPath(room));

    public Task<(HandoffNote? Value, string? Error)> SaveHandoffAsync(string room, HandoffInput note) =>
        ClinicalRequestAsync<HandoffNote>(HttpMethod.Post, HandoffPath(room), note);

    public Task<(ApiResult? Value, string? Error)> ReadHandoffAsync(string room, Guid id) =>
        ClinicalRequestAsync<ApiResult>(HttpMethod.Put, $"{HandoffPath(room)}/{id:N}/read");

    private static string GrantPath(string patient, string staff) =>
        $"api/admin/clinical/patients/{Uri.EscapeDataString(patient)}/grants/{Uri.EscapeDataString(staff)}";

    private static string HandoffPath(string room) => $"api/handoff/rooms/{Uri.EscapeDataString(room)}";

    private async Task<(T? Value, string? Error)> ClinicalRequestAsync<T>(HttpMethod method, string path, object? body = null,
        Action<ClinicalSupportDetails>? onFailure = null) where T : class
    {
        try
        {
            using var response = await SendAsync(method, path, body);
            if (response.IsSuccessStatusCode)
            {
                var payload = await response.Content.ReadFromJsonAsync<T>();
                return payload is null ? (null, Unavailable) : (payload, null);
            }

            if (onFailure is not null && await ClinicalSupportDetails.ReadAsync(response) is { } details)
            {
                onFailure(details);
                return (null, $"{details.Message} ({details.Code})");
            }

            return (null, response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests => ErrorFor(response.StatusCode),
                HttpStatusCode.Forbidden => "Bạn không có quyền thao tác với hồ sơ này.",
                HttpStatusCode.NotFound => "Không tìm thấy hồ sơ hoặc chức năng chưa khả dụng cho tài khoản này.",
                HttpStatusCode.BadRequest => await TryReadErrorMessageAsync(response) ?? "Thông tin hồ sơ không hợp lệ.",
                HttpStatusCode.Conflict => await TryReadErrorMessageAsync(response) ?? "Dữ liệu đã thay đổi. Hãy tải lại.",
                HttpStatusCode.RequestEntityTooLarge => "Hồ sơ vượt quá dung lượng cho phép.",
                _ => Unavailable
            });
        }
        catch (Exception ex) when (IsNetworkFailure(ex)) { return (null, Unavailable); }
    }

    // Doc thong diep loi JSON tra ve (co the dung truong Message hoac message) tu API.
    private static async Task<string?> TryReadErrorMessageAsync(HttpResponseMessage response)
    {
        try
        {
            using var doc = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            if (doc.RootElement.TryGetProperty("message", out var lower) && lower.ValueKind == System.Text.Json.JsonValueKind.String)
                return lower.GetString();
            if (doc.RootElement.TryGetProperty("Message", out var upper) && upper.ValueKind == System.Text.Json.JsonValueKind.String)
                return upper.GetString();
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    // API tu kiem tra quyen; User tu giao dien khong cap quyen quan tri.
    public Task<(bool Success, string Message)> RevokeSessionsAsync(User admin, string targetStaffId) =>
        ChangeAccountAsync(targetStaffId, "revoke-sessions");
    public Task<(bool Success, string Message)> SuspendUserAsync(User admin, string targetStaffId) =>
        ChangeAccountAsync(targetStaffId, "suspend");
    public Task<(bool Success, string Message)> UnsuspendUserAsync(User admin, string targetStaffId) =>
        ChangeAccountAsync(targetStaffId, "unsuspend");
    public Task<(bool Success, string Message)> AssignNurseRoomAsync(User admin, string nurseStaffId, string roomNumber) =>
        ChangeAccountAsync(nurseStaffId, "room", roomNumber);

    // Dinh kem Bearer token neu da dang nhap va gui yeu cau HTTP den API.
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null,
        CancellationToken cancellationToken = default, HttpCompletionOption completionOption = HttpCompletionOption.ResponseContentRead)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (path.StartsWith("api/admin/", StringComparison.Ordinal))
        {
            request.Headers.Add("X-Hospital-Client-Version", typeof(HospitalApiClient).Assembly.GetName().Version!.ToString(3));
            if (AccountAppointmentId is Guid id &&
                (path.StartsWith("api/admin/users", StringComparison.Ordinal) ||
                 path == "api/admin/session-audit" ||
                 path.StartsWith("api/admin/patient-assistant/audit", StringComparison.Ordinal)))
                request.Headers.Add("X-Authority-Appointment", id.ToString("N"));
        }
        if (body is not null) request.Content = JsonContent.Create(body);
        return await http.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsNetworkFailure(Exception ex) => ex is HttpRequestException or TaskCanceledException
        or System.Text.Json.JsonException or System.IO.IOException;
    private static string ErrorFor(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "Phiên đăng nhập đã hết hạn. Vui lòng đăng xuất và đăng nhập lại.",
        HttpStatusCode.Forbidden => "Tài khoản này không có quyền quản trị.",
        HttpStatusCode.TooManyRequests => "Bạn thao tác quá nhanh. Vui lòng chờ một phút rồi thử lại.",
        _ => Unavailable
    };
    public void Dispose() { token = null; http.Dispose(); }
}

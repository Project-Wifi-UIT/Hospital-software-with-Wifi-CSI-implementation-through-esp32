using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hospital.Imaging;

namespace HospitalImagingImporter;

/// <summary>Xác minh ánh xạ bệnh nhân bằng phiên HospitalApi của người vận hành.</summary>
internal static class OperatorMapping
{
    /// <summary>Xác thực mật khẩu và TOTP, đọc một ánh xạ rồi thu hồi phiên.</summary>
    /// <param name="http">Máy khách đã trỏ đến địa chỉ quản trị HospitalApi trên mạng riêng.</param>
    /// <param name="patientId">Mã bệnh nhân demo phải khớp với phản hồi.</param>
    /// <param name="identifier">Mã nhân viên hoặc email đăng nhập.</param>
    /// <param name="password">Mật khẩu HospitalApi của người vận hành.</param>
    /// <param name="readTotp">Hàm đọc mã TOTP sau khi HospitalApi xác nhận mật khẩu.</param>
    /// <param name="ct">Tín hiệu hủy luồng xác thực và tra cứu.</param>
    internal static async Task<string> Read(HttpClient http, string patientId, string identifier, string password,
        Func<string> readTotp, CancellationToken ct)
    {
        var login = await Post("api/auth/login", new { identifier, password });
        if (login.Text("otpPurpose") != "totp-login" || login.Text("challengeId") is not { Length: > 0 } challengeId)
            throw new InvalidDataException("Sign in with an enrolled hospital authenticator.");
        var verified = await Post("api/auth/otp/verify", new { challengeId, code = readTotp(), purpose = "totp-login" });
        if (verified.Text("accessToken") is not { Length: > 0 } token)
            throw new InvalidDataException("Hospital session was not issued.");

        // Giới hạn mã Bearer vào đúng hai yêu cầu dùng phiên quản trị.
        var authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                "api/admin/imaging/patient-mappings/" + Uri.EscapeDataString(patientId));
            request.Headers.Authorization = authorization;
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            return json.Text("patientId") == patientId && json.Text("fhirPatientId") is { } id && ImagingTransport.IsId(id)
                ? id : throw new InvalidDataException("HospitalApi did not return the expected mapping.");
        }
        finally
        {
            // Dùng thời hạn riêng để hủy thao tác tra cứu không làm bỏ qua yêu cầu đăng xuất.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var logout = new HttpRequestMessage(HttpMethod.Post, "api/auth/logout");
            logout.Headers.Authorization = authorization;
            try { using var response = await http.SendAsync(logout, cleanup.Token); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
        }

        // path là đường dẫn xác thực và body là dữ liệu JSON của bước đang thực hiện.
        async Task<JsonElement> Post(string path, object body)
        {
            using var response = await http.PostAsJsonAsync(path, body, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        }
    }
}

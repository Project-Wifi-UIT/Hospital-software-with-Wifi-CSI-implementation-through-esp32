using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HospitalUsers.Services;

internal sealed record ClinicalSupportDetails(string Code, Guid RequestId, DateTimeOffset RecordedAtUtc)
{
    public string Message => Code switch
    {
        "TEMPORARY_SERVICE_ERROR" => "Hệ thống tạm thời chưa thể xử lý yêu cầu. Vui lòng thử lại.",
        "AUTHENTICATION_REQUIRED" => "Vui lòng đăng nhập lại.",
        "RATE_LIMITED" => "Có quá nhiều yêu cầu. Vui lòng thử lại.",
        _ => "Hệ thống chưa xác minh được quyền truy cập của bạn. Vui lòng liên hệ quản trị viên."
    };

    public string ClipboardText => FormattableString.Invariant(
        $"{Code} | {RequestId:D} | {RecordedAtUtc.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC");

    internal static async Task<ClinicalSupportDetails?> ReadAsync(HttpResponseMessage response)
    {
        string? expectedCode = response.StatusCode switch
        {
            HttpStatusCode.ServiceUnavailable => "TEMPORARY_SERVICE_ERROR",
            HttpStatusCode.Unauthorized => "AUTHENTICATION_REQUIRED",
            HttpStatusCode.TooManyRequests => "RATE_LIMITED",
            HttpStatusCode.Forbidden or HttpStatusCode.NotFound => "ACCESS_UNVERIFIED",
            _ => null
        };
        if (expectedCode is null) return null;
        try
        {
            var details = await response.Content.ReadFromJsonAsync<ClinicalSupportDetails>();
            return details is { RequestId: var id } && id != Guid.Empty && details.RecordedAtUtc != default
                && details.Code == expectedCode ? details : null;
        }
        catch (JsonException) { return null; }
    }
}

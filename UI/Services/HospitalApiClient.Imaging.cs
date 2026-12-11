using System.Net;
using System.Net.Http.Json;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

public sealed partial class HospitalApiClient
{
    // Orthanc giới hạn DICOM gốc 32 MiB. JSON cần thêm chỗ cho Base64 và khóa đã bọc.
    private const int MaxImagingEnvelopeBytes = 48 * 1024 * 1024;

    /// <summary>Tải các bệnh nhân được phân công cho bác sĩ của phiên hiện tại.</summary>
    /// <param name="cancellationToken">Tín hiệu hủy khi tải lại hoặc đóng cửa sổ.</param>
    internal Task<(HttpStatusCode Status, ImagingPatientsResponse? Data)> GetImagingPatientsAsync(
        CancellationToken cancellationToken) =>
        ReadImagingAsync("api/imaging/patients",
            async (content, ct) => (await content.ReadFromJsonAsync<ImagingPatientsResponse>(ct).ConfigureAwait(false))
                is { Patients: not null } result ? result : null, cancellationToken);

    /// <summary>Tải các lần chụp của bệnh nhân do bác sĩ chọn.</summary>
    /// <param name="patientId">Mã bệnh nhân nội bộ từ danh sách được phép xem.</param>
    /// <param name="cancellationToken">Tín hiệu hủy khi đổi bệnh nhân hoặc đóng cửa sổ.</param>
    internal Task<(HttpStatusCode Status, ImagingStudiesResponse? Data)> GetImagingStudiesAsync(
        string patientId, CancellationToken cancellationToken) =>
        ReadImagingAsync($"api/imaging/patients/{Uri.EscapeDataString(patientId)}/studies",
            async (content, ct) => (await content.ReadFromJsonAsync<ImagingStudiesResponse>(ct).ConfigureAwait(false))
                is { Studies: not null } result ? result : null, cancellationToken);

    /// <summary>Tải gói DICOM mã hóa của ảnh đã chọn vào bộ nhớ.</summary>
    /// <param name="patientId">Mã bệnh nhân nội bộ đang chọn.</param>
    /// <param name="recordId">Mã hồ sơ bảo mật của lần chụp.</param>
    /// <param name="imageId">Mã ảnh do API cung cấp cho lần chụp.</param>
    /// <param name="cancellationToken">Tín hiệu hủy khi đổi lựa chọn hoặc đóng cửa sổ.</param>
    internal Task<(HttpStatusCode Status, ClinicalEnvelope? Data)> GetImagingImageAsync(
        string patientId, Guid recordId, string imageId, CancellationToken cancellationToken) =>
        ReadImagingAsync($"api/imaging/patients/{Uri.EscapeDataString(patientId)}/studies/{recordId:N}/images/{Uri.EscapeDataString(imageId)}",
            ReadImagingEnvelopeAsync, cancellationToken);

    /// <summary>Gửi yêu cầu hình ảnh bằng phiên hiện có và chuyển lỗi về trạng thái dùng trong cửa sổ.</summary>
    /// <typeparam name="T">Kiểu dữ liệu phản hồi của yêu cầu.</typeparam>
    /// <param name="path">Đường dẫn tương đối của API hình ảnh.</param>
    /// <param name="read">Hàm đọc nội dung phản hồi khi API trả HTTP 200.</param>
    /// <param name="cancellationToken">Tín hiệu hủy từ cửa sổ.</param>
    private async Task<(HttpStatusCode Status, T? Data)> ReadImagingAsync<T>(
        string path, Func<HttpContent, CancellationToken, Task<T?>> read, CancellationToken cancellationToken)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(token)) return (HttpStatusCode.Unauthorized, null);

        // Giữ thời hạn của HttpClient cho cả phần nội dung đọc sau khi đã nhận phần đầu.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(http.Timeout);
        try
        {
            using var response = await SendAsync(HttpMethod.Get, path, cancellationToken: deadline.Token,
                completionOption: HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return (HttpStatusCode.Unauthorized, null);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                return (HttpStatusCode.NotFound, null);
            if (response.StatusCode != HttpStatusCode.OK)
                return (HttpStatusCode.ServiceUnavailable, null);

            var data = await read(response.Content, deadline.Token).ConfigureAwait(false);
            return data is null ? (HttpStatusCode.ServiceUnavailable, null) : (HttpStatusCode.OK, data);
        }
        catch (Exception ex) when (IsNetworkFailure(ex) || ex is OperationCanceledException or System.Text.Json.JsonException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return (HttpStatusCode.ServiceUnavailable, null);
        }
    }

    /// <summary>Đọc gói mã hóa có giới hạn dung lượng.</summary>
    /// <param name="content">Nội dung phản hồi HTTP của yêu cầu mở ảnh.</param>
    /// <param name="cancellationToken">Tín hiệu hủy hoặc hết hạn khi tải ảnh.</param>
    private static async Task<ClinicalEnvelope?> ReadImagingEnvelopeAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (!string.Equals(content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            return null;

        await content.LoadIntoBufferAsync(MaxImagingEnvelopeBytes, cancellationToken).ConfigureAwait(false);
        var envelope = await content.ReadFromJsonAsync<ClinicalEnvelope>(cancellationToken).ConfigureAwait(false);
        return envelope is { Kind: "Dicom", Ciphertext.Length: > 0, WrappedKey.Length: > 0 } ? envelope : null;
    }
}

/// <summary>Bệnh nhân có phân công chăm sóc còn hiệu lực cho bác sĩ đang đăng nhập.</summary>
/// <param name="PatientId">Mã bệnh nhân nội bộ dùng trong đường dẫn API.</param>
/// <param name="DisplayName">Tên bệnh nhân hiển thị trong danh sách chọn.</param>
internal sealed record ImagingPatient(string PatientId, string DisplayName);

/// <summary>Thông tin tóm tắt của một lần chụp.</summary>
/// <param name="StudyId">Mã lần chụp dùng trong đường dẫn API.</param>
/// <param name="RecordId">Mã hồ sơ bảo mật dùng để tải gói mã hóa.</param>
/// <param name="Date">Thời điểm chụp nếu có trong hồ sơ.</param>
/// <param name="Modalities">Danh sách phương thức chụp, ví dụ CT hoặc MR.</param>
/// <param name="ImageId">Mã ảnh trong lần chụp, có thể trống nếu chưa có ảnh để mở.</param>
internal sealed record ImagingStudy(string StudyId, Guid RecordId, DateTimeOffset? Date, string[] Modalities, string? ImageId);

/// <summary>Phản hồi danh sách bệnh nhân được phân công.</summary>
/// <param name="Patients">Các bệnh nhân trong danh sách do API trả về.</param>
/// <param name="Truncated">Cho biết danh sách còn mục vượt giới hạn của API.</param>
internal sealed record ImagingPatientsResponse(ImagingPatient[] Patients, bool Truncated);

/// <summary>Phản hồi danh sách lần chụp của bệnh nhân đã chọn.</summary>
/// <param name="Studies">Các lần chụp trong danh sách do API trả về.</param>
/// <param name="Truncated">Cho biết danh sách còn mục vượt giới hạn của API.</param>
internal sealed record ImagingStudiesResponse(ImagingStudy[] Studies, bool Truncated);

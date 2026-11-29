using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Hospital.Imaging;

public sealed partial class DicomWebClient
{
    /// <summary>Xác minh bệnh nhân và UID đã lưu hoặc phát hiện xung đột qua QIDO-RS.</summary>
    /// <param name="uids">Bộ UID của nghiên cứu, chuỗi và ảnh.</param>
    /// <param name="patientId">Mã bệnh nhân phải khớp Patient ID.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<bool> HasMatchingInstance(DicomUids uids, string patientId, CancellationToken ct)
    {
        if (!uids.IsValid || !ImagingTransport.IsId(patientId)) throw new InvalidDataException("Invalid DICOM linkage.");
        var studies = await Query("studies?StudyInstanceUID=" + uids.StudyUid, ct);
        if (studies.Length == 0) return false;
        if (studies.Length != 1 || Tag(studies[0], "0020000D") != uids.StudyUid ||
            Tag(studies[0], "00100020") != patientId)
            throw new InvalidDataException("Conflicting or ambiguous archived study.");
        var instances = await Query($"studies/{uids.StudyUid}/instances", ct);
        if (instances.Length != 1 || Tag(instances[0], "0020000D") != uids.StudyUid ||
            Tag(instances[0], "0020000E") != uids.SeriesUid || Tag(instances[0], "00080018") != uids.SopInstanceUid)
            throw new InvalidDataException("Archived study does not contain exactly the expected instance.");
        return true;
    }

    /// <summary>Gửi một tệp DICOM qua STOW-RS dạng multipart.</summary>
    /// <param name="dicom">Nội dung gốc của tệp DICOM.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task Store(byte[] dicom, CancellationToken ct)
    {
        using var timeout = Limit(ct);
        using var body = new MultipartContent("related");
        body.Headers.ContentType!.Parameters.Add(new NameValueHeaderValue("type", "\"application/dicom\""));
        var file = new ByteArrayContent(dicom);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/dicom");
        body.Add(file);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(origin, "studies")) { Content = body };
        request.Headers.Accept.ParseAdd("application/dicom+json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Lấy tệp nguyên bản, giới hạn dung lượng và từ chối nhiều phần ảnh.</summary>
    /// <param name="uids">Bộ UID xác định ảnh.</param>
    /// <param name="maxBytes">Giới hạn dung lượng.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<byte[]> RetrieveOriginal(DicomUids uids, int maxBytes, CancellationToken ct)
    {
        if (!uids.IsValid) throw new InvalidDataException("Invalid DICOM identifiers.");
        using var timeout = Limit(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(origin, uids.InstancePath));
        request.Headers.Accept.ParseAdd("multipart/related; type=\"application/dicom\"; transfer-syntax=*");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        var media = response.Content.Headers.ContentType;
        if (media?.MediaType == "application/dicom")
            return await ImagingTransport.ReadBounded(response.Content, maxBytes, timeout.Token);
        if (media?.MediaType != "multipart/related")
            throw new InvalidDataException("Orthanc did not return native DICOM.");
        var boundary = media.Parameters.FirstOrDefault(p => p.Name.Equals("boundary", StringComparison.OrdinalIgnoreCase))
            ?.Value?.Trim('"');
        if (string.IsNullOrEmpty(boundary) || boundary.Length > 70)
            throw new InvalidDataException("Orthanc returned an invalid multipart boundary.");
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        var reader = new MultipartReader(boundary, stream) { BodyLengthLimit = maxBytes };
        var part = await reader.ReadNextSectionAsync(timeout.Token);
        if (part is null || !MediaTypeHeaderValue.TryParse(part.ContentType, out var type) || type.MediaType != "application/dicom")
            throw new InvalidDataException("No native DICOM part was returned.");
        var bytes = await ImagingTransport.ReadBounded(part.Body, maxBytes, timeout.Token);
        if (await reader.ReadNextSectionAsync(timeout.Token) is not null)
            throw new InvalidDataException("Expected exactly one native DICOM part.");
        return bytes;
    }

    /// <summary>Đọc danh sách DICOM JSON trả về qua QIDO-RS.</summary>
    /// <param name="path">Đường dẫn tương đối và bộ lọc.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private async Task<JsonElement[]> Query(string path, CancellationToken ct)
    {
        using var timeout = Limit(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(origin, path));
        request.Headers.Accept.ParseAdd("application/dicom+json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NoContent) return [];
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await ImagingTransport.ReadBounded(response.Content, 1024 * 1024, timeout.Token));
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid DICOMweb query response.");
        return doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();
    }

    /// <summary>Đọc giá trị chuỗi đầu tiên trong một thẻ.</summary>
    /// <param name="dataset">Bộ thẻ của một kết quả QIDO-RS.</param>
    /// <param name="tag">Mã thẻ DICOM dạng tám ký tự hệ mười sáu.</param>
    private static string? Tag(JsonElement dataset, string tag)
    {
        var value = dataset.Property(tag).Array("Value").FirstOrDefault();
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>Tạo giới hạn 20 giây cho thao tác DICOMweb.</summary>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private static CancellationTokenSource Limit(CancellationToken ct)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        return timeout;
    }
}

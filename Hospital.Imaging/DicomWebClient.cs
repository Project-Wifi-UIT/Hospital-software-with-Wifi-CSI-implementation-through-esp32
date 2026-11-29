using System.Net;
using System.Net.Http.Headers;

namespace Hospital.Imaging;

/// <summary>Gọi thao tác DICOMweb qua đường truyền riêng.</summary>
/// <param name="http">Máy khách HTTPS dùng mTLS.</param>
/// <param name="origin">URL gốc DICOMweb.</param>
public sealed partial class DicomWebClient(HttpClient http, Uri origin)
{
    /// <summary>Lấy khung đầu dạng PNG qua WADO-RS.</summary>
    /// <param name="instance">Bộ UID của ảnh.</param>
    /// <param name="maxBytes">Số byte PNG tối đa.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<byte[]?> RenderFirstFrame(DicomUids instance, int maxBytes, CancellationToken ct)
    {
        if (!instance.IsValid) throw new InvalidDataException("Invalid DICOM identifiers.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var work = timeout.Token;
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(origin, instance.InstancePath + "/frames/1/rendered"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("image/png"));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, work);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "image/png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Orthanc did not return a PNG.");
        return await ImagingTransport.ReadBounded(response.Content, maxBytes, work);
    }
}

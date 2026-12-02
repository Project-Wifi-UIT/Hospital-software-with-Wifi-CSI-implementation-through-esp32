using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Hospital.Imaging;

/// <summary>Một trang kết quả tìm kiếm FHIR.</summary>
/// <param name="Resources">Các tài nguyên đúng loại trong trang.</param>
/// <param name="Next">Liên kết trang kế tiếp, nếu có.</param>
public sealed record FhirPage(IReadOnlyList<JsonElement> Resources, string? Next);

/// <summary>Gửi yêu cầu Azure FHIR và kiểm tra phản hồi.</summary>
/// <param name="http">Máy khách HTTP không tự chuyển hướng.</param>
/// <param name="origin">URL gốc của dịch vụ.</param>
/// <param name="token">Hàm lấy mã truy cập Entra.</param>
public sealed class FhirClient(HttpClient http, Uri origin, Func<CancellationToken, Task<string>> token)
{
    private const int MaxJsonBytes = 4 * 1024 * 1024;

    /// <summary>Tìm tài nguyên qua một bộ lọc FHIR.</summary>
    /// <param name="type">Loại tài nguyên.</param>
    /// <param name="parameter">Tên bộ lọc.</param>
    /// <param name="value">Giá trị bộ lọc.</param>
    /// <param name="count">Số bản ghi yêu cầu mỗi trang.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task<FhirPage> Search(string type, string parameter, string value, int count, CancellationToken ct)
    {
        var filters = $"{parameter}={Uri.EscapeDataString(value)}&_count={count}";
        return SearchPage(type, new Uri(origin, type + "?" + filters), ct);
    }

    /// <summary>Tạo tài nguyên khi chưa có định danh trùng khớp.</summary>
    /// <param name="type">Loại tài nguyên.</param>
    /// <param name="identifier">Hệ và giá trị định danh dùng cho If-None-Exist.</param>
    /// <param name="body">Nội dung tài nguyên.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task ConditionalCreate(string type, string identifier, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(origin, type));
        request.Headers.Add("If-None-Exist", "identifier=" + Uri.EscapeDataString(identifier));
        request.Content = JsonContent.Create(body, new MediaTypeHeaderValue("application/fhir+json"));
        await Send(request, ct, readBody: false);
    }

    /// <summary>Kiểm tra loại tài nguyên và liên kết phân trang trong Bundle.</summary>
    /// <param name="type">Loại tài nguyên được phép.</param>
    /// <param name="uri">URL truy vấn đã kiểm tra.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private async Task<FhirPage> SearchPage(string type, Uri uri, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        JsonElement bundle = (await Send(request, ct))!.Value;
        if (bundle.Text("resourceType") != "Bundle" || bundle.Text("type") != "searchset")
            throw new InvalidDataException("FHIR search did not return a searchset.");
        var resources = bundle.Array("entry").Where(e => e.Property("search").Text("mode") != "outcome").Select(e => e.Property("resource")).ToArray();
        if (resources.Any(r => r.Text("resourceType") != type))
            throw new InvalidDataException("FHIR search returned an unexpected resource.");
        var next = bundle.Array("link").Where(l => l.Text("relation") == "next").Select(l => l.Text("url")).ToArray();
        if (next.Length > 1 || next.Length == 1 && string.IsNullOrWhiteSpace(next[0]))
            throw new InvalidDataException("FHIR search returned an invalid continuation.");
        return new(resources, next.SingleOrDefault());
    }

    /// <summary>Gắn mã truy cập, giới hạn thời gian và kích thước.</summary>
    /// <param name="request">Yêu cầu HTTP đã tạo.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    /// <param name="readBody">Cho biết có cần đọc JSON phản hồi hay không.</param>
    private async Task<JsonElement?> Send(HttpRequestMessage request, CancellationToken ct, bool readBody = true)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var work = timeout.Token;
        request.Headers.Accept.ParseAdd("application/fhir+json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token(work));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, work);
        response.EnsureSuccessStatusCode();
        if (!readBody) return null;
        using var json = JsonDocument.Parse(await ImagingTransport.ReadBounded(response.Content, MaxJsonBytes, work));
        return json.RootElement.Clone();
    }
}

/// <summary>Đọc trường JSON theo kiểu dữ liệu dự kiến.</summary>
public static class FhirJson
{
    /// <summary>Lấy trường từ đối tượng JSON.</summary>
    /// <param name="element">Giá trị JSON nguồn.</param>
    /// <param name="name">Tên trường.</param>
    public static JsonElement Property(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var property) ? property : default;
    /// <summary>Đọc trường JSON dạng chuỗi.</summary>
    /// <param name="element">Giá trị JSON nguồn.</param>
    /// <param name="name">Tên trường.</param>
    public static string? Text(this JsonElement element, string name)
    {
        var property = element.Property(name);
        return property.ValueKind == JsonValueKind.String ? property.GetString() : null;
    }
    /// <summary>Duyệt trường JSON dạng mảng.</summary>
    /// <param name="element">Giá trị JSON nguồn.</param>
    /// <param name="name">Tên trường.</param>
    public static IEnumerable<JsonElement> Array(this JsonElement element, string name)
    {
        var property = element.Property(name);
        return property.ValueKind == JsonValueKind.Array ? property.EnumerateArray() : [];
    }
}

using System.Net;
using System.Net.Http.Json;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

public sealed partial class HospitalApiClient
{
    internal async Task<OperationResult> RegisterWithDepartmentCheckAsync(Registration input)
    {
        // Let RegisterAsync return its normal field errors without making a network request.
        if (Validation.Register(input).Count != 0)
            return await RegisterAsync(input);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            using var response = await http.GetAsync("api/departments", timeout.Token);
            // Older servers have no catalog endpoint and validate the submitted name themselves.
            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                response.EnsureSuccessStatusCode();
                var catalog = await response.Content.ReadFromJsonAsync<DepartmentCatalogResponse>(timeout.Token);
                if (string.IsNullOrWhiteSpace(catalog?.Version) || catalog.Departments is not { Count: > 0 })
                    return new(false, "Danh mục khoa không hợp lệ. Vui lòng thử lại.");
                if (catalog.Version != DepartmentCatalog.Public.Version)
                    return new(false, "Khác phiên bản danh mục khoa. Vui lòng cập nhật ứng dụng.");
            }
        }
        catch (Exception ex) when (IsNetworkFailure(ex) || ex is OperationCanceledException or NotSupportedException)
        {
            return new(false, "Không tải được danh mục khoa. Kiểm tra kết nối và thử lại.");
        }

        return await RegisterAsync(input);
    }
}

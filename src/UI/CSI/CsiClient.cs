using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hospital.Csi;

namespace HospitalUsers.Services;

public sealed partial class HospitalApiClient
{
    internal async Task<ConsoleAccess[]> ConsoleAccessAsync(bool fleet, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, fleet ? "api/admin/devices/access" : "api/csi/access",
            cancellationToken: ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return [];
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ConsoleAccess[]>(ct) ?? [];
    }

    internal async Task<T> ConsoleRequestAsync<T>(Guid appointment, string path, CancellationToken ct, object? body = null)
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, path);
        request.Headers.Authorization = new("Bearer", token);
        request.Headers.Add("X-Authority-Appointment", appointment.ToString("N"));
        request.Headers.Add("X-Hospital-Client-Version", typeof(HospitalApiClient).Assembly.GetName().Version!.ToString(3));
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode == HttpStatusCode.NoContent) return default!;
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException();
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hospital.Csi;

namespace HospitalUsers.Services;

public sealed partial class HospitalApiClient
{
    private static readonly JsonSerializerOptions ConsoleJson = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };

    internal async Task<ConsoleAccess[]> ConsoleAccessAsync(bool fleet, CancellationToken ct)
    {
#if Worker_CLIENT
        // Both appointment discovery and every dashboard refresh use this path.
        if (fleet) return [];
#endif
        using var response = await SendAsync(HttpMethod.Get, fleet ? "api/admin/devices/access" : "api/csi/access",
            cancellationToken: ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return [];
        response.EnsureSuccessStatusCode();
        var choices = await response.Content.ReadFromJsonAsync<ConsoleAccess[]>(ConsoleJson, ct)
            ?? throw new JsonException();
        var seen = new HashSet<Guid>();
        foreach (var choice in choices)
        {
            if (choice is null || choice.Fleet != fleet || choice.Appointment == Guid.Empty ||
                !seen.Add(choice.Appointment) || string.IsNullOrWhiteSpace(choice.Scope) ||
                string.IsNullOrWhiteSpace(choice.Role) || choice.Rooms is null ||
                choice.Rooms.Any(r => !ValidConsoleSegment(r)) ||
                choice.Rooms.Distinct(StringComparer.Ordinal).Count() != choice.Rooms.Length)
                throw new JsonException();
        }
        return choices;
    }

    // Preserve raw appointment IDs for cross-boundary duplicate detection.
    // Legacy read-only IT choices must never become selectable fleet grants.
    internal static bool IsDashboardChoice(ConsoleAccess choice) =>
        !choice.Fleet || choice is { Role: "DeviceTechnician", Manage: true, Rooms.Length: > 0 };

    internal static bool ValidConsoleSegment(string value) =>
        !string.IsNullOrWhiteSpace(value) && value is not ("." or "..") &&
        !value.Any(c => char.IsControl(c) || c is '/' or '\\');

    // ConsoleAccess describes visibility, not the grant's actual power subset.
    // ClinicalLeader isn't returned by /csi/access. Never manufacture an appointment
    // for it, or infer confirmation from a technician's fleet or pending flag.
    internal async Task<bool> CanConfirmAsync(ConsoleAccess access, CancellationToken ct)
    {
        if (access is not { Fleet: false, Manage: false, Role: "DirectorOfNursing" or "WardNurseManager",
                Rooms.Length: > 0 }) return false;
        try
        {
            var view = await ConsoleRequestAsync<JsonElement>(access.Appointment,
                $"api/admin/authority/appointments/{access.Appointment:D}", ct);
            return view.ValueKind == JsonValueKind.Object &&
                view.TryGetProperty("effective", out var active) && active.ValueKind == JsonValueKind.True &&
                view.TryGetProperty("grant", out var grant) && grant.ValueKind == JsonValueKind.Object &&
                grant.TryGetProperty("id", out var id) && id.TryGetGuid(out var actual) && actual == access.Appointment &&
                grant.TryGetProperty("role", out var role) && role.GetString() == access.Role &&
                grant.TryGetProperty("scope", out var scope) && scope.GetString() == access.Scope &&
                grant.TryGetProperty("powers", out var powers) &&
                powers.GetString()?.Split(',', StringSplitOptions.TrimEntries).Contains("ConfirmRoomRemap") == true;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    internal async Task<T> ConsoleRequestAsync<T>(Guid appointment, string path, CancellationToken ct,
        object? body = null, Action? onDispatched = null, HttpStatusCode? expected = null, byte[]? login = null)
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, path);
        // Check the exact bearer used to construct the POST, even if the shared client changes.
        var bearer = token;
        if (body != null && !login.AsSpan().SequenceEqual(TokenFingerprint(bearer)))
            throw new OperationCanceledException(ct);
        request.Headers.Authorization = new("Bearer", bearer);
        request.Headers.Add("X-Authority-Appointment", appointment.ToString("N"));
        request.Headers.Add("X-Hospital-Client-Version", typeof(HospitalApiClient).Assembly.GetName().Version!.ToString(3));
        if (body != null) request.Content = JsonContent.Create(body);
        ct.ThrowIfCancellationRequested();
        var send = http.SendAsync(request, ct);
        if (body != null) onDispatched?.Invoke();
        using var response = await send;
        response.EnsureSuccessStatusCode();
        if (expected.HasValue && response.StatusCode != expected) throw new JsonException();
        if (body != null && response.StatusCode == HttpStatusCode.NoContent) return default!;
        var result = await response.Content.ReadFromJsonAsync<T>(ConsoleJson, ct) ?? throw new JsonException();
        // In particular, stop a multi-room read before it can use another login.
        if (token != bearer) throw new OperationCanceledException(ct);
        return result;
    }

    // Outcome of the last console mutation, scoped to one authenticated session
    // and one fully authorized scope. Only SHA-256 fingerprints are retained:
    // never the raw token, appointment, rooms, proposal, receipt, or key material.
    private byte[]? csiPendingFingerprint;
    private byte[]? csiPendingScope;
    private CsiPendingKind? csiPending;

    internal void CsiMarkDispatched(ConsoleAccess access, byte[]? login)
    {
        csiPending = CsiPendingKind.Uncertain;
        csiPendingFingerprint = login;
        csiPendingScope = CsiScopeFingerprint(access);
    }

    internal void CsiMarkConfirmed(ConsoleAccess access)
    {
        // Upgrade only the still-current dispatch. In particular, never rebind
        // an old login's outcome to a token changed while the POST was in flight.
        if (CsiPending != CsiPendingKind.Uncertain || !CsiSameScope(access)) return;
        csiPending = CsiPendingKind.Confirmed;
    }

    // An explicit server rejection is definitive: nothing is left uncertain.
    internal void CsiMarkRejected() => CsiClearPending();

    internal void CsiClearPending()
    {
        csiPending = null;
        csiPendingFingerprint = null;
        csiPendingScope = null;
    }

    // A fresh view resolves the outcome only for the same login and full scope.
    // Failed discovery or a changed scope leaves the generic notice unresolved.
    internal bool CsiResolvePending(ConsoleAccess access)
    {
        if (CsiPending is null || !CsiSameScope(access)) return false;
        CsiClearPending();
        return true;
    }

    private bool CsiSameScope(ConsoleAccess access) =>
        csiPendingScope is { } scope && scope.AsSpan().SequenceEqual(CsiScopeFingerprint(access));

    private static byte[] CsiScopeFingerprint(ConsoleAccess access) =>
        System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(access, ConsoleJson));

    internal byte[]? CsiTokenFingerprint() => TokenFingerprint(token);

    private static byte[]? TokenFingerprint(string? token) => token is null ? null :
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));

    internal CsiPendingKind? CsiPending
    {
        get
        {
            if (csiPending is not { } kind) return null;
            byte[]? current = CsiTokenFingerprint();
            bool same = csiPendingFingerprint is null ? current is null :
                current is not null && csiPendingFingerprint.AsSpan().SequenceEqual(current);
            if (!same)
            {
                // A different login must never inherit the previous session's notice.
                CsiClearPending();
                return null;
            }
            return kind;
        }
    }
}

// Distinguishes a dispatched-but-uncertain command from a server-confirmed
// change whose follow-up refresh failed. Explicit rejections clear the state.
internal enum CsiPendingKind { Uncertain, Confirmed }

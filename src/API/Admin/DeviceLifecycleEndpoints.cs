// Tuyen quan ly vong doi thiet bi ESP32 va doi phong co xac nhan doc lap (/api/admin/devices/*):
// - DeviceTechnician (ManageDevices) dang ky thiet bi gan 1 phong thuoc don vi, xoay khoa SHA-256, ngung hoat dong va xem chan doan;
// - De xuat doi phong (/remaps) chi co hieu luc tai EffectiveAt sau khi nguoi co quyen ConfirmRoomRemap o phong dich xac nhan doc lap;
// - AuthorizeUploadAsync & VerifyAnyActiveKeyAsync xac thuc upload CSI/FHIR va bao toan quy thuoc phong lich su.
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HospitalApi;

/// <summary>Yeu cau dang ky thiet bi ESP32 moi gan voi mot phong da xac minh trong ScopedAuthority:Rooms.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record EnrollDeviceRequest(string? DeviceId, string? RoomNumber, string? Key);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record RotateDeviceKeyRequest(string? Key);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record RemapDeviceRequest(string? DestinationRoom, DateTimeOffset EffectiveAt, string? Reason);

internal sealed record DeviceRoomBinding(string Room, string Scope, DateTimeOffset EffectiveFrom, DateTimeOffset? EffectiveUntil = null);

internal sealed record DeviceRemapProposal(Guid Id, string SourceRoom, string DestinationRoom, string DestinationScope,
    DateTimeOffset EffectiveAt, string Reason, AuthorityDecision ProposedBy, AuthorityDecision? ConfirmedBy = null);

internal sealed record ScopedDeviceRecord(string DeviceId, string OrganizationScope, string KeyHashHex, bool Retired,
    List<DeviceRoomBinding> Bindings, List<DeviceRemapProposal> Remaps, DateTimeOffset? LastSeenUtc = null,
    long UploadCount = 0, long ErrorCount = 0, string? LastError = null);

internal sealed record DeviceRegistry(Dictionary<string, ScopedDeviceRecord> Devices)
{
    public static DeviceRegistry Empty() => new(new Dictionary<string, ScopedDeviceRecord>(StringComparer.Ordinal));
}

internal static class DeviceLifecycleEndpoints
{
    internal const string StateKey = "devices/registry/v1";

    public static void Map(RouteGroupBuilder admin)
    {
        var group = admin.MapGroup("/devices");
        group.MapPost("", EnrollAsync);
        group.MapPost("/{deviceId}/rotate-key", RotateKeyAsync);
        group.MapPost("/{deviceId}/retire", RetireAsync);
        group.MapGet("/{deviceId}/diagnostics", DiagnosticsAsync);
        group.MapPost("/{deviceId}/remaps", ProposeRemapAsync);
        group.MapPost("/{deviceId}/remaps/{remapId:guid}/confirm", ConfirmRemapAsync);
    }

    public static string HashKey(byte[] keyBytes) => Convert.ToHexString(SHA256.HashData(keyBytes));

    public static bool MatchesHash(byte[] suppliedBytes, string storedHashHex) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(suppliedBytes), Convert.FromHexString(storedHashHex));

    public static DeviceRoomBinding? ActiveBinding(ScopedDeviceRecord device, DateTimeOffset now) =>
        device.Bindings.LastOrDefault(b => b.EffectiveFrom <= now && (b.EffectiveUntil is null || now < b.EffectiveUntil));

    private static async Task<IResult> EnrollAsync(EnrollDeviceRequest input, HttpContext context, ScopedAuthority authority,
        IConfiguration configuration, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!CsiRules.IsName(input.DeviceId) || !CsiRules.IsName(input.RoomNumber))
            return Results.BadRequest();
        byte[] keyBytes;
        if (input.Key is null)
        {
            keyBytes = RandomNumberGenerator.GetBytes(32);
        }
        else if (!DeviceApiKeyValidator.TryDecodeKey(input.Key, out keyBytes))
        {
            return Results.BadRequest();
        }

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.DeviceTechnician || !actor.Has(AuthorityPower.ManageDevices))
            return Results.StatusCode(403);

        if (NursingShiftEndpoints.RoomScope(configuration, input.RoomNumber!) is not { } roomScope ||
            !actor.Covers(roomScope))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        string keyHash = HashKey(keyBytes);
        var record = new ScopedDeviceRecord(input.DeviceId!, roomScope, keyHash, false,
            [new(input.RoomNumber!, roomScope, now)], []);

        var saved = await workflow.ChangeLockedAsync<DeviceRegistry, bool>(StateKey, previous =>
        {
            var registry = previous ?? DeviceRegistry.Empty();
            if (registry.Devices.ContainsKey(input.DeviceId!))
                return Task.FromResult<(DeviceRegistry?, bool)>((null, false));
            registry.Devices[input.DeviceId!] = record;
            return Task.FromResult<(DeviceRegistry?, bool)>((registry, true));
        }, cancellationToken);
        if (!saved) return Results.Conflict();

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "DeviceLifecycle", "device-enroll", actor.AccountId, actor.StaffId, actor.Id,
            $"Room:{input.RoomNumber}", roomScope, "Allowed",
            JsonSerializer.Serialize(new { deviceId = input.DeviceId, room = input.RoomNumber }, JsonSerializerOptions.Web), now),
            cancellationToken);

        return Results.Created($"/api/admin/devices/{input.DeviceId}/diagnostics",
            new { deviceId = input.DeviceId, room = input.RoomNumber, organizationScope = roomScope, key = Convert.ToBase64String(keyBytes) });
    }

    private static async Task<IResult> RotateKeyAsync(string deviceId, RotateDeviceKeyRequest? input, HttpContext context,
        ScopedAuthority authority, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!CsiRules.IsName(deviceId)) return Results.BadRequest();
        byte[] keyBytes;
        if (input?.Key is null) keyBytes = RandomNumberGenerator.GetBytes(32);
        else if (!DeviceApiKeyValidator.TryDecodeKey(input.Key, out keyBytes)) return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.DeviceTechnician || !actor.Has(AuthorityPower.ManageDevices))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        string newHash = HashKey(keyBytes);
        string? scope = null;
        var reply = await workflow.ChangeLockedAsync<DeviceRegistry, IResult>(StateKey, previous =>
        {
            if (previous is null || !previous.Devices.TryGetValue(deviceId, out var device))
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.NotFound()));
            if (!actor.Covers(device.OrganizationScope))
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.StatusCode(403)));
            if (device.Retired)
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.Conflict()));
            previous.Devices[deviceId] = device with { KeyHashHex = newHash };
            scope = device.OrganizationScope;
            return Task.FromResult<(DeviceRegistry?, IResult)>((previous,
                Results.Ok(new { deviceId, key = Convert.ToBase64String(keyBytes) })));
        }, cancellationToken);

        if (scope is not null)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "DeviceLifecycle", "device-rotate-key", actor.AccountId, actor.StaffId, actor.Id,
                deviceId, scope, "Allowed", "{}", now), cancellationToken);
        }
        return reply;
    }

    private static async Task<IResult> RetireAsync(string deviceId, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!CsiRules.IsName(deviceId)) return Results.BadRequest();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.DeviceTechnician || !actor.Has(AuthorityPower.ManageDevices))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        string? scope = null;
        var reply = await workflow.ChangeLockedAsync<DeviceRegistry, IResult>(StateKey, previous =>
        {
            if (previous is null || !previous.Devices.TryGetValue(deviceId, out var device))
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.NotFound()));
            if (!actor.Covers(device.OrganizationScope))
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.StatusCode(403)));
            if (device.Retired)
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.Conflict()));
            previous.Devices[deviceId] = device with { Retired = true };
            scope = device.OrganizationScope;
            return Task.FromResult<(DeviceRegistry?, IResult)>((previous, Results.Ok(new { deviceId, retired = true })));
        }, cancellationToken);

        if (scope is not null)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "DeviceLifecycle", "device-retire", actor.AccountId, actor.StaffId, actor.Id,
                deviceId, scope, "Allowed", "{}", now), cancellationToken);
        }
        return reply;
    }

    private static async Task<IResult> DiagnosticsAsync(string deviceId, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!CsiRules.IsName(deviceId)) return Results.BadRequest();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !(actor.Has(AuthorityPower.ManageDevices) || actor.Has(AuthorityPower.AuthorizeMaintenance)))
            return Results.StatusCode(403);

        var registry = await workflow.ReadAsync<DeviceRegistry>(StateKey, cancellationToken);
        if (registry is null || !registry.Devices.TryGetValue(deviceId, out var device)) return Results.NotFound();
        if (!actor.Covers(device.OrganizationScope)) return Results.StatusCode(403);

        var active = ActiveBinding(device, clock.GetUtcNow());
        return Results.Ok(new
        {
            device.DeviceId,
            device.OrganizationScope,
            device.Retired,
            activeRoom = active?.Room,
            activeScope = active?.Scope,
            device.LastSeenUtc,
            device.UploadCount,
            device.ErrorCount,
            device.LastError,
            device.Bindings,
            device.Remaps
        });
    }

    private static async Task<IResult> ProposeRemapAsync(string deviceId, RemapDeviceRequest input, HttpContext context,
        ScopedAuthority authority, IConfiguration configuration, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!CsiRules.IsName(deviceId) || !CsiRules.IsName(input.DestinationRoom) ||
            input.EffectiveAt.Offset != TimeSpan.Zero || input.EffectiveAt == DateTimeOffset.MaxValue ||
            string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500)
            return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.DeviceTechnician || !actor.Has(AuthorityPower.ManageDevices))
            return Results.StatusCode(403);

        if (NursingShiftEndpoints.RoomScope(configuration, input.DestinationRoom!) is not { } destScope)
            return Results.BadRequest();

        var now = clock.GetUtcNow();
        if (input.EffectiveAt < now) return Results.StatusCode(403);

        var remapId = Guid.NewGuid();
        string? sourceScope = null;
        var reply = await workflow.ChangeLockedAsync<DeviceRegistry, IResult>(StateKey, previous =>
        {
            if (previous is null || !previous.Devices.TryGetValue(deviceId, out var device))
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.NotFound()));
            if (!actor.Covers(device.OrganizationScope))
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.StatusCode(403)));
            if (device.Retired)
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.Conflict()));
            var current = ActiveBinding(device, now);
            if (current is null || current.Room == input.DestinationRoom)
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.Conflict()));

            var remap = new DeviceRemapProposal(remapId, current.Room, input.DestinationRoom!, destScope,
                input.EffectiveAt, input.Reason.Trim(), AuthorityDecision.From(actor, now));
            device.Remaps.Add(remap);
            sourceScope = device.OrganizationScope;
            return Task.FromResult<(DeviceRegistry?, IResult)>((previous,
                Results.Created($"/api/admin/devices/{deviceId}/diagnostics", new { id = remapId, pendingConfirmation = true })));
        }, cancellationToken);

        if (sourceScope is not null)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "DeviceLifecycle", "device-remap-propose", actor.AccountId, actor.StaffId, actor.Id,
                $"Room:{input.DestinationRoom}", sourceScope, "Recorded",
                JsonSerializer.Serialize(new { deviceId, remapId, effectiveAt = input.EffectiveAt }, JsonSerializerOptions.Web), now),
                cancellationToken);
        }
        return reply;
    }

    private static async Task<IResult> ConfirmRemapAsync(string deviceId, Guid remapId, HttpContext context,
        ScopedAuthority authority, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!CsiRules.IsName(deviceId)) return Results.BadRequest();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ConfirmRoomRemap))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        string? destScope = null;
        string? destRoom = null;
        var reply = await workflow.ChangeLockedAsync<DeviceRegistry, IResult>(StateKey, previous =>
        {
            if (previous is null || !previous.Devices.TryGetValue(deviceId, out var device))
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.NotFound()));
            int remapIdx = device.Remaps.FindIndex(r => r.Id == remapId);
            if (remapIdx < 0) return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.NotFound()));
            var remap = device.Remaps[remapIdx];
            if (remap.ConfirmedBy is not null || device.Retired)
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.Conflict()));
            if (!actor.Covers(remap.DestinationScope) ||
                actor.SamePerson(remap.ProposedBy.AccountId, remap.ProposedBy.StaffId))
                return Task.FromResult<(DeviceRegistry?, IResult)>((null, Results.StatusCode(403)));

            var bindings = new List<DeviceRoomBinding>(device.Bindings);
            int lastIdx = bindings.Count - 1;
            if (lastIdx >= 0 && bindings[lastIdx].EffectiveUntil is null)
                bindings[lastIdx] = bindings[lastIdx] with { EffectiveUntil = remap.EffectiveAt };
            bindings.Add(new DeviceRoomBinding(remap.DestinationRoom, remap.DestinationScope, remap.EffectiveAt));
            device.Remaps[remapIdx] = remap with { ConfirmedBy = AuthorityDecision.From(actor, now) };
            previous.Devices[deviceId] = device with
            {
                OrganizationScope = remap.DestinationScope,
                Bindings = bindings
            };
            destScope = remap.DestinationScope;
            destRoom = remap.DestinationRoom;
            return Task.FromResult<(DeviceRegistry?, IResult)>((previous,
                Results.Ok(new { deviceId, remapId, destinationRoom = destRoom, effectiveAt = remap.EffectiveAt })));
        }, cancellationToken);

        if (destScope is not null)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "DeviceLifecycle", "device-remap-confirm", actor.AccountId, actor.StaffId, actor.Id,
                $"Room:{destRoom}", destScope, "Allowed",
                JsonSerializer.Serialize(new { deviceId, remapId }, JsonSerializerOptions.Web), now),
                cancellationToken);
        }
        return reply;
    }

    /// <summary>Kiểm tra xác thực và phòng hiệu lực của thiết bị trong chế độ bổ nhiệm, đồng thời cập nhật chẩn đoán.</summary>
    public static async Task<(int StatusCode, string? BoundRoom)> AuthorizeUploadAsync(IWorkflowStore workflow,
        TimeProvider clock, string deviceId, string suppliedKey, string? bodyDeviceId, string? bodyRoom,
        bool validateOnlyBodyChecks, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || !DeviceApiKeyValidator.TryDecodeKey(suppliedKey, out var suppliedBytes))
            return (401, null);

        var now = clock.GetUtcNow();
        return await workflow.ChangeLockedAsync<DeviceRegistry, (int, string?)>(StateKey, previous =>
        {
            if (previous is null || !previous.Devices.TryGetValue(deviceId, out var device) ||
                device.Retired || !MatchesHash(suppliedBytes, device.KeyHashHex))
            {
                if (previous is not null && previous.Devices.TryGetValue(deviceId, out var failed))
                {
                    previous.Devices[deviceId] = failed with
                    {
                        ErrorCount = failed.ErrorCount + 1,
                        LastError = failed.Retired ? "Retired" : "Unauthorized",
                        LastSeenUtc = now
                    };
                    return Task.FromResult<(DeviceRegistry?, (int, string?))>((previous, (401, null)));
                }
                return Task.FromResult<(DeviceRegistry?, (int, string?))>((null, (401, null)));
            }

            if (!validateOnlyBodyChecks)
                return Task.FromResult<(DeviceRegistry?, (int, string?))>((null, (200, ActiveBinding(device, now)?.Room)));

            var binding = ActiveBinding(device, now);
            if (bodyDeviceId != deviceId || binding is null || bodyRoom != binding.Room)
            {
                previous.Devices[deviceId] = device with
                {
                    ErrorCount = device.ErrorCount + 1,
                    LastError = "RoomMismatch",
                    LastSeenUtc = now
                };
                return Task.FromResult<(DeviceRegistry?, (int, string?))>((previous, (403, binding?.Room)));
            }

            previous.Devices[deviceId] = device with
            {
                UploadCount = device.UploadCount + 1,
                LastSeenUtc = now
            };
            return Task.FromResult<(DeviceRegistry?, (int, string?))>((previous, (200, binding.Room)));
        }, cancellationToken);
    }

    /// <summary>Kiểm tra khóa thiết bị hợp lệ còn hoạt động cho tuyến nhận CSI cũ khi được cho phép.</summary>
    public static async Task<bool> VerifyAnyActiveKeyAsync(IWorkflowStore workflow, string suppliedKey,
        CancellationToken cancellationToken)
    {
        if (!DeviceApiKeyValidator.TryDecodeKey(suppliedKey, out var suppliedBytes)) return false;
        var registry = await workflow.ReadAsync<DeviceRegistry>(StateKey, cancellationToken);
        if (registry is null) return false;
        bool matched = false;
        foreach (var device in registry.Devices.Values)
        {
            if (!device.Retired && MatchesHash(suppliedBytes, device.KeyHashHex))
                matched = true;
        }
        return matched;
    }
}

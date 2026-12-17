using System.Text.Json;
using System.Text.Json.Serialization;
using Hospital.Csi;

namespace HospitalApi;

internal static partial class CsiConsole
{
    internal static string Model(string node) => node.StartsWith("esp32s3-", StringComparison.Ordinal) ? "ESP32-S3" : "ESP32";
    private static string? Home(string device) => Deployment.FirstOrDefault(x => x.Value.Contains(device)).Key;

    private static bool InScope(AuthorityGrant actor, ScopedDeviceRecord device, IConfiguration config, DateTimeOffset now) =>
        actor.Covers(device.OrganizationScope) &&
        DeviceLifecycleEndpoints.ActiveBinding(device, now) is { } binding &&
        actor.Covers(binding.Scope) && Covers(actor, binding.Room, config) &&
        NursingShiftEndpoints.RoomScope(config, binding.Room) == binding.Scope;

    private static async Task<IResult> Fleet(HttpContext ctx, ScopedAuthority authority, IWorkflowStore store,
        IConfiguration config, TimeProvider clock)
    {
        var ct = ctx.RequestAborted;
        var actor = await authority.ActorAsync(ctx, await authority.ReadAsync(ct));
        var now = clock.GetUtcNow();
        var allowed = actor != null && Technical(actor) && Deployment.Keys.Any(r => Covers(actor, r, config));
        await Audit(ctx, store, actor, "csi-fleet", "fleet", allowed, now);
        if (!allowed || actor == null) return Results.StatusCode(403);
        var registry = await store.ReadAsync<DeviceRegistry>(DeviceLifecycleEndpoints.StateKey, ct);
        var nodes = new List<NodeHealth>();
        foreach (var (home, devices) in Deployment)
        foreach (var id in devices)
        {
            if (registry?.Devices.GetValueOrDefault(id) is not { } device)
            {
                if (Covers(actor, home, config)) nodes.Add(new(id, Model(id), null, false, 0, 0, null, null, false));
                continue;
            }
            if (!InScope(actor, device, config, now)) continue;
            var binding = DeviceLifecycleEndpoints.ActiveBinding(device, now)!;
            var pulse = await store.ReadAsync<Pulse>(PulseKey(id), ct);
            if (device.Retired || pulse?.Room != binding.Room || pulse?.AtUtc < binding.EffectiveFrom) pulse = null;
            nodes.Add(new(id, Model(id), binding.Room, device.Retired, device.UploadCount, device.ErrorCount,
                pulse?.AtUtc, pulse?.RateHz, device.Remaps.Any(r => r.EffectiveAt > now)));
        }
        return actor.Current(clock.GetUtcNow()) ? Results.Ok(new FleetSummary(now, nodes.ToArray())) : Results.StatusCode(403);
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Change(string? Room, string? Sha256);

    private static async Task<IResult> Command(string deviceId, string operation, Change input, HttpContext ctx,
        ScopedAuthority authority, IWorkflowStore store, IConfiguration config, TimeProvider clock)
    {
        var ct = ctx.RequestAborted;
        var actor = await authority.ActorAsync(ctx, await authority.ReadAsync(ct));
        var now = clock.GetUtcNow();
        if (actor?.Role != AuthorityRole.DeviceTechnician || !Technical(actor))
        {
            await Audit(ctx, store, actor, "csi-device-write", "fleet", false, now);
            return Results.StatusCode(403);
        }
        if (Home(deviceId) is not { } home || operation is not ("assign" or "rotate" or "remap"))
            return Results.BadRequest();
        if (operation == "remap" ? input.Sha256 != null :
            input.Sha256 is not { Length: 64 } || !input.Sha256.All(Uri.IsHexDigit)) return Results.BadRequest();
        if (operation == "rotate" ? input.Room != null : input.Room == null) return Results.BadRequest();
        if (input.Room != null && !Covers(actor, input.Room, config))
        {
            await Audit(ctx, store, actor, "csi-" + operation, deviceId, false, now);
            return Results.StatusCode(403);
        }

        // Same registry, binding history and independent confirmation as the original device API.
        // The console accepts only a digest and commits its audit with the change.
        var result = await store.ChangeAndAuditAsync<DeviceRegistry, IResult>(DeviceLifecycleEndpoints.StateKey, previous =>
        {
            Task<(DeviceRegistry?, IResult, AuthorityAuditEvent?)> Reply(IResult result, DeviceRegistry? saved = null,
                DeviceRemapProposal? proposal = null) =>
                Task.FromResult<(DeviceRegistry?, IResult, AuthorityAuditEvent?)>((saved, result, saved == null ? null :
                    new("DeviceLifecycle", "csi-" + operation, actor.AccountId, actor.StaffId, actor.Id, deviceId,
                        actor.Scope, "Allowed", JsonSerializer.Serialize(new { input.Room, remapId = proposal?.Id,
                            effectiveAt = proposal?.EffectiveAt }), now)));

            var registry = previous ?? DeviceRegistry.Empty();
            var device = registry.Devices.GetValueOrDefault(deviceId);
            if (!actor.Current(clock.GetUtcNow()) || (device == null ? !Covers(actor, home, config) :
                !InScope(actor, device, config, now))) return Reply(Results.StatusCode(403));
            if (operation == "assign")
            {
                if (device != null) return Reply(Results.Conflict());
                registry.Devices.Add(deviceId, new(deviceId, actor.Scope, input.Sha256!.ToUpperInvariant(), false,
                    [new(input.Room!, actor.Scope, now)], []));
                return Reply(Results.NoContent(), registry);
            }
            if (device == null) return Reply(Results.NotFound());
            if (device.Retired) return Reply(Results.Conflict());
            if (operation == "rotate")
            {
                var hash = input.Sha256!.ToUpperInvariant();
                if (device.KeyHashHex == hash) return Reply(Results.Conflict());
                registry.Devices[deviceId] = device with { KeyHashHex = hash };
                return Reply(Results.NoContent(), registry);
            }
            var current = DeviceLifecycleEndpoints.ActiveBinding(device, now)!;
            if (current.Room == input.Room || device.Remaps.Any(r => r.EffectiveAt > now))
                return Reply(Results.Conflict());
            var remap = new DeviceRemapProposal(Guid.NewGuid(), current.Room, input.Room!, actor.Scope,
                now.AddMinutes(15), "CSI console", AuthorityDecision.From(actor, now));
            device.Remaps.Add(remap);
            return Reply(Results.Ok(new { remap.Id, remap.EffectiveAt }), registry, remap);
        }, ct);
        if (result is IStatusCodeHttpResult { StatusCode: 403 })
            await Audit(ctx, store, actor, "csi-" + operation, deviceId, false, now);
        return result;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record Pulse(string Room, DateTimeOffset AtUtc, double? RateHz);
    private static string PulseKey(string id) => $"csi/health/{id}";

    private static async Task<IResult> Health(HttpContext ctx, ScopedAuthority authority, IWorkflowStore store,
        IConfiguration config, TimeProvider clock)
    {
        var request = ctx.Request;
        var ct = ctx.RequestAborted;
        var id = request.Headers["X-Device-Id"].ToString();
        if (Home(id) == null || !DeviceApiKeyValidator.TryDecodeKey(request.Headers[DeviceApiKeyValidator.HeaderName], out var key))
            return Results.Unauthorized();
        if (request.ContentLength is not (> 0 and <= 512)) return Results.StatusCode(413);
        if (!request.HasJsonContentType()) return Results.StatusCode(415);
        Pulse? pulse;
        try
        {
            pulse = await request.ReadFromJsonAsync<Pulse>(new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                AllowDuplicateProperties = false, PropertyNameCaseInsensitive = false, NumberHandling = JsonNumberHandling.Strict
            }, ct);
        }
        catch (JsonException) { return Results.BadRequest(); }

        return await authority.SerializeAsync<IResult>(async () =>
        {
            var registry = await store.ReadAsync<DeviceRegistry>(DeviceLifecycleEndpoints.StateKey, ct);
            if (registry?.Devices.GetValueOrDefault(id) is not { Retired: false } device ||
                !DeviceLifecycleEndpoints.MatchesHash(key, device.KeyHashHex)) return Results.Unauthorized();
            var now = clock.GetUtcNow();
            if (pulse == null || pulse.AtUtc.Offset != TimeSpan.Zero || pulse.AtUtc > now ||
                pulse.AtUtc < now.AddSeconds(-30) || pulse.RateHz is < 0 or > 10000) return Results.BadRequest();
            if (DeviceLifecycleEndpoints.ActiveBinding(device, now) is not { } active ||
                pulse.Room != active.Room || pulse.AtUtc < active.EffectiveFrom ||
                NursingShiftEndpoints.RoomScope(config, active.Room) != active.Scope) return Results.StatusCode(403);
            return await store.ChangeAsync<Pulse, IResult>(PulseKey(id), previous =>
                previous != null && previous.AtUtc >= pulse.AtUtc ? (null, Results.Conflict()) :
                (pulse, Results.NoContent()), ct);
        }, ct);
    }
}

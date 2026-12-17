using Hospital.Csi;
using HospitalUsers.Models;

namespace HospitalApi;

internal sealed partial class ScopedAuthority
{
    internal async Task<List<AuthorityGrant>> ConsoleAppointments(User user, CancellationToken ct)
    {
        var ledger = await ReadAsync(ct);
        var result = new List<AuthorityGrant>();
        foreach (var grant in roots.Values.Concat(ledger?.Grants.Values.AsEnumerable() ?? []))
            if (grant.AccountId == user.UserId && grant.StaffId == user.StaffId &&
                await ResolveAsync(grant.Id, ledger) is { } active &&
                active.AccountId == user.UserId && active.StaffId == user.StaffId)
                result.Add(active);
        return result;
    }
}

internal static partial class CsiConsole
{
    internal static readonly Dictionary<string, string[]> Deployment = new()
    {
        ["WardA-101"] = ["esp32s3-01", "esp32s3-02"],
        ["WardA-102"] = ["esp32-03", "esp32-04"]
    };

    internal static void Map(WebApplication app, RouteGroupBuilder authenticated, RouteGroupBuilder admin)
    {
        authenticated.MapGet("/csi/access", (HttpContext ctx, ScopedAuthority authority, IWorkflowStore store,
            IConfiguration config, TimeProvider clock) => Access(ctx, authority, store, config, clock, false));
        var fleet = admin.MapGroup("/devices");
        fleet.MapGet("/access", (HttpContext ctx, ScopedAuthority authority, IWorkflowStore store,
            IConfiguration config, TimeProvider clock) => Access(ctx, authority, store, config, clock, true));
        fleet.MapGet("/fleet", Fleet);
        fleet.MapPost("/{deviceId}/console/{operation}", Command);
        if (app.Configuration.GetValue<bool>("CsiLan:Enabled"))
        {
            app.MapPost("/api/csi/lan", LanReceiver.Receive).RequireRateLimiting("device-csi");
            app.MapPost("/api/csi/health", Health).RequireRateLimiting("device-csi");
        }
    }

    private static bool Clinical(AuthorityGrant grant) =>
        grant.Kind != AuthorityKind.Delegation && (grant.IsNursing || grant.Role == AuthorityRole.AttendingDoctor);

    private static bool Technical(AuthorityGrant grant) => grant.Role switch
    {
        AuthorityRole.DeviceTechnician => grant.Has(AuthorityPower.ManageDevices),
        AuthorityRole.ItManager => grant.Has(AuthorityPower.AuthorizeMaintenance),
        AuthorityRole.ServerAdministrator => grant.Has(AuthorityPower.MaintainHost),
        AuthorityRole.DatabaseAdministrator => grant.Has(AuthorityPower.MaintainDatabase),
        _ => false
    };

    private static bool Covers(AuthorityGrant actor, string room, IConfiguration config) =>
        Deployment.ContainsKey(room) && NursingShiftEndpoints.RoomScope(config, room) is { } ward && actor.Covers(ward);

    private static async Task<IResult> Access(HttpContext ctx, ScopedAuthority authority, IWorkflowStore store,
        IConfiguration config, TimeProvider clock, bool fleet)
    {
        var user = (User)ctx.Items["AuthenticatedUser"]!;
        var result = new List<ConsoleAccess>();
        foreach (var actor in await authority.ConsoleAppointments(user, ctx.RequestAborted))
        {
            if (!(fleet ? Technical(actor) : Clinical(actor))) continue;
            var rooms = new List<string>();
            foreach (var room in Deployment.Keys.Where(r => Covers(actor, r, config)))
                if (fleet || await Window(ctx, room, actor, authority, store, config, clock.GetUtcNow()) != null)
                    rooms.Add(room);
            if (rooms.Count > 0)
                result.Add(new(actor.Id, actor.Role.ToString(), actor.Scope, rooms.ToArray(), fleet,
                    actor.Role == AuthorityRole.DeviceTechnician));
        }
        return result.Count == 0 ? Results.StatusCode(403) : Results.Ok(result);
    }

    private static async Task<(DateTimeOffset Start, DateTimeOffset End)?> Window(HttpContext ctx, string room,
        AuthorityGrant actor, ScopedAuthority authority, IWorkflowStore store, IConfiguration config, DateTimeOffset now)
    {
        if (!Clinical(actor) || !Covers(actor, room, config) || !actor.Current(now)) return null;
        if (actor.Role == AuthorityRole.StaffNurse)
        {
            var shifts = await NursingShiftEndpoints.ActiveRoomCsiWindowsAsync(authority, store, config,
                (User)ctx.Items["AuthenticatedUser"]!, room, now, ctx.RequestAborted);
            foreach (var shift in shifts.Where(x => x.AppointmentId == actor.Id).OrderByDescending(x => x.StartsAt))
                return (shift.StartsAt, shift.EndsAt);
            return null;
        }
        // The showcase ward shifts start at 07:00 and 19:00 in Vietnam (00:00 and 12:00 UTC).
        var start = new DateTimeOffset(now.UtcDateTime.Date.AddHours(now.UtcDateTime.Hour / 12 * 12));
        var end = start.AddHours(12);
        return (start < actor.ValidFrom ? actor.ValidFrom : start, end > actor.ValidUntil ? actor.ValidUntil : end);
    }

    internal static async Task<IResult> Summary(HttpContext ctx, string room, int limit, ScopedAuthority authority,
        IWorkflowStore store, IConfiguration config, TimeProvider clock)
    {
        var ct = ctx.RequestAborted;
        var actor = await authority.ActorAsync(ctx, await authority.ReadAsync(ct));
        var now = clock.GetUtcNow();
        var window = actor == null ? null : await Window(ctx, room, actor, authority, store, config, now);
        await Audit(ctx, store, actor, "csi-summary", Deployment.ContainsKey(room) ? room : "unknown", window != null, now);
        if (window is not { } shift) return Results.StatusCode(403);
        var rows = await store.ReadAsync<List<LanReceiver.Entry>>(LanReceiver.HistoryKey(room), ct);
        var history = (rows ?? []).Select(r => r.Sample)
            .Where(r => r.EffectiveUtc >= shift.Start && r.EffectiveUtc < shift.End && r.EffectiveUtc <= now)
            .Take(limit).ToArray();
        if (clock.GetUtcNow() >= shift.End) return Results.StatusCode(403);
        return Results.Ok(new RoomSummary(room, shift.Start, shift.End, now, history));
    }

    private static Task Audit(HttpContext ctx, IWorkflowStore store, AuthorityGrant? actor,
        string operation, string target, bool allowed, DateTimeOffset now)
    {
        var user = (User)ctx.Items["AuthenticatedUser"]!;
        return store.RecordAuthorityAuditAsync(new("CsiConsole", operation, user.UserId, user.StaffId, actor?.Id,
            target, actor?.Scope ?? "", allowed ? "Allowed" : "Denied", "{}", now), ctx.RequestAborted);
    }
}

using HospitalUsers.Models;
using HospitalUsers.Data;

namespace HospitalApi;

// A dashboard ID is never a reset credential. Only the client that proved mailbox
// ownership holds the separate, random ticket in OtpStore.
internal sealed class StaffReviews(TimeProvider clock, ScopedAuthority authority, IUserRepository users,
    IAuthenticatorRepository credentials, ILogger<StaffReviews> log)
{
    private sealed record Pending(ResetReview View, string Version, int? Actor = null, Guid? Appointment = null, string? ActorStaffId = null);
    private readonly Dictionary<Guid, Pending> requests = new();
    private readonly object gate = new();

    private Pending? Read(Guid id)
    {
        lock (gate)
            return requests.TryGetValue(id, out var row) && row.View.ExpiresAt > clock.GetUtcNow() ? row : null;
    }

    internal async Task<(User User, AuthenticatorCredential Factor)?> Eligible(string identifier, string? version = null)
    {
        var user = await users.FindAsync(identifier);
        if (user is not { ApprovalStatus: "APPROVED", IsAdmin: false } ||
            await credentials.Get(user.UserId) is not { } factor ||
            (version != null && AuthenticatorService.SessionVersion(user, factor) != version)) return null;
        return (user, factor);
    }

    internal Guid? Submit(User user, string version)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            foreach (var id in requests.Where(x => x.Value.View.ExpiresAt <= now ||
                x.Value.View.StaffId == user.StaffId).Select(x => x.Key).ToArray()) requests.Remove(id);
            if (requests.Count >= 1000) return null;
            var view = new ResetReview(Guid.NewGuid(), user.StaffId, user.FullName, now, now.AddMinutes(5));
            requests.Add(view.Id, new(view, version));
            return view.Id;
        }
    }

    private async Task<bool> Allowed(User actor, AuthorityGrant? grant, AuthorityLedger? ledger, Pending row)
    {
        var match = await Eligible(row.View.StaffId, row.Version);
        if (match is not { } target || actor.UserId == target.User.UserId || actor.StaffId == target.User.StaffId ||
            actor.ApprovalStatus != "APPROVED") return false;
        if (!authority.Enabled) return actor.IsAdmin;
        return grant != null && grant.AccountId == actor.UserId && grant.StaffId == actor.StaffId &&
            grant.Current(clock.GetUtcNow()) && grant.Has(AuthorityPower.ManageAccounts) &&
            ScopedAuthorityEndpoints.CanManageTarget(authority, ledger, grant, target.User, false);
    }

    internal async Task<IResult> Dashboard(HttpContext ctx, Guid? id, bool approve)
    {
        if (ctx.Items["AuthenticatedUser"] is not User actor) return Results.StatusCode(403);
        var ledger = authority.Enabled ? await authority.ReadAsync(ctx.RequestAborted) : null;
        var grant = authority.Enabled ? await authority.ActorAsync(ctx, ledger) : null;
        if (authority.Enabled ? grant?.Has(AuthorityPower.ManageAccounts) != true : !actor.IsAdmin)
            return Results.StatusCode(403);
        if (id is null)
        {
            Pending[] snapshot;
            lock (gate) snapshot = requests.Values.Where(r => r.Actor == null && r.View.ExpiresAt > clock.GetUtcNow()).ToArray();
            List<ResetReview> visible = [];
            foreach (var item in snapshot)
                if (await Allowed(actor, grant, ledger, item) && Read(item.View.Id) == item) visible.Add(item.View);
            return Results.Ok(visible);
        }
        if (Read(id.Value) is not { Actor: null } row || !await Allowed(actor, grant, ledger, row))
            return Results.StatusCode(403);
        lock (gate)
        {
            if (Read(id.Value) != row) return Results.Conflict();
            if (approve) requests[id.Value] = row with { Actor = actor.UserId, Appointment = grant?.Id, ActorStaffId = actor.StaffId };
            else requests.Remove(id.Value);
        }
        log.LogWarning("Password review {Review} by account {Actor}, approved {Allowed}", id, actor.UserId, approve);
        return Results.Ok(new ApiResult(true, approve ? "Đã duyệt." : "Đã từ chối."));
    }

    internal Task<ApiResult> Claim(OtpPayload payload, AuthenticatorChallenges challenges, CancellationToken ct) =>
        authority.Enabled ? authority.SerializeAsync(() => ClaimCore(payload, challenges, ct), ct)
            : ClaimCore(payload, challenges, ct);

    private async Task<ApiResult> ClaimCore(OtpPayload payload, AuthenticatorChallenges challenges, CancellationToken ct)
    {
        ApiResult denied = new(false, "Yêu cầu đã hết hạn, bị từ chối hoặc không còn hợp lệ.");
        if (payload.ReviewId is not Guid id || Read(id) is not { } row || row.Version != payload.CredentialVersion ||
            row.View.StaffId != payload.StaffId) return denied;
        if (row.Actor is null) return new(false, "Đã xác minh email. Đang chờ quản trị viên duyệt.");
        var ledger = authority.Enabled ? await authority.ReadAsync(ct) : null;
        var grant = row.Appointment is Guid appointment ? await authority.ResolveAsync(appointment, ledger) : null;
        var admin = await users.FindAsync(row.ActorStaffId!);
        if (admin == null || admin.UserId != row.Actor || !await Allowed(admin, grant, ledger, row) ||
            await Eligible(payload.StaffId, row.Version) is not { } target) return denied;
        lock (gate)
        {
            if (Read(id) != row) return denied;
            var issued = challenges.Create(new("totp-reset", payload.StaffId,
                OtpStore.CredentialVersion(target.User), target.Factor.Id, ResetVersion: row.Version));
            if (issued == null) return new(false, "Máy chủ đang bận.");
            requests.Remove(id);
            return new(true, "Đã được duyệt. Hãy đặt mật khẩu mới.", RecoveryToken: issued.Value.Token);
        }
    }
}

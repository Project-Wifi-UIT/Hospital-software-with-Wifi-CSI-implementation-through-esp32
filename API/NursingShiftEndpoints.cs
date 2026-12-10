// Tuyen phan cong ca truc dieu duong va ban giao ca CSI theo phong (/api/clinical/rooms/{room}/*):
// - DirectorOfNursing / WardNurseManager phe duyet ca truc va ban giao phong thuoc khoa (ScopedAuthority:Rooms);
// - ChargeNurse chi duoc duyet ca thay thuong le (RoutineCover=true) khi co Delegation/Acting chua ApproveNursing;
// - Officer thuc hien buoc kich hoat (activate) doc lap;
// - ActiveRoomCsiWindowsAsync loc du lieu CSI va ghi chu ban giao phong dung cua so [StartsAt, EndsAt) hoac HandoverEndsAt.
using System.Text.Json.Serialization;
using HospitalUsers.Models;

namespace HospitalApi;

/// <summary>Dieu kien ca truc dieu duong cho mot phong CSI cu the va co danh dau ca thay thuong le.</summary>
internal sealed record NursingShiftTerms(string Room, int AccountId, string StaffId, string Permission,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool RoutineCover = false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record NursingShiftRequest(NursingShiftTerms Terms, [property: JsonRequired] int ExpectedRevision,
    Guid ActorAppointment, Guid RecipientAppointment, string? CareNeed);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record NursingHandoverRequest(Guid OutgoingAssignmentId, NursingShiftTerms IncomingTerms,
    DateTimeOffset OutgoingEndsAt, string? OverlapReason, bool OverlapApproved,
    [property: JsonRequired] int ExpectedRevision, Guid ActorAppointment, Guid IncomingRecipientAppointment, string? CareNeed);

internal sealed record StoredNursingShift(string Room, NursingShiftTerms Terms, Guid RecipientAppointment,
    AssignmentState State, string WardScope, AssignmentRevocation? Revoked = null,
    DateTimeOffset? HandoverEndsAt = null, Guid? HandoverId = null);

internal sealed record StoredNursingHandover(Guid Id, string Room, Guid OutgoingAssignmentId, NursingShiftTerms IncomingTerms,
    DateTimeOffset OutgoingEndsAt, Guid IncomingRecipientAppointment, string? OverlapReason, bool OverlapApproved,
    AssignmentState State, string WardScope);

internal sealed record NursingRoomState(Dictionary<Guid, StoredNursingShift> Assignments,
    Dictionary<Guid, StoredNursingHandover> Handovers, List<ClinicalPermissionAudit> Audit)
{
    public static NursingRoomState Empty() => new([], [], []);
}

internal static class NursingShiftEndpoints
{
    public static void Map(RouteGroupBuilder clinical)
    {
        var rooms = clinical.MapGroup("/rooms/{room}");
        rooms.MapPost("/shift-assignments/{assignmentId:guid}/{operation}", AdvanceShiftAsync);
        rooms.MapPost("/handovers/{handoverId:guid}/{operation}", AdvanceHandoverAsync);
    }

    public static string StateKey(string room) => $"nursing/room/{room}";

    public static string? RoomScope(IConfiguration configuration, string room)
    {
        if (!CsiRules.IsName(room)) return null;
        var scope = configuration[$"ScopedAuthority:Rooms:{room}"];
        return ScopedAuthority.ValidScope(scope) ? scope : null;
    }

    private static AssignmentStep? ParseStep(string operation) => operation switch
    {
        "sponsor" => AssignmentStep.Sponsor,
        "approve" => AssignmentStep.Approve,
        "activate" => AssignmentStep.Activate,
        _ => null
    };

    private static bool ValidTerms(NursingShiftTerms? terms, string room, AuthorityGrant recipient, DateTimeOffset now) =>
        terms is not null && terms.Room == room && terms.Permission == "ReadCsi" &&
        terms.StartsAt.Offset == TimeSpan.Zero && terms.EndsAt.Offset == TimeSpan.Zero &&
        terms.StartsAt != default && terms.EndsAt != DateTimeOffset.MaxValue &&
        terms.StartsAt < terms.EndsAt && now < terms.EndsAt &&
        recipient.IsNursing && recipient.AccountId == terms.AccountId && recipient.StaffId == terms.StaffId &&
        recipient.CoversWindow(terms.StartsAt, terms.EndsAt);

    private static bool CanApproveShift(AuthorityGrant approver, NursingShiftTerms terms, string wardScope,
        AssignmentDecision sponsor, AuthorityGrant recipient)
    {
        if (approver.SamePerson(sponsor.AccountId, sponsor.StaffId) ||
            approver.SamePerson(recipient.AccountId, recipient.StaffId) ||
            !approver.Covers(wardScope) || !approver.CoversWindow(terms.StartsAt, terms.EndsAt))
            return false;
        if (approver.Role is AuthorityRole.DirectorOfNursing or AuthorityRole.WardNurseManager)
            return approver.Has(AuthorityPower.ApproveNursing);
        if (approver.Role == AuthorityRole.ChargeNurse)
            return terms.RoutineCover && approver.Kind == AuthorityKind.Delegation &&
                approver.Has(AuthorityPower.ApproveNursing);
        return false;
    }

    private static bool TryAdvance(AssignmentStep step, int expectedRevision, AssignmentState previous,
        AuthorityGrant actor, AuthorityGrant recipient, NursingShiftTerms terms, string wardScope,
        DateTimeOffset now, string? careNeed, int? extraExcludedAccount, string? extraExcludedStaff,
        out AssignmentState next)
    {
        next = previous;
        if (previous.Revision != expectedRevision) return false;
        var decision = new AssignmentDecision(actor.AccountId, actor.StaffId, actor.Id, now);
        switch (step)
        {
            case AssignmentStep.Sponsor when previous.Sponsorship is null &&
                actor.IsNursing && actor.Has(AuthorityPower.SponsorNursing) && !string.IsNullOrWhiteSpace(careNeed):
                next = previous with { Revision = 1, CareNeed = careNeed, Sponsorship = decision };
                return true;
            case AssignmentStep.Approve when previous.Sponsorship is { } sponsor && previous.Approval is null &&
                now >= sponsor.At && CanApproveShift(actor, terms, wardScope, sponsor, recipient) &&
                (extraExcludedAccount is null || !actor.SamePerson(extraExcludedAccount.Value, extraExcludedStaff!)):
                next = previous with { Revision = 2, Approval = decision };
                return true;
            case AssignmentStep.Activate when previous.Approval is { } approval && previous.Activation is null &&
                now >= approval.At && actor.Role == AuthorityRole.Officer && actor.Has(AuthorityPower.Activate) &&
                actor.Covers(wardScope) && actor.CoversWindow(terms.StartsAt, terms.EndsAt) &&
                !actor.SamePerson(recipient.AccountId, recipient.StaffId) &&
                !actor.SamePerson(approval.AccountId, approval.StaffId) &&
                (previous.Sponsorship is not { } sp || !actor.SamePerson(sp.AccountId, sp.StaffId)) &&
                (extraExcludedAccount is null || !actor.SamePerson(extraExcludedAccount.Value, extraExcludedStaff!)):
                next = previous with { Revision = 3, Activation = decision };
                return true;
            default:
                return false;
        }
    }

    private static async Task<DateTimeOffset> DecisionsValidUntilAsync(ScopedAuthority authority, AuthorityLedger? ledger,
        NursingShiftTerms terms, AssignmentState state, string wardScope, AuthorityGrant recipient)
    {
        var until = terms.EndsAt;
        if (state.Sponsorship is { } sp)
        {
            var g = await authority.ResolveAsync(sp.AppointmentId, ledger);
            if (g is null || !g.SamePerson(sp.AccountId, sp.StaffId) || g.ValidFrom > sp.At ||
                !g.IsNursing || !g.Has(AuthorityPower.SponsorNursing) || !g.Covers(wardScope) ||
                !g.CoversWindow(terms.StartsAt, terms.EndsAt))
                return DateTimeOffset.MinValue;
            if (until > g.ValidUntil) until = g.ValidUntil;
        }
        if (state.Approval is { } ap && state.Sponsorship is { } spForAp)
        {
            var g = await authority.ResolveAsync(ap.AppointmentId, ledger);
            if (g is null || !g.SamePerson(ap.AccountId, ap.StaffId) || g.ValidFrom > ap.At ||
                !CanApproveShift(g, terms, wardScope, spForAp, recipient))
                return DateTimeOffset.MinValue;
            if (until > g.ValidUntil) until = g.ValidUntil;
        }
        if (state.Activation is { } ac)
        {
            var g = await authority.ResolveAsync(ac.AppointmentId, ledger);
            if (g is null || !g.SamePerson(ac.AccountId, ac.StaffId) || g.ValidFrom > ac.At ||
                g.Role != AuthorityRole.Officer || !g.Has(AuthorityPower.Activate) ||
                !g.Covers(wardScope) || !g.CoversWindow(terms.StartsAt, terms.EndsAt))
                return DateTimeOffset.MinValue;
            if (until > g.ValidUntil) until = g.ValidUntil;
        }
        return until;
    }

    /// <summary>Trả danh sách cửa sổ ca trực hợp lệ hiện tại của điều dưỡng cho đúng một phòng.</summary>
    public static async Task<IReadOnlyList<(DateTimeOffset StartsAt, DateTimeOffset EndsAt, Guid AppointmentId)>> ActiveRoomCsiWindowsAsync(
        ScopedAuthority authority, IWorkflowStore workflow, IConfiguration configuration, User user, string room,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (user.ApprovalStatus != "APPROVED" || user.IsAdmin ||
            await authority.IsPendingVerificationAsync(user.StaffId, cancellationToken) ||
            RoomScope(configuration, room) is not { } wardScope)
            return [];
        var state = await workflow.ReadAsync<NursingRoomState>(StateKey(room), cancellationToken);
        if (state is null || state.Assignments.Count == 0) return [];
        var ledger = await authority.ReadAsync(cancellationToken);
        var windows = new List<(DateTimeOffset, DateTimeOffset, Guid)>();
        foreach (var row in state.Assignments.Values)
        {
            if (row.Revoked is not null || row.Room != room || row.WardScope != wardScope ||
                row.State is not { Revision: 3, Sponsorship: not null, Approval: not null, Activation: not null } ||
                row.Terms.Permission != "ReadCsi" || row.Terms.AccountId != user.UserId || row.Terms.StaffId != user.StaffId)
                continue;
            var recipient = await authority.ResolveAsync(row.RecipientAppointment, ledger);
            if (recipient is null || !recipient.IsNursing || !recipient.Covers(wardScope) ||
                !recipient.CoversWindow(row.Terms.StartsAt, row.Terms.EndsAt))
                continue;
            var decisionsEnd = await DecisionsValidUntilAsync(authority, ledger, row.Terms, row.State, wardScope, recipient);
            var end = row.HandoverEndsAt is { } hEnd && hEnd < decisionsEnd ? hEnd : decisionsEnd;
            if (row.Terms.StartsAt <= now && now < end)
                windows.Add((row.Terms.StartsAt, end, row.RecipientAppointment));
        }
        return windows;
    }

    private static async Task<IResult> AdvanceShiftAsync(string room, Guid assignmentId, string operation,
        NursingShiftRequest input, HttpContext context, ScopedAuthority authority, IConfiguration configuration,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var step = ParseStep(operation);
        if (!authority.Enabled || step is null || RoomScope(configuration, room) is not { } wardScope)
            return Results.NotFound();
        if (assignmentId == Guid.Empty || input.Terms is null || input.Terms.Room != room ||
            input.Terms.Permission != "ReadCsi" || input.CareNeed?.Length > 1000 ||
            (step != AssignmentStep.Sponsor && input.CareNeed is not null))
            return Results.BadRequest();

        return await workflow.ChangeLockedAsync<NursingRoomState, IResult>(StateKey(room), async previous =>
        {
            var user = await ApiHost.FindCurrentUserAsync(context);
            if (user is null) return (null, ApiHost.InvalidSession());
            var ledger = await authority.ReadAsync(cancellationToken);
            var actor = await authority.ResolveAsync(input.ActorAppointment, ledger);
            var recipient = await authority.ResolveAsync(input.RecipientAppointment, ledger);
            if (actor is null || actor.AccountId != user.UserId || actor.StaffId != user.StaffId ||
                recipient is null || !actor.Covers(wardScope) || !recipient.Covers(wardScope))
                return (null, Results.StatusCode(403));

            var state = previous ?? NursingRoomState.Empty();
            var row = state.Assignments.GetValueOrDefault(assignmentId);
            if (row is null && step != AssignmentStep.Sponsor) return (null, Results.NotFound());
            row ??= new(room, input.Terms, input.RecipientAppointment, new(), wardScope);
            if (row.Revoked is not null || row.Room != room || row.WardScope != wardScope ||
                row.RecipientAppointment != input.RecipientAppointment ||
                row.State.Revision != input.ExpectedRevision || row.Terms != input.Terms)
                return (null, Results.Conflict());

            var now = clock.GetUtcNow();
            if (!ValidTerms(row.Terms, room, recipient, now) || !actor.CoversWindow(row.Terms.StartsAt, row.Terms.EndsAt))
                return (null, Results.StatusCode(403));

            var upstreamEnd = await DecisionsValidUntilAsync(authority, ledger, row.Terms, row.State, wardScope, recipient);
            if (upstreamEnd <= now) return (null, Results.StatusCode(403));

            if (!TryAdvance(step.Value, input.ExpectedRevision, row.State, actor, recipient, row.Terms, wardScope,
                now, input.CareNeed, null, null, out var nextState))
                return (null, Results.StatusCode(403));

            state.Assignments[assignmentId] = row with { State = nextState };
            state.Audit.Add(new(user.StaffId, recipient.StaffId, "nursing-shift-" + operation, now, actor.Id));
            return (state, Results.Ok(new { assignmentId, nextState.Revision }));
        }, cancellationToken);
    }

    private static async Task<IResult> AdvanceHandoverAsync(string room, Guid handoverId, string operation,
        NursingHandoverRequest input, HttpContext context, ScopedAuthority authority, IConfiguration configuration,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var step = ParseStep(operation);
        if (!authority.Enabled || step is null || RoomScope(configuration, room) is not { } wardScope)
            return Results.NotFound();
        if (handoverId == Guid.Empty || input.OutgoingAssignmentId == Guid.Empty || input.IncomingTerms is null ||
            input.IncomingTerms.Room != room || input.IncomingTerms.Permission != "ReadCsi" ||
            input.OutgoingEndsAt.Offset != TimeSpan.Zero || input.OutgoingEndsAt == DateTimeOffset.MaxValue ||
            input.CareNeed?.Length > 1000 || (step != AssignmentStep.Sponsor && input.CareNeed is not null) ||
            input.OverlapReason?.Length > 500)
            return Results.BadRequest();

        int maxOverlapMinutes = Math.Clamp(configuration.GetValue("ScopedAuthority:MaxHandoverOverlapMinutes", 60), 1, 240);
        var overlap = input.OutgoingEndsAt - input.IncomingTerms.StartsAt;
        if (overlap > TimeSpan.FromMinutes(maxOverlapMinutes))
            return Results.BadRequest(new ApiResult(false, "Thời gian chồng lấn bàn giao ca vượt quá giới hạn cho phép."));

        return await workflow.ChangeLockedAsync<NursingRoomState, IResult>(StateKey(room), async previous =>
        {
            var user = await ApiHost.FindCurrentUserAsync(context);
            if (user is null) return (null, ApiHost.InvalidSession());
            if (overlap > TimeSpan.Zero && (!input.OverlapApproved || string.IsNullOrWhiteSpace(input.OverlapReason)))
                return (null, Results.StatusCode(403));

            var ledger = await authority.ReadAsync(cancellationToken);
            var actor = await authority.ResolveAsync(input.ActorAppointment, ledger);
            var recipient = await authority.ResolveAsync(input.IncomingRecipientAppointment, ledger);
            if (actor is null || actor.AccountId != user.UserId || actor.StaffId != user.StaffId ||
                recipient is null || !actor.Covers(wardScope) || !recipient.Covers(wardScope))
                return (null, Results.StatusCode(403));

            var state = previous ?? NursingRoomState.Empty();
            if (!state.Assignments.TryGetValue(input.OutgoingAssignmentId, out var outgoing) ||
                outgoing.Revoked is not null || outgoing.State.Revision != 3 || outgoing.Room != room || outgoing.WardScope != wardScope ||
                input.OutgoingEndsAt <= outgoing.Terms.StartsAt || input.OutgoingEndsAt > outgoing.Terms.EndsAt ||
                (outgoing.Terms.AccountId == input.IncomingTerms.AccountId && outgoing.Terms.StaffId == input.IncomingTerms.StaffId))
                return (null, Results.Conflict());

            if (state.Assignments.Values.Any(a => a.HandoverId == handoverId)) return (null, Results.Conflict());

            var handover = state.Handovers.GetValueOrDefault(handoverId);
            if (handover is null && step != AssignmentStep.Sponsor) return (null, Results.NotFound());
            handover ??= new(handoverId, room, input.OutgoingAssignmentId, input.IncomingTerms, input.OutgoingEndsAt,
                input.IncomingRecipientAppointment, input.OverlapReason?.Trim(), input.OverlapApproved, new(), wardScope);

            if (handover.OutgoingAssignmentId != input.OutgoingAssignmentId || handover.IncomingTerms != input.IncomingTerms ||
                handover.OutgoingEndsAt != input.OutgoingEndsAt ||
                handover.IncomingRecipientAppointment != input.IncomingRecipientAppointment ||
                handover.OverlapApproved != input.OverlapApproved ||
                handover.WardScope != wardScope || handover.State.Revision != input.ExpectedRevision)
                return (null, Results.Conflict());

            var now = clock.GetUtcNow();
            if (!ValidTerms(handover.IncomingTerms, room, recipient, now) ||
                !actor.CoversWindow(handover.IncomingTerms.StartsAt, handover.IncomingTerms.EndsAt))
                return (null, Results.StatusCode(403));

            var upstreamEnd = await DecisionsValidUntilAsync(authority, ledger, handover.IncomingTerms, handover.State, wardScope, recipient);
            if (upstreamEnd <= now) return (null, Results.StatusCode(403));

            if (!TryAdvance(step.Value, input.ExpectedRevision, handover.State, actor, recipient, handover.IncomingTerms,
                wardScope, now, input.CareNeed, outgoing.Terms.AccountId, outgoing.Terms.StaffId, out var nextState))
                return (null, Results.StatusCode(403));

            state.Handovers[handoverId] = handover with { State = nextState };
            if (step == AssignmentStep.Activate)
            {
                if (state.Assignments.ContainsKey(handoverId)) return (null, Results.Conflict());
                state.Assignments[handover.OutgoingAssignmentId] = outgoing with
                {
                    HandoverEndsAt = handover.OutgoingEndsAt,
                    HandoverId = handoverId
                };
                state.Assignments[handoverId] = new StoredNursingShift(
                    room, handover.IncomingTerms, handover.IncomingRecipientAppointment, nextState, wardScope, HandoverId: handoverId);
            }
            state.Audit.Add(new(user.StaffId, recipient.StaffId, "nursing-handover-" + operation, now, actor.Id));
            return (state, Results.Ok(new { handoverId, nextState.Revision, outgoingEndsAt = handover.OutgoingEndsAt }));
        }, cancellationToken);
    }
}

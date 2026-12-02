// Tuyen phan cong cham soc, ban giao benh nhan, chuyen giuong va phan cong theo nhom (/api/clinical/*):
// - Phan cong doc lap tung quyen lam sang (ReadImaging, Write, Read, Update, ReadHistory) qua chuoi sponsor -> approve -> activate;
// - Ban giao cat dung moc thoi gian hoac cho phep chong lan co gioi han (MaxHandoverOverlapMinutes);
// - Chuyen giuong (bed-transfer) chi cap nhat phong va khong tu dong cap quyen doc/ghi ho so;
// - Phan cong theo nhom (care-teams) phan giai thanh tung ban ghi phan cong cu the cho tung benh nhan.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HospitalUsers.Models;

namespace HospitalApi;

/// <summary>Yeu cau ban giao quyen cham soc benh nhan tu bac si cu sang bac si moi co gioi han chong lan.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CareHandoverRequest(Guid OutgoingAssignmentId, ImagingAssignmentTerms IncomingTerms,
    DateTimeOffset OutgoingEndsAt, string? OverlapReason, bool OverlapApproved,
    [property: JsonRequired] int ExpectedRevision, Guid ActorAppointment, Guid IncomingRecipientAppointment, string? CareNeed);

/// <summary>Ghi nhan chuyen phong/giuong cua benh nhan; khong tu dong mo quyen ho so lam sang.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record BedTransferRequest(string? RoomNumber, string? Reason);

/// <summary>Yeu cau phan cong theo nhom cham soc, duoc phan giai thanh tung phan cong rieng theo benh nhan.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CareTeamAssignmentRequest(Guid RecipientAppointment, int RecipientAccountId, string RecipientStaffId,
    string Permission, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
    [property: JsonRequired] int ExpectedRevision, Guid ActorAppointment, string? CareNeed);

/// <summary>Dang ky cac tuyen phan cong cham soc, ban giao va chuyen giuong duoi /api/clinical.</summary>
internal static class CareAssignmentEndpoints
{
    public static void Map(RouteGroupBuilder clinical)
    {
        clinical.MapPost("/patients/{patientId}/care-assignments/{assignmentId:guid}/{operation}", AdvanceCareAsync);
        clinical.MapPost("/patients/{patientId}/handovers/{handoverId:guid}/{operation}", AdvanceHandoverAsync);
        clinical.MapPost("/patients/{patientId}/bed-transfer", RecordBedTransferAsync);
        clinical.MapPost("/care-teams/{teamId}/assignments/{batchId:guid}/{operation}", AdvanceCareTeamAsync);
    }

    private static AssignmentStep? ParseStep(string operation) => operation switch
    {
        "sponsor" => AssignmentStep.Sponsor,
        "approve" => AssignmentStep.Approve,
        "activate" => AssignmentStep.Activate,
        _ => null
    };

    private static bool ValidCareTerms(ImagingAssignmentTerms terms, VerifiedAssignmentAppointment recipient, DateTimeOffset now) =>
        terms is not null &&
        AssignmentAuthority.CarePermissions.Contains(terms.Permission, StringComparer.Ordinal) &&
        terms.StartsAt.Offset == TimeSpan.Zero && terms.EndsAt.Offset == TimeSpan.Zero &&
        terms.StartsAt != default && terms.EndsAt != DateTimeOffset.MaxValue &&
        terms.StartsAt < terms.EndsAt && now < terms.EndsAt &&
        recipient.IsCurrentFor(terms.PatientScope, now) &&
        recipient.Role is AssignmentRole.AttendingDoctor or AssignmentRole.ResidentDoctor &&
        recipient.AccountId == terms.AccountId && recipient.StaffId == terms.StaffId &&
        recipient.ValidFrom <= terms.StartsAt && terms.EndsAt <= recipient.ValidUntil;

    private static bool TryAdvanceState(AssignmentStep step, int expectedRevision, AssignmentState previous,
        VerifiedAssignmentAppointment actor, VerifiedAssignmentAppointment recipient, DateTimeOffset now,
        string? careNeed, int? extraExcludedAccount, string? extraExcludedStaff, out AssignmentState next)
    {
        next = previous;
        if (previous.Revision != expectedRevision) return false;
        var decision = new AssignmentDecision(actor.AccountId, actor.StaffId, actor.AppointmentId, now);
        switch (step)
        {
            case AssignmentStep.Sponsor when previous.Sponsorship is null && actor.IsClinical
                && actor.Capabilities.HasFlag(AssignmentCapability.Sponsor) && !string.IsNullOrWhiteSpace(careNeed):
                next = previous with { Revision = 1, CareNeed = careNeed, Sponsorship = decision };
                return true;
            case AssignmentStep.Approve when previous.Sponsorship is { } sponsor && previous.Approval is null
                && actor.IsClinical && actor.Capabilities.HasFlag(AssignmentCapability.Approve)
                && now >= sponsor.At
                && actor.AccountId != sponsor.AccountId && actor.StaffId != sponsor.StaffId
                && actor.AccountId != recipient.AccountId && actor.StaffId != recipient.StaffId
                && (extraExcludedAccount is null || (actor.AccountId != extraExcludedAccount && actor.StaffId != extraExcludedStaff)):
                next = previous with { Revision = 2, Approval = decision };
                return true;
            case AssignmentStep.Activate when previous.Approval is { } approval && previous.Activation is null
                && now >= approval.At && actor.Role == AssignmentRole.StaffAccessOfficer
                && actor.Capabilities.HasFlag(AssignmentCapability.Activate)
                && actor.AccountId != recipient.AccountId && actor.StaffId != recipient.StaffId
                && actor.AccountId != approval.AccountId && actor.StaffId != approval.StaffId
                && actor.AccountId != previous.Sponsorship?.AccountId && actor.StaffId != previous.Sponsorship?.StaffId
                && (extraExcludedAccount is null || (actor.AccountId != extraExcludedAccount && actor.StaffId != extraExcludedStaff)):
                next = previous with { Revision = 3, Activation = decision };
                return true;
            default:
                return false;
        }
    }

    private static async Task<IResult> AdvanceCareAsync(string patientId, Guid assignmentId, string operation,
        AssignmentRequest input, HttpContext context, AssignmentAuthority authority, ClinicalAccess access,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var step = ParseStep(operation);
        if (!authority.Enabled || !authority.Scoped || step is null || access.FindById(patientId) is not { } patient)
            return Results.NotFound();
        if (assignmentId == Guid.Empty || input.Terms is null || input.Terms.PatientScope != patient.Scope ||
            !AssignmentAuthority.CarePermissions.Contains(input.Terms.Permission, StringComparer.Ordinal) ||
            input.CareNeed?.Length > 1000 || step != AssignmentStep.Sponsor && input.CareNeed is not null)
            return Results.BadRequest();

        return await workflow.ChangeLockedAsync<ClinicalPatientState, IResult>(ClinicalAccess.StateKey(patient.Scope), async previous =>
        {
            var user = await ApiHost.FindCurrentUserAsync(context);
            if (user is null) return (null, ApiHost.InvalidSession());
            if (access.FindById(patientId) != patient) return (null, Results.NotFound());
            var actor = await authority.ResolveAsync(input.ActorAppointment, patient, input.Terms.Permission);
            var recipient = await authority.ResolveAsync(input.RecipientAppointment, patient, input.Terms.Permission);
            if (actor is null || actor.AccountId != user.UserId || actor.StaffId != user.StaffId || recipient is null)
                return (null, Results.StatusCode(403));

            var state = previous ?? ClinicalPatientState.Empty();
            var row = state.Assignments.GetValueOrDefault(assignmentId);
            if (row is null && step != AssignmentStep.Sponsor) return (null, Results.NotFound());
            row ??= new(patientId, patient.HospitalPatientId, patient.DicomPatientId, input.Terms, input.RecipientAppointment,
                new(), OrganizationScope: patient.OrganizationScope);
            if (row.Revoked is not null || !row.Matches(patient, true) || row.RecipientAppointment != input.RecipientAppointment ||
                row.State.Revision != input.ExpectedRevision || row.Terms != input.Terms)
                return (null, Results.Conflict());

            var now = clock.GetUtcNow();
            if (!ValidCareTerms(row.Terms, recipient, now) || !actor.IsCurrentFor(patient.Scope, now) ||
                input.Terms.StartsAt < actor.ValidFrom || input.Terms.EndsAt > actor.ValidUntil)
                return (null, Results.StatusCode(403));

            var upstreamEnd = await authority.DecisionsValidUntilAsync(row, patient);
            if (upstreamEnd <= now) return (null, Results.StatusCode(403));

            if (!TryAdvanceState(step.Value, input.ExpectedRevision, row.State, actor, recipient, now, input.CareNeed,
                null, null, out var nextState))
                return (null, Results.StatusCode(403));

            state.Assignments[assignmentId] = row with { State = nextState };
            state.Audit.Add(new(user.StaffId, recipient.StaffId, "care-assignment-" + operation, now, actor.AppointmentId));
            return (state, Results.Ok(new { assignmentId, nextState.Revision }));
        }, cancellationToken);
    }

    private static async Task<IResult> AdvanceHandoverAsync(string patientId, Guid handoverId, string operation,
        CareHandoverRequest input, HttpContext context, AssignmentAuthority authority, ClinicalAccess access,
        IWorkflowStore workflow, IConfiguration configuration, TimeProvider clock, CancellationToken cancellationToken)
    {
        var step = ParseStep(operation);
        if (!authority.Enabled || !authority.Scoped || step is null || access.FindById(patientId) is not { } patient)
            return Results.NotFound();
        if (handoverId == Guid.Empty || input.OutgoingAssignmentId == Guid.Empty || input.IncomingTerms is null ||
            input.IncomingTerms.PatientScope != patient.Scope ||
            !AssignmentAuthority.CarePermissions.Contains(input.IncomingTerms.Permission, StringComparer.Ordinal) ||
            input.OutgoingEndsAt.Offset != TimeSpan.Zero || input.OutgoingEndsAt == DateTimeOffset.MaxValue ||
            input.CareNeed?.Length > 1000 || (step != AssignmentStep.Sponsor && input.CareNeed is not null) ||
            input.OverlapReason?.Length > 500)
            return Results.BadRequest();

        int maxOverlapMinutes = Math.Clamp(configuration.GetValue("ScopedAuthority:MaxHandoverOverlapMinutes", 60), 1, 240);
        var overlap = input.OutgoingEndsAt - input.IncomingTerms.StartsAt;
        if (overlap > TimeSpan.FromMinutes(maxOverlapMinutes))
            return Results.BadRequest(new ApiResult(false, "Thời gian chồng lấn bàn giao vượt quá giới hạn cho phép."));

        return await workflow.ChangeLockedAsync<ClinicalPatientState, IResult>(ClinicalAccess.StateKey(patient.Scope), async previous =>
        {
            var user = await ApiHost.FindCurrentUserAsync(context);
            if (user is null) return (null, ApiHost.InvalidSession());
            if (access.FindById(patientId) != patient) return (null, Results.NotFound());
            if (overlap > TimeSpan.Zero && (!input.OverlapApproved || string.IsNullOrWhiteSpace(input.OverlapReason)))
                return (null, Results.StatusCode(403));

            var actor = await authority.ResolveAsync(input.ActorAppointment, patient, input.IncomingTerms.Permission);
            var recipient = await authority.ResolveAsync(input.IncomingRecipientAppointment, patient, input.IncomingTerms.Permission);
            if (actor is null || actor.AccountId != user.UserId || actor.StaffId != user.StaffId || recipient is null)
                return (null, Results.StatusCode(403));

            var state = previous ?? ClinicalPatientState.Empty();
            if (!state.Assignments.TryGetValue(input.OutgoingAssignmentId, out var outgoing) ||
                outgoing.Revoked is not null || outgoing.State.Revision != 3 || !outgoing.Matches(patient, true) ||
                outgoing.Terms.Permission != input.IncomingTerms.Permission ||
                input.OutgoingEndsAt <= outgoing.Terms.StartsAt || input.OutgoingEndsAt > outgoing.Terms.EndsAt ||
                (outgoing.Terms.AccountId == input.IncomingTerms.AccountId && outgoing.Terms.StaffId == input.IncomingTerms.StaffId))
                return (null, Results.Conflict());

            var row = state.Assignments.Values.FirstOrDefault(a => a.HandoverId == handoverId);
            if (row is not null) return (null, Results.Conflict());

            var handover = state.Handovers.GetValueOrDefault(handoverId);
            if (handover is null && step != AssignmentStep.Sponsor) return (null, Results.NotFound());
            handover ??= new(handoverId, patientId, input.OutgoingAssignmentId, input.IncomingTerms, input.OutgoingEndsAt,
                input.IncomingRecipientAppointment, input.OverlapReason?.Trim(), input.OverlapApproved, new(), patient.OrganizationScope);

            if (handover.OutgoingAssignmentId != input.OutgoingAssignmentId || handover.IncomingTerms != input.IncomingTerms ||
                handover.OutgoingEndsAt != input.OutgoingEndsAt ||
                handover.IncomingRecipientAppointment != input.IncomingRecipientAppointment ||
                handover.OverlapApproved != input.OverlapApproved ||
                handover.OrganizationScope != patient.OrganizationScope ||
                handover.State.Revision != input.ExpectedRevision)
                return (null, Results.Conflict());

            var now = clock.GetUtcNow();
            if (!ValidCareTerms(handover.IncomingTerms, recipient, now) || !actor.IsCurrentFor(patient.Scope, now) ||
                handover.IncomingTerms.StartsAt < actor.ValidFrom || handover.IncomingTerms.EndsAt > actor.ValidUntil)
                return (null, Results.StatusCode(403));

            var upstreamEnd = await authority.DecisionsValidUntilAsync(handover.IncomingTerms, handover.State, patient);
            if (upstreamEnd <= now) return (null, Results.StatusCode(403));

            if (!TryAdvanceState(step.Value, input.ExpectedRevision, handover.State, actor, recipient, now, input.CareNeed,
                outgoing.Terms.AccountId, outgoing.Terms.StaffId, out var nextState))
                return (null, Results.StatusCode(403));

            var updatedHandover = handover with { State = nextState };
            state.Handovers[handoverId] = updatedHandover;
            if (step == AssignmentStep.Activate)
            {
                if (state.Assignments.ContainsKey(handoverId)) return (null, Results.Conflict());
                state.Assignments[handover.OutgoingAssignmentId] = outgoing with
                {
                    HandoverEndsAt = handover.OutgoingEndsAt,
                    HandoverId = handoverId
                };
                state.Assignments[handoverId] = new StoredImagingAssignment(
                    patientId, patient.HospitalPatientId, patient.DicomPatientId, handover.IncomingTerms,
                    handover.IncomingRecipientAppointment, nextState, OrganizationScope: patient.OrganizationScope, HandoverId: handoverId);
            }
            state.Audit.Add(new(user.StaffId, recipient.StaffId, "handover-" + operation, now, actor.AppointmentId));
            return (state, Results.Ok(new { handoverId, nextState.Revision, outgoingEndsAt = handover.OutgoingEndsAt }));
        }, cancellationToken);
    }

    private static async Task<IResult> RecordBedTransferAsync(string patientId, BedTransferRequest input, HttpContext context,
        ScopedAuthority authority, AssignmentAuthority assignmentAuthority, ClinicalAccess access,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!assignmentAuthority.Enabled || !authority.Enabled || access.FindById(patientId) is not { } patient)
            return Results.NotFound();
        if (!CsiRules.IsName(input.RoomNumber) || input.Reason?.Length > 500)
            return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || patient.OrganizationScope is not { } scope || !actor.Covers(scope))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        await workflow.ChangeLockedAsync<ClinicalPatientState, bool>(ClinicalAccess.StateKey(patient.Scope), previous =>
        {
            var state = (previous ?? ClinicalPatientState.Empty()) with { CurrentRoom = input.RoomNumber };
            state.Audit.Add(new(actor.StaffId, input.RoomNumber!, "bed-transfer", now, actor.Id));
            return Task.FromResult<(ClinicalPatientState?, bool)>((state, true));
        }, cancellationToken);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "CareAssignment", "bed-transfer", actor.AccountId, actor.StaffId, actor.Id,
            patient.PatientId, scope, "Recorded",
            JsonSerializer.Serialize(new { room = input.RoomNumber }, JsonSerializerOptions.Web), now), cancellationToken);
        return Results.Ok(new { patientId = patient.PatientId, currentRoom = input.RoomNumber });
    }

    private static async Task<IResult> AdvanceCareTeamAsync(string teamId, Guid batchId, string operation,
        CareTeamAssignmentRequest input, HttpContext context, IConfiguration configuration, ScopedAuthority authority,
        AssignmentAuthority assignmentAuthority, ClinicalAccess access, IWorkflowStore workflow,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var step = ParseStep(operation);
        if (!assignmentAuthority.Enabled || !authority.Enabled || step is null || !CsiRules.IsName(teamId))
            return Results.NotFound();
        var user = await ApiHost.FindCurrentUserAsync(context);
        if (user is null) return ApiHost.InvalidSession();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actorGrant = await authority.ResolveAsync(input.ActorAppointment, ledger);
        if (actorGrant is null || actorGrant.AccountId != user.UserId || actorGrant.StaffId != user.StaffId ||
            (context.Request.Headers.TryGetValue(ScopedAuthority.Header, out var headerValues) &&
             (headerValues.Count != 1 || !Guid.TryParse(headerValues[0], out var headerId) || headerId != input.ActorAppointment)))
            return Results.StatusCode(403);

        var patientIds = configuration.GetSection($"Clinical:CareTeams:{teamId}:PatientIds")
            .GetChildren().Select(c => c.Value).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (patientIds.Length == 0 || batchId == Guid.Empty || input.RecipientAccountId <= 0 ||
            !HospitalUsers.Services.Validation.IsStaffId(input.RecipientStaffId) ||
            !AssignmentAuthority.CarePermissions.Contains(input.Permission, StringComparer.Ordinal) ||
            input.CareNeed?.Length > 1000 || (step != AssignmentStep.Sponsor && input.CareNeed is not null))
            return Results.BadRequest();

        var patients = new List<ClinicalPatient>();
        foreach (var pid in patientIds)
        {
            if (access.FindById(pid) is not { } patient || patient.OrganizationScope is null)
                return Results.NotFound();
            if (!actorGrant.Covers(patient.OrganizationScope))
                return Results.StatusCode(403);
            patients.Add(patient);
        }

        var assignedIds = new List<Guid>();
        var now = clock.GetUtcNow();
        foreach (var patient in patients)
        {
            Guid assignmentId = DeterministicAssignmentId(batchId, patient.Scope);
            var terms = new ImagingAssignmentTerms(patient.Scope, input.RecipientAccountId, input.RecipientStaffId,
                input.Permission, input.StartsAt, input.EndsAt);
            var itemResult = await workflow.ChangeLockedAsync<ClinicalPatientState, IResult?>(ClinicalAccess.StateKey(patient.Scope), async previous =>
            {
                var actor = await assignmentAuthority.ResolveAsync(input.ActorAppointment, patient, input.Permission);
                var recipient = await assignmentAuthority.ResolveAsync(input.RecipientAppointment, patient, input.Permission);
                if (actor is null || actor.AccountId != user.UserId || actor.StaffId != user.StaffId || recipient is null)
                    return (null, Results.StatusCode(403));
                var state = previous ?? ClinicalPatientState.Empty();
                var row = state.Assignments.GetValueOrDefault(assignmentId);
                if (row is null && step != AssignmentStep.Sponsor) return (null, Results.NotFound());
                row ??= new(patient.PatientId, patient.HospitalPatientId, patient.DicomPatientId, terms,
                    input.RecipientAppointment, new(), OrganizationScope: patient.OrganizationScope);
                if (row.Revoked is not null || !row.Matches(patient, true) || row.RecipientAppointment != input.RecipientAppointment ||
                    row.State.Revision != input.ExpectedRevision || row.Terms != terms)
                    return (null, Results.Conflict());
                if (!ValidCareTerms(row.Terms, recipient, now) || !actor.IsCurrentFor(patient.Scope, now) ||
                    terms.StartsAt < actor.ValidFrom || terms.EndsAt > actor.ValidUntil)
                    return (null, Results.StatusCode(403));
                var upstreamEnd = await assignmentAuthority.DecisionsValidUntilAsync(row, patient);
                if (upstreamEnd <= now) return (null, Results.StatusCode(403));
                if (!TryAdvanceState(step.Value, input.ExpectedRevision, row.State, actor, recipient, now, input.CareNeed,
                    null, null, out var nextState))
                    return (null, Results.StatusCode(403));
                state.Assignments[assignmentId] = row with { State = nextState };
                state.Audit.Add(new(user.StaffId, recipient.StaffId, "care-team-" + operation, now, actor.AppointmentId));
                return (state, null);
            }, cancellationToken);
            if (itemResult is not null) return itemResult;
            assignedIds.Add(assignmentId);
        }

        return Results.Ok(new { teamId, batchId, patientIds, assignmentIds = assignedIds, revision = input.ExpectedRevision + 1 });
    }

    private static Guid DeterministicAssignmentId(Guid batchId, Guid patientScope)
    {
        Span<byte> input = stackalloc byte[32];
        batchId.TryWriteBytes(input[..16]);
        patientScope.TryWriteBytes(input[16..]);
        return new Guid(SHA256.HashData(input).AsSpan(0, 16));
    }
}

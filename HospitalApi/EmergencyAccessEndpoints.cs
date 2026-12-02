// Tuyen truy cap khan cap chi doc fail-closed (/api/clinical/emergency-access/* & /api/admin/oversight/emergency-alerts/*):
// - Danh cho bac si (Patient) hoac dieu duong (Room) co quyen EmergencyRead trong dung pham vi don vi;
// - Thoi han toi da 30 phut, cam gia han (/extend tra 403), ghi nhan so lan lap va han ra soat 24 gio;
// - PrivacyOfficer / PrivacyAlternate / ClinicalLeader ra soat doc lap (khong tu ra soat);
// - Neu khong ghi duoc AuthorityAudit truoc khi cap du lieu, chan ngay voi 503 (downtimeRequired=true).
using System.Text.Json;
using System.Text.Json.Serialization;
using HospitalUsers.Models;

namespace HospitalApi;

/// <summary>Yeu cau bat quyen doc khan cap cho mot benh nhan hoac mot phong, toi da 30 phut kem ly do.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record EmergencyAccessRequest(Guid? AppointmentId, string? TargetType, string? TargetId,
    string? Reason, int DurationMinutes);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record EmergencyReviewRequest(string? Outcome, string? Notes);

internal sealed record EmergencyReview(Guid ReviewerAppointmentId, int ReviewerAccountId, string ReviewerStaffId,
    DateTimeOffset ReviewedAt, string Outcome, string? Notes);

internal sealed record EmergencyGrant(Guid Id, int AccountId, string StaffId, Guid AppointmentId,
    string TargetType, string TargetId, string Scope, string Reason, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
    DateTimeOffset ReviewDueAt, int RepeatIndex, int TargetRepeatIndex, string EscalationTarget,
    AuthorityDecision? Revocation = null, EmergencyReview? Review = null);

internal sealed record EmergencyLedger(Dictionary<Guid, EmergencyGrant> Grants);

internal static class EmergencyAccessEndpoints
{
    internal const string StateKey = "authority/emergency/v1";
    internal const string DowntimeMessage =
        "Không thể xác minh hoặc ghi nhật ký kiểm toán. Truy cập khẩn cấp bị từ chối; chuyển sang quy trình dự phòng (downtime procedure).";

    public static void MapClinical(RouteGroupBuilder clinical)
    {
        var group = clinical.MapGroup("/emergency-access");
        group.MapPost("", RequestAsync);
        group.MapPost("/{id:guid}/extend", ExtendBlockedAsync);
        group.MapPost("/{id:guid}/revoke", RevokeAsync);
    }

    public static void MapAdmin(RouteGroupBuilder admin)
    {
        var group = admin.MapGroup("/oversight/emergency-alerts");
        group.MapGet("", ListAlertsAsync);
        group.MapPost("/{id:guid}/review", ReviewAsync);
    }

    private static IResult DowntimeDenied() =>
        Results.Json(new { success = false, message = DowntimeMessage, downtimeRequired = true }, statusCode: 503);

    private static IResult ExtendBlockedAsync(Guid id) =>
        Results.Json(new ApiResult(false, "Quyền khẩn cấp không thể gia hạn; phải gửi yêu cầu mới kèm lý do mới."), statusCode: 403);

    private static async Task<IResult> RequestAsync(EmergencyAccessRequest input, HttpContext context, ScopedAuthority authority,
        IConfiguration configuration, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!authority.Enabled) return Results.NotFound();
        if (input.TargetType is not ("Patient" or "Room") || string.IsNullOrWhiteSpace(input.TargetId) ||
            string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500 ||
            input.DurationMinutes is < 1 or > 30)
            return Results.BadRequest();

        if (context.Items["AuthenticatedUser"] is not User user || user.ApprovalStatus != "APPROVED" || user.IsAdmin)
            return Results.StatusCode(403);

        Guid? headerAppointment = null;
        if (context.Request.Headers.TryGetValue(ScopedAuthority.Header, out var headerValues))
        {
            if (headerValues.Count != 1 || !Guid.TryParse(headerValues[0], out var parsedHeader))
                return Results.StatusCode(403);
            headerAppointment = parsedHeader;
        }
        Guid? selectedId = input.AppointmentId ?? headerAppointment;
        if (selectedId is not { } appointmentId || (headerAppointment is { } hId && hId != appointmentId))
            return Results.StatusCode(403);

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ResolveAsync(appointmentId, ledger);
        if (actor is null || actor.AccountId != user.UserId || actor.StaffId != user.StaffId ||
            !actor.Has(AuthorityPower.EmergencyRead))
            return Results.StatusCode(403);

        string canonicalTarget;
        string targetScope;
        if (input.TargetType == "Patient")
        {
            var access = context.RequestServices.GetService<ClinicalAccess>();
            if (!actor.IsClinical || user.ApprovedRole != "Doctor" || access is null)
                return Results.StatusCode(403);
            var patient = access.FindById(input.TargetId) ?? access.FindByHospitalId(input.TargetId);
            if (patient is null || patient.OrganizationScope is not { } pScope || !actor.Covers(pScope))
                return Results.StatusCode(403);
            canonicalTarget = patient.PatientId;
            targetScope = pScope;
        }
        else
        {
            if (!actor.IsNursing || user.ApprovedRole != "Nurse" ||
                NursingShiftEndpoints.RoomScope(configuration, input.TargetId) is not { } roomScope ||
                !actor.Covers(roomScope))
                return Results.StatusCode(403);
            canonicalTarget = input.TargetId;
            targetScope = roomScope;
        }

        var existing = await workflow.ReadAsync<EmergencyLedger>(StateKey, cancellationToken);
        int repeatIndex = (existing?.Grants.Values.Count(g => g.StaffId == user.StaffId) ?? 0) + 1;
        int targetRepeatIndex = (existing?.Grants.Values.Count(g => g.StaffId == user.StaffId &&
            g.TargetType == input.TargetType && g.TargetId == canonicalTarget) ?? 0) + 1;

        var now = clock.GetUtcNow();
        var grantId = Guid.NewGuid();
        var endsAt = now.AddMinutes(input.DurationMinutes);
        var reviewDueAt = now.AddHours(24);
        var grant = new EmergencyGrant(grantId, user.UserId, user.StaffId, actor.Id,
            input.TargetType, canonicalTarget, targetScope, input.Reason.Trim(),
            now, endsAt, reviewDueAt, repeatIndex, targetRepeatIndex, "PrivacyAlternate / ClinicalOversightLead");

        try
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "EmergencyAccess", "emergency-activate", user.UserId, user.StaffId, actor.Id,
                $"{input.TargetType}:{canonicalTarget}", targetScope, "Allowed",
                JsonSerializer.Serialize(new
                {
                    grantId,
                    reason = grant.Reason,
                    durationMinutes = input.DurationMinutes,
                    repeatIndex,
                    targetRepeatIndex,
                    reviewDueAt
                }, JsonSerializerOptions.Web), now), cancellationToken);
        }
        catch
        {
            return DowntimeDenied();
        }

        return await workflow.ChangeLockedAsync<EmergencyLedger, IResult>(StateKey, previous =>
        {
            var store = previous ?? new([]);
            store.Grants[grant.Id] = grant;
            return Task.FromResult<(EmergencyLedger?, IResult)>((store, Results.Created($"/api/clinical/emergency-access/{grant.Id}", new
            {
                grant.Id,
                grant.TargetType,
                grant.TargetId,
                grant.StartsAt,
                grant.EndsAt,
                grant.ReviewDueAt,
                grant.RepeatIndex,
                grant.TargetRepeatIndex,
                alertIssued = true
            })));
        }, cancellationToken);
    }

    private static async Task<IResult> RevokeAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!authority.Enabled) return Results.NotFound();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null) return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        var result = await workflow.ChangeLockedAsync<EmergencyLedger, (IResult Reply, EmergencyGrant? Grant)>(StateKey, previous =>
        {
            if (previous is null || !previous.Grants.TryGetValue(id, out var grant))
                return Task.FromResult<(EmergencyLedger?, (IResult, EmergencyGrant?))>((null, (Results.NotFound(), null)));
            bool allowed = actor.SamePerson(grant.AccountId, grant.StaffId) ||
                actor.Has(AuthorityPower.ReviewEmergency) ||
                (actor.Role is AuthorityRole.ClinicalLeader or AuthorityRole.DirectorOfNursing && actor.Covers(grant.Scope));
            if (!allowed)
                return Task.FromResult<(EmergencyLedger?, (IResult, EmergencyGrant?))>((null, (Results.StatusCode(403), null)));
            if (grant.Revocation is not null)
                return Task.FromResult<(EmergencyLedger?, (IResult, EmergencyGrant?))>((null, (Results.Conflict(), null)));
            var updated = grant with { Revocation = AuthorityDecision.From(actor, now) };
            previous.Grants[id] = updated;
            return Task.FromResult<(EmergencyLedger?, (IResult, EmergencyGrant?))>((previous,
                (Results.Ok(new { id, revokedAt = now }), updated)));
        }, cancellationToken);

        if (result.Grant is { } revoked)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "EmergencyAccess", "emergency-revoke", actor.AccountId, actor.StaffId, actor.Id,
                $"{revoked.TargetType}:{revoked.TargetId}", revoked.Scope, "Recorded",
                JsonSerializer.Serialize(new { grantId = id }, JsonSerializerOptions.Web), now), cancellationToken);
        }
        return result.Reply;
    }

    private static async Task<IResult> ListAlertsAsync(HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ReviewEmergency)) return Results.StatusCode(403);

        var store = await workflow.ReadAsync<EmergencyLedger>(StateKey, cancellationToken);
        var now = clock.GetUtcNow();
        var grants = store?.Grants.Values.OrderBy(g => g.StartsAt).ToArray() ?? [];
        var alerts = grants
            .Where(g => actor.Covers(g.Scope))
            .Select(g =>
            {
                bool overdue = g.Review is null && now > g.ReviewDueAt;
                return new
                {
                    g.Id,
                    g.StaffId,
                    g.AppointmentId,
                    g.TargetType,
                    g.TargetId,
                    g.Scope,
                    g.Reason,
                    g.StartsAt,
                    g.EndsAt,
                    g.ReviewDueAt,
                    g.RepeatIndex,
                    g.TargetRepeatIndex,
                    revoked = g.Revocation is not null,
                    reviewed = g.Review is not null,
                    g.Review,
                    overdue,
                    escalatedTo = overdue ? g.EscalationTarget : null
                };
            }).ToArray();
        return Results.Ok(new { alerts });
    }

    private static async Task<IResult> ReviewAsync(Guid id, EmergencyReviewRequest input, HttpContext context,
        ScopedAuthority authority, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Outcome) || input.Outcome.Length > 100 || input.Notes?.Length > 500)
            return Results.BadRequest();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ReviewEmergency)) return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        var review = new EmergencyReview(actor.Id, actor.AccountId, actor.StaffId, now, input.Outcome.Trim(), input.Notes?.Trim());
        var result = await workflow.ChangeLockedAsync<EmergencyLedger, (IResult Reply, EmergencyGrant? Grant)>(StateKey, previous =>
        {
            if (previous is null || !previous.Grants.TryGetValue(id, out var grant))
                return Task.FromResult<(EmergencyLedger?, (IResult, EmergencyGrant?))>((null, (Results.NotFound(), null)));
            if (!actor.Covers(grant.Scope) || actor.SamePerson(grant.AccountId, grant.StaffId))
                return Task.FromResult<(EmergencyLedger?, (IResult, EmergencyGrant?))>((null, (Results.StatusCode(403), null)));
            if (grant.Review is not null)
                return Task.FromResult<(EmergencyLedger?, (IResult, EmergencyGrant?))>((null, (Results.Conflict(), null)));
            var updated = grant with { Review = review };
            previous.Grants[id] = updated;
            return Task.FromResult<(EmergencyLedger?, (IResult, EmergencyGrant?))>((previous,
                (Results.Ok(new { id, review }), updated)));
        }, cancellationToken);

        if (result.Grant is { } reviewed)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "EmergencyAccess", "emergency-review", actor.AccountId, actor.StaffId, actor.Id,
                $"{reviewed.TargetType}:{reviewed.TargetId}", reviewed.Scope, "Recorded",
                JsonSerializer.Serialize(new { grantId = id, outcome = review.Outcome }, JsonSerializerOptions.Web), now), cancellationToken);
        }
        return result.Reply;
    }

    /// <summary>Tìm quyền đọc khẩn cấp đang hiệu lực cho một bệnh nhân sau khi xác minh lại danh tính và bổ nhiệm.</summary>
    public static async Task<EmergencyGrant?> ActivePatientEmergencyAsync(ScopedAuthority authority, IWorkflowStore workflow,
        TimeProvider clock, User user, ClinicalPatient patient, CancellationToken cancellationToken,
        EmergencyLedger? snapshot = null, bool readFromStore = true)
    {
        if (!authority.Enabled || user.IsAdmin || user.ApprovalStatus != "APPROVED" || user.ApprovedRole != "Doctor" ||
            patient.OrganizationScope is null || await authority.IsPendingVerificationAsync(user.StaffId, cancellationToken))
            return null;
        var store = readFromStore ? await workflow.ReadAsync<EmergencyLedger>(StateKey, cancellationToken) : snapshot;
        if (store is null) return null;
        var ledger = await authority.ReadAsync(cancellationToken);
        var now = clock.GetUtcNow();
        foreach (var grant in store.Grants.Values)
        {
            if (grant.Revocation is not null || grant.TargetType != "Patient" || grant.TargetId != patient.PatientId ||
                grant.AccountId != user.UserId || grant.StaffId != user.StaffId ||
                now < grant.StartsAt || now >= grant.EndsAt)
                continue;
            var appointment = await authority.ResolveAsync(grant.AppointmentId, ledger);
            if (appointment is not null && appointment.IsClinical && appointment.Has(AuthorityPower.EmergencyRead) &&
                appointment.Covers(patient.OrganizationScope))
                return grant;
        }
        return null;
    }

    /// <summary>Tìm quyền đọc khẩn cấp CSI đang hiệu lực cho một phòng sau khi xác minh lại bổ nhiệm.</summary>
    public static async Task<EmergencyGrant?> ActiveRoomEmergencyAsync(ScopedAuthority authority, IWorkflowStore workflow,
        IConfiguration configuration, TimeProvider clock, User user, string room, CancellationToken cancellationToken)
    {
        if (!authority.Enabled || user.IsAdmin || user.ApprovalStatus != "APPROVED" || user.ApprovedRole != "Nurse" ||
            await authority.IsPendingVerificationAsync(user.StaffId, cancellationToken) ||
            NursingShiftEndpoints.RoomScope(configuration, room) is not { } wardScope)
            return null;
        var store = await workflow.ReadAsync<EmergencyLedger>(StateKey, cancellationToken);
        if (store is null) return null;
        var ledger = await authority.ReadAsync(cancellationToken);
        var now = clock.GetUtcNow();
        foreach (var grant in store.Grants.Values)
        {
            if (grant.Revocation is not null || grant.TargetType != "Room" || grant.TargetId != room ||
                grant.AccountId != user.UserId || grant.StaffId != user.StaffId ||
                now < grant.StartsAt || now >= grant.EndsAt)
                continue;
            var appointment = await authority.ResolveAsync(grant.AppointmentId, ledger);
            if (appointment is not null && appointment.IsNursing && appointment.Has(AuthorityPower.EmergencyRead) &&
                appointment.Covers(wardScope))
                return grant;
        }
        return null;
    }

    public static async Task<bool> TryRecordEmergencyReadAsync(IWorkflowStore workflow, TimeProvider clock,
        EmergencyGrant grant, User user, string action, string targetRef, CancellationToken cancellationToken)
    {
        try
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "EmergencyAccess", action, user.UserId, user.StaffId, grant.AppointmentId,
                targetRef, grant.Scope, "Allowed",
                JsonSerializer.Serialize(new { grantId = grant.Id, reason = grant.Reason }, JsonSerializerOptions.Web),
                clock.GetUtcNow()), cancellationToken);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

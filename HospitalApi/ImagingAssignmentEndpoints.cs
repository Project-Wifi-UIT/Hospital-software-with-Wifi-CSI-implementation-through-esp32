using System.Text.Json.Serialization;

namespace HospitalApi;

/// <summary>Người gọi xác nhận toàn bộ điều kiện đã xem cho cùng một đề nghị.</summary>
/// <param name="Terms">Điều kiện cần so khớp với tuyến và nguồn máy chủ.</param>
/// <param name="ExpectedRevision">Phiên bản trước khi chuyển bước.</param>
/// <param name="ActorAppointment">Bổ nhiệm phải thuộc tài khoản đang đăng nhập.</param>
/// <param name="RecipientAppointment">Bổ nhiệm của bác sĩ nhận quyền.</param>
/// <param name="CareNeed">Lý do chăm sóc tại bước bảo trợ.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record AssignmentRequest(ImagingAssignmentTerms Terms, [property: JsonRequired] int ExpectedRevision,
    Guid ActorAppointment, Guid RecipientAppointment, string? CareNeed);

internal static class ImagingAssignmentEndpoints
{
    public static void Map(RouteGroupBuilder clinical) =>
        clinical.MapPost("/patients/{patientId}/imaging-assignments/{assignmentId:guid}/{operation}", AdvanceAsync);

    private static async Task<IResult> AdvanceAsync(string patientId, Guid assignmentId, string operation,
        AssignmentRequest input, HttpContext context, AssignmentAuthority authority, ClinicalAccess access,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        AssignmentStep? step = operation switch { "sponsor" => AssignmentStep.Sponsor, "approve" => AssignmentStep.Approve,
            "activate" => AssignmentStep.Activate, _ => null };
        if (!authority.Enabled || step is null || access.FindById(patientId) is not { } patient) return Results.NotFound();
        if (assignmentId == Guid.Empty || input.Terms is null || input.Terms.PatientScope != patient.Scope ||
            input.CareNeed?.Length > 1000 || step != AssignmentStep.Sponsor && input.CareNeed is not null) return Results.BadRequest();
        return await workflow.ChangeLockedAsync<ClinicalPatientState, IResult>(ClinicalAccess.StateKey(patient.Scope), async previous =>
        {
            var user = await ApiHost.FindCurrentUserAsync(context);
            if (user is null) return (null, ApiHost.InvalidSession());
            if (access.FindById(patientId) != patient) return (null, Results.NotFound());
            var actor = await authority.ResolveAsync(input.ActorAppointment, patient);
            var recipient = await authority.ResolveAsync(input.RecipientAppointment, patient);
            if (actor is null || actor.AccountId != user.UserId || actor.StaffId != user.StaffId || recipient is null)
                return (null, Results.StatusCode(403));
            var state = previous ?? ClinicalPatientState.Empty();
            var row = state.Assignments.GetValueOrDefault(assignmentId);
            if (row is null && step != AssignmentStep.Sponsor) return (null, Results.NotFound());
            row ??= new(patientId, patient.HospitalPatientId, patient.DicomPatientId, input.Terms, input.RecipientAppointment, new(),
                OrganizationScope: authority.Scoped ? patient.OrganizationScope : null);
            if (row.Revoked is not null || !row.Matches(patient, authority.Scoped) || row.RecipientAppointment != input.RecipientAppointment ||
                row.State.Revision != input.ExpectedRevision || row.Terms != input.Terms) return (null, Results.Conflict());
            if (authority.Scoped && (input.Terms.StartsAt < actor.ValidFrom || input.Terms.EndsAt > actor.ValidUntil ||
                step == AssignmentStep.Activate && (actor.AccountId == recipient.AccountId || actor.StaffId == recipient.StaffId ||
                    actor.AccountId == row.State.Approval?.AccountId || actor.StaffId == row.State.Approval?.StaffId ||
                    actor.AccountId == row.State.Sponsorship?.AccountId || actor.StaffId == row.State.Sponsorship?.StaffId)))
                return (null, Results.StatusCode(403));
            var upstreamEnd = await authority.DecisionsValidUntilAsync(row, patient);
            var now = clock.GetUtcNow();
            if (upstreamEnd <= now) return (null, Results.StatusCode(403));
            var model = new ClinicalAssignment(row.Terms, row.State);
            if (!model.TryAdvance(step.Value, input.Terms, input.ExpectedRevision, actor, recipient, now, input.CareNeed))
                return (null, Results.StatusCode(403));
            // Cùng một lần ghi chứa quyết định kích hoạt và phân công mà bộ kiểm tra quyền sử dụng.
            state.Assignments[assignmentId] = row with { State = model.State };
            state.Audit.Add(new(user.StaffId, recipient.StaffId, "assignment-" + operation, clock.GetUtcNow(),
                authority.Scoped ? actor.AppointmentId : null));
            return (state, Results.Ok(new { assignmentId, model.State.Revision }));
        }, cancellationToken);
    }
}

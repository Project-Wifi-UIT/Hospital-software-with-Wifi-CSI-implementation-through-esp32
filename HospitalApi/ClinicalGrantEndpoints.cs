using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalApi;

internal static class ClinicalGrantEndpoints
{
    public static void Map(RouteGroupBuilder admin)
    {
        var group = admin.MapGroup("/clinical/patients/{patientId}/grants/{staffId}");
        group.MapGet("", GetAsync);
        group.MapPut("", SetAsync);
        group.MapPost("/revoke", RevokeAsync);
        admin.MapGet("/clinical/key-plan/{staffId}", KeyPlanAsync);
    }

    private static async Task<IResult> GetAsync(string patientId, string staffId, HttpContext context, ClinicalAccess access,
        AssignmentAuthority authority, ScopedAuthority scoped, IUserRepository users, CancellationToken cancellationToken)
    {
        if (scoped.Enabled && !await ScopedAuthorityEndpoints.HasManageAccountsAsync(context, scoped))
            return Results.StatusCode(403);
        if (access.FindById(patientId) is not { } patient || !Validation.IsStaffId(staffId)) return Results.NotFound();
        if (scoped.Enabled && (patient.OrganizationScope is not { } scope ||
            await ScopedAuthorityEndpoints.ClinicalAdminAsync(context, scoped, users, staffId, scope) is null))
            return Results.StatusCode(403);
        var state = await access.StateAsync(patient.Scope, cancellationToken);
        return Results.Ok(await ViewAsync(state, patient, staffId, authority, users, access));
    }

    private static async Task<IResult> SetAsync(string patientId, string staffId, ClinicalGrantUpdate input, HttpContext context,
        IUserRepository users, ClinicalAccess access, AssignmentAuthority authority, ScopedAuthority scoped,
        IWorkflowStore store, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (scoped.Enabled && !await ScopedAuthorityEndpoints.HasManageAccountsAsync(context, scoped))
            return Results.StatusCode(403);
        if (authority.Enabled) return Results.StatusCode(403);
        if (access.FindById(patientId) is not { } patient || !Validation.IsStaffId(staffId)) return Results.NotFound();
        var target = await users.FindAsync(staffId);
        if (target is not { IsAdmin: false, ApprovedRole: "Doctor", ApprovalStatus: "APPROVED" } || target.StaffId != staffId)
            return Results.NotFound();
        if (input.Grant is not { ExpiresAt: { } expires } || expires <= clock.GetUtcNow())
            return Results.BadRequest(new ApiResult(false, "Phân công cần có thời hạn trong tương lai."));

        var result = await store.ChangeAsync<ClinicalPatientState, ClinicalGrantView?>(ClinicalAccess.StateKey(patient.Scope), existing =>
        {
            var state = existing ?? ClinicalPatientState.Empty();
            if (Revision(state, staffId) != input.ExpectedRevision) return (null, null);
            state.Grants[staffId] = input.Grant;
            state.Audit.Add(new(Actor(context), staffId, "set-grant", clock.GetUtcNow()));
            return (state, View(access, patient, state, staffId));
        }, cancellationToken);
        return result is null ? Results.Conflict(new ApiResult(false, "Quyền đã thay đổi. Hãy tải lại trước khi lưu.")) : Results.Ok(result);
    }

    private static async Task<IResult> RevokeAsync(string patientId, string staffId, ClinicalRevocation input, HttpContext context,
        ClinicalAccess access, AssignmentAuthority authority, ScopedAuthority scoped, IUserRepository users, IWorkflowStore store,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (scoped.Enabled && !await ScopedAuthorityEndpoints.HasManageAccountsAsync(context, scoped))
            return Results.StatusCode(403);
        if (access.FindById(patientId) is not { } patient || !Validation.IsStaffId(staffId)) return Results.NotFound();
        AuthorityGrant? actor = null;
        if (scoped.Enabled && (patient.OrganizationScope is not { } scope ||
            (actor = await ScopedAuthorityEndpoints.ClinicalAdminAsync(context, scoped, users, staffId, scope)) is null))
            return Results.StatusCode(403);
        var category = input.Permission switch { "Read" => "observation", "ReadImaging" => "imaging", _ => null };
        if (input.Permission is not ("Read" or "ReadImaging" or "Write" or "LinkImaging" or "Update" or "ReadHistory") ||
            (input.Rotate && category is null)) return Results.BadRequest(new ApiResult(false, "Quyền cần thu hồi không hợp lệ."));

        var result = await store.ChangeAsync<ClinicalPatientState, ClinicalPatientState>(ClinicalAccess.StateKey(patient.Scope), existing =>
        {
            var state = existing ?? ClinicalPatientState.Empty();
            var grant = access.Grant(patient, state, staffId);
            string action = "revoke-" + input.Permission;
            string rotationAction = "revoke-and-rotate-" + input.Permission;
            // Hủy cả đề nghị đang chờ hoặc chưa tới ngày hiệu lực, kể cả khi bổ nhiệm vừa bị rút.
            var revokeAssignments = (authority.Scoped || input.Permission == "ReadImaging")
                ? state.Assignments.Where(pair => pair.Value.Terms.StaffId == staffId &&
                    pair.Value.Terms.Permission == input.Permission && pair.Value.Revoked is null).ToArray()
                : [];
            foreach (var (id, row) in revokeAssignments)
            {
                var user = (User)context.Items["AuthenticatedUser"]!;
                state.Assignments[id] = row with { Revoked = new(user.UserId, user.StaffId, clock.GetUtcNow(), actor?.Id),
                    State = row.State with { Revision = checked(row.State.Revision + 1) } };
            }
            if (revokeAssignments.Length == 0 && !grant.Allows(input.Permission))
            {
                var recent = state.Audit.FindLast(entry => entry.Target == staffId &&
                    (entry.Action == action || entry.Action == rotationAction || entry.Action == "set-grant"));
                if (!input.Rotate || recent is null || recent.Action == rotationAction)
                    return (null, state);
            }

            state.Grants[staffId] = input.Permission switch
            {
                "Read" => grant with { Read = false }, "ReadImaging" => grant with { ReadImaging = false },
                "Write" => grant with { Write = false }, "LinkImaging" => grant with { LinkImaging = false },
                "Update" => grant with { Update = false }, _ => grant with { ReadHistory = false }
            };
            if (input.Rotate)
                state.Policies[category!] = new(checked(state.Policy(category!).Version + 1), true);
            state.Audit.Add(new(Actor(context), staffId, input.Rotate ? rotationAction : action, clock.GetUtcNow(), actor?.Id));
            return (state, state);
        }, cancellationToken);
        return Results.Ok(await ViewAsync(result, patient, staffId, authority, users, access));
    }

    private static async Task<ClinicalGrantView> ViewAsync(ClinicalPatientState? state, ClinicalPatient patient, string staffId,
        AssignmentAuthority authority, IUserRepository users, ClinicalAccess access)
    {
        if (!authority.Enabled) return View(access, patient, state, staffId);
        var doctor = await users.FindAsync(staffId);
        var grant = doctor?.StaffId == staffId ? await authority.EffectiveGrantAsync(patient, state, doctor) : new(null);
        return View(grant, patient, state, staffId);
    }

    private static ClinicalGrantView View(ClinicalAccess access, ClinicalPatient patient, ClinicalPatientState? state, string staffId) =>
        View(access.Grant(patient, state, staffId), patient, state, staffId);

    private static ClinicalGrantView View(ClinicalGrant grant, ClinicalPatient patient, ClinicalPatientState? state, string staffId) => new(
        grant, patient.Scope, state?.Policy("observation") ?? new(0, false),
        state?.Policy("imaging") ?? new(0, false), Revision(state, staffId));

    private static int Revision(ClinicalPatientState? state, string staffId) => state?.Audit.Count(entry => entry.Target == staffId) ?? 0;

    private static async Task<IResult> KeyPlanAsync(string staffId, HttpContext context, ScopedAuthority scoped, IUserRepository users, ClinicalAccess access,
        CancellationToken cancellationToken)
    {
        if (scoped.Enabled && !await ScopedAuthorityEndpoints.HasManageAccountsAsync(context, scoped))
            return Results.StatusCode(403);
        if (!Validation.IsStaffId(staffId) || await users.FindAsync(staffId) is not
            { IsAdmin: false, ApprovalStatus: "APPROVED", ApprovedRole: "Doctor" } doctor || doctor.StaffId != staffId)
            return Results.NotFound();
        AuthorityGrant? actor = null;
        if (scoped.Enabled && (actor = await ScopedAuthorityEndpoints.ClinicalAdminAsync(context, scoped, users, staffId, null)) is null)
            return Results.StatusCode(403);
        var attributes = new List<string>();
        foreach (var patient in access.Patients())
        {
            if (actor is not null && (patient.OrganizationScope is not { } scope || !actor.Covers(scope))) continue;
            var state = await access.StateAsync(patient.Scope, cancellationToken);
            if (await access.AllowsAsync(doctor, patient, state, "Read"))
                attributes.Add(FormattableString.Invariant($"observation:{patient.Scope:N}:{state?.Policy("observation").Version ?? 0}"));
            if (await access.AllowsAsync(doctor, patient, state, "ReadImaging"))
                attributes.Add(FormattableString.Invariant($"imaging:{patient.Scope:N}:{state?.Policy("imaging").Version ?? 0}"));
        }
        return Results.Ok(new ClinicalKeyPlan(staffId, attributes.ToArray()));
    }

    private static string Actor(HttpContext context) => ((User)context.Items["AuthenticatedUser"]!).StaffId;
}

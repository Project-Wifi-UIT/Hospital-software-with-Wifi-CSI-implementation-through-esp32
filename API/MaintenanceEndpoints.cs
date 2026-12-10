// Tuyen bao tri ha tang co phe duyet va chan lo du lieu (/api/admin/maintenance/*):
// - ItManager tao/thu hoi cua so bao tri co thoi han cho tai khoan dinh danh rieng (khong tu giao cho minh);
// - Tach biet tuyet doi tai khoan Host (ServerAdministrator/MaintainHost) va Database (DatabaseAdministrator/MaintainDatabase);
// - Chan doan mac dinh chi tra metadata/che du lieu; truy cap du lieu dinh danh can phe duyet rieng tu PrivacyOfficer/PrivacyAlternate.
using System.Text.Json;
using System.Text.Json.Serialization;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalApi;

/// <summary>Yeu cau tao cua so bao tri Host hoac Database gan voi tai khoan va khoa dinh danh rieng.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record MaintenanceWindowRequest(string? TargetType, string? AssigneeStaffId, string? NamedCredentialId,
    string? Scope, string? Purpose, string? DataMode, DateTimeOffset ValidFrom, DateTimeOffset ValidUntil);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ExecuteMaintenanceRequest(string? NamedCredentialId, string? Operation);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record DataExposureApprovalRequest(string? DataScope, string? Purpose, DateTimeOffset ValidUntil);

internal sealed record DataExposureApproval(Guid Id, Guid ApproverAppointmentId, int ApproverAccountId,
    string ApproverStaffId, string DataScope, string Purpose, DateTimeOffset ValidUntil, DateTimeOffset ApprovedAt);

internal sealed record MaintenanceWindow(Guid Id, string TargetType, string AssigneeStaffId, int AssigneeAccountId,
    string NamedCredentialId, string Scope, string Purpose, string DataMode, DateTimeOffset ValidFrom, DateTimeOffset ValidUntil,
    AuthorityDecision ApprovedBy, AuthorityDecision? Revocation = null, DataExposureApproval? DataExposure = null);

internal sealed record MaintenanceLedger(Dictionary<Guid, MaintenanceWindow> Windows);

internal static class MaintenanceEndpoints
{
    internal const string StateKey = "maintenance/windows/v1";

    public static void Map(RouteGroupBuilder admin)
    {
        var group = admin.MapGroup("/maintenance");
        group.MapPost("/windows", CreateWindowAsync);
        group.MapGet("/windows", ListWindowsAsync);
        group.MapPost("/windows/{id:guid}/revoke", RevokeWindowAsync);
        group.MapPost("/windows/{id:guid}/execute", ExecuteWindowAsync);
        group.MapGet("/diagnostics", GetDiagnosticsAsync);
        group.MapPost("/windows/{id:guid}/data-exposure-approval", ApproveDataExposureAsync);
        group.MapGet("/windows/{id:guid}/identifiable-data", ReadIdentifiableDataAsync);
    }

    private static async Task<IResult> CreateWindowAsync(MaintenanceWindowRequest input, HttpContext context,
        ScopedAuthority authority, IUserRepository users, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (input.TargetType is not ("Host" or "Database") ||
            input.AssigneeStaffId is not { } assigneeStaff || !Validation.IsStaffId(assigneeStaff) ||
            string.IsNullOrWhiteSpace(input.NamedCredentialId) || input.NamedCredentialId.Length > 100 ||
            string.IsNullOrWhiteSpace(input.Purpose) || input.Purpose.Length > 500 ||
            input.DataMode is not ("MetadataOnly" or "SyntheticOrMasked") ||
            (input.Scope != "*" && !ScopedAuthority.ValidScope(input.Scope)) ||
            input.ValidFrom.Offset != TimeSpan.Zero || input.ValidUntil.Offset != TimeSpan.Zero ||
            input.ValidFrom >= input.ValidUntil || input.ValidUntil == DateTimeOffset.MaxValue)
            return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.ItManager || !actor.Has(AuthorityPower.AuthorizeMaintenance) ||
            !actor.Covers(input.Scope!))
            return Results.StatusCode(403);

        var assignee = await users.FindAsync(assigneeStaff);
        if (assignee is not { ApprovalStatus: "APPROVED" } || actor.SamePerson(assignee.UserId, assignee.StaffId))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        if (input.ValidUntil <= now) return Results.StatusCode(403);

        var id = Guid.NewGuid();
        var window = new MaintenanceWindow(id, input.TargetType, assignee.StaffId, assignee.UserId,
            input.NamedCredentialId.Trim(), input.Scope!, input.Purpose.Trim(), input.DataMode,
            input.ValidFrom, input.ValidUntil, AuthorityDecision.From(actor, now));

        await workflow.ChangeLockedAsync<MaintenanceLedger, bool>(StateKey, previous =>
        {
            var store = previous ?? new([]);
            store.Windows[id] = window;
            return Task.FromResult<(MaintenanceLedger?, bool)>((store, true));
        }, cancellationToken);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "Maintenance", "maintenance-approve", actor.AccountId, actor.StaffId, actor.Id,
            $"{input.TargetType}:{window.NamedCredentialId}", window.Scope, "Allowed",
            JsonSerializer.Serialize(new { windowId = id, assignee = assignee.StaffId, input.DataMode }, JsonSerializerOptions.Web), now),
            cancellationToken);
        return Results.Created($"/api/admin/maintenance/windows/{id}", new { id, window.TargetType, window.NamedCredentialId });
    }

    private static async Task<IResult> ListWindowsAsync(HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !(actor.Role is AuthorityRole.ItManager or AuthorityRole.ServerAdministrator
            or AuthorityRole.DatabaseAdministrator or AuthorityRole.PrivacyOfficer or AuthorityRole.PrivacyAlternate))
            return Results.StatusCode(403);

        var store = await workflow.ReadAsync<MaintenanceLedger>(StateKey, cancellationToken);
        return Results.Ok(new { windows = store?.Windows.Values.ToArray() ?? [] });
    }

    private static async Task<IResult> RevokeWindowAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !(actor.Has(AuthorityPower.AuthorizeMaintenance) || actor.Role == AuthorityRole.Owner))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        var result = await workflow.ChangeLockedAsync<MaintenanceLedger, (IResult Reply, MaintenanceWindow? Window)>(StateKey, previous =>
        {
            if (previous is null || !previous.Windows.TryGetValue(id, out var window))
                return Task.FromResult<(MaintenanceLedger?, (IResult, MaintenanceWindow?))>((null, (Results.NotFound(), null)));
            if (!actor.Covers(window.Scope))
                return Task.FromResult<(MaintenanceLedger?, (IResult, MaintenanceWindow?))>((null, (Results.StatusCode(403), null)));
            if (window.Revocation is not null)
                return Task.FromResult<(MaintenanceLedger?, (IResult, MaintenanceWindow?))>((null, (Results.Conflict(), null)));
            var updated = window with { Revocation = AuthorityDecision.From(actor, now) };
            previous.Windows[id] = updated;
            return Task.FromResult<(MaintenanceLedger?, (IResult, MaintenanceWindow?))>((previous, (Results.Ok(new { id, revokedAt = now }), updated)));
        }, cancellationToken);

        if (result.Window is { } revoked)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "Maintenance", "maintenance-revoke", actor.AccountId, actor.StaffId, actor.Id,
                $"{revoked.TargetType}:{revoked.NamedCredentialId}", revoked.Scope, "Recorded",
                JsonSerializer.Serialize(new { windowId = id }, JsonSerializerOptions.Web), now), cancellationToken);
        }
        return result.Reply;
    }

    private static async Task<IResult> ExecuteWindowAsync(Guid id, ExecuteMaintenanceRequest input, HttpContext context,
        ScopedAuthority authority, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.NamedCredentialId) || string.IsNullOrWhiteSpace(input.Operation) || input.Operation.Length > 200)
            return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null) return Results.StatusCode(403);

        var store = await workflow.ReadAsync<MaintenanceLedger>(StateKey, cancellationToken);
        if (store is null || !store.Windows.TryGetValue(id, out var window)) return Results.NotFound();

        var now = clock.GetUtcNow();
        bool roleMatches = window.TargetType == "Host"
            ? actor.Role == AuthorityRole.ServerAdministrator && actor.Has(AuthorityPower.MaintainHost)
            : actor.Role == AuthorityRole.DatabaseAdministrator && actor.Has(AuthorityPower.MaintainDatabase);
        if (!roleMatches || !actor.Covers(window.Scope) ||
            !actor.SamePerson(window.AssigneeAccountId, window.AssigneeStaffId) ||
            window.NamedCredentialId != input.NamedCredentialId.Trim() ||
            window.Revocation is not null || now < window.ValidFrom || now >= window.ValidUntil)
            return Results.StatusCode(403);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "Maintenance", "maintenance-execute", actor.AccountId, actor.StaffId, actor.Id,
            $"{window.TargetType}:{window.NamedCredentialId}", window.Scope, "Allowed",
            JsonSerializer.Serialize(new { windowId = id, operation = input.Operation.Trim(), window.DataMode }, JsonSerializerOptions.Web), now),
            cancellationToken);

        return Results.Ok(new
        {
            windowId = id,
            window.TargetType,
            window.NamedCredentialId,
            window.DataMode,
            executedOperation = input.Operation.Trim(),
            executedBy = actor.StaffId,
            diagnosticsMode = "synthetic-or-metadata-only"
        });
    }

    private static async Task<IResult> GetDiagnosticsAsync(HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !(actor.Has(AuthorityPower.AuthorizeMaintenance) ||
            actor.Has(AuthorityPower.MaintainHost) || actor.Has(AuthorityPower.MaintainDatabase)))
            return Results.StatusCode(403);

        var windows = await workflow.ReadAsync<MaintenanceLedger>(StateKey, cancellationToken);
        return Results.Ok(new
        {
            checkedAtUtc = clock.GetUtcNow(),
            serviceStatus = "healthy",
            activeWindowCount = windows?.Windows.Values.Count(w => w.Revocation is null && w.ValidUntil > clock.GetUtcNow()) ?? 0,
            piiExposed = false,
            syntheticMarker = "MASKED-DIAGNOSTICS"
        });
    }

    private static async Task<IResult> ApproveDataExposureAsync(Guid id, DataExposureApprovalRequest input, HttpContext context,
        ScopedAuthority authority, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.DataScope) || input.DataScope.Length > 100 ||
            string.IsNullOrWhiteSpace(input.Purpose) || input.Purpose.Length > 500 ||
            input.ValidUntil.Offset != TimeSpan.Zero || input.ValidUntil == DateTimeOffset.MaxValue)
            return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.AuthorizeInvestigation) ||
            actor.Role is not (AuthorityRole.PrivacyOfficer or AuthorityRole.PrivacyAlternate))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        var approvalId = Guid.NewGuid();
        var result = await workflow.ChangeLockedAsync<MaintenanceLedger, (IResult Reply, MaintenanceWindow? Window)>(StateKey, previous =>
        {
            if (previous is null || !previous.Windows.TryGetValue(id, out var window))
                return Task.FromResult<(MaintenanceLedger?, (IResult, MaintenanceWindow?))>((null, (Results.NotFound(), null)));
            if (window.Revocation is not null || now >= window.ValidUntil ||
                input.ValidUntil <= now || input.ValidUntil > window.ValidUntil ||
                actor.SamePerson(window.ApprovedBy.AccountId, window.ApprovedBy.StaffId) ||
                actor.SamePerson(window.AssigneeAccountId, window.AssigneeStaffId))
                return Task.FromResult<(MaintenanceLedger?, (IResult, MaintenanceWindow?))>((null, (Results.StatusCode(403), null)));

            var updated = window with
            {
                DataExposure = new(approvalId, actor.Id, actor.AccountId, actor.StaffId,
                    input.DataScope.Trim(), input.Purpose.Trim(), input.ValidUntil, now)
            };
            previous.Windows[id] = updated;
            return Task.FromResult<(MaintenanceLedger?, (IResult, MaintenanceWindow?))>((previous,
                (Results.Ok(new { approvalId, windowId = id, validUntil = input.ValidUntil }), updated)));
        }, cancellationToken);

        if (result.Window is { } approved)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "Maintenance", "maintenance-data-exposure-approve", actor.AccountId, actor.StaffId, actor.Id,
                $"{approved.TargetType}:{approved.NamedCredentialId}", approved.Scope, "Allowed",
                JsonSerializer.Serialize(new { windowId = id, approvalId, dataScope = input.DataScope.Trim() }, JsonSerializerOptions.Web), now),
                cancellationToken);
        }
        return result.Reply;
    }

    private static async Task<IResult> ReadIdentifiableDataAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null) return Results.StatusCode(403);

        var store = await workflow.ReadAsync<MaintenanceLedger>(StateKey, cancellationToken);
        if (store is null || !store.Windows.TryGetValue(id, out var window)) return Results.NotFound();

        var now = clock.GetUtcNow();
        bool roleMatches = window.TargetType == "Host"
            ? actor.Role == AuthorityRole.ServerAdministrator && actor.Has(AuthorityPower.MaintainHost)
            : actor.Role == AuthorityRole.DatabaseAdministrator && actor.Has(AuthorityPower.MaintainDatabase);
        if (!roleMatches || !actor.Covers(window.Scope) ||
            !actor.SamePerson(window.AssigneeAccountId, window.AssigneeStaffId) ||
            window.Revocation is not null || now < window.ValidFrom || now >= window.ValidUntil ||
            window.DataExposure is not { } exposure || now >= exposure.ValidUntil)
            return Results.StatusCode(403);

        try
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "Maintenance", "maintenance-identifiable-read", actor.AccountId, actor.StaffId, actor.Id,
                $"{window.TargetType}:{window.NamedCredentialId}", exposure.DataScope, "Allowed",
                JsonSerializer.Serialize(new { windowId = id, exposureApprovalId = exposure.Id }, JsonSerializerOptions.Web), now),
                cancellationToken);
        }
        catch
        {
            return Results.StatusCode(503);
        }

        return Results.Ok(new
        {
            windowId = id,
            exposureApprovalId = exposure.Id,
            exposure.DataScope,
            accessedBy = actor.StaffId,
            namedCredential = window.NamedCredentialId,
            records = new[] { new { reference = exposure.DataScope, status = "approved-identifiable-diagnostic-payload" } }
        });
    }
}

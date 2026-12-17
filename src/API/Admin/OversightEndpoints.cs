// Tuyen dieu tra vu viec va bao cao tong hop co che nhom nho (/api/admin/oversight/cases/* & /api/admin/reports/*):
// - PrivacyOfficer (hoac PrivacyAlternate khi co xung dot loi ich) mo/dong vu viec co thoi han, pham vi va AccessAuditor doc lap;
// - AccessAuditor doc AuthorityAudit dinh danh theo vu viec; doc ho so lam sang can phe duyet rieng tu ClinicalApprover;
// - QualityAnalyst & ExecutiveViewer xem/xuat bao cao tong hop ap dung che nhom nho + che bu tru (ApplyDisclosure) dong nhat.
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalApi;

/// <summary>Yeu cau mo vu viec dieu tra truy cap co pham vi nhan vien/benh nhan/phong, thoi han va quyen xuat.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record OpenInvestigationRequest(string? Purpose, string? AuditorStaffId, Guid AuditorAppointmentId,
    string[]? ScopeStaffIds, string[]? ScopePatientIds, string[]? ScopeRooms, string[]? ImplicatedStaffIds,
    DateTimeOffset ValidUntil, bool AllowExport);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record InvestigationClinicalApprovalRequest(string[]? PatientIds, DateTimeOffset ValidUntil, string? Reason);

internal sealed record InvestigationClinicalApproval(Guid Id, Guid ApproverAppointmentId, int ApproverAccountId,
    string ApproverStaffId, string[] PatientIds, DateTimeOffset ValidUntil, DateTimeOffset ApprovedAt, string Reason);

internal sealed record InvestigationCase(Guid Id, string Purpose, string OpenedByStaffId, int OpenedByAccountId,
    Guid OpenedByAppointmentId, string AuditorStaffId, int AuditorAccountId, Guid AuditorAppointmentId,
    string[] ScopeStaffIds, string[] ScopePatientIds, string[] ScopeRooms, string[] ImplicatedStaffIds,
    DateTimeOffset ValidFrom, DateTimeOffset ValidUntil, bool AllowExport, bool Closed = false,
    DateTimeOffset? ClosedAt = null, List<InvestigationClinicalApproval>? ClinicalApprovals = null);

internal sealed record InvestigationLedger(Dictionary<Guid, InvestigationCase> Cases);

internal sealed record MetricBucketInput(string Unit, string Category, int Count);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ReportSeedRequest(string? Scope, MetricBucketInput[]? Buckets);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record QualityExportRequest(string? Unit, string? Format);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ExecutiveSummaryDraftRequest(string? Title, MetricBucketInput[]? Buckets);

internal sealed record DisclosedBucket(string Unit, string Category, int? Count, bool Suppressed, string? SuppressionReason = null);

internal sealed record DisclosedReport(int Threshold, int VisibleTotal, bool TotalSuppressed, DisclosedBucket[] Buckets);

internal sealed record ExecutiveSummary(Guid Id, string Title, string AuthorStaffId, Guid AuthorAppointmentId,
    DateTimeOffset CreatedAt, MetricBucketInput[] RawBuckets, AuthorityDecision? Approval = null);

internal sealed record ReportsLedger(Dictionary<string, List<MetricBucketInput>> UnitMetrics,
    Dictionary<Guid, ExecutiveSummary> Summaries)
{
    public static ReportsLedger Empty() => new(new(StringComparer.Ordinal), []);
}

internal static class OversightEndpoints
{
    internal const string CasesKey = "oversight/cases/v1";
    internal const string ReportsKey = "oversight/reports/v1";

    public static void Map(RouteGroupBuilder admin)
    {
        var cases = admin.MapGroup("/oversight/cases");
        cases.MapPost("", OpenCaseAsync);
        cases.MapGet("/{id:guid}", GetCaseAsync);
        cases.MapPost("/{id:guid}/close", CloseCaseAsync);
        cases.MapGet("/{id:guid}/audit", ReadCaseAuditAsync);
        cases.MapPost("/{id:guid}/clinical-approval", ApproveClinicalAsync);
        cases.MapGet("/{id:guid}/clinical/{patientId}", ReadCaseClinicalAsync);
        cases.MapPost("/{id:guid}/export", ExportCaseAsync);

        var reports = admin.MapGroup("/reports");
        reports.MapPost("/metrics", SeedMetricsAsync);
        reports.MapGet("/quality", GetQualityReportAsync);
        reports.MapPost("/quality/export", ExportQualityReportAsync);
        reports.MapPost("/executive/summaries", CreateExecutiveSummaryAsync);
        reports.MapPost("/executive/summaries/{id:guid}/approve", ApproveExecutiveSummaryAsync);
        reports.MapGet("/executive", GetExecutiveReportAsync);
        reports.MapPost("/executive/export", ExportExecutiveReportAsync);
    }

    private static async Task<IResult> OpenCaseAsync(OpenInvestigationRequest input, HttpContext context, ScopedAuthority authority,
        IUserRepository users, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Purpose) || input.Purpose.Length > 500 ||
            input.AuditorStaffId is not { } auditorStaffId || !Validation.IsStaffId(auditorStaffId) ||
            input.AuditorAppointmentId == Guid.Empty || input.ValidUntil.Offset != TimeSpan.Zero ||
            input.ValidUntil == DateTimeOffset.MaxValue)
            return Results.BadRequest();

        var scopeStaff = (input.ScopeStaffIds ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToArray();
        var scopePatients = (input.ScopePatientIds ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToArray();
        var scopeRooms = (input.ScopeRooms ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToArray();
        var implicated = (input.ImplicatedStaffIds ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToArray();
        if (scopeStaff.Length + scopePatients.Length + scopeRooms.Length == 0)
            return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.AuthorizeInvestigation))
            return Results.StatusCode(403);
        if (implicated.Contains(actor.StaffId, StringComparer.Ordinal))
            return Results.StatusCode(403);

        var auditorUser = await users.FindAsync(auditorStaffId);
        var auditorGrant = await authority.ResolveAsync(input.AuditorAppointmentId, ledger);
        if (auditorUser is not { ApprovalStatus: "APPROVED" } || auditorGrant is null ||
            auditorGrant.Role != AuthorityRole.AccessAuditor || !auditorGrant.Has(AuthorityPower.AuditAccess) ||
            auditorGrant.AccountId != auditorUser.UserId || auditorGrant.StaffId != auditorStaffId ||
            actor.SamePerson(auditorGrant.AccountId, auditorGrant.StaffId) ||
            implicated.Contains(auditorStaffId, StringComparer.Ordinal))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        if (input.ValidUntil <= now) return Results.StatusCode(403);

        var caseId = Guid.NewGuid();
        var record = new InvestigationCase(caseId, input.Purpose.Trim(), actor.StaffId, actor.AccountId, actor.Id,
            auditorGrant.StaffId, auditorGrant.AccountId, auditorGrant.Id,
            scopeStaff, scopePatients, scopeRooms, implicated, now, input.ValidUntil, input.AllowExport, false, null, []);

        await workflow.ChangeLockedAsync<InvestigationLedger, bool>(CasesKey, previous =>
        {
            var store = previous ?? new([]);
            store.Cases[caseId] = record;
            return Task.FromResult<(InvestigationLedger?, bool)>((store, true));
        }, cancellationToken);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "Investigation", "case-open", actor.AccountId, actor.StaffId, actor.Id,
            caseId.ToString("N"), "*", "Allowed",
            JsonSerializer.Serialize(new { auditorStaffId, validUntil = input.ValidUntil, implicated }, JsonSerializerOptions.Web), now),
            cancellationToken);
        return Results.Created($"/api/admin/oversight/cases/{caseId}", new { id = caseId, record.ValidUntil });
    }

    private static async Task<IResult> GetCaseAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null) return Results.StatusCode(403);
        var store = await workflow.ReadAsync<InvestigationLedger>(CasesKey, cancellationToken);
        if (store is null || !store.Cases.TryGetValue(id, out var item)) return Results.NotFound();
        if (item.ImplicatedStaffIds.Contains(actor.StaffId, StringComparer.Ordinal))
            return Results.StatusCode(403);
        bool allowed = actor.Has(AuthorityPower.AuthorizeInvestigation) ||
            (actor.Role == AuthorityRole.AccessAuditor && actor.Has(AuthorityPower.AuditAccess) &&
             actor.SamePerson(item.AuditorAccountId, item.AuditorStaffId));
        return allowed ? Results.Ok(item) : Results.StatusCode(403);
    }

    private static async Task<IResult> CloseCaseAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.AuthorizeInvestigation)) return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        var (reply, closed) = await workflow.ChangeLockedAsync<InvestigationLedger, (IResult Reply, bool Closed)>(CasesKey, previous =>
        {
            if (previous is null || !previous.Cases.TryGetValue(id, out var item))
                return Task.FromResult<(InvestigationLedger?, (IResult, bool))>((null, (Results.NotFound(), false)));
            if (item.ImplicatedStaffIds.Contains(actor.StaffId, StringComparer.Ordinal))
                return Task.FromResult<(InvestigationLedger?, (IResult, bool))>((null, (Results.StatusCode(403), false)));
            if (item.Closed)
                return Task.FromResult<(InvestigationLedger?, (IResult, bool))>((null, (Results.Conflict(), false)));
            previous.Cases[id] = item with { Closed = true, ClosedAt = now };
            return Task.FromResult<(InvestigationLedger?, (IResult, bool))>((previous, (Results.Ok(new { id, closedAt = now }), true)));
        }, cancellationToken);

        if (closed)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "Investigation", "case-close", actor.AccountId, actor.StaffId, actor.Id,
                id.ToString("N"), "*", "Recorded", "{}", now), cancellationToken);
        }
        return reply;
    }

    private static async Task<IResult> ReadCaseAuditAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.AccessAuditor || !actor.Has(AuthorityPower.AuditAccess))
            return Results.StatusCode(403);

        var store = await workflow.ReadAsync<InvestigationLedger>(CasesKey, cancellationToken);
        if (store is null || !store.Cases.TryGetValue(id, out var item)) return Results.NotFound();
        var now = clock.GetUtcNow();
        if (item.ImplicatedStaffIds.Contains(actor.StaffId, StringComparer.Ordinal) ||
            !actor.SamePerson(item.AuditorAccountId, item.AuditorStaffId) ||
            actor.Id != item.AuditorAppointmentId ||
            item.Closed || now >= item.ValidUntil)
            return Results.StatusCode(403);

        try
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "Investigation", "case-audit-read", actor.AccountId, actor.StaffId, actor.Id,
                id.ToString("N"), "*", "Allowed", "{}", now), cancellationToken);
        }
        catch
        {
            return Results.StatusCode(503);
        }

        var allEvents = await workflow.ReadAuthorityAuditAsync(cancellationToken);
        var filteredEvents = allEvents.Where(e => MatchesCaseScope(e, item)).ToArray();
        var filteredGrants = (ledger?.Grants.Values ?? Enumerable.Empty<AuthorityGrant>())
            .Where(g => item.ScopeStaffIds.Contains(g.StaffId, StringComparer.Ordinal))
            .Select(g => new { g.Id, g.StaffId, g.Role, g.Scope, g.ValidFrom, g.ValidUntil, g.Issued, g.Approval, g.Activation, g.Revocation })
            .ToArray();

        return Results.Ok(new { caseId = id, purpose = item.Purpose, events = filteredEvents, grants = filteredGrants });
    }

    private static async Task<IResult> ApproveClinicalAsync(Guid id, InvestigationClinicalApprovalRequest input, HttpContext context,
        ScopedAuthority authority, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (input.PatientIds is not { Length: > 0 } patientIds ||
            input.ValidUntil.Offset != TimeSpan.Zero || input.ValidUntil == DateTimeOffset.MaxValue ||
            string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500)
            return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.IsClinical || !(actor.Has(AuthorityPower.ApprovePersonnel) || actor.Has(AuthorityPower.ApproveImaging)))
            return Results.StatusCode(403);

        var access = context.RequestServices.GetService<ClinicalAccess>();
        var now = clock.GetUtcNow();
        var cleanPatients = patientIds.Distinct(StringComparer.Ordinal).ToArray();
        foreach (var pid in cleanPatients)
        {
            var patient = access?.FindById(pid);
            if (patient is null || patient.OrganizationScope is null || !actor.Covers(patient.OrganizationScope))
                return Results.StatusCode(403);
        }

        var approvalId = Guid.NewGuid();
        var (reply, approved) = await workflow.ChangeLockedAsync<InvestigationLedger, (IResult Reply, bool Approved)>(CasesKey, previous =>
        {
            if (previous is null || !previous.Cases.TryGetValue(id, out var item))
                return Task.FromResult<(InvestigationLedger?, (IResult, bool))>((null, (Results.NotFound(), false)));
            if (item.Closed || now >= item.ValidUntil || input.ValidUntil <= now || input.ValidUntil > item.ValidUntil ||
                item.ImplicatedStaffIds.Contains(actor.StaffId, StringComparer.Ordinal) ||
                actor.SamePerson(item.OpenedByAccountId, item.OpenedByStaffId) ||
                actor.SamePerson(item.AuditorAccountId, item.AuditorStaffId) ||
                !cleanPatients.All(pid => item.ScopePatientIds.Contains(pid, StringComparer.Ordinal)))
                return Task.FromResult<(InvestigationLedger?, (IResult, bool))>((null, (Results.StatusCode(403), false)));

            var approvals = new List<InvestigationClinicalApproval>(item.ClinicalApprovals ?? []);
            var record = new InvestigationClinicalApproval(approvalId, actor.Id, actor.AccountId, actor.StaffId,
                cleanPatients, input.ValidUntil, now, input.Reason.Trim());
            approvals.Add(record);
            previous.Cases[id] = item with { ClinicalApprovals = approvals };
            return Task.FromResult<(InvestigationLedger?, (IResult, bool))>((previous,
                (Results.Ok(new { approvalId, validUntil = input.ValidUntil }), true)));
        }, cancellationToken);

        if (approved)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "Investigation", "case-clinical-approval", actor.AccountId, actor.StaffId, actor.Id,
                id.ToString("N"), actor.Scope, "Recorded",
                JsonSerializer.Serialize(new { approvalId, patientIds = cleanPatients }, JsonSerializerOptions.Web), now),
                cancellationToken);
        }
        return reply;
    }

    private static async Task<IResult> ReadCaseClinicalAsync(Guid id, string patientId, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.AccessAuditor || !actor.Has(AuthorityPower.AuditAccess))
            return Results.StatusCode(403);

        var store = await workflow.ReadAsync<InvestigationLedger>(CasesKey, cancellationToken);
        if (store is null || !store.Cases.TryGetValue(id, out var item)) return Results.NotFound();
        var now = clock.GetUtcNow();
        if (item.ImplicatedStaffIds.Contains(actor.StaffId, StringComparer.Ordinal) ||
            !actor.SamePerson(item.AuditorAccountId, item.AuditorStaffId) ||
            actor.Id != item.AuditorAppointmentId ||
            item.Closed || now >= item.ValidUntil ||
            !item.ScopePatientIds.Contains(patientId, StringComparer.Ordinal))
            return Results.StatusCode(403);

        bool hasClinicalApproval = (item.ClinicalApprovals ?? []).Any(a =>
            now < a.ValidUntil && a.PatientIds.Contains(patientId, StringComparer.Ordinal));
        if (!hasClinicalApproval)
            return Results.StatusCode(403);

        var access = context.RequestServices.GetService<ClinicalAccess>();
        var patient = access?.FindById(patientId);
        if (patient is null) return Results.NotFound();

        try
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "Investigation", "case-clinical-read", actor.AccountId, actor.StaffId, actor.Id,
                patient.PatientId, patient.OrganizationScope ?? "*", "Allowed",
                JsonSerializer.Serialize(new { caseId = id }, JsonSerializerOptions.Web), now), cancellationToken);
        }
        catch
        {
            return Results.StatusCode(503);
        }

        var state = await access!.StateAsync(patient.Scope, cancellationToken);
        return Results.Ok(new
        {
            caseId = id,
            patient = new { patient.PatientId, patient.HospitalPatientId, patient.OrganizationScope },
            recordIds = state?.Records.Keys.ToArray() ?? [],
            assignments = state?.Assignments.Values.Select(a => new
            {
                a.Terms.StaffId, a.Terms.Permission, a.Terms.StartsAt, a.Terms.EndsAt, a.Revoked
            }).ToArray() ?? []
        });
    }

    private static async Task<IResult> ExportCaseAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.AccessAuditor || !actor.Has(AuthorityPower.AuditAccess))
            return Results.StatusCode(403);

        var store = await workflow.ReadAsync<InvestigationLedger>(CasesKey, cancellationToken);
        if (store is null || !store.Cases.TryGetValue(id, out var item)) return Results.NotFound();
        var now = clock.GetUtcNow();
        if (item.ImplicatedStaffIds.Contains(actor.StaffId, StringComparer.Ordinal) ||
            !actor.SamePerson(item.AuditorAccountId, item.AuditorStaffId) ||
            actor.Id != item.AuditorAppointmentId ||
            item.Closed || now >= item.ValidUntil || !item.AllowExport)
            return Results.StatusCode(403);

        try
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "Investigation", "case-export", actor.AccountId, actor.StaffId, actor.Id,
                id.ToString("N"), "*", "Allowed", "{}", now), cancellationToken);
        }
        catch
        {
            return Results.StatusCode(503);
        }

        var allEvents = await workflow.ReadAuthorityAuditAsync(cancellationToken);
        var filteredEvents = allEvents.Where(e => MatchesCaseScope(e, item)).ToArray();
        return Results.Ok(new { exportedAt = now, caseId = id, purpose = item.Purpose, events = filteredEvents });
    }

    private static bool MatchesCaseScope(AuthorityAuditEvent entry, InvestigationCase item) =>
        item.ScopeStaffIds.Contains(entry.ActorStaffId, StringComparer.Ordinal) ||
        item.ScopeStaffIds.Any(s => entry.TargetRef.Contains(s, StringComparison.Ordinal)) ||
        item.ScopePatientIds.Any(p => entry.TargetRef.Equals(p, StringComparison.Ordinal) ||
            entry.TargetRef.Equals("Patient:" + p, StringComparison.Ordinal)) ||
        item.ScopeRooms.Any(r => entry.TargetRef.Equals(r, StringComparison.Ordinal) ||
            entry.TargetRef.Equals("Room:" + r, StringComparison.Ordinal));

    // --- Ticket 10: Aggregate disclosure & reports ---

    public static DisclosedReport ApplyDisclosure(IEnumerable<MetricBucketInput> rawBuckets, int threshold)
    {
        int k = Math.Max(2, threshold);
        var grouped = rawBuckets
            .Where(b => b.Count >= 0 && !string.IsNullOrWhiteSpace(b.Unit) && !string.IsNullOrWhiteSpace(b.Category))
            .GroupBy(b => (Unit: b.Unit.Trim(), Category: b.Category.Trim()))
            .Select(g => (g.Key.Unit, g.Key.Category, Count: g.Sum(x => x.Count)))
            .OrderBy(x => x.Unit, StringComparer.Ordinal)
            .ThenBy(x => x.Category, StringComparer.Ordinal)
            .ToArray();

        var smallIndices = new HashSet<int>();
        for (int i = 0; i < grouped.Length; i++)
        {
            if (grouped[i].Count > 0 && grouped[i].Count < k)
                smallIndices.Add(i);
        }

        // Complementary suppression prevents recovering a single small cell from visible totals.
        if (smallIndices.Count == 1)
        {
            int companion = -1;
            int minNonSmall = int.MaxValue;
            for (int i = 0; i < grouped.Length; i++)
            {
                if (!smallIndices.Contains(i) && grouped[i].Count >= k && grouped[i].Count < minNonSmall)
                {
                    minNonSmall = grouped[i].Count;
                    companion = i;
                }
            }
            if (companion >= 0) smallIndices.Add(companion);
        }

        var disclosed = new List<DisclosedBucket>(grouped.Length);
        int visibleTotal = 0;
        for (int i = 0; i < grouped.Length; i++)
        {
            if (smallIndices.Contains(i))
            {
                disclosed.Add(new(grouped[i].Unit, grouped[i].Category, null, true,
                    grouped[i].Count < k ? "small-cell-suppressed" : "complementary-suppressed"));
            }
            else
            {
                visibleTotal += grouped[i].Count;
                disclosed.Add(new(grouped[i].Unit, grouped[i].Category, grouped[i].Count, false));
            }
        }
        return new DisclosedReport(k, visibleTotal, smallIndices.Count > 0, disclosed.ToArray());
    }

    private static int Threshold(IConfiguration configuration) =>
        Math.Max(2, configuration.GetValue("ScopedAuthority:SmallCellThreshold", 5));

    private static async Task<IResult> SeedMetricsAsync(ReportSeedRequest input, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Scope) || (input.Scope != "*" && !ScopedAuthority.ValidScope(input.Scope)) ||
            input.Buckets is null || input.Buckets.Length == 0)
            return Results.BadRequest();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Covers(input.Scope) ||
            !(actor.Role is AuthorityRole.Owner or AuthorityRole.QualityAnalyst or AuthorityRole.ClinicalLeader or AuthorityRole.DirectorOfNursing))
            return Results.StatusCode(403);

        await workflow.ChangeLockedAsync<ReportsLedger, bool>(ReportsKey, previous =>
        {
            var store = previous ?? ReportsLedger.Empty();
            store.UnitMetrics[input.Scope] = [.. input.Buckets];
            return Task.FromResult<(ReportsLedger?, bool)>((store, true));
        }, cancellationToken);
        return Results.Ok(new { scope = input.Scope, bucketCount = input.Buckets.Length });
    }

    private static async Task<IResult> GetQualityReportAsync(string? unit, HttpContext context, ScopedAuthority authority,
        IConfiguration configuration, IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        string targetScope = string.IsNullOrWhiteSpace(unit) ? "*" : unit;
        if (targetScope != "*" && !ScopedAuthority.ValidScope(targetScope)) return Results.BadRequest();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.QualityAnalyst || !actor.Has(AuthorityPower.ViewAggregate) ||
            !actor.Covers(targetScope))
            return Results.StatusCode(403);

        var report = await BuildQualityDisclosedAsync(targetScope, actor, configuration, workflow, cancellationToken);
        return Results.Ok(report);
    }

    private static async Task<IResult> ExportQualityReportAsync(QualityExportRequest input, HttpContext context,
        ScopedAuthority authority, IConfiguration configuration, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        string targetScope = string.IsNullOrWhiteSpace(input.Unit) ? "*" : input.Unit;
        string format = string.IsNullOrWhiteSpace(input.Format) ? "json" : input.Format.ToLowerInvariant();
        if ((targetScope != "*" && !ScopedAuthority.ValidScope(targetScope)) || format is not ("json" or "csv"))
            return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.QualityAnalyst || !actor.Has(AuthorityPower.ViewAggregate) ||
            !actor.Covers(targetScope))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        var report = await BuildQualityDisclosedAsync(targetScope, actor, configuration, workflow, cancellationToken);
        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "ReportExport", "quality-export", actor.AccountId, actor.StaffId, actor.Id,
            targetScope, targetScope, "Allowed",
            JsonSerializer.Serialize(new { format, threshold = report.Threshold }, JsonSerializerOptions.Web), now),
            cancellationToken);

        return format == "csv"
            ? Results.Ok(new { format, csv = ToCsv(report), report })
            : Results.Ok(new { format, report });
    }

    private static async Task<DisclosedReport> BuildQualityDisclosedAsync(string targetScope, AuthorityGrant actor,
        IConfiguration configuration, IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        var store = await workflow.ReadAsync<ReportsLedger>(ReportsKey, cancellationToken) ?? ReportsLedger.Empty();
        var buckets = store.UnitMetrics
            .Where(pair => (targetScope == "*" ? actor.Covers(pair.Key) : pair.Key == targetScope))
            .SelectMany(pair => pair.Value);
        return ApplyDisclosure(buckets, Threshold(configuration));
    }

    private static async Task<IResult> CreateExecutiveSummaryAsync(ExecutiveSummaryDraftRequest input, HttpContext context,
        ScopedAuthority authority, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 200 || input.Buckets is not { Length: > 0 })
            return Results.BadRequest();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !(actor.Has(AuthorityPower.ViewAggregate) || actor.Role == AuthorityRole.Owner))
            return Results.StatusCode(403);

        var id = Guid.NewGuid();
        var now = clock.GetUtcNow();
        var summary = new ExecutiveSummary(id, input.Title.Trim(), actor.StaffId, actor.Id, now, input.Buckets);
        await workflow.ChangeLockedAsync<ReportsLedger, bool>(ReportsKey, previous =>
        {
            var store = previous ?? ReportsLedger.Empty();
            store.Summaries[id] = summary;
            return Task.FromResult<(ReportsLedger?, bool)>((store, true));
        }, cancellationToken);
        return Results.Created($"/api/admin/reports/executive", new { id, approved = false });
    }

    private static async Task<IResult> ApproveExecutiveSummaryAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !(actor.Role is AuthorityRole.Owner or AuthorityRole.Administrator or AuthorityRole.PrivacyOfficer))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        return await workflow.ChangeLockedAsync<ReportsLedger, IResult>(ReportsKey, previous =>
        {
            if (previous is null || !previous.Summaries.TryGetValue(id, out var item))
                return Task.FromResult<(ReportsLedger?, IResult)>((null, Results.NotFound()));
            if (item.AuthorStaffId == actor.StaffId)
                return Task.FromResult<(ReportsLedger?, IResult)>((null, Results.StatusCode(403)));
            if (item.Approval is not null)
                return Task.FromResult<(ReportsLedger?, IResult)>((null, Results.Conflict()));
            previous.Summaries[id] = item with { Approval = AuthorityDecision.From(actor, now) };
            return Task.FromResult<(ReportsLedger?, IResult)>((previous, Results.Ok(new { id, approved = true })));
        }, cancellationToken);
    }

    private static async Task<IResult> GetExecutiveReportAsync(HttpContext context, ScopedAuthority authority,
        IConfiguration configuration, IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.ExecutiveViewer || !actor.Has(AuthorityPower.ViewExecutiveSummary))
            return Results.StatusCode(403);

        var summaries = await BuildExecutiveDisclosedAsync(configuration, workflow, cancellationToken);
        return Results.Ok(new { summaries });
    }

    private static async Task<IResult> ExportExecutiveReportAsync(QualityExportRequest input, HttpContext context,
        ScopedAuthority authority, IConfiguration configuration, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        string format = string.IsNullOrWhiteSpace(input.Format) ? "json" : input.Format.ToLowerInvariant();
        if (format is not ("json" or "csv")) return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || actor.Role != AuthorityRole.ExecutiveViewer || !actor.Has(AuthorityPower.ViewExecutiveSummary))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        var summaries = await BuildExecutiveDisclosedAsync(configuration, workflow, cancellationToken);
        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "ReportExport", "executive-export", actor.AccountId, actor.StaffId, actor.Id,
            "hospital-executive", "*", "Allowed",
            JsonSerializer.Serialize(new { format, summaryCount = summaries.Length }, JsonSerializerOptions.Web), now),
            cancellationToken);

        return format == "csv"
            ? Results.Ok(new { format, csv = string.Join("\n", summaries.Select(s => $"# {s.Title}\n" + ToCsv(s.Report))), summaries })
            : Results.Ok(new { format, summaries });
    }

    private sealed record DisclosedExecutiveView(Guid Id, string Title, DateTimeOffset ApprovedAt, DisclosedReport Report);

    private static async Task<DisclosedExecutiveView[]> BuildExecutiveDisclosedAsync(IConfiguration configuration,
        IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        var store = await workflow.ReadAsync<ReportsLedger>(ReportsKey, cancellationToken) ?? ReportsLedger.Empty();
        int threshold = Threshold(configuration);
        return store.Summaries.Values
            .Where(s => s.Approval is not null)
            .OrderBy(s => s.CreatedAt)
            .Select(s => new DisclosedExecutiveView(s.Id, s.Title, s.Approval!.At, ApplyDisclosure(s.RawBuckets, threshold)))
            .ToArray();
    }

    private static string ToCsv(DisclosedReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Unit,Category,Count,Suppressed");
        foreach (var b in report.Buckets)
            sb.AppendLine($"{b.Unit},{b.Category},{(b.Count?.ToString() ?? "SUPPRESSED")},{b.Suppressed}");
        return sb.ToString();
    }
}

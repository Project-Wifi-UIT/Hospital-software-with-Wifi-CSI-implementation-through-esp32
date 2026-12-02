// Tuyen chuyen doi tai khoan, thiet bi ESP32 va dien tap rollback (/api/admin/transition/*):
// - Danh gia tai khoan cu (giu nguyen danh tinh & MFA trong IAuthenticatorRepository), dua truong hop mo ho vao PendingVerification;
// - Mang sang thiet bi ESP32 gan dung 1 phong da xac minh (giu nguyen khoa SHA-256), chan thiet bi da phong/phong la;
// - Kiem ke va xu ly rui ro hoi sinh quyen da thu hoi tu ca 2 nguon grant cu (ClinicalPatientState.Grants & cau hinh tinh).
using System.Text.Json;
using System.Text.Json.Serialization;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalApi;

/// <summary>Danh sach ma nhan vien bo sung can danh gia chuyen doi cung danh ba ScopedAuthority:People.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record AssessTransitionRequest(string[]? StaffIds = null);

/// <summary>Ly do dua mot tai khoan vao hang cho xac minh chuyen doi (PendingVerification).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record QueueAccountTransitionRequest(string? Reason);

/// <summary>Ho so tai khoan dang cho xac minh, giu nguyen MFA nhung bi chan quyen nghiep vu cho den khi duoc xac minh.</summary>
internal sealed record PendingTransitionAccount(string StaffId, int AccountId, string[] Reasons, bool MfaRetained,
    DateTimeOffset QueuedAt, string QueuedByStaffId);

/// <summary>Thiet bi ESP32 co gan ket phong mo ho (da phong hoac chua anh xa khoa) bi chan chuyen doi tu dong.</summary>
internal sealed record PendingTransitionDevice(string DeviceId, string[] ConfiguredRooms, string Reason,
    DateTimeOffset AssessedAt);

/// <summary>So trang thai chuyen doi luu trong IWorkflowStore (tai khoan cho xac minh, da xac minh va thiet bi bi chan).</summary>
internal sealed record TransitionLedger(Dictionary<string, PendingTransitionAccount> PendingAccounts,
    HashSet<string> VerifiedStaffIds, Dictionary<string, PendingTransitionDevice> PendingDevices)
{
    public static TransitionLedger Empty() =>
        new(new(StringComparer.Ordinal), new(StringComparer.Ordinal), new(StringComparer.Ordinal));
}

/// <summary>Canh bao grant cu con hieu luc co nguy co mo lai quyen da thu hoi khi tat co ScopedAuthority/Phase2.</summary>
internal sealed record TransitionRollbackRisk(string Source, string PatientId, string StaffId,
    string[] Permissions, DateTimeOffset ExpiresAt, bool WouldResurrectRevokedAccess,
    bool RequiresConfigRemoval, bool ShadowedByPersistedGrant);

/// <summary>Dang ky cac tuyen danh gia chuyen doi, hang cho xac minh, carry-forward thiet bi va dien tap rollback.</summary>
internal static class TransitionEndpoints
{
    internal const string StateKey = "transition/state/v1";

    public static void Map(RouteGroupBuilder admin)
    {
        var group = admin.MapGroup("/transition");
        group.MapPost("/assess", AssessAsync);
        group.MapGet("/inventory", InventoryAsync);
        group.MapPost("/accounts/{staffId}/queue", QueueAccountAsync);
        group.MapPost("/accounts/{staffId}/verify", VerifyAccountAsync);
        group.MapPost("/devices/{deviceId}/carry-forward", CarryForwardDeviceAsync);
        group.MapGet("/rollback-audit", RollbackAuditAsync);
        group.MapPost("/rollback-remediate", RollbackRemediateAsync);
    }

    private static async Task<IResult> AssessAsync(AssessTransitionRequest? input, HttpContext context,
        ScopedAuthority authority, IUserRepository users, IAuthenticatorRepository authenticators,
        DeviceApiKeyValidator keys, IConfiguration configuration, IWorkflowStore workflow, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ManageTransition))
            return Results.StatusCode(403);

        var candidateIds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var id in authority.ConfiguredPeopleStaffIds()) candidateIds.Add(id);
        var existingTransition = await workflow.ReadAsync<TransitionLedger>(StateKey, cancellationToken);
        if (existingTransition is not null)
        {
            foreach (var id in existingTransition.PendingAccounts.Keys) candidateIds.Add(id);
            foreach (var id in existingTransition.VerifiedStaffIds) candidateIds.Add(id);
        }
        if (input?.StaffIds is not null)
        {
            foreach (var id in input.StaffIds)
            {
                if (!Validation.IsStaffId(id)) return Results.BadRequest();
                candidateIds.Add(id);
            }
        }

        var now = clock.GetUtcNow();
        var accountAssessments = new List<object>();
        var toQueue = new Dictionary<string, PendingTransitionAccount>(StringComparer.Ordinal);

        foreach (var staffId in candidateIds)
        {
            var user = await users.FindAsync(staffId);
            if (user is null || user.StaffId != staffId)
            {
                accountAssessments.Add(new { staffId, status = "MissingAccount", mfaRetained = false, reasons = new[] { "MissingAccount" } });
                continue;
            }
            var scopes = authority.Scopes(user);
            if (actor.Role != AuthorityRole.Owner && (scopes.Length == 0 || !scopes.All(actor.Covers)))
                continue;

            var auth = await authenticators.Get(user.UserId);
            bool mfaRetained = auth is not null;
            var reasons = new List<string>();
            if (user.IsAdmin && !await authority.HasAnyActiveAppointmentAsync(
                user, ledger, g => g.Role is AuthorityRole.Owner or AuthorityRole.Administrator))
                reasons.Add("LegacyIsAdmin");
            if (!string.IsNullOrWhiteSpace(user.ManagedRoom))
                reasons.Add("LegacyManagedRoom");
            if (scopes.Length == 0)
                reasons.Add("UnverifiedDirectoryScope");
            if (user.ApprovalStatus != "APPROVED" ||
                (user.ApprovedRole is not ("Doctor" or "Nurse") &&
                 !await authority.HasAnyActiveAppointmentAsync(user, ledger, _ => true)))
                reasons.Add("AmbiguousRole");

            bool alreadyVerified = existingTransition?.VerifiedStaffIds.Contains(staffId) == true;
            bool queued = (reasons.Count > 0 && !alreadyVerified) ||
                existingTransition?.PendingAccounts.ContainsKey(staffId) == true;
            if (reasons.Count > 0 && !alreadyVerified)
                toQueue[staffId] = new PendingTransitionAccount(staffId, user.UserId, [.. reasons], mfaRetained, now, actor.StaffId);

            accountAssessments.Add(new
            {
                staffId,
                accountId = user.UserId,
                mfaRetained,
                scopes,
                status = queued ? "PendingVerification" : "Verified",
                reasons = reasons.Count > 0 ? reasons.ToArray()
                    : existingTransition?.PendingAccounts.TryGetValue(staffId, out var existing) == true ? existing.Reasons : []
            });
        }

        var registry = await workflow.ReadAsync<DeviceRegistry>(DeviceLifecycleEndpoints.StateKey, cancellationToken);
        var deviceAssessments = new List<object>();
        var blockedDevices = new Dictionary<string, PendingTransitionDevice>(StringComparer.Ordinal);
        var readyDevices = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (deviceId, rooms) in keys.ConfiguredDevices())
        {
            string? singleScope = rooms.Length == 1 ? NursingShiftEndpoints.RoomScope(configuration, rooms[0]) : null;
            if (actor.Role != AuthorityRole.Owner && (singleScope is null || !actor.Covers(singleScope)))
            {
                if (singleScope is null && actor.Role != AuthorityRole.Owner) continue;
                if (singleScope is not null && !actor.Covers(singleScope)) continue;
            }

            if (registry?.Devices.TryGetValue(deviceId, out var enrolled) == true)
            {
                readyDevices.Add(deviceId);
                deviceAssessments.Add(new
                {
                    deviceId,
                    rooms,
                    organizationScope = enrolled.OrganizationScope,
                    retired = enrolled.Retired,
                    status = "AlreadyEnrolled",
                    reason = (string?)null
                });
                continue;
            }

            if (singleScope is not null)
            {
                readyDevices.Add(deviceId);
                deviceAssessments.Add(new
                {
                    deviceId,
                    rooms,
                    organizationScope = singleScope,
                    status = "ReadyToCarryForward",
                    reason = (string?)null
                });
            }
            else
            {
                string reason = rooms.Length != 1 ? "AmbiguousMultiRoomBinding" : "UnverifiedRoomScope";
                blockedDevices[deviceId] = new PendingTransitionDevice(deviceId, rooms, reason, now);
                deviceAssessments.Add(new
                {
                    deviceId,
                    rooms,
                    organizationScope = (string?)null,
                    status = "BlockedPendingReview",
                    reason
                });
            }
        }

        var updated = await workflow.ChangeLockedAsync<TransitionLedger, TransitionLedger>(StateKey, previous =>
        {
            var store = previous ?? TransitionLedger.Empty();
            foreach (var (staffId, entry) in toQueue)
                store.PendingAccounts[staffId] = entry;
            foreach (var deviceId in readyDevices)
                store.PendingDevices.Remove(deviceId);
            foreach (var (deviceId, entry) in blockedDevices)
                store.PendingDevices[deviceId] = entry;
            return Task.FromResult<(TransitionLedger?, TransitionLedger)>((store, store));
        }, cancellationToken);
        authority.UpdateTransitionSnapshot(updated);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "Transition", "transition-assess", actor.AccountId, actor.StaffId, actor.Id,
            "Inventory", actor.Scope, "Recorded",
            JsonSerializer.Serialize(new
            {
                accountsAssessed = accountAssessments.Count,
                pendingAccountCount = updated.PendingAccounts.Count,
                devicesAssessed = deviceAssessments.Count,
                pendingDeviceCount = updated.PendingDevices.Count
            }, JsonSerializerOptions.Web), now), cancellationToken);

        return Results.Ok(new
        {
            accounts = accountAssessments,
            devices = deviceAssessments,
            pendingAccountCount = updated.PendingAccounts.Count,
            pendingDeviceCount = updated.PendingDevices.Count
        });
    }

    private static async Task<IResult> InventoryAsync(HttpContext context, ScopedAuthority authority,
        IConfiguration configuration, IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ManageTransition))
            return Results.StatusCode(403);

        var store = await workflow.ReadAsync<TransitionLedger>(StateKey, cancellationToken) ?? TransitionLedger.Empty();
        return Results.Ok(new
        {
            pendingAccounts = store.PendingAccounts.Values.OrderBy(a => a.StaffId, StringComparer.Ordinal).ToArray(),
            verifiedStaffIds = store.VerifiedStaffIds.OrderBy(s => s, StringComparer.Ordinal).ToArray(),
            pendingDevices = store.PendingDevices.Values.OrderBy(d => d.DeviceId, StringComparer.Ordinal).ToArray(),
            classroomDirectSqlSeparated = !configuration.GetValue<bool>("Classroom:DirectSqlEnabled"),
            minimumClientVersion = configuration["ScopedAuthority:MinimumClientVersion"],
            allowLegacyKeyOnlyObservation = configuration.GetValue<bool>("ScopedAuthority:AllowLegacyKeyOnlyObservation")
        });
    }

    private static async Task<IResult> QueueAccountAsync(string staffId, QueueAccountTransitionRequest input,
        HttpContext context, ScopedAuthority authority, IUserRepository users, IAuthenticatorRepository authenticators,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!Validation.IsStaffId(staffId) || string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500)
            return Results.BadRequest();

        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ManageTransition))
            return Results.StatusCode(403);

        var target = await users.FindAsync(staffId);
        if (target is null || target.StaffId != staffId) return Results.NotFound();
        var scopes = authority.Scopes(target);
        if (actor.SamePerson(target.UserId, target.StaffId) ||
            (actor.Role != AuthorityRole.Owner && (scopes.Length == 0 || !scopes.All(actor.Covers))))
            return Results.StatusCode(403);

        var auth = await authenticators.Get(target.UserId);
        var now = clock.GetUtcNow();
        var entry = new PendingTransitionAccount(target.StaffId, target.UserId, [input.Reason.Trim()],
            auth is not null, now, actor.StaffId);

        var updated = await workflow.ChangeLockedAsync<TransitionLedger, TransitionLedger>(StateKey, previous =>
        {
            var store = previous ?? TransitionLedger.Empty();
            store.VerifiedStaffIds.Remove(target.StaffId);
            store.PendingAccounts[target.StaffId] = entry;
            return Task.FromResult<(TransitionLedger?, TransitionLedger)>((store, store));
        }, cancellationToken);
        authority.UpdateTransitionSnapshot(updated);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "Transition", "transition-queue-account", actor.AccountId, actor.StaffId, actor.Id,
            target.StaffId, scopes.FirstOrDefault() ?? actor.Scope, "Recorded",
            JsonSerializer.Serialize(new { reason = entry.Reasons[0], mfaRetained = entry.MfaRetained }, JsonSerializerOptions.Web), now),
            cancellationToken);

        return Results.Ok(new { staffId = target.StaffId, status = "PendingVerification", entry.MfaRetained, entry.Reasons });
    }

    private static async Task<IResult> VerifyAccountAsync(string staffId, HttpContext context, ScopedAuthority authority,
        IUserRepository users, IAuthenticatorRepository authenticators, IWorkflowStore workflow, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!Validation.IsStaffId(staffId)) return Results.BadRequest();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ManageTransition))
            return Results.StatusCode(403);

        var target = await users.FindAsync(staffId);
        if (target is null || target.StaffId != staffId) return Results.NotFound();
        var scopes = authority.Scopes(target);
        if (actor.SamePerson(target.UserId, target.StaffId) ||
            (actor.Role != AuthorityRole.Owner && (scopes.Length == 0 || !scopes.All(actor.Covers))))
            return Results.StatusCode(403);
        if (target.ApprovalStatus != "APPROVED" || scopes.Length == 0)
            return Results.Conflict(new ApiResult(false, "Tài khoản chưa đủ điều kiện xác minh đơn vị và trạng thái."));

        var auth = await authenticators.Get(target.UserId);
        var now = clock.GetUtcNow();
        var updated = await workflow.ChangeLockedAsync<TransitionLedger, TransitionLedger>(StateKey, previous =>
        {
            var store = previous ?? TransitionLedger.Empty();
            store.PendingAccounts.Remove(target.StaffId);
            store.VerifiedStaffIds.Add(target.StaffId);
            return Task.FromResult<(TransitionLedger?, TransitionLedger)>((store, store));
        }, cancellationToken);
        authority.UpdateTransitionSnapshot(updated);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "Transition", "transition-verify-account", actor.AccountId, actor.StaffId, actor.Id,
            target.StaffId, scopes[0], "Allowed",
            JsonSerializer.Serialize(new { mfaRetained = auth is not null, scopes }, JsonSerializerOptions.Web), now),
            cancellationToken);

        return Results.Ok(new { staffId = target.StaffId, status = "Verified", mfaRetained = auth is not null, scopes });
    }

    private static async Task<IResult> CarryForwardDeviceAsync(string deviceId, HttpContext context, ScopedAuthority authority,
        DeviceApiKeyValidator keys, IConfiguration configuration, IWorkflowStore workflow, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!CsiRules.IsName(deviceId)) return Results.BadRequest();
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ManageTransition))
            return Results.StatusCode(403);

        if (!keys.TryGetConfiguredDevice(deviceId, out var keyBytes, out var rooms))
            return Results.NotFound();
        if (rooms.Length != 1)
            return Results.Conflict(new ApiResult(false, "Thiết bị gắn nhiều phòng nên bị chặn chuyển đổi; cần đăng ký lại rõ từng phòng."));
        if (NursingShiftEndpoints.RoomScope(configuration, rooms[0]) is not { } wardScope)
            return Results.Conflict(new ApiResult(false, "Phòng cấu hình chưa thuộc đơn vị đã xác minh trong ScopedAuthority:Rooms."));
        if (!actor.Covers(wardScope))
            return Results.StatusCode(403);

        var now = clock.GetUtcNow();
        var record = new ScopedDeviceRecord(deviceId, wardScope, DeviceLifecycleEndpoints.HashKey(keyBytes),
            false, [new(rooms[0], wardScope, now)], []);
        bool inserted = await workflow.ChangeLockedAsync<DeviceRegistry, bool>(DeviceLifecycleEndpoints.StateKey, previous =>
        {
            var registry = previous ?? DeviceRegistry.Empty();
            if (registry.Devices.ContainsKey(deviceId))
                return Task.FromResult<(DeviceRegistry?, bool)>((null, false));
            registry.Devices[deviceId] = record;
            return Task.FromResult<(DeviceRegistry?, bool)>((registry, true));
        }, cancellationToken);
        if (!inserted) return Results.Conflict();

        var updated = await workflow.ChangeLockedAsync<TransitionLedger, TransitionLedger>(StateKey, previous =>
        {
            var store = previous ?? TransitionLedger.Empty();
            store.PendingDevices.Remove(deviceId);
            return Task.FromResult<(TransitionLedger?, TransitionLedger)>((store, store));
        }, cancellationToken);
        authority.UpdateTransitionSnapshot(updated);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "Transition", "transition-device-carry-forward", actor.AccountId, actor.StaffId, actor.Id,
            $"Room:{rooms[0]}", wardScope, "Allowed",
            JsonSerializer.Serialize(new { deviceId, room = rooms[0] }, JsonSerializerOptions.Web), now),
            cancellationToken);

        return Results.Created($"/api/admin/devices/{deviceId}/diagnostics",
            new { deviceId, room = rooms[0], organizationScope = wardScope, carriedForward = true });
    }

    private static async Task<IResult> RollbackAuditAsync(HttpContext context, ScopedAuthority authority,
        IUserRepository users, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ManageTransition))
            return Results.StatusCode(403);

        var access = context.RequestServices.GetService<ClinicalAccess>();
        var assignmentAuthority = context.RequestServices.GetService<AssignmentAuthority>();
        if (access is null || assignmentAuthority is null)
            return Results.Ok(new { safeToRollback = true, totalRisks = 0, persistedRisks = 0, configRisks = 0, risks = Array.Empty<TransitionRollbackRisk>() });

        var risks = await CollectRollbackRisksAsync(actor, access, assignmentAuthority, authority, users, ledger, clock.GetUtcNow(), cancellationToken);
        int persistedCount = risks.Count(r => r.Source == "PersistedWorkflowGrant");
        int configCount = risks.Count(r => r.Source == "StaticConfigGrant");
        return Results.Ok(new
        {
            safeToRollback = risks.Count == 0,
            totalRisks = risks.Count,
            persistedRisks = persistedCount,
            configRisks = configCount,
            risks
        });
    }

    private static async Task<IResult> RollbackRemediateAsync(HttpContext context, ScopedAuthority authority,
        IUserRepository users, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ManageTransition))
            return Results.StatusCode(403);

        var access = context.RequestServices.GetService<ClinicalAccess>();
        var assignmentAuthority = context.RequestServices.GetService<AssignmentAuthority>();
        if (access is null || assignmentAuthority is null)
            return Results.Ok(new { remediatedPersistedCount = 0, remainingConfigRisks = 0, safeToRollback = true, risks = Array.Empty<TransitionRollbackRisk>() });

        var now = clock.GetUtcNow();
        var preRisks = await CollectRollbackRisksAsync(actor, access, assignmentAuthority, authority, users, ledger, now, cancellationToken);
        var toRemoveByPatient = preRisks
            .Where(r => r.Source == "PersistedWorkflowGrant")
            .GroupBy(r => r.PatientId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(r => r.StaffId).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

        int remediatedCount = 0;
        foreach (var patient in access.Patients())
        {
            if (!toRemoveByPatient.TryGetValue(patient.PatientId, out var staffToRemove) || staffToRemove.Count == 0)
                continue;
            remediatedCount += await workflow.ChangeAsync<ClinicalPatientState, int>(ClinicalAccess.StateKey(patient.Scope), existing =>
            {
                if (existing is null) return (null, 0);
                int removed = 0;
                foreach (var staffId in staffToRemove)
                {
                    if (existing.Grants.Remove(staffId))
                    {
                        existing.Audit.Add(new(actor.StaffId, staffId, "transition-rollback-remediate", now, actor.Id));
                        removed++;
                    }
                }
                return removed > 0 ? (existing, removed) : (null, 0);
            }, cancellationToken);
        }

        var remaining = await CollectRollbackRisksAsync(actor, access, assignmentAuthority, authority, users, ledger, now, cancellationToken);
        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "Transition", "transition-rollback-remediate", actor.AccountId, actor.StaffId, actor.Id,
            "RollbackAudit", actor.Scope, "Recorded",
            JsonSerializer.Serialize(new { remediatedPersistedCount = remediatedCount, remainingRisks = remaining.Count }, JsonSerializerOptions.Web), now),
            cancellationToken);

        return Results.Ok(new
        {
            remediatedPersistedCount = remediatedCount,
            remainingConfigRisks = remaining.Count(r => r.Source == "StaticConfigGrant"),
            safeToRollback = remaining.Count == 0,
            risks = remaining
        });
    }

    private static async Task<List<TransitionRollbackRisk>> CollectRollbackRisksAsync(AuthorityGrant actor,
        ClinicalAccess access, AssignmentAuthority assignmentAuthority, ScopedAuthority authority, IUserRepository users,
        AuthorityLedger? ledger, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var risks = new List<TransitionRollbackRisk>();
        foreach (var patient in access.Patients())
        {
            if (patient.OrganizationScope is not { } pScope || !actor.Covers(pScope)) continue;
            var state = await access.StateAsync(patient.Scope, cancellationToken);
            var staffCache = new Dictionary<string, (ClinicalGrant Effective, bool ResurrectsRevoked)>(StringComparer.Ordinal);

            async Task<(ClinicalGrant Effective, bool ResurrectsRevoked)> EvaluateAsync(string staffId)
            {
                if (staffCache.TryGetValue(staffId, out var cached)) return cached;
                var user = await users.FindAsync(staffId);
                bool pending = await authority.IsPendingVerificationAsync(staffId, cancellationToken);
                var effective = user is not null && !pending
                    ? await assignmentAuthority.EffectiveGrantAsync(patient, state, user)
                    : new ClinicalGrant(null);
                bool hadRevokedAssignment = state?.Assignments.Values.Any(a =>
                    a.Terms.StaffId == staffId &&
                    (a.Revoked is not null || (a.HandoverEndsAt is { } h && h <= now) || a.Terms.EndsAt <= now)) == true;
                bool hadGrantRevocationAudit = state?.Audit.Any(e =>
                    e.Target == staffId && e.Action.StartsWith("revoke", StringComparison.Ordinal)) == true;
                bool hadRevokedAuthority = ledger?.Grants.Values.Any(g =>
                    g.StaffId == staffId && (g.Revocation is not null || g.ValidUntil <= now)) == true;
                bool inactiveAccount = user is null || user.ApprovalStatus != "APPROVED" || user.IsAdmin || pending;
                bool resurrects = hadRevokedAssignment || hadGrantRevocationAudit || hadRevokedAuthority || inactiveAccount;
                return staffCache[staffId] = (effective, resurrects);
            }

            if (state is not null)
            {
                foreach (var (staffId, grant) in state.Grants.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    if (grant.ExpiresAt is not { } exp || exp <= now) continue;
                    var (effective, resurrects) = await EvaluateAsync(staffId);
                    var exceeding = ExceedingPermissions(grant, effective);
                    if (exceeding.Length > 0)
                    {
                        risks.Add(new("PersistedWorkflowGrant", patient.PatientId, staffId, exceeding, exp,
                            resurrects, RequiresConfigRemoval: false, ShadowedByPersistedGrant: false));
                    }
                }
            }

            foreach (var (staffId, grant) in access.ConfiguredGrants(patient).OrderBy(pair => pair.StaffId, StringComparer.Ordinal))
            {
                if (grant.ExpiresAt is not { } exp || exp <= now) continue;
                var (effective, resurrects) = await EvaluateAsync(staffId);
                var exceeding = ExceedingPermissions(grant, effective);
                if (exceeding.Length > 0)
                {
                    bool shadowed = state?.Grants.ContainsKey(staffId) == true;
                    risks.Add(new("StaticConfigGrant", patient.PatientId, staffId, exceeding, exp,
                        resurrects, RequiresConfigRemoval: true, ShadowedByPersistedGrant: shadowed));
                }
            }
        }
        return risks;
    }

    private static string[] ExceedingPermissions(ClinicalGrant legacy, ClinicalGrant effective) =>
        AssignmentAuthority.CarePermissions.Concat(["LinkImaging"]).Distinct(StringComparer.Ordinal)
            .Where(p => legacy.Allows(p) && !effective.Allows(p))
            .ToArray();
}

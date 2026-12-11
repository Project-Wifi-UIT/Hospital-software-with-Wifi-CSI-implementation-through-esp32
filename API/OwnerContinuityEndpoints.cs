// Tuyen ke nhiem va khoi phuc quyen Owner (/api/admin/authority/owner/*):
// - Bootstrap Owner dau tien co bang chung (Evidence);
// - Chuyen giao co ke hoach do TransferVerifier doc lap xac minh (VerifyOwnerTransfer);
// - Khoi phuc khan cap 2 nguoi do hai RecoveryAuthority doc lap dong thuan (RecoverOwner);
// - Thu hoi nguyen tu phien dac quyen cua Owner cu (TokenVersion++ + SecurityAuditLogs) va ghi AuthorityAudit.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalApi;

/// <summary>Yeu cau khoi tao Owner ban dau khi he thong chua cau hinh Owner goc.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record OwnerBootstrapRequest(string? TargetStaffId, DateTimeOffset ValidUntil, string? Evidence);

/// <summary>De xuat chuyen giao quyen Owner co ke hoach can TransferVerifier doc lap xac minh.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record OwnerTransferRequest(string? TargetStaffId, DateTimeOffset ValidUntil, string? Reason);

/// <summary>De xuat khoi phuc Owner khan cap can hai RecoveryAuthority doc lap phe duyet.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record OwnerRecoveryRequest(string? TargetStaffId, DateTimeOffset ValidUntil, string? Reason);

/// <summary>Dang ky cac tuyen quan ly vong doi Owner duoi nhom /api/admin/authority/owner.</summary>
internal static class OwnerContinuityEndpoints
{
    private static IResult Forbidden() => Results.StatusCode(403);

    public static void Map(RouteGroupBuilder authorityGroup)
    {
        var owner = authorityGroup.MapGroup("/owner");
        owner.MapGet("", StatusAsync);
        owner.MapPost("/bootstrap", BootstrapAsync);
        owner.MapPost("/transfers", ProposeTransferAsync);
        owner.MapPost("/transfers/{id:guid}/verify", VerifyTransferAsync);
        owner.MapPost("/recoveries", ProposeRecoveryAsync);
        owner.MapPost("/recoveries/{id:guid}/approve", ApproveRecoveryAsync);
    }

    private static async Task<IResult> StatusAsync(HttpContext context, ScopedAuthority authority, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !(actor.Role is AuthorityRole.Owner or AuthorityRole.TransferVerifier
            or AuthorityRole.RecoveryAuthority or AuthorityRole.Administrator or AuthorityRole.PrivacyOfficer
            or AuthorityRole.PrivacyAlternate or AuthorityRole.AccessAuditor))
            return Forbidden();
        var active = await authority.ActiveOwnerAsync(ledger);
        return Results.Ok(new
        {
            activeOwner = active is null ? null : new { active.Id, active.StaffId, active.ValidFrom, active.ValidUntil, active.ContinuityId },
            bootstrap = ledger?.OwnerBootstrap,
            transfers = ledger?.OwnerTransfers ?? [],
            recoveries = ledger?.OwnerRecoveries ?? []
        });
    }

    /// <summary>Thiết lập Owner đầu tiên khi hệ thống chưa có Owner hoạt động và khóa bootstrap khớp cấu hình.</summary>
    private static async Task<IResult> BootstrapAsync(OwnerBootstrapRequest input, HttpContext context, ScopedAuthority authority,
        IConfiguration configuration, IUserRepository users, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (input.TargetStaffId is not { } targetStaffId || !Validation.IsStaffId(targetStaffId) ||
            input.ValidUntil.Offset != TimeSpan.Zero || input.ValidUntil == DateTimeOffset.MaxValue ||
            string.IsNullOrWhiteSpace(input.Evidence) || input.Evidence.Length > 500)
            return Results.BadRequest();

        string? configuredSecret = configuration["ScopedAuthority:BootstrapSecret"];
        string? suppliedSecret = context.Request.Headers["X-Owner-Bootstrap-Secret"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(configuredSecret) || configuredSecret.Length < 16 || string.IsNullOrWhiteSpace(suppliedSecret) ||
            !CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.UTF8.GetBytes(configuredSecret)),
                SHA256.HashData(Encoding.UTF8.GetBytes(suppliedSecret))))
            return Forbidden();

        if (context.Items["AuthenticatedUser"] is not User caller || caller.ApprovalStatus != "APPROVED")
            return Forbidden();
        var target = await users.FindAsync(targetStaffId);
        if (target is not { ApprovalStatus: "APPROVED" } || target.StaffId != targetStaffId)
            return Forbidden();

        var existingLedger = await authority.ReadAsync(cancellationToken);
        if (authority.HasConfiguredRootOwner() || existingLedger?.OwnerBootstrap is not null || authority.RecordedOwner(existingLedger) is not null)
            return Results.Conflict();

        var now = clock.GetUtcNow();
        if (input.ValidUntil <= now) return Forbidden();

        var bootstrapId = Guid.NewGuid();
        var grantId = Guid.NewGuid();
        var grant = new AuthorityGrant(grantId, target.UserId, target.StaffId, AuthorityRole.Owner, "*",
            ScopedAuthority.RolePowers(AuthorityRole.Owner), AuthorityPower.None, AuthorityKind.Appointment,
            now, input.ValidUntil, ContinuityId: bootstrapId);
        if (!ScopedAuthority.ValidTerms(grant) || !authority.Eligible(grant, target))
            return Forbidden();

        var bootRecord = new OwnerBootstrapRecord(bootstrapId, grantId, target.UserId, target.StaffId, now, input.ValidUntil,
            input.Evidence.Trim(), now);
        try
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "OwnerContinuity", "owner-bootstrap", caller.UserId, caller.StaffId, grantId,
                target.StaffId, "*", "Allowed",
                JsonSerializer.Serialize(new { bootstrapId, evidence = bootRecord.Evidence }, JsonSerializerOptions.Web), now),
                cancellationToken);
        }
        catch
        {
            return Results.StatusCode(503);
        }

        return await authority.ChangeAsync(ledger =>
        {
            if (authority.HasConfiguredRootOwner() || ledger.OwnerBootstrap is not null || authority.RecordedOwner(ledger) is not null)
                return Task.FromResult<(AuthorityLedger?, IResult)>((null, Results.Conflict()));
            ledger.Grants[grant.Id] = grant;
            var next = ledger with { OwnerBootstrap = bootRecord };
            return Task.FromResult<(AuthorityLedger?, IResult)>((next,
                Results.Created($"/api/admin/authority/appointments/{grant.Id}", new { id = grant.Id, bootstrapId, targetStaffId = target.StaffId })));
        }, cancellationToken);
    }

    /// <summary>Owner hiện tại đề xuất chuyển giao quyền sở hữu sang người nhận khác.</summary>
    private static async Task<IResult> ProposeTransferAsync(OwnerTransferRequest input, HttpContext context, ScopedAuthority authority,
        IUserRepository users, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (input.TargetStaffId is not { } targetStaffId || !Validation.IsStaffId(targetStaffId) ||
            input.ValidUntil.Offset != TimeSpan.Zero || input.ValidUntil == DateTimeOffset.MaxValue ||
            string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500)
            return Results.BadRequest();

        Guid proposalId = Guid.Empty;
        string? auditTarget = null;
        int actorUserId = 0;
        string actorStaffId = "";
        Guid actorGrantId = Guid.Empty;
        DateTimeOffset now = default;

        var result = await authority.ChangeAsync(async ledger =>
        {
            var actor = await authority.ActorAsync(context, ledger);
            if (actor is null || actor.Role != AuthorityRole.Owner || !actor.Has(AuthorityPower.TransferOwner))
                return (null, Forbidden());
            var target = await users.FindAsync(targetStaffId);
            if (target is not { ApprovalStatus: "APPROVED" } || target.StaffId != targetStaffId ||
                actor.SamePerson(target.UserId, target.StaffId))
                return (null, Forbidden());

            now = clock.GetUtcNow();
            if (input.ValidUntil <= now) return (null, Forbidden());
            var probe = new AuthorityGrant(Guid.NewGuid(), target.UserId, target.StaffId, AuthorityRole.Owner, "*",
                ScopedAuthority.RolePowers(AuthorityRole.Owner), AuthorityPower.None, AuthorityKind.Appointment,
                now, input.ValidUntil, ContinuityId: Guid.NewGuid());
            if (!ScopedAuthority.ValidTerms(probe) || !authority.Eligible(probe, target, ownerContinuity: true))
                return (null, Forbidden());

            proposalId = Guid.NewGuid();
            var proposal = new OwnerTransferProposal(proposalId, actor.Id, actor.AccountId, actor.StaffId,
                target.UserId, target.StaffId, input.ValidUntil, input.Reason.Trim(), AuthorityDecision.From(actor, now));
            ledger.OwnerTransfers.Add(proposal);
            auditTarget = target.StaffId;
            actorUserId = actor.AccountId;
            actorStaffId = actor.StaffId;
            actorGrantId = actor.Id;
            return (ledger, Results.Created($"/api/admin/authority/owner/transfers/{proposalId}", new { id = proposalId }));
        }, cancellationToken);

        if (proposalId != Guid.Empty && auditTarget is not null)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "OwnerContinuity", "owner-transfer-propose", actorUserId, actorStaffId, actorGrantId,
                auditTarget, "*", "Recorded",
                JsonSerializer.Serialize(new { transferId = proposalId, reason = input.Reason.Trim() }, JsonSerializerOptions.Web), now),
                cancellationToken);
        }
        return result;
    }

    /// <summary>Người xác minh độc lập hoàn tất chuyển giao, thu hồi bổ nhiệm và mọi phiên của Owner cũ.</summary>
    private static async Task<IResult> VerifyTransferAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IUserRepository users, IOperationsRepository operations, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledgerSnapshot = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledgerSnapshot);
        if (actor is null || actor.Role != AuthorityRole.TransferVerifier || !actor.Has(AuthorityPower.VerifyOwnerTransfer))
            return Forbidden();
        var proposal = ledgerSnapshot?.OwnerTransfers.FirstOrDefault(item => item.Id == id);
        if (proposal is null) return Results.NotFound();
        if (proposal.Verified is not null) return Results.Conflict();

        if (actor.SamePerson(proposal.OutgoingAccountId, proposal.OutgoingStaffId) ||
            actor.SamePerson(proposal.TargetAccountId, proposal.TargetStaffId))
            return Forbidden();

        var now = clock.GetUtcNow();
        if (proposal.ValidUntil <= now || await authority.ResolveAsync(proposal.OutgoingAppointmentId, ledgerSnapshot) is null)
            return Forbidden();
        var target = await users.FindAsync(proposal.TargetStaffId);
        var outgoing = await users.FindAsync(proposal.OutgoingStaffId);
        if (target is not { ApprovalStatus: "APPROVED" } || target.UserId != proposal.TargetAccountId || outgoing is null)
            return Forbidden();
        if (context.Items["AuthenticatedUser"] is not User verifierUser ||
            operations is not IScopedAccountRepository accounts)
            return Results.StatusCode(503);

        var nextGrantId = Guid.NewGuid();
        var replacement = new AuthorityGrant(nextGrantId, target.UserId, target.StaffId, AuthorityRole.Owner, "*",
            ScopedAuthority.RolePowers(AuthorityRole.Owner), AuthorityPower.None, AuthorityKind.Appointment,
            now, proposal.ValidUntil, Issued: proposal.Proposed, Approval: AuthorityDecision.From(actor, now), ContinuityId: proposal.Id);
        if (!ScopedAuthority.ValidTerms(replacement) || !authority.Eligible(replacement, target, ownerContinuity: true))
            return Forbidden();

        if (!await accounts.RevokePrivilegedSessions(verifierUser, outgoing, "owner-transfer-revoke-sessions", actor.Id))
            return Results.StatusCode(503);

        var commitResult = await authority.ChangeAsync(ledger =>
        {
            var currentProposal = ledger.OwnerTransfers.FirstOrDefault(item => item.Id == id);
            if (currentProposal is null) return Task.FromResult<(AuthorityLedger?, IResult)>((null, Results.NotFound()));
            if (currentProposal.Verified is not null) return Task.FromResult<(AuthorityLedger?, IResult)>((null, Results.Conflict()));

            RevokeRecordedOwners(authority, ledger, AuthorityDecision.From(actor, now));
            ledger.Grants[replacement.Id] = replacement;
            int idx = ledger.OwnerTransfers.FindIndex(item => item.Id == id);
            ledger.OwnerTransfers[idx] = currentProposal with
            {
                Verified = AuthorityDecision.From(actor, now),
                ReplacementAppointmentId = replacement.Id
            };
            return Task.FromResult<(AuthorityLedger?, IResult)>((ledger, Results.Ok(new
            {
                transferId = id,
                appointmentId = replacement.Id,
                targetStaffId = target.StaffId,
                formerOwnerRevoked = proposal.OutgoingStaffId
            })));
        }, cancellationToken);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "OwnerContinuity", "owner-transfer-complete", actor.AccountId, actor.StaffId, actor.Id,
            $"{proposal.OutgoingStaffId}->{target.StaffId}", "*", "Allowed",
            JsonSerializer.Serialize(new { transferId = id, replacementAppointmentId = replacement.Id }, JsonSerializerOptions.Web), now),
            cancellationToken);
        return commitResult;
    }

    /// <summary>Thẩm quyền khôi phục thứ nhất mở đề xuất thay thế Owner vắng mặt (chưa chuyển quyền).</summary>
    private static async Task<IResult> ProposeRecoveryAsync(OwnerRecoveryRequest input, HttpContext context, ScopedAuthority authority,
        IUserRepository users, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (input.TargetStaffId is not { } targetStaffId || !Validation.IsStaffId(targetStaffId) ||
            input.ValidUntil.Offset != TimeSpan.Zero || input.ValidUntil == DateTimeOffset.MaxValue ||
            string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500)
            return Results.BadRequest();

        Guid recoveryId = Guid.Empty;
        string? auditTarget = null;
        int actorUserId = 0;
        string actorStaffId = "";
        Guid actorGrantId = Guid.Empty;
        DateTimeOffset now = default;

        var result = await authority.ChangeAsync(async ledger =>
        {
            var actor = await authority.ActorAsync(context, ledger);
            if (actor is null || actor.Role != AuthorityRole.RecoveryAuthority || !actor.Has(AuthorityPower.RecoverOwner))
                return (null, Forbidden());
            var formerOwner = authority.RecordedOwner(ledger);
            var target = await users.FindAsync(targetStaffId);
            if (target is not { ApprovalStatus: "APPROVED" } || target.StaffId != targetStaffId ||
                actor.SamePerson(target.UserId, target.StaffId) ||
                (formerOwner is not null && actor.SamePerson(formerOwner.AccountId, formerOwner.StaffId)))
                return (null, Forbidden());

            now = clock.GetUtcNow();
            if (input.ValidUntil <= now) return (null, Forbidden());
            var probe = new AuthorityGrant(Guid.NewGuid(), target.UserId, target.StaffId, AuthorityRole.Owner, "*",
                ScopedAuthority.RolePowers(AuthorityRole.Owner), AuthorityPower.None, AuthorityKind.Appointment,
                now, input.ValidUntil, ContinuityId: Guid.NewGuid());
            if (!ScopedAuthority.ValidTerms(probe) || !authority.Eligible(probe, target, ownerContinuity: true))
                return (null, Forbidden());

            recoveryId = Guid.NewGuid();
            var proposal = new OwnerRecoveryProposal(recoveryId, formerOwner?.Id, formerOwner?.AccountId, formerOwner?.StaffId,
                target.UserId, target.StaffId, input.ValidUntil, input.Reason.Trim(), AuthorityDecision.From(actor, now));
            ledger.OwnerRecoveries.Add(proposal);
            auditTarget = target.StaffId;
            actorUserId = actor.AccountId;
            actorStaffId = actor.StaffId;
            actorGrantId = actor.Id;
            return (ledger, Results.Created($"/api/admin/authority/owner/recoveries/{recoveryId}",
                new { id = recoveryId, pendingSecondApproval = true }));
        }, cancellationToken);

        if (recoveryId != Guid.Empty && auditTarget is not null)
        {
            await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                "OwnerContinuity", "owner-recovery-propose", actorUserId, actorStaffId, actorGrantId,
                auditTarget, "*", "Recorded",
                JsonSerializer.Serialize(new { recoveryId, reason = input.Reason.Trim() }, JsonSerializerOptions.Web), now),
                cancellationToken);
        }
        return result;
    }

    /// <summary>Thẩm quyền khôi phục độc lập thứ hai phê duyệt để hoàn tất thay thế và thu hồi phiên Owner cũ.</summary>
    private static async Task<IResult> ApproveRecoveryAsync(Guid id, HttpContext context, ScopedAuthority authority,
        IUserRepository users, IOperationsRepository operations, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        var ledgerSnapshot = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledgerSnapshot);
        if (actor is null || actor.Role != AuthorityRole.RecoveryAuthority || !actor.Has(AuthorityPower.RecoverOwner))
            return Forbidden();
        var proposal = ledgerSnapshot?.OwnerRecoveries.FirstOrDefault(item => item.Id == id);
        if (proposal is null) return Results.NotFound();
        if (proposal.SecondApproval is not null) return Results.Conflict();

        var formerOwner = authority.RecordedOwner(ledgerSnapshot);
        if (proposal.FormerAppointmentId != formerOwner?.Id) return Results.Conflict();
        if (actor.SamePerson(proposal.FirstApproval.AccountId, proposal.FirstApproval.StaffId) ||
            actor.SamePerson(proposal.TargetAccountId, proposal.TargetStaffId) ||
            (formerOwner is not null && actor.SamePerson(formerOwner.AccountId, formerOwner.StaffId)))
            return Forbidden();

        var now = clock.GetUtcNow();
        if (proposal.ValidUntil <= now ||
            await authority.ResolveAsync(proposal.FirstApproval.AppointmentId, ledgerSnapshot) is null)
            return Forbidden();
        var target = await users.FindAsync(proposal.TargetStaffId);
        if (target is not { ApprovalStatus: "APPROVED" } || target.UserId != proposal.TargetAccountId)
            return Forbidden();
        if (context.Items["AuthenticatedUser"] is not User verifierUser ||
            operations is not IScopedAccountRepository accounts)
            return Results.StatusCode(503);

        string? formerStaff = formerOwner?.StaffId;
        var formerUser = formerStaff is null ? null : await users.FindAsync(formerStaff);

        var nextGrantId = Guid.NewGuid();
        var replacement = new AuthorityGrant(nextGrantId, target.UserId, target.StaffId, AuthorityRole.Owner, "*",
            ScopedAuthority.RolePowers(AuthorityRole.Owner), AuthorityPower.None, AuthorityKind.Appointment,
            now, proposal.ValidUntil, Issued: proposal.FirstApproval, Approval: AuthorityDecision.From(actor, now), ContinuityId: proposal.Id);
        if (!ScopedAuthority.ValidTerms(replacement) || !authority.Eligible(replacement, target, ownerContinuity: true))
            return Forbidden();

        if (formerUser is not null && formerUser.UserId == proposal.FormerAccountId && formerUser.UserId != verifierUser.UserId &&
            !await accounts.RevokePrivilegedSessions(verifierUser, formerUser, "owner-recovery-revoke-sessions", actor.Id))
            return Results.StatusCode(503);

        var commitResult = await authority.ChangeAsync(ledger =>
        {
            var currentProposal = ledger.OwnerRecoveries.FirstOrDefault(item => item.Id == id);
            if (currentProposal is null) return Task.FromResult<(AuthorityLedger?, IResult)>((null, Results.NotFound()));
            if (currentProposal.SecondApproval is not null) return Task.FromResult<(AuthorityLedger?, IResult)>((null, Results.Conflict()));

            RevokeRecordedOwners(authority, ledger, AuthorityDecision.From(actor, now));
            ledger.Grants[replacement.Id] = replacement;
            int idx = ledger.OwnerRecoveries.FindIndex(item => item.Id == id);
            ledger.OwnerRecoveries[idx] = currentProposal with
            {
                SecondApproval = AuthorityDecision.From(actor, now),
                ReplacementAppointmentId = replacement.Id
            };
            return Task.FromResult<(AuthorityLedger?, IResult)>((ledger, Results.Ok(new
            {
                recoveryId = id,
                appointmentId = replacement.Id,
                targetStaffId = target.StaffId,
                formerOwnerRevoked = formerStaff
            })));
        }, cancellationToken);

        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
            "OwnerContinuity", "owner-recovery-complete", actor.AccountId, actor.StaffId, actor.Id,
            $"{formerStaff ?? "none"}->{target.StaffId}", "*", "Allowed",
            JsonSerializer.Serialize(new { recoveryId = id, replacementAppointmentId = replacement.Id }, JsonSerializerOptions.Web), now),
            cancellationToken);
        return commitResult;
    }

    private static void RevokeRecordedOwners(ScopedAuthority authority, AuthorityLedger ledger, AuthorityDecision decision)
    {
        foreach (var owner in authority.RecordedOwners(ledger).Where(owner => authority.IsRootKey(owner.Id)))
            ledger.RevokedRoots.Add(owner.Id);
        foreach (var (grantId, grant) in ledger.Grants.Where(pair => pair.Value.Role == AuthorityRole.Owner && pair.Value.Revocation is null).ToArray())
            ledger.Grants[grantId] = grant with { Revocation = decision };
    }
}

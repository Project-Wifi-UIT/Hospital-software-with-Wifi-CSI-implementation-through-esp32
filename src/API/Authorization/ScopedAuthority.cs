// Mo hinh phan cap tham quyen toan vien (22 vai tro AuthorityRole, 30 quyen AuthorityPower).
// Ho tro bo nhiem theo don vi (Appointment), uy quyen (Delegation), tam thoi (Acting),
// tach biet nhiem vu (SoD), ke nhiem Owner va khoa trang thai cho xac minh chuyen doi (PendingVerification).
// Xem danh ba 23 tai khoan thu nghiem va bang quyen tai docs/ROLE-ACCOUNTS.md va docs/AUTHORITY-HIERARCHY.md.
using System.Globalization;
using System.Text.Json.Serialization;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalApi;

/// <summary>
/// 22 vai tro tham quyen toan vien chia thanh 5 nhom:
/// (1) Quan tri &amp; ke nhiem Owner: Owner, TransferVerifier, RecoveryAuthority, Administrator, Officer;
/// (2) Lam sang bac si (ApprovedRole=Doctor): ClinicalLeader, ClinicalApprover, AttendingDoctor, ResidentDoctor;
/// (3) Dieu duong &amp; CSI (ApprovedRole=Nurse): DirectorOfNursing, WardNurseManager, ChargeNurse, StaffNurse;
/// (4) Giam sat &amp; bao cao: PrivacyOfficer, PrivacyAlternate, AccessAuditor, QualityAnalyst, ExecutiveViewer;
/// (5) Ky thuat &amp; thiet bi ESP32: ItManager, ServerAdministrator, DatabaseAdministrator, DeviceTechnician.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<AuthorityRole>))]
internal enum AuthorityRole
{
    Owner, TransferVerifier, RecoveryAuthority,
    ClinicalLeader, Administrator, Officer, ClinicalApprover, AttendingDoctor, ResidentDoctor,
    DirectorOfNursing, WardNurseManager, ChargeNurse, StaffNurse,
    PrivacyOfficer, PrivacyAlternate, AccessAuditor, QualityAnalyst, ExecutiveViewer,
    ItManager, ServerAdministrator, DatabaseAdministrator, DeviceTechnician
}

/// <summary>Loai bo nhiem: bo nhiem chinh thuc, uy quyen co thoi han hoac bo nhiem tam thoi kem ly do.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AuthorityKind>))]
internal enum AuthorityKind { Appointment, Delegation, Acting }

/// <summary>Tap 30 quyen thao tac (bitmask 64-bit) duoc anh xa theo tung AuthorityRole trong RolePowers.</summary>
[Flags]
[JsonConverter(typeof(JsonStringEnumConverter<AuthorityPower>))]
internal enum AuthorityPower : long
{
    None = 0,
    AppointAdmin = 1L << 0,
    AppointOfficer = 1L << 1,
    ManageAccounts = 1L << 2,
    AppointClinical = 1L << 3,
    ApprovePersonnel = 1L << 4,
    Sponsor = 1L << 5,
    ApproveImaging = 1L << 6,
    Activate = 1L << 7,
    TransferOwner = 1L << 8,
    VerifyOwnerTransfer = 1L << 9,
    RecoverOwner = 1L << 10,
    WriteObservation = 1L << 11,
    AppointNursing = 1L << 12,
    ApproveNursing = 1L << 13,
    SponsorNursing = 1L << 14,
    EmergencyRead = 1L << 15,
    ReviewEmergency = 1L << 16,
    AuthorizeInvestigation = 1L << 17,
    AuditAccess = 1L << 18,
    ViewAggregate = 1L << 19,
    ViewExecutiveSummary = 1L << 20,
    AuthorizeMaintenance = 1L << 21,
    MaintainHost = 1L << 22,
    MaintainDatabase = 1L << 23,
    ManageDevices = 1L << 24,
    ConfirmRoomRemap = 1L << 25,
    ManageTransition = 1L << 26,
    AppointOversight = 1L << 27,
    AppointTechnical = 1L << 28,
    AppointLeaders = 1L << 29
}

/// <summary>Dấu vết gắn quyết định với một danh tính và một bổ nhiệm do máy chủ xác minh.</summary>
/// <param name="AppointmentId">Bổ nhiệm duy nhất dùng cho quyết định.</param>
/// <param name="AccountId">Khóa tài khoản trong kho người dùng.</param>
/// <param name="StaffId">Mã nhân viên chính tắc.</param>
/// <param name="At">Thời điểm máy chủ ghi nhận theo UTC.</param>
internal sealed record AuthorityDecision(Guid AppointmentId, int AccountId, string StaffId, DateTimeOffset At)
{
    public static AuthorityDecision From(AuthorityGrant actor, DateTimeOffset at) =>
        new(actor.Id, actor.AccountId, actor.StaffId, at);
}

/// <summary>Bổ nhiệm theo đơn vị, với điều kiện cấp và các quyết định phụ thuộc bất biến.</summary>
/// <param name="Id">Khóa máy chủ cấp cho bản ghi mới.</param>
/// <param name="AccountId">Khóa tài khoản nhận bổ nhiệm.</param>
/// <param name="StaffId">Mã nhân viên của tài khoản nhận bổ nhiệm.</param>
/// <param name="Role">Vai trò được cấp trong đơn vị.</param>
/// <param name="Scope">Mã đơn vị chính tắc, hoặc toàn viện đối với vai trò toàn viện.</param>
/// <param name="Powers">Tập thao tác được cấp.</param>
/// <param name="Delegable">Tập thao tác được ủy quyền tiếp.</param>
/// <param name="Kind">Bổ nhiệm theo vai trò, ủy quyền hoặc bổ nhiệm tạm thời.</param>
/// <param name="ValidFrom">Đầu khoảng hiệu lực, theo UTC.</param>
/// <param name="ValidUntil">Cuối khoảng hiệu lực, không tính thời điểm kết thúc.</param>
/// <param name="Issued">Người cấp, bổ nhiệm cha và thời điểm cấp.</param>
/// <param name="Approval">Quyết định độc lập cho bổ nhiệm cá nhân, ủy quyền hoặc tạm thời.</param>
/// <param name="Activation">Quyết định đưa đề nghị đã duyệt vào hiệu lực.</param>
/// <param name="Revocation">Dấu vết thu hồi vĩnh viễn.</param>
/// <param name="Reissues">Khóa bản ghi trước đó được cấp lại bằng quyết định mới.</param>
/// <param name="Reason">Lý do rõ ràng khi cấp bổ nhiệm tạm thời.</param>
/// <param name="ContinuityId">Khóa hồ sơ bootstrap, chuyển giao hoặc khôi phục Owner.</param>
internal sealed record AuthorityGrant(Guid Id, int AccountId, string StaffId, AuthorityRole Role, string Scope,
    AuthorityPower Powers, AuthorityPower Delegable, AuthorityKind Kind, DateTimeOffset ValidFrom, DateTimeOffset ValidUntil,
    AuthorityDecision? Issued = null, AuthorityDecision? Approval = null, AuthorityDecision? Activation = null,
    AuthorityDecision? Revocation = null, Guid? Reissues = null, string? Reason = null, Guid? ContinuityId = null)
{
    public bool NeedsApproval => Kind is AuthorityKind.Delegation or AuthorityKind.Acting ||
        Role is AuthorityRole.AttendingDoctor or AuthorityRole.ResidentDoctor or AuthorityRole.ChargeNurse or AuthorityRole.StaffNurse;
    public bool IsClinical => Role is AuthorityRole.ClinicalLeader or AuthorityRole.ClinicalApprover or
        AuthorityRole.AttendingDoctor or AuthorityRole.ResidentDoctor;
    public bool IsNursing => Role is AuthorityRole.DirectorOfNursing or AuthorityRole.WardNurseManager or
        AuthorityRole.ChargeNurse or AuthorityRole.StaffNurse;
    public bool IsRootRole => Role is AuthorityRole.Owner or AuthorityRole.ClinicalLeader or AuthorityRole.DirectorOfNursing or
        AuthorityRole.TransferVerifier or AuthorityRole.RecoveryAuthority;
    public bool IsHospitalWideRole => Role is AuthorityRole.Owner or AuthorityRole.TransferVerifier or AuthorityRole.RecoveryAuthority or
        AuthorityRole.PrivacyOfficer or AuthorityRole.PrivacyAlternate or AuthorityRole.AccessAuditor or AuthorityRole.ExecutiveViewer or
        AuthorityRole.ItManager or AuthorityRole.ServerAdministrator or AuthorityRole.DatabaseAdministrator or AuthorityRole.QualityAnalyst;
    public bool MustBeHospitalWide => Role is AuthorityRole.Owner or AuthorityRole.TransferVerifier or AuthorityRole.RecoveryAuthority or
        AuthorityRole.PrivacyOfficer or AuthorityRole.PrivacyAlternate or AuthorityRole.AccessAuditor or AuthorityRole.ExecutiveViewer;
    public bool Has(AuthorityPower power) => (Powers & power) == power;
    public bool Covers(string scope) => (Scope == "*" && IsHospitalWideRole) || Scope == scope;
    public bool SamePerson(int id, string staff) => id == AccountId || staff == StaffId;
    public bool CoversWindow(DateTimeOffset start, DateTimeOffset end) => ValidFrom <= start && end <= ValidUntil;
    public bool Current(DateTimeOffset now) => Revocation is null && ValidFrom <= now && now < ValidUntil;
}

internal sealed record OwnerBootstrapRecord(Guid Id, Guid OwnerAppointmentId, int AccountId, string StaffId,
    DateTimeOffset ValidFrom, DateTimeOffset ValidUntil, string Evidence, DateTimeOffset At);

internal sealed record OwnerTransferProposal(Guid Id, Guid OutgoingAppointmentId, int OutgoingAccountId, string OutgoingStaffId,
    int TargetAccountId, string TargetStaffId, DateTimeOffset ValidUntil, string Reason,
    AuthorityDecision Proposed, AuthorityDecision? Verified = null, Guid? ReplacementAppointmentId = null);

internal sealed record OwnerRecoveryProposal(Guid Id, Guid? FormerAppointmentId, int? FormerAccountId, string? FormerStaffId,
    int TargetAccountId, string TargetStaffId, DateTimeOffset ValidUntil, string Reason,
    AuthorityDecision FirstApproval, AuthorityDecision? SecondApproval = null, Guid? ReplacementAppointmentId = null);

internal sealed record AuthorityLedger(Dictionary<Guid, AuthorityGrant> Grants)
{
    public HashSet<Guid> RevokedRoots { get; init; } = [];
    public OwnerBootstrapRecord? OwnerBootstrap { get; init; }
    public List<OwnerTransferProposal> OwnerTransfers { get; init; } = [];
    public List<OwnerRecoveryProposal> OwnerRecoveries { get; init; } = [];
}

/// <summary>Phân giải quyền của một bổ nhiệm từ danh tính, đơn vị và chuỗi quyết định phía máy chủ.</summary>
/// <param name="configuration">Nguồn tin cậy cho danh tính và bổ nhiệm gốc của pilot.</param>
/// <param name="users">Kho tài khoản hiện hành dùng để đối chiếu danh tính và trạng thái.</param>
/// <param name="workflow">Kho ghi bổ nhiệm, ủy quyền và lịch sử quyết định.</param>
/// <param name="clock">Đồng hồ UTC phục vụ kiểm tra hiệu lực.</param>
/// <param name="enabled">Cờ bật rõ ràng cho chế độ bổ nhiệm theo đơn vị.</param>
internal sealed partial class ScopedAuthority(IConfiguration configuration, IUserRepository users, IWorkflowStore workflow,
    TimeProvider clock, bool enabled) : IDisposable
{
    internal const string StateKey = "authority/scoped/v1";
    internal const string Header = "X-Authority-Appointment";
    // Tuyến DICOM giữ khóa ở quyết định phát hành sau khi đọc upstream.
    internal static readonly object LockAtRelease = new();
    private readonly SemaphoreSlim gate = new(1);
    private readonly AsyncLocal<Snapshot?> current = new();
    private readonly Dictionary<Guid, AuthorityGrant> roots = enabled ? ReadRoots(configuration) : [];
    private readonly Dictionary<string, Person> people = enabled ? ReadPeople(configuration) : [];
    public bool Enabled { get; } = enabled;

    private sealed record Person(int AccountId, string[] Scopes);
    private sealed record Snapshot(AuthorityLedger? Ledger, TransitionLedger? Transition);

    public static bool ValidScope(string? scope) => CsiRules.IsName(scope);

    // Only new requests use the catalog. Existing grants retain their original scope and lifecycle.
    public static bool ValidIssueScope(string? scope, string? departmentCode)
    {
        if (departmentCode is not null)
            return string.Equals(scope, departmentCode, StringComparison.Ordinal) &&
                DepartmentCatalog.Find(departmentCode) is { ScopeEnabled: true };

        if (scope == "*") return true; // ValidTerms and Eligible enforce hospital-wide authority.
        if (!ValidScope(scope)) return false;

        // Older clients send only scope. Reserve catalog codes, leaving other units to the verified directory.
        var department = DepartmentCatalog.All.FirstOrDefault(d =>
            string.Equals(d.Summary.Code, scope, StringComparison.OrdinalIgnoreCase));
        return department is null || (department.ScopeEnabled && department.Summary.Code == scope);
    }

    public string[] Scopes(User user) =>
        people.TryGetValue(user.StaffId, out var person) && person.AccountId == user.UserId ? person.Scopes : [];

    public IReadOnlyCollection<string> ConfiguredPeopleStaffIds() => people.Keys;

    /// <summary>Chạy quyết định trong cùng thứ tự với các thay đổi bổ nhiệm và tài khoản.</summary>
    /// <param name="action">Thao tác đã được xác thực trong chế độ bổ nhiệm.</param>
    /// <param name="cancellationToken">Tín hiệu hủy trong lúc chờ khóa hoặc truy cập kho.</param>
    public async Task<T> SerializeAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await workflow.SerializeAuthorityAsync(async () =>
            {
                // Đọc trước khi giữ khóa bệnh nhân, vì kho file dùng chung khóa cho mọi bản ghi.
                current.Value = new(
                    await workflow.ReadAsync<AuthorityLedger>(StateKey, cancellationToken),
                    await workflow.ReadAsync<TransitionLedger>(TransitionEndpoints.StateKey, cancellationToken));
                try { return await action(); }
                finally { current.Value = null; }
            }, cancellationToken);
        }
        finally { gate.Release(); }
    }

    public void Dispose() => gate.Dispose();

    public Task<AuthorityLedger?> ReadAsync(CancellationToken cancellationToken) =>
        current.Value is { } snapshot ? Task.FromResult(snapshot.Ledger) : workflow.ReadAsync<AuthorityLedger>(StateKey, cancellationToken);

    public Task<IResult> ChangeAsync(Func<AuthorityLedger, Task<(AuthorityLedger?, IResult)>> action,
        CancellationToken cancellationToken) =>
        workflow.ChangeLockedAsync<AuthorityLedger, IResult>(StateKey, async state =>
        {
            var (next, result) = await action(state ?? new([]));
            if (next is not null && current.Value is { } snap)
                current.Value = snap with { Ledger = next };
            return (next, result);
        }, cancellationToken);

    public void UpdateTransitionSnapshot(TransitionLedger next)
    {
        if (current.Value is { } snap)
            current.Value = snap with { Transition = next };
    }

    public async Task<bool> IsPendingVerificationAsync(string staffId, CancellationToken cancellationToken)
    {
        if (!Enabled) return false;
        var transition = current.Value is { } snap
            ? snap.Transition
            : await workflow.ReadAsync<TransitionLedger>(TransitionEndpoints.StateKey, cancellationToken);
        return transition?.PendingAccounts.ContainsKey(staffId) == true;
    }

    public async Task<bool> HasAnyActiveAppointmentAsync(User user, AuthorityLedger? ledger, Func<AuthorityGrant, bool> predicate)
    {
        foreach (var root in roots.Values)
        {
            if (root.AccountId == user.UserId && root.StaffId == user.StaffId && predicate(root) &&
                await ResolveAsync(root.Id, ledger) is not null)
                return true;
        }
        if (ledger is not null)
        {
            foreach (var grant in ledger.Grants.Values)
            {
                if (grant.AccountId == user.UserId && grant.StaffId == user.StaffId && predicate(grant) &&
                    await ResolveAsync(grant.Id, ledger) is not null)
                    return true;
            }
        }
        return false;
    }

    public async Task<AccountAppointment[]> ManagementAppointmentsAsync(User user, AuthorityLedger? ledger, bool includeAssistantAudit = false)
    {
        var result = new List<AccountAppointment>();
        foreach (var grant in roots.Values.Concat(ledger?.Grants.Values.AsEnumerable() ?? []))
            if (grant.AccountId == user.UserId && grant.StaffId == user.StaffId &&
                (grant.Has(AuthorityPower.ManageAccounts) || (includeAssistantAudit && grant.Has(AuthorityPower.AuditAccess)))
                && await ResolveAsync(grant.Id, ledger) is not null)
                result.Add(new(grant.Id, grant.Role.ToString(), grant.Scope));
        return result.ToArray();
    }

    public AuthorityGrant? Find(Guid id, AuthorityLedger? state)
    {
        if (roots.TryGetValue(id, out var root))
            return state?.RevokedRoots.Contains(id) == true
                ? root with { Revocation = new AuthorityDecision(id, root.AccountId, root.StaffId, root.ValidFrom) }
                : root;
        return state?.Grants.GetValueOrDefault(id);
    }

    /// <summary>Xác minh đã mất hiệu lực vĩnh viễn trước khi cho cấp lại.</summary>
    /// <param name="row">Bổ nhiệm cũ và các quyết định mà bổ nhiệm dựa vào.</param>
    /// <param name="ledger">Sổ bổ nhiệm dùng để tra cứu các mắt xích phụ thuộc.</param>
    public bool PermanentlyLost(AuthorityGrant row, AuthorityLedger ledger)
    {
        var now = clock.GetUtcNow();
        var visited = new HashSet<Guid>();
        var remaining = new Stack<AuthorityGrant>();
        remaining.Push(row);
        while (remaining.TryPop(out var grant))
        {
            if (!visited.Add(grant.Id)) continue;
            if (grant.Revocation is not null || ledger.RevokedRoots.Contains(grant.Id) || grant.ValidUntil <= now) return true;
            foreach (var decision in new[] { grant.Issued, grant.Approval, grant.Activation })
                if (decision is not null && Find(decision.AppointmentId, ledger) is { } upstream)
                    remaining.Push(upstream);
        }
        return false;
    }

    public bool IsProtectedTarget(User target, AuthorityLedger? ledger) =>
        target.IsAdmin || IsRootPerson(target, ledger) || HasProtectedAppointment(target, ledger);

    public bool HasProtectedAppointment(User target, AuthorityLedger? ledger) =>
        ledger?.Grants.Values.Any(grant =>
            grant.Role is AuthorityRole.Owner or AuthorityRole.Administrator or AuthorityRole.TransferVerifier
                or AuthorityRole.RecoveryAuthority or AuthorityRole.PrivacyOfficer or AuthorityRole.PrivacyAlternate
                or AuthorityRole.AccessAuditor &&
            grant.Revocation is null && clock.GetUtcNow() < grant.ValidUntil &&
            grant.SamePerson(target.UserId, target.StaffId)) == true;

    public bool IsRootPerson(User target, AuthorityLedger? ledger = null) =>
        roots.Values.Any(root => ledger?.RevokedRoots.Contains(root.Id) != true && root.SamePerson(target.UserId, target.StaffId)) ||
        ledger?.Grants.Values.Any(grant => grant.Role == AuthorityRole.Owner && grant.Revocation is null &&
            clock.GetUtcNow() < grant.ValidUntil && grant.SamePerson(target.UserId, target.StaffId)) == true;

    // Recovery must retire the recorded predecessor even while its holder is ineligible.
    public AuthorityGrant? RecordedOwner(AuthorityLedger? ledger) => RecordedOwners(ledger).FirstOrDefault();

    public IEnumerable<AuthorityGrant> RecordedOwners(AuthorityLedger? ledger)
    {
        if (ledger is not null)
            foreach (var grant in ledger.Grants.Values)
                if (grant.Role == AuthorityRole.Owner && grant.Revocation is null && VerifyOwnerContinuity(grant, ledger))
                    yield return grant;

        foreach (var root in roots.Values)
            if (root.Role == AuthorityRole.Owner && ledger?.RevokedRoots.Contains(root.Id) != true)
                yield return root;
    }

    public async Task<AuthorityGrant?> ActiveOwnerAsync(AuthorityLedger? ledger)
    {
        foreach (var candidate in RecordedOwners(ledger))
            if (await ResolveAsync(candidate.Id, ledger) is { } active)
                return active;
        return null;
    }

    public static bool VerifyOwnerContinuity(AuthorityGrant row, AuthorityLedger ledger)
    {
        if (row.Role != AuthorityRole.Owner || row.ContinuityId is not { } id) return false;
        if (ledger.OwnerBootstrap is { } boot && boot.Id == id)
            return boot.OwnerAppointmentId == row.Id && boot.AccountId == row.AccountId &&
                boot.StaffId == row.StaffId && !string.IsNullOrWhiteSpace(boot.Evidence);
        var transfer = ledger.OwnerTransfers.FirstOrDefault(item => item.Id == id);
        if (transfer is { Verified: { } verified, ReplacementAppointmentId: { } replacement } && replacement == row.Id)
            return transfer.TargetAccountId == row.AccountId && transfer.TargetStaffId == row.StaffId &&
                transfer.Proposed.AccountId != verified.AccountId && verified.AccountId != row.AccountId;
        var recovery = ledger.OwnerRecoveries.FirstOrDefault(item => item.Id == id);
        if (recovery is { SecondApproval: { } second, ReplacementAppointmentId: { } recoveredId } && recoveredId == row.Id)
            return recovery.TargetAccountId == row.AccountId && recovery.TargetStaffId == row.StaffId &&
                recovery.FirstApproval.AccountId != second.AccountId && second.AccountId != row.AccountId;
        return false;
    }

    public bool HasConfiguredRootOwner() => roots.Values.Any(root => root.Role == AuthorityRole.Owner);

    public bool IsRootKey(Guid id) => roots.ContainsKey(id);

    /// <summary>Đọc bổ nhiệm đã chọn và kiểm tra bổ nhiệm thuộc người giữ phiên.</summary>
    /// <param name="context">Phiên hiện tại và tiêu đề chọn một bổ nhiệm.</param>
    /// <param name="ledger">Ảnh chụp sổ bổ nhiệm được đọc dưới khóa của thao tác.</param>
    public async Task<AuthorityGrant?> ActorAsync(HttpContext context, AuthorityLedger? ledger)
    {
        if (context.Items["AuthenticatedUser"] is not User user ||
            !context.Request.Headers.TryGetValue(Header, out var values) || values.Count != 1 ||
            !Guid.TryParse(values[0], out var id)) return null;
        var row = await ResolveAsync(id, ledger);
        return row is not null && row.AccountId == user.UserId && row.StaffId == user.StaffId ? row : null;
    }

    /// <summary>Chỉ trả bổ nhiệm khi tài khoản và mọi cấp phụ thuộc hiện vẫn hợp lệ.</summary>
    /// <param name="id">Khóa bổ nhiệm được dùng như lựa chọn tra cứu.</param>
    /// <param name="ledger">Trạng thái đã lưu của các bổ nhiệm và quyết định.</param>
    public async Task<AuthorityGrant?> ResolveAsync(Guid id, AuthorityLedger? ledger)
    {
        var now = clock.GetUtcNow();
        var activePath = new HashSet<Guid>();
        var verified = new Dictionary<Guid, AuthorityGrant?>();
        var resolved = await Resolve(id);
        return resolved?.Current(clock.GetUtcNow()) == true ? resolved : null;

        async Task<AuthorityGrant?> Resolve(Guid key)
        {
            if (verified.TryGetValue(key, out var known)) return known;
            if (activePath.Count >= 32 || !activePath.Add(key)) return null;
            var result = await Verify(key);
            activePath.Remove(key);
            return verified[key] = result;
        }

        async Task<AuthorityGrant?> Verify(Guid key)
        {
            var row = Find(key, ledger);
            if (row is null || row.Id != key || !row.Current(now) || !ValidTerms(row) ||
                await IsPendingVerificationAsync(row.StaffId, default) ||
                await users.FindAsync(row.StaffId) is not { ApprovalStatus: "APPROVED" } person ||
                person.UserId != row.AccountId || person.StaffId != row.StaffId) return null;

            bool verifiedOwner = ledger is not null && VerifyOwnerContinuity(row, ledger);
            if (!Eligible(row, person, ownerContinuity: verifiedOwner)) return null;

            if (roots.ContainsKey(key))
                return ledger?.RevokedRoots.Contains(key) == true ? null : (row.IsRootRole ? row : null);
            if (row.Role == AuthorityRole.Owner)
                return verifiedOwner ? row : null;
            if (row.Issued is not { } issuance ||
                await Resolve(issuance.AppointmentId) is not { } issuer ||
                !Matches(issuance, issuer) ||
                (row.Kind == AuthorityKind.Acting ? issuance.At > row.ValidFrom : issuance.At != row.ValidFrom) ||
                !CanIssue(issuer, row)) return null;

            if (!row.NeedsApproval) return row.Approval is null && row.Activation is null ? row : null;
            if (row.Approval is not { } approval || row.Activation is not { } activation ||
                issuance.At > approval.At || approval.At > activation.At || now < activation.At ||
                await Resolve(approval.AppointmentId) is not { } approver || !Matches(approval, approver) ||
                !CanApprove(approver, row, ledger) ||
                await Resolve(activation.AppointmentId) is not { } officer || !Matches(activation, officer) ||
                !CanActivate(officer, row)) return null;
            return row;
        }
    }

    public static bool Matches(AuthorityDecision decision, AuthorityGrant row) =>
        decision.AccountId == row.AccountId && decision.StaffId == row.StaffId &&
        decision.At.Offset == TimeSpan.Zero && row.ValidFrom <= decision.At && decision.At < row.ValidUntil;

    /// <summary>Đối chiếu điều kiện tài khoản và đơn vị trước khi cho nhận bổ nhiệm.</summary>
    /// <param name="row">Vai trò và đơn vị định cấp hoặc đang được xác minh.</param>
    /// <param name="person">Tài khoản do kho người dùng trả về.</param>
    public bool Eligible(AuthorityGrant row, User person, bool ownerContinuity = false)
    {
        if (person.ApprovalStatus != "APPROVED") return false;
        // Trusted root configuration or a verified continuity record establishes existing Owner authority.
        // New bootstrap requests still require an explicit hospital-wide directory scope.
        if (row.Role == AuthorityRole.Owner && row.Scope == "*" &&
            row.AccountId == person.UserId && row.StaffId == person.StaffId &&
            (ownerContinuity || (roots.TryGetValue(row.Id, out var configured) && configured == row)))
            return true;
        var personScopes = Scopes(person);
        // A named unit cannot authorize a hospital-wide appointment. Upgrade its verified
        // directory entry to "*" only after confirming hospital-wide authority.
        bool scopeMatch = personScopes.Contains("*", StringComparer.Ordinal) || personScopes.Contains(row.Scope, StringComparer.Ordinal);
        if (!scopeMatch) return false;
        if (row.IsClinical) return !person.IsAdmin && person.ApprovedRole == "Doctor";
        if (row.IsNursing) return !person.IsAdmin && person.ApprovedRole == "Nurse";
        return true;
    }

    public static bool ValidTerms(AuthorityGrant row) => row.Id != Guid.Empty && row.AccountId > 0 &&
        row.StaffId is not null && Validation.IsStaffId(row.StaffId) &&
        (row.MustBeHospitalWide ? row.Scope == "*" :
            row.IsHospitalWideRole ? row.Scope == "*" || ValidScope(row.Scope) : ValidScope(row.Scope)) &&
        Enum.IsDefined(row.Role) && Enum.IsDefined(row.Kind) &&
        row.ValidFrom != default && row.ValidFrom.Offset == TimeSpan.Zero && row.ValidUntil.Offset == TimeSpan.Zero &&
        row.ValidFrom < row.ValidUntil && row.ValidUntil != DateTimeOffset.MaxValue &&
        (row.Powers & ~RolePowers(row.Role)) == 0 && (row.Delegable & ~row.Powers) == 0 &&
        (row.Kind != AuthorityKind.Acting || (!string.IsNullOrWhiteSpace(row.Reason) && row.Reason.Length <= 500)) &&
        (row.Powers != AuthorityPower.None || row.Role is AuthorityRole.AttendingDoctor or AuthorityRole.ResidentDoctor or AuthorityRole.StaffNurse);

    /// <summary>Kiểm tra một bổ nhiệm cha có đủ quyền cấp hoặc ủy quyền toàn bộ điều kiện.</summary>
    /// <param name="issuer">Bổ nhiệm đang có hiệu lực của người cấp.</param>
    /// <param name="row">Điều kiện của bổ nhiệm con đang xét.</param>
    public static bool CanIssue(AuthorityGrant issuer, AuthorityGrant row)
    {
        if (issuer.SamePerson(row.AccountId, row.StaffId) || !issuer.Covers(row.Scope) ||
            !issuer.CoversWindow(row.ValidFrom, row.ValidUntil)) return false;
        if (row.Kind == AuthorityKind.Delegation)
            return !issuer.IsRootRole &&
                (issuer.Role == row.Role ||
                    (issuer.Role is AuthorityRole.DirectorOfNursing or AuthorityRole.WardNurseManager &&
                     row.Role == AuthorityRole.ChargeNurse)) &&
                row.Powers != AuthorityPower.None && (row.Powers & ~issuer.Delegable) == 0;
        bool allowActing = row.Kind == AuthorityKind.Acting;
        return row.Role switch
        {
            AuthorityRole.Administrator or AuthorityRole.TransferVerifier or AuthorityRole.RecoveryAuthority =>
                issuer.Role == AuthorityRole.Owner && issuer.Has(AuthorityPower.AppointAdmin),
            AuthorityRole.ClinicalLeader or AuthorityRole.DirectorOfNursing =>
                issuer.Role == AuthorityRole.Owner && issuer.Has(AuthorityPower.AppointLeaders),
            AuthorityRole.PrivacyOfficer or AuthorityRole.PrivacyAlternate or AuthorityRole.AccessAuditor or
                AuthorityRole.QualityAnalyst or AuthorityRole.ExecutiveViewer =>
                issuer.Role == AuthorityRole.Owner && issuer.Has(AuthorityPower.AppointOversight),
            AuthorityRole.ItManager or AuthorityRole.ServerAdministrator or AuthorityRole.DatabaseAdministrator or
                AuthorityRole.DeviceTechnician =>
                issuer.Role == AuthorityRole.Owner && issuer.Has(AuthorityPower.AppointTechnical),
            AuthorityRole.Officer => issuer.Role == AuthorityRole.Administrator && issuer.Has(AuthorityPower.AppointOfficer),
            AuthorityRole.ClinicalApprover or AuthorityRole.AttendingDoctor or AuthorityRole.ResidentDoctor =>
                issuer.Role == AuthorityRole.ClinicalLeader && issuer.Has(AuthorityPower.AppointClinical),
            AuthorityRole.WardNurseManager or AuthorityRole.StaffNurse =>
                issuer.Role == AuthorityRole.DirectorOfNursing && issuer.Has(AuthorityPower.AppointNursing),
            AuthorityRole.ChargeNurse =>
                issuer.Role == AuthorityRole.DirectorOfNursing && issuer.Has(AuthorityPower.AppointNursing) &&
                (allowActing || !row.Has(AuthorityPower.ApproveNursing)),
            _ => false
        };
    }

    /// <summary>Kiểm tra người duyệt độc lập, đúng phạm vi, quyền và thời hạn.</summary>
    /// <param name="approver">Bổ nhiệm duy nhất của người đang duyệt.</param>
    /// <param name="row">Điều kiện cấp đã lưu.</param>
    /// <param name="ledger">Sổ dùng để đối chiếu cấp trên của người duyệt.</param>
    public bool CanApprove(AuthorityGrant approver, AuthorityGrant row, AuthorityLedger? ledger) =>
        row.Issued is { } issuer && !approver.SamePerson(issuer.AccountId, issuer.StaffId) &&
        !approver.SamePerson(row.AccountId, row.StaffId) && approver.Covers(row.Scope) &&
        !CandidateIsUpstream(approver, row, ledger) && row.ValidUntil <= approver.ValidUntil &&
        (row.IsClinical ? approver.Has(AuthorityPower.ApprovePersonnel) && approver.IsClinical :
         row.IsNursing ? (approver.Has(AuthorityPower.ApproveNursing) && approver.IsNursing) ||
             (approver.Has(AuthorityPower.ApprovePersonnel) && approver.IsClinical) :
         approver.Has(AuthorityPower.ManageAccounts) && approver.Role is AuthorityRole.Owner or AuthorityRole.Administrator);

    /// <summary>Kiểm tra Officer có thể đưa đề nghị đã duyệt vào hiệu lực.</summary>
    /// <param name="officer">Bổ nhiệm có quyền kích hoạt trong đơn vị.</param>
    /// <param name="row">Bản ghi đã được người duyệt độc lập xác nhận.</param>
    public static bool CanActivate(AuthorityGrant officer, AuthorityGrant row) =>
        row.Issued is { } issued && row.Approval is { } approval &&
        officer.Role == AuthorityRole.Officer && officer.Has(AuthorityPower.Activate) &&
        officer.Covers(row.Scope) && row.ValidUntil <= officer.ValidUntil &&
        !officer.SamePerson(row.AccountId, row.StaffId) &&
        !officer.SamePerson(issued.AccountId, issued.StaffId) &&
        !officer.SamePerson(approval.AccountId, approval.StaffId);

    private bool CandidateIsUpstream(AuthorityGrant actor, AuthorityGrant candidate, AuthorityLedger? ledger)
    {
        var seen = new HashSet<Guid> { actor.Id };
        for (var parent = actor.Issued; parent is not null; parent = Find(parent.AppointmentId, ledger)?.Issued)
        {
            if (!seen.Add(parent.AppointmentId) || seen.Count > 32 || candidate.SamePerson(parent.AccountId, parent.StaffId)) return true;
        }
        return false;
    }

    /// <summary>Kiểm tra người cấp hoặc người quản lý đủ quyền thu hồi trong đơn vị.</summary>
    /// <param name="actor">Bổ nhiệm dùng cho quyết định thu hồi.</param>
    /// <param name="row">Bổ nhiệm sẽ bị thu hồi.</param>
    /// <param name="ledger">Sổ bổ nhiệm dùng để chặn thu hồi quyền cấp trên.</param>
    public bool CanRevoke(AuthorityGrant actor, AuthorityGrant row, AuthorityLedger ledger) =>
        row.Issued is { } issuer && !actor.SamePerson(row.AccountId, row.StaffId) && actor.Covers(row.Scope) &&
        (actor.Role == AuthorityRole.Owner || actor.Id == issuer.AppointmentId ||
            actor.Role == AuthorityRole.Administrator && actor.Has(AuthorityPower.AppointOfficer) && row.Role == AuthorityRole.Officer ||
            actor.Role == AuthorityRole.ClinicalLeader && actor.Has(AuthorityPower.AppointClinical) && row.IsClinical && !row.IsRootRole ||
            actor.Role == AuthorityRole.DirectorOfNursing && actor.Has(AuthorityPower.AppointNursing) && row.IsNursing && !row.IsRootRole) &&
        !CandidateIsUpstream(actor, row, ledger);

    public static AuthorityPower RolePowers(AuthorityRole role) => role switch
    {
        AuthorityRole.Owner => AuthorityPower.AppointAdmin | AuthorityPower.ManageAccounts | AuthorityPower.TransferOwner |
            AuthorityPower.AppointOversight | AuthorityPower.AppointTechnical | AuthorityPower.AppointLeaders |
            AuthorityPower.ManageTransition,
        AuthorityRole.TransferVerifier => AuthorityPower.VerifyOwnerTransfer,
        AuthorityRole.RecoveryAuthority => AuthorityPower.RecoverOwner,
        AuthorityRole.ClinicalLeader => AuthorityPower.AppointClinical | AuthorityPower.Sponsor | AuthorityPower.ConfirmRoomRemap |
            AuthorityPower.ReviewEmergency | AuthorityPower.EmergencyRead,
        AuthorityRole.Administrator => AuthorityPower.AppointOfficer | AuthorityPower.ManageAccounts | AuthorityPower.ManageTransition,
        AuthorityRole.Officer => AuthorityPower.Activate,
        AuthorityRole.ClinicalApprover => AuthorityPower.ApproveImaging | AuthorityPower.ApprovePersonnel,
        AuthorityRole.AttendingDoctor or AuthorityRole.ResidentDoctor =>
            AuthorityPower.Sponsor | AuthorityPower.WriteObservation | AuthorityPower.EmergencyRead,
        AuthorityRole.DirectorOfNursing => AuthorityPower.AppointNursing | AuthorityPower.SponsorNursing |
            AuthorityPower.ApproveNursing | AuthorityPower.ConfirmRoomRemap | AuthorityPower.EmergencyRead,
        AuthorityRole.WardNurseManager => AuthorityPower.SponsorNursing | AuthorityPower.ApproveNursing |
            AuthorityPower.ConfirmRoomRemap | AuthorityPower.EmergencyRead,
        AuthorityRole.ChargeNurse => AuthorityPower.SponsorNursing | AuthorityPower.ApproveNursing | AuthorityPower.EmergencyRead,
        AuthorityRole.StaffNurse => AuthorityPower.EmergencyRead,
        AuthorityRole.PrivacyOfficer or AuthorityRole.PrivacyAlternate =>
            AuthorityPower.AuthorizeInvestigation | AuthorityPower.ReviewEmergency,
        AuthorityRole.AccessAuditor => AuthorityPower.AuditAccess,
        AuthorityRole.QualityAnalyst => AuthorityPower.ViewAggregate,
        AuthorityRole.ExecutiveViewer => AuthorityPower.ViewExecutiveSummary,
        AuthorityRole.ItManager => AuthorityPower.AuthorizeMaintenance,
        AuthorityRole.ServerAdministrator => AuthorityPower.MaintainHost,
        AuthorityRole.DatabaseAdministrator => AuthorityPower.MaintainDatabase,
        AuthorityRole.DeviceTechnician => AuthorityPower.ManageDevices,
        _ => AuthorityPower.None
    };

    private static Dictionary<Guid, AuthorityGrant> ReadRoots(IConfiguration configuration)
    {
        var result = new Dictionary<Guid, AuthorityGrant>();
        foreach (var row in configuration.GetSection("ScopedAuthority:Roots").GetChildren())
        {
            if (!Guid.TryParseExact(row.Key, "N", out var id) || !int.TryParse(row["AccountId"], out var account) ||
                !Enum.TryParse<AuthorityRole>(row["Role"], out var role) || role.ToString() != row["Role"] ||
                role is not (AuthorityRole.Owner or AuthorityRole.ClinicalLeader or AuthorityRole.DirectorOfNursing or
                    AuthorityRole.TransferVerifier or AuthorityRole.RecoveryAuthority) ||
                !TryUtc(row["ValidFrom"], out var start) || !TryUtc(row["ValidUntil"], out var end)) continue;
            var root = new AuthorityGrant(id, account, row["StaffId"] ?? "", role, row["Scope"] ?? "",
                RolePowers(role), AuthorityPower.None, AuthorityKind.Appointment, start, end);
            if (ValidTerms(root)) result.Add(id, root);
        }
        // Bổ nhiệm Owner gốc chỉ đại diện một người trong pilot.
        var owners = result.Values.Where(item => item.Role == AuthorityRole.Owner).Select(item => item.Id).ToArray();
        if (owners.Length > 1)
            foreach (var owner in owners) result.Remove(owner);
        return result;
    }

    private static bool TryUtc(string? value, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out time) &&
        time.Offset == TimeSpan.Zero && (value!.EndsWith('Z') || value.EndsWith("+00:00", StringComparison.Ordinal));

    private static Dictionary<string, Person> ReadPeople(IConfiguration configuration)
    {
        var result = new Dictionary<string, Person>(StringComparer.Ordinal);
        foreach (var row in configuration.GetSection("ScopedAuthority:People").GetChildren())
        {
            if (!Validation.IsStaffId(row.Key) || !int.TryParse(row["AccountId"], out var id) || id <= 0) continue;
            var scopes = row.GetSection("Scopes").GetChildren().Select(entry => entry.Value ?? "").ToArray();
            if (scopes.Length > 0 && scopes.All(scope => scope == "*" || ValidScope(scope)))
                result.Add(row.Key, new(id, scopes));
        }
        return result;
    }
}

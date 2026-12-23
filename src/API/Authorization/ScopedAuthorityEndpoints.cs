// Tuyen quan tri bo nhiem theo pham vi (/api/admin/authority/appointments/*) va diem noi toan bo nhom tuyen ScopedAuthority:
// - Gan OwnerContinuityEndpoints, EmergencyAccessEndpoints, OversightEndpoints, MaintenanceEndpoints, DeviceLifecycleEndpoints, TransitionEndpoints;
// - Moi thao tac quan tri yeu cau dung mot tieu de X-Authority-Appointment hop le, khop pham vi va chuoi bo nhiem con hieu luc.
using System.Text.Json.Serialization;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalApi;

/// <summary>Đề nghị cấp một bổ nhiệm hoặc ủy quyền theo phạm vi đơn vị.</summary>
/// <param name="TargetStaffId">Mã tra cứu người nhận trong nguồn danh tính đã xác minh.</param>
/// <param name="Role">Vai trò cần cấp theo danh mục của máy chủ.</param>
/// <param name="Capabilities">Các quyền cần cấp, phân cách bằng dấu phẩy.</param>
/// <param name="Delegable">Các quyền được cấp tiếp, là tập con của quyền cần cấp.</param>
/// <param name="Scope">Một đơn vị đã được xác minh cho người nhận.</param>
/// <param name="ValidUntil">Hạn UTC hữu hạn, nằm trong thời hạn của bổ nhiệm cha.</param>
/// <param name="Kind">Appointment hoặc Delegation.</param>
/// <param name="Reissues">Khóa bổ nhiệm cũ đã mất hiệu lực, nếu đây là lần cấp lại.</param>
/// <param name="ValidFrom">Thời điểm bắt đầu quyền tạm thời.</param>
/// <param name="Reason">Lý do cấp quyền tạm thời.</param>
/// <param name="DepartmentCode">Mã khoa được phép bổ nhiệm, nếu cung cấp phải trùng khớp với Scope.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record AuthorityRequest(string? TargetStaffId, string Role, string Capabilities, string Delegable,
    string Scope, DateTimeOffset ValidUntil, string Kind, Guid? Reissues,
    DateTimeOffset? ValidFrom = null, string? Reason = null, string? DepartmentCode = null);

internal static class ScopedAuthorityEndpoints
{
    internal static bool CanManageTarget(ScopedAuthority authority, AuthorityLedger? ledger, AuthorityGrant actor, User target, bool delete)
    {
        var scopes = authority.Scopes(target);
        return scopes.Length > 0 && scopes.All(actor.Covers) && !actor.SamePerson(target.UserId, target.StaffId)
            && !authority.IsRootPerson(target, ledger)
            && (actor.Role == AuthorityRole.Owner || !authority.IsProtectedTarget(target, ledger))
            && (!delete || !authority.HasProtectedAppointment(target, ledger));
    }

    public static async Task<IResult> ListAccounts(HttpContext ctx, IUserRepository users, bool scoped)
    {
        var authority = ctx.RequestServices.GetRequiredService<ScopedAuthority>();
        var ledger = scoped ? await authority.ReadAsync(ctx.RequestAborted) : null;
        var actor = scoped ? await authority.ActorAsync(ctx, ledger) : null;
        if (scoped && actor?.Has(AuthorityPower.ManageAccounts) != true) return Forbidden();
        var rows = new List<ManagedAccountSummary>();
        foreach (var u in await users.GetAccountsAsync())
        {
            if (scoped && !CanManageTarget(authority, ledger, actor!, u, false)) continue;
            rows.Add(new(u.UserId, u.StaffId, u.FullName, u.Email, u.Phone ?? "", u.Department ?? "",
                u.IsAdmin ? "Admin" : u.ApprovedRole ?? u.RequestedRole ?? "",
                u.ApprovalStatus switch { "APPROVED" => "ACTIVE", "SUSPENDED" => "BLOCKED", _ => u.ApprovalStatus },
                u.IsAdmin, u.CreatedAt, u.LastLogin, CanSuspend: scoped || !u.IsAdmin,
                CanDelete: scoped && CanManageTarget(authority, ledger, actor!, u, true)));
        }
        return Results.Ok(rows);
    }

    public static async Task<IResult> ListAccountActivity(HttpContext context, IOperationsRepository repository,
        ScopedAuthority authority, bool scoped, long? id)
    {
        if (id is <= 0) return Results.BadRequest();
        if (repository is not IScopedAccountRepository accounts || context.Items["AuthenticatedUser"] is not User user)
            return Results.StatusCode(503);

        var cancellationToken = context.RequestAborted;
        if (!scoped)
            return Results.Ok(await accounts.ReadOwnAccountActivity(user, null, id, cancellationToken));

        // The authenticated admin group already holds the scoped authority lock.
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor?.Has(AuthorityPower.ManageAccounts) != true) return Forbidden();
        return Results.Ok(await accounts.ReadOwnAccountActivity(user, actor.Id, id, cancellationToken));
    }

    private static IResult Forbidden() => Results.StatusCode(403);

    public static void Map(RouteGroupBuilder admin)
    {
        var group = admin.MapGroup("/authority");
        OwnerContinuityEndpoints.Map(group);
        EmergencyAccessEndpoints.MapAdmin(admin);
        OversightEndpoints.Map(admin);
        MaintenanceEndpoints.Map(admin);
        DeviceLifecycleEndpoints.Map(admin);
        TransitionEndpoints.Map(admin);
        var appointments = group.MapGroup("/appointments");
        appointments.MapGet("", ListAsync);
        appointments.MapGet("/{id:guid}", GetAsync);
        appointments.MapPost("", IssueAsync);
        appointments.MapPost("/{id:guid}/{operation}", DecideAsync);
    }

    /// <summary>Liệt kê lịch sử bổ nhiệm trong phạm vi của bổ nhiệm đang dùng.</summary>
    /// <param name="context">Phiên xác thực và bổ nhiệm được chọn ở tiêu đề.</param>
    /// <param name="authority">Nguồn kiểm tra bổ nhiệm và sổ quyết định.</param>
    /// <param name="cancellationToken">Tín hiệu hủy yêu cầu.</param>
    private static async Task<IResult> ListAsync(HttpContext context, ScopedAuthority authority, CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null) return Forbidden();
        var rows = new List<object>();
        foreach (var row in ledger?.Grants.Values.AsEnumerable().OrderBy(grant => grant.ValidFrom) ?? Enumerable.Empty<AuthorityGrant>())
        {
            if (CanView(actor, row)) rows.Add(await ViewAsync(authority, ledger, row));
        }
        return Results.Ok(rows);
    }

    /// <summary>Đọc điều kiện bất biến và trạng thái hiệu lực của một bản ghi cụ thể.</summary>
    /// <param name="id">Khóa bản ghi cần kiểm tra trước khi ra quyết định.</param>
    /// <param name="context">Phiên hiện tại và bổ nhiệm được chọn.</param>
    /// <param name="authority">Nguồn kiểm tra phạm vi và đọc sổ bổ nhiệm.</param>
    /// <param name="cancellationToken">Tín hiệu hủy yêu cầu.</param>
    private static async Task<IResult> GetAsync(Guid id, HttpContext context, ScopedAuthority authority,
        CancellationToken cancellationToken)
    {
        var ledger = await authority.ReadAsync(cancellationToken);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null) return Forbidden();
        var row = authority.Find(id, ledger);
        return row is not null && CanView(actor, row) ? Results.Ok(await ViewAsync(authority, ledger, row)) : Results.NotFound();
    }

    private static bool CanView(AuthorityGrant actor, AuthorityGrant row) =>
        actor.Covers(row.Scope) && (actor.SamePerson(row.AccountId, row.StaffId) ||
            (actor.Powers & (AuthorityPower.AppointAdmin | AuthorityPower.AppointOfficer | AuthorityPower.AppointClinical |
                AuthorityPower.ApprovePersonnel | AuthorityPower.Activate | AuthorityPower.ManageAccounts |
                AuthorityPower.AppointNursing | AuthorityPower.ApproveNursing | AuthorityPower.AppointLeaders |
                AuthorityPower.AppointOversight | AuthorityPower.AppointTechnical)) != 0);

    private static async Task<object> ViewAsync(ScopedAuthority authority, AuthorityLedger? ledger, AuthorityGrant row) =>
        new { grant = row, effective = await authority.ResolveAsync(row.Id, ledger) is not null };

    /// <summary>Lưu đúng điều kiện cấp mới, kèm bổ nhiệm cha và bằng chứng cấp lại nếu có.</summary>
    /// <param name="input">Điều kiện được đề nghị, không chứa danh tính người ra quyết định.</param>
    /// <param name="context">Phiên và bổ nhiệm đang được người cấp sử dụng.</param>
    /// <param name="authority">Bộ kiểm tra phạm vi và kho quyết định.</param>
    /// <param name="users">Kho tra cứu mã nhân viên người nhận.</param>
    /// <param name="clock">Đồng hồ tin cậy để ghi thời điểm cấp.</param>
    /// <param name="cancellationToken">Tín hiệu hủy yêu cầu.</param>
    private static Task<IResult> IssueAsync(AuthorityRequest input, HttpContext context, ScopedAuthority authority,
        IUserRepository users, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (input.TargetStaffId is not { } targetStaffId || !Validation.IsStaffId(targetStaffId) ||
            !ScopedAuthority.ValidIssueScope(input.Scope, input.DepartmentCode) ||
            !Enum.TryParse<AuthorityKind>(input.Kind, out var kind) || kind.ToString() != input.Kind ||
            !Enum.TryParse<AuthorityRole>(input.Role, out var role) || role.ToString() != input.Role ||
            kind != AuthorityKind.Acting && input.ValidFrom is not null ||
            kind == AuthorityKind.Acting && (string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500))
            return Task.FromResult(Results.BadRequest());
        if (!ParsePowers(input.Capabilities, out var powers) || !ParsePowers(input.Delegable, out var delegable))
            return Task.FromResult(Results.BadRequest());

        return authority.ChangeAsync(async ledger =>
        {
            var actor = await authority.ActorAsync(context, ledger);
            if (actor is null || await users.FindAsync(targetStaffId) is not { } person || person.StaffId != targetStaffId)
                return (null, Forbidden());
            var now = clock.GetUtcNow();
            var validFrom = kind == AuthorityKind.Acting && input.ValidFrom is { } requestedFrom ? requestedFrom.ToUniversalTime() : now;
            if (kind == AuthorityKind.Acting && (validFrom < now || (input.ValidFrom is { } raw && raw.Offset != TimeSpan.Zero)))
                return (null, Forbidden());
            var row = new AuthorityGrant(Guid.NewGuid(), person.UserId, person.StaffId, role, input.Scope, powers, delegable, kind,
                validFrom, input.ValidUntil, Issued: AuthorityDecision.From(actor, now), Reissues: input.Reissues, Reason: input.Reason?.Trim());
            if (!ScopedAuthority.ValidTerms(row) || !authority.Eligible(row, person) || !ScopedAuthority.CanIssue(actor, row))
                return (null, Forbidden());
            var matching = ledger.Grants.Values.Where(grant => SameTerms(grant, row) &&
                (kind != AuthorityKind.Acting || (grant.ValidUntil > row.ValidFrom && grant.ValidFrom < row.ValidUntil))).ToArray();
            if (matching.Any(grant => !authority.PermanentlyLost(grant, ledger)) ||
                (input.Reissues is { } oldId ? !ledger.Grants.Values.Any(grant => SameTerms(grant, row) && grant.Id == oldId) : matching.Length > 0))
                return (null, Results.Conflict());
            ledger.Grants.Add(row.Id, row);
            return (ledger, Results.Created($"/api/admin/authority/appointments/{row.Id}", new { row.Id, pending = row.NeedsApproval }));
        }, cancellationToken);
    }

    /// <summary>Duyệt, kích hoạt hoặc thu hồi đúng bản ghi đã cấp.</summary>
    /// <param name="id">Khóa bản ghi lưu điều kiện bất biến.</param>
    /// <param name="operation">Bước approve, activate hoặc revoke.</param>
    /// <param name="context">Phiên và bổ nhiệm đang được dùng để ra quyết định.</param>
    /// <param name="authority">Bộ kiểm tra hiệu lực và chuỗi quyết định.</param>
    /// <param name="users">Kho xác minh lại người nhận với trạng thái mới nhất.</param>
    /// <param name="clock">Đồng hồ ghi thời gian quyết định theo UTC.</param>
    /// <param name="cancellationToken">Tín hiệu hủy yêu cầu.</param>
    private static Task<IResult> DecideAsync(Guid id, string operation, HttpContext context, ScopedAuthority authority,
        IUserRepository users, TimeProvider clock, CancellationToken cancellationToken) =>
        authority.ChangeAsync(async ledger =>
        {
            var actor = await authority.ActorAsync(context, ledger);
            if (actor is null) return (null, Forbidden());
            if (!ledger.Grants.TryGetValue(id, out var row) || operation is not ("approve" or "activate" or "revoke"))
                return (null, Results.NotFound());
            if (!actor.Covers(row.Scope)) return (null, Forbidden());
            var now = clock.GetUtcNow();
            var decision = AuthorityDecision.From(actor, now);
            if (operation == "revoke")
            {
                if (!authority.CanRevoke(actor, row, ledger)) return (null, Forbidden());
                if (row.Revocation is not null) return (null, Results.Conflict());
                return Save(row with { Revocation = decision });
            }

            bool activeOrUpcoming = row.Revocation is null && now < row.ValidUntil &&
                (row.Kind == AuthorityKind.Acting || row.ValidFrom <= now);
            if (!activeOrUpcoming || !row.NeedsApproval || row.Issued is not { } issuance ||
                await authority.ResolveAsync(issuance.AppointmentId, ledger) is not { } issuer ||
                !ScopedAuthority.CanIssue(issuer, row) || !ScopedAuthority.ValidTerms(row) ||
                !ScopedAuthority.Matches(issuance, issuer) ||
                (row.Kind == AuthorityKind.Acting ? issuance.At > row.ValidFrom : issuance.At != row.ValidFrom) ||
                await users.FindAsync(row.StaffId) is not { } person || person.UserId != row.AccountId ||
                person.StaffId != row.StaffId || !authority.Eligible(row, person))
                return (null, Forbidden());

            if (operation == "approve")
            {
                if (!authority.CanApprove(actor, row, ledger)) return (null, Forbidden());
                if (row.Approval is not null || row.Activation is not null) return (null, Results.Conflict());
                return Save(row with { Approval = decision });
            }

            if (row.Approval is not { } approval) return (null, Results.Conflict());
            if (!ScopedAuthority.CanActivate(actor, row) || now < approval.At || approval.At < issuance.At ||
                await authority.ResolveAsync(approval.AppointmentId, ledger) is not { } approver ||
                !ScopedAuthority.Matches(approval, approver) || !authority.CanApprove(approver, row, ledger))
                return (null, Forbidden());
            if (row.Activation is not null) return (null, Results.Conflict());
            return Save(row with { Activation = decision });

            (AuthorityLedger?, IResult) Save(AuthorityGrant changed)
            {
                var savedNow = clock.GetUtcNow();
                if (!actor.Current(savedNow) || (operation != "revoke" &&
                    !(row.Revocation is null && savedNow < row.ValidUntil && (row.Kind == AuthorityKind.Acting || row.ValidFrom <= savedNow))))
                    return (null, Forbidden());
                ledger.Grants[id] = changed;
                return (ledger, Results.Ok(new { id, operation }));
            }
        }, cancellationToken);

    /// <summary>Kiểm tra toàn bộ phạm vi người nhận trước khi đổi trạng thái tài khoản hoặc thu hồi phiên.</summary>
    /// <param name="staffId">Mã nhân viên đích đã qua cú pháp của tuyến hiện có.</param>
    /// <param name="action">Thao tác quản trị tài khoản được tuyến chọn.</param>
    /// <param name="context">Phiên và duy nhất một bổ nhiệm của quản trị viên.</param>
    /// <param name="repository">Kho áp dụng TokenVersion cùng nhật ký bảo mật.</param>
    public static async Task<IResult> AccountAsync(string staffId, string action, HttpContext context, IOperationsRepository repository)
    {
        var authority = context.RequestServices.GetRequiredService<ScopedAuthority>();
        var ledger = await authority.ReadAsync(context.RequestAborted);
        var actor = await authority.ActorAsync(context, ledger);
        if (actor is null || !actor.Has(AuthorityPower.ManageAccounts) ||
            await context.RequestServices.GetRequiredService<IUserRepository>().FindAsync(staffId) is not { } target ||
            target.StaffId != staffId || !CanManageTarget(authority, ledger, actor, target, action == "delete"))
            return Forbidden();
        if (repository is not IScopedAccountRepository accounts) return Results.StatusCode(503);
        if (!actor.Current(context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow())) return Forbidden();
        var user = (User)context.Items["AuthenticatedUser"]!;
        bool changed = await accounts.ChangeScopedAccount(user, target, action, actor.Id);
        return changed ? Results.Ok(new ApiResult(true, action == "delete" ? "Đã xóa tài khoản." : "Đã cập nhật tài khoản.")) :
            Results.Conflict(new ApiResult(false, "Không thể thực hiện thay đổi này."));
    }

    /// <summary>Kiểm tra bổ nhiệm quản trị được chọn cho hành động hướng đến bệnh nhân và nhân viên.</summary>
    /// <param name="context">Phiên và bổ nhiệm đã chọn.</param>
    /// <param name="authority">Nguồn xác minh bổ nhiệm và phạm vi nhân viên.</param>
    /// <param name="users">Kho tra cứu đích theo mã nhân viên.</param>
    /// <param name="staffId">Nhân viên đích của thao tác.</param>
    /// <param name="scope">Đơn vị đã xác minh của bệnh nhân nếu thao tác áp dụng cho một bệnh nhân.</param>
    public static async Task<AuthorityGrant?> ClinicalAdminAsync(HttpContext context, ScopedAuthority authority,
        IUserRepository users, string staffId, string? scope)
    {
        var actor = await authority.ActorAsync(context, await authority.ReadAsync(context.RequestAborted));
        if (actor is null || !actor.Has(AuthorityPower.ManageAccounts) ||
            await users.FindAsync(staffId) is not { } target || target.StaffId != staffId ||
            actor.SamePerson(target.UserId, target.StaffId)) return null;
        var scopes = authority.Scopes(target);
        return (scope is null ? scopes.Any(actor.Covers) : actor.Covers(scope) && scopes.Contains(scope, StringComparer.Ordinal))
            ? actor : null;
    }

    /// <summary>Kiểm tra nhanh người gọi có ít nhất một bổ nhiệm quản lý tài khoản hợp lệ trước khi tra đích.</summary>
    public static async Task<bool> HasManageAccountsAsync(HttpContext context, ScopedAuthority authority)
    {
        var actor = await authority.ActorAsync(context, await authority.ReadAsync(context.RequestAborted));
        return actor is not null && actor.Has(AuthorityPower.ManageAccounts);
    }

    private static bool SameTerms(AuthorityGrant old, AuthorityGrant row) =>
        old.AccountId == row.AccountId && old.StaffId == row.StaffId && old.Scope == row.Scope &&
        old.Role == row.Role && old.Kind == row.Kind && old.Powers == row.Powers && old.Delegable == row.Delegable;

    private static bool ParsePowers(string? value, out AuthorityPower powers)
    {
        powers = AuthorityPower.None;
        if (value is null) return false;
        var names = value.Split(',', StringSplitOptions.TrimEntries);
        if (names.Length > 32 || names.Contains("None") && names.Length > 1) return false;
        foreach (var name in names)
        {
            if (!Enum.TryParse<AuthorityPower>(name, out var power) || !Enum.IsDefined(power) ||
                power.ToString() != name || (power != AuthorityPower.None && (powers & power) != 0)) return false;
            powers |= power;
        }
        return true;
    }
}

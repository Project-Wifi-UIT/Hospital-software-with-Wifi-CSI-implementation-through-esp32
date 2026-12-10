// Phan giai phan cong cham soc benh nhan theo che do Phase 2 hoac ScopedAuthority (22 vai tro).
// Ho tro doc lap tung quyen ReadImaging, Write, Read, Update, ReadHistory, ban giao (HandoverEndsAt)
// va chan ngay khi tai khoan dang o trang thai cho xac minh chuyen doi (PendingVerification).
using HospitalUsers.Data;
using HospitalUsers.Models;
using System.Globalization;

namespace HospitalApi;

// Mỗi đề nghị lưu nguyên điều kiện, bổ nhiệm nhận quyền và lịch sử quyết định dưới khóa bệnh nhân.
internal sealed record StoredImagingAssignment(string PatientId, string HospitalPatientId, string? DicomPatientId, ImagingAssignmentTerms Terms,
    Guid RecipientAppointment, AssignmentState State, AssignmentRevocation? Revoked = null, string? OrganizationScope = null,
    DateTimeOffset? HandoverEndsAt = null, Guid? HandoverId = null)
{
    public bool Matches(ClinicalPatient patient, bool scoped) => PatientId == patient.PatientId && HospitalPatientId == patient.HospitalPatientId &&
        DicomPatientId == patient.DicomPatientId && Terms.PatientScope == patient.Scope &&
        (scoped ? OrganizationScope is not null && OrganizationScope == patient.OrganizationScope : OrganizationScope is null);
}
internal sealed record AssignmentRevocation(int AccountId, string StaffId, DateTimeOffset At, Guid? AppointmentId = null);

internal sealed record StoredPatientHandover(Guid Id, string PatientId, Guid OutgoingAssignmentId, ImagingAssignmentTerms IncomingTerms,
    DateTimeOffset OutgoingEndsAt, Guid IncomingRecipientAppointment, string? OverlapReason, bool OverlapApproved,
    AssignmentState State, string? OrganizationScope = null);

internal sealed class AssignmentAuthority(IConfiguration configuration, IUserRepository users, TimeProvider clock, bool enabled,
    ScopedAuthority scoped)
{
    internal static readonly string[] CarePermissions = ["ReadImaging", "Write", "Read", "Update", "ReadHistory"];
    public bool Enabled { get; } = enabled;
    public bool Scoped => scoped.Enabled;

    public Task<bool> IsPendingVerificationAsync(string staffId, CancellationToken cancellationToken = default) =>
        Scoped ? scoped.IsPendingVerificationAsync(staffId, cancellationToken) : Task.FromResult(false);

    /// <summary>Phân giải bổ nhiệm cho đúng bệnh nhân bằng nguồn thẩm quyền đang được bật.</summary>
    /// <param name="id">Khóa tra cứu, không phải bằng chứng về quyền.</param>
    /// <param name="patient">Bệnh nhân và đơn vị đã tra trên máy chủ.</param>
    /// <param name="permission">Thao tác đang xin phân công để kiểm tra quyền duyệt tương ứng.</param>
    public async Task<VerifiedAssignmentAppointment?> ResolveAsync(Guid id, ClinicalPatient patient, string permission = "ReadImaging")
    {
        if (!Scoped) return await ResolveConfiguredAsync(id, patient.Scope);
        if (patient.OrganizationScope is not { } scope ||
            await scoped.ResolveAsync(id, await scoped.ReadAsync(default)) is not { } grant || !grant.Covers(scope)) return null;
        var role = grant.Role switch
        {
            AuthorityRole.ClinicalLeader => AssignmentRole.MedicalDirector,
            AuthorityRole.ClinicalApprover => AssignmentRole.DepartmentChief,
            AuthorityRole.AttendingDoctor => AssignmentRole.AttendingDoctor,
            AuthorityRole.ResidentDoctor => AssignmentRole.ResidentDoctor,
            AuthorityRole.Officer => AssignmentRole.StaffAccessOfficer,
            _ => AssignmentRole.Other
        };
        if (role == AssignmentRole.Other) return null;
        var capabilities = AssignmentCapability.None;
        if (grant.Has(AuthorityPower.Sponsor)) capabilities |= AssignmentCapability.Sponsor;
        if (grant.Has(AuthorityPower.ApproveImaging) || (permission != "ReadImaging" && grant.Has(AuthorityPower.ApprovePersonnel)))
            capabilities |= AssignmentCapability.Approve;
        if (grant.Has(AuthorityPower.Activate)) capabilities |= AssignmentCapability.Activate;
        return new(grant.Id, grant.AccountId, grant.StaffId, patient.Scope, role, capabilities, true,
            grant.Activation?.At ?? grant.ValidFrom, grant.ValidUntil);
    }

    private async Task<VerifiedAssignmentAppointment?> ResolveConfiguredAsync(Guid id, Guid scope)
    {
        if (id == Guid.Empty) return null;
        var row = configuration.GetSection($"Clinical:Phase2:Appointments:{id:N}");
        if (!bool.TryParse(row["Verified"], out var verified) || !verified ||
            !bool.TryParse(row["Revoked"], out var revoked) || revoked ||
            !Guid.TryParse(row["PatientScope"], out var bound) || bound != scope ||
            !int.TryParse(row["AccountId"], out var account) || row["StaffId"] is not { } staff ||
            !HospitalUsers.Services.Validation.IsStaffId(staff) ||
            !Enum.TryParse<AssignmentRole>(row["Role"], out var role) || !Enum.IsDefined(role) ||
            !Enum.TryParse<AssignmentCapability>(row["Capabilities"], out var capabilities) ||
            (capabilities & ~(AssignmentCapability.Sponsor | AssignmentCapability.Approve | AssignmentCapability.Activate)) != 0 ||
            !Utc(row["ValidFrom"], out var start) || !Utc(row["ValidUntil"], out var end) || end == DateTimeOffset.MaxValue)
            return null;
        var user = await users.FindAsync(staff);
        if (user is not { ApprovalStatus: "APPROVED" } || user.UserId != account || user.StaffId != staff ||
            role != AssignmentRole.StaffAccessOfficer && (user.IsAdmin || user.ApprovedRole != "Doctor")) return null;
        var appointment = new VerifiedAssignmentAppointment(id, account, staff, scope, role, capabilities, true, start, end);
        return appointment.IsCurrentFor(scope, clock.GetUtcNow()) ? appointment : null;
    }

    private static bool Utc(string? input, out DateTimeOffset date) =>
        DateTimeOffset.TryParse(input, CultureInfo.InvariantCulture, DateTimeStyles.None, out date) &&
        date.Offset == TimeSpan.Zero && (input!.EndsWith('Z') || input.EndsWith("+00:00", StringComparison.Ordinal));

    /// <summary>Giới hạn hiệu lực theo bổ nhiệm ngắn nhất trong các bước đã ghi.</summary>
    /// <param name="row">Phân công và chuỗi quyết định lưu trong kho workflow.</param>
    /// <param name="patient">Bệnh nhân và đơn vị xác minh từ máy chủ.</param>
    public Task<DateTimeOffset> DecisionsValidUntilAsync(StoredImagingAssignment row, ClinicalPatient patient) =>
        DecisionsValidUntilAsync(row.Terms, row.State, patient);

    /// <summary>Giới hạn hiệu lực theo bổ nhiệm ngắn nhất của điều kiện và chuỗi quyết định.</summary>
    /// <param name="terms">Điều kiện phân công cần kiểm tra cửa sổ thời gian.</param>
    /// <param name="state">Chuỗi quyết định bảo trợ, duyệt và kích hoạt.</param>
    /// <param name="patient">Bệnh nhân và đơn vị xác minh từ máy chủ.</param>
    public async Task<DateTimeOffset> DecisionsValidUntilAsync(ImagingAssignmentTerms terms, AssignmentState state, ClinicalPatient patient)
    {
        var until = terms.EndsAt;
        foreach (var (decision, capability) in new[] { (state.Sponsorship, AssignmentCapability.Sponsor),
            (state.Approval, AssignmentCapability.Approve), (state.Activation, AssignmentCapability.Activate) })
        {
            if (decision is null) continue;
            var appointment = await ResolveAsync(decision.AppointmentId, patient, terms.Permission);
            if (appointment is null || appointment.AccountId != decision.AccountId || appointment.StaffId != decision.StaffId ||
                appointment.ValidFrom > decision.At || !appointment.Capabilities.HasFlag(capability) ||
                Scoped && (terms.StartsAt < appointment.ValidFrom || terms.EndsAt > appointment.ValidUntil) ||
                !(capability == AssignmentCapability.Activate ? appointment.Role == AssignmentRole.StaffAccessOfficer : appointment.IsClinical))
                return DateTimeOffset.MinValue;
            if (until > appointment.ValidUntil) until = appointment.ValidUntil;
        }
        return until;
    }

    public async Task<ClinicalGrant> EffectiveGrantAsync(ClinicalPatient patient, ClinicalPatientState? state, User doctor)
    {
        if (state is null || doctor is not { IsAdmin: false, ApprovedRole: "Doctor", ApprovalStatus: "APPROVED" } ||
            await IsPendingVerificationAsync(doctor.StaffId))
            return new(null);
        DateTimeOffset? readImaging = null, write = null, read = null, update = null, readHistory = null;
        var now = clock.GetUtcNow();
        foreach (var row in state.Assignments.Values)
        {
            var terms = row.Terms;
            if (row.Revoked is not null || row.State is not { Revision: 3, Sponsorship: not null, Approval: not null, Activation: not null } ||
                !row.Matches(patient, Scoped) ||
                (!Scoped && terms.Permission != "ReadImaging") ||
                (Scoped && !CarePermissions.Contains(terms.Permission, StringComparer.Ordinal)) ||
                terms.AccountId != doctor.UserId || terms.StaffId != doctor.StaffId) continue;
            var recipient = await ResolveAsync(row.RecipientAppointment, patient, terms.Permission);
            var end = await DecisionsValidUntilAsync(row, patient);
            if (row.HandoverEndsAt is { } handoverEnd && handoverEnd < end) end = handoverEnd;
            if (recipient is not { Role: AssignmentRole.AttendingDoctor or AssignmentRole.ResidentDoctor } ||
                recipient.AccountId != doctor.UserId || recipient.StaffId != doctor.StaffId ||
                recipient.ValidFrom > terms.StartsAt || terms.EndsAt > recipient.ValidUntil ||
                terms.StartsAt > now || now >= end) continue;
            switch (terms.Permission)
            {
                case "ReadImaging": readImaging = Max(readImaging, end); break;
                case "Write": write = Max(write, end); break;
                case "Read": read = Max(read, end); break;
                case "Update": update = Max(update, end); break;
                case "ReadHistory": readHistory = Max(readHistory, end); break;
            }
        }
        DateTimeOffset? latest = new[] { readImaging, write, read, update, readHistory }.Where(x => x is not null).Max();
        return new(latest, Write: write > now, Read: read > now, ReadImaging: readImaging > now,
            Update: update > now, ReadHistory: readHistory > now);

        static DateTimeOffset? Max(DateTimeOffset? current, DateTimeOffset candidate) =>
            current is null || current < candidate ? candidate : current;
    }
}

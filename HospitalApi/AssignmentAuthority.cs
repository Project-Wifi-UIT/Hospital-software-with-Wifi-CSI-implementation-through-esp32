using HospitalUsers.Data;
using HospitalUsers.Models;
using System.Globalization;

namespace HospitalApi;

// Mỗi đề nghị lưu nguyên điều kiện, bổ nhiệm nhận quyền và lịch sử quyết định dưới khóa bệnh nhân.
internal sealed record StoredImagingAssignment(string PatientId, string HospitalPatientId, string? DicomPatientId, ImagingAssignmentTerms Terms,
    Guid RecipientAppointment, AssignmentState State, AssignmentRevocation? Revoked = null)
{
    public bool Matches(ClinicalPatient patient) => PatientId == patient.PatientId && HospitalPatientId == patient.HospitalPatientId &&
        DicomPatientId == patient.DicomPatientId && Terms.PatientScope == patient.Scope;
}
internal sealed record AssignmentRevocation(int AccountId, string StaffId, DateTimeOffset At);

internal sealed class AssignmentAuthority(IConfiguration configuration, IUserRepository users, TimeProvider clock, bool enabled)
{
    public bool Enabled { get; } = enabled;

    /// <summary>Đọc bổ nhiệm gốc do máy chủ quản lý rồi đối chiếu tài khoản hiện hành.</summary>
    /// <param name="id">Khóa tra cứu, không phải bằng chứng về quyền.</param>
    /// <param name="scope">Bệnh nhân của yêu cầu hiện tại.</param>
    public async Task<VerifiedAssignmentAppointment?> ResolveAsync(Guid id, Guid scope)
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
    public async Task<DateTimeOffset> DecisionsValidUntilAsync(StoredImagingAssignment row)
    {
        var until = row.Terms.EndsAt;
        foreach (var (decision, capability) in new[] { (row.State.Sponsorship, AssignmentCapability.Sponsor),
            (row.State.Approval, AssignmentCapability.Approve), (row.State.Activation, AssignmentCapability.Activate) })
        {
            if (decision is null) continue;
            var appointment = await ResolveAsync(decision.AppointmentId, row.Terms.PatientScope);
            if (appointment is null || appointment.AccountId != decision.AccountId || appointment.StaffId != decision.StaffId ||
                appointment.ValidFrom > decision.At || !appointment.Capabilities.HasFlag(capability) ||
                !(capability == AssignmentCapability.Activate ? appointment.Role == AssignmentRole.StaffAccessOfficer : appointment.IsClinical))
                return DateTimeOffset.MinValue;
            if (until > appointment.ValidUntil) until = appointment.ValidUntil;
        }
        return until;
    }

    public async Task<ClinicalGrant> EffectiveGrantAsync(ClinicalPatient patient, ClinicalPatientState? state, User doctor)
    {
        DateTimeOffset? latest = null;
        if (state is null || doctor is not { IsAdmin: false, ApprovedRole: "Doctor", ApprovalStatus: "APPROVED" }) return new(null);
        foreach (var row in state.Assignments.Values)
        {
            var terms = row.Terms;
            if (row.Revoked is not null || row.State is not { Revision: 3, Sponsorship: not null, Approval: not null, Activation: not null } ||
                !row.Matches(patient) || terms.Permission != "ReadImaging" ||
                terms.AccountId != doctor.UserId || terms.StaffId != doctor.StaffId) continue;
            var recipient = await ResolveAsync(row.RecipientAppointment, patient.Scope);
            var end = await DecisionsValidUntilAsync(row);
            var now = clock.GetUtcNow();
            if (recipient is { Role: AssignmentRole.AttendingDoctor or AssignmentRole.ResidentDoctor } &&
                recipient.AccountId == doctor.UserId && recipient.StaffId == doctor.StaffId &&
                recipient.ValidFrom <= terms.StartsAt && terms.EndsAt <= recipient.ValidUntil &&
                terms.StartsAt <= now && now < end && (latest is null || latest < end)) latest = end;
        }
        return new(latest, ReadImaging: latest > clock.GetUtcNow());
    }
}

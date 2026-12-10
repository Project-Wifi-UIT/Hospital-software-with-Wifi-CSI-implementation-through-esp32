using HospitalUsers.Services;

namespace HospitalApi;

// Vai trò được chiếu từ bổ nhiệm đã xác minh; các vai trò ngoài phạm vi dùng Other.
internal enum AssignmentRole { Other, MedicalDirector, DepartmentChief, AttendingDoctor, ResidentDoctor, StaffAccessOfficer }
[Flags]
internal enum AssignmentCapability { None = 0, Sponsor = 1, Approve = 2, Activate = 4 }
internal enum AssignmentStep { Sponsor, Approve, Activate }

/// <summary>Bổ nhiệm do nguồn thẩm quyền tin cậy cung cấp riêng cho mỗi lần chuyển bước.</summary>
/// <param name="AppointmentId">Định danh bổ nhiệm đã xác minh.</param>
/// <param name="AccountId">Định danh tài khoản ổn định qua các bổ nhiệm của cùng người.</param>
/// <param name="StaffId">Mã nhân viên chính tắc gắn với tài khoản.</param>
/// <param name="PatientScope">Bệnh nhân nằm trong phạm vi đã được nguồn thẩm quyền phân giải.</param>
/// <param name="Role">Vai trò của chính bổ nhiệm này.</param>
/// <param name="Capabilities">Quyền cụ thể đã được cấp trong phạm vi trên.</param>
/// <param name="Current">Nguồn đã kiểm tra tài khoản, bổ nhiệm và chuỗi ủy quyền còn hiệu lực.</param>
/// <param name="ValidFrom">Đầu khoảng hiệu lực UTC, tính cả thời điểm này.</param>
/// <param name="ValidUntil">Cuối khoảng hiệu lực UTC, loại trừ thời điểm này.</param>
internal sealed record VerifiedAssignmentAppointment(Guid AppointmentId, int AccountId, string StaffId, Guid PatientScope,
    AssignmentRole Role, AssignmentCapability Capabilities, bool Current, DateTimeOffset ValidFrom, DateTimeOffset ValidUntil)
{
    /// <summary>Kiểm tra bổ nhiệm có hiệu lực cho bệnh nhân tại thời điểm quyết định.</summary>
    /// <param name="scope">Phạm vi bệnh nhân cần đối chiếu.</param>
    /// <param name="now">Thời điểm UTC của quyết định.</param>
    internal bool IsCurrentFor(Guid scope, DateTimeOffset now) =>
        Current && AppointmentId != Guid.Empty && AccountId > 0 && StaffId is not null && Validation.IsStaffId(StaffId)
        && scope != Guid.Empty && PatientScope == scope && ValidFrom.Offset == TimeSpan.Zero && ValidUntil.Offset == TimeSpan.Zero
        && ValidFrom != default && ValidFrom <= now && now < ValidUntil;

    internal bool IsClinical => Role is AssignmentRole.MedicalDirector or AssignmentRole.DepartmentChief
        or AssignmentRole.AttendingDoctor or AssignmentRole.ResidentDoctor;
}

/// <summary>Các điều kiện cố định mà người duyệt xác nhận cùng nhau.</summary>
/// <param name="PatientScope">Khóa phạm vi của bệnh nhân được phân công.</param>
/// <param name="AccountId">Khóa tài khoản của bác sĩ nhận quyền.</param>
/// <param name="StaffId">Mã nhân viên chính tắc của bác sĩ.</param>
/// <param name="Permission">Quyền được yêu cầu. Quy trình này dùng ReadImaging.</param>
/// <param name="StartsAt">Thời điểm UTC bắt đầu hiệu lực.</param>
/// <param name="EndsAt">Thời điểm UTC kết thúc hiệu lực.</param>
internal sealed record ImagingAssignmentTerms(Guid PatientScope, int AccountId, string StaffId, string Permission,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>Dấu vết của một bước được chấp nhận trong quy trình.</summary>
/// <param name="AccountId">Khóa tài khoản của người ra quyết định.</param>
/// <param name="StaffId">Mã nhân viên của người ra quyết định.</param>
/// <param name="AppointmentId">Khóa bổ nhiệm đã dùng để quyết định.</param>
/// <param name="At">Thời điểm UTC ra quyết định.</param>
internal sealed record AssignmentDecision(int AccountId, string StaffId, Guid AppointmentId, DateTimeOffset At);

/// <summary>Trạng thái hiện tại của một đề nghị phân công.</summary>
/// <param name="Revision">Phiên bản tăng thêm khi một bước được chấp nhận.</param>
/// <param name="CareNeed">Lý do chăm sóc mà người bảo trợ đã cung cấp.</param>
/// <param name="Sponsorship">Dấu vết bước bảo trợ.</param>
/// <param name="Approval">Dấu vết bước duyệt.</param>
/// <param name="Activation">Dấu vết bước kích hoạt.</param>
internal sealed record AssignmentState(int Revision = 0, string? CareNeed = null,
    AssignmentDecision? Sponsorship = null, AssignmentDecision? Approval = null, AssignmentDecision? Activation = null);

/// <summary>Quy trình nội bộ độc lập cho một phân công đọc ảnh của một bệnh nhân.</summary>
/// <param name="terms">Điều kiện gắn cố định với phân công.</param>
internal sealed class ClinicalAssignment(ImagingAssignmentTerms terms, AssignmentState? previous = null)
{
    private readonly object gate = new();
    private volatile AssignmentState state = previous ?? new();
    public ImagingAssignmentTerms Terms { get; } = terms;
    public AssignmentState State => state;

    /// <summary>Xác thực điều kiện và ghi một bước hợp lệ trong quy trình.</summary>
    /// <param name="step">Bước nghiệp vụ cần ghi nhận.</param>
    /// <param name="requested">Nội dung chính xác mà người thực hiện đang xác nhận.</param>
    /// <param name="expectedRevision">Phiên bản được người thực hiện xem trước khi quyết định.</param>
    /// <param name="actor">Bổ nhiệm hiện hành của người đã xác thực từ phiên máy chủ.</param>
    /// <param name="recipient">Bổ nhiệm hiện hành của bác sĩ nhận phân công.</param>
    /// <param name="now">Thời điểm quyết định theo đồng hồ UTC của máy chủ.</param>
    /// <param name="careNeed">Lý do chăm sóc do người bảo trợ ghi ở bước đầu.</param>
    public bool TryAdvance(AssignmentStep step, ImagingAssignmentTerms requested, int expectedRevision,
        VerifiedAssignmentAppointment actor, VerifiedAssignmentAppointment recipient, DateTimeOffset now, string? careNeed = null)
    {
        if (requested != Terms || Terms.Permission != "ReadImaging" || now.Offset != TimeSpan.Zero
            || Terms.StartsAt.Offset != TimeSpan.Zero || Terms.EndsAt.Offset != TimeSpan.Zero
            || requested.StartsAt.Offset != TimeSpan.Zero || requested.EndsAt.Offset != TimeSpan.Zero
            || Terms.StartsAt == default || Terms.EndsAt == DateTimeOffset.MaxValue
            || Terms.StartsAt >= Terms.EndsAt || now >= Terms.EndsAt
            || !actor.IsCurrentFor(Terms.PatientScope, now) || !recipient.IsCurrentFor(Terms.PatientScope, now)
            || recipient.Role is not (AssignmentRole.AttendingDoctor or AssignmentRole.ResidentDoctor)
            || recipient.AccountId != Terms.AccountId || recipient.StaffId != Terms.StaffId
            || Terms.StartsAt < recipient.ValidFrom || Terms.EndsAt > recipient.ValidUntil)
            return false;

        lock (gate)
        {
            if (state.Revision != expectedRevision) return false;
            var decision = new AssignmentDecision(actor.AccountId, actor.StaffId, actor.AppointmentId, now);
            switch (step)
            {
                case AssignmentStep.Sponsor when state.Sponsorship is null && actor.IsClinical
                    && actor.Capabilities.HasFlag(AssignmentCapability.Sponsor) && !string.IsNullOrWhiteSpace(careNeed):
                    state = state with { Revision = 1, CareNeed = careNeed, Sponsorship = decision };
                    return true;
                case AssignmentStep.Approve when state.Sponsorship is { } sponsor && state.Approval is null
                    && actor.IsClinical && actor.Capabilities.HasFlag(AssignmentCapability.Approve)
                    && now >= sponsor.At && actor.AccountId != sponsor.AccountId && actor.StaffId != sponsor.StaffId
                    && actor.AccountId != recipient.AccountId && actor.StaffId != recipient.StaffId:
                    state = state with { Revision = 2, Approval = decision };
                    return true;
                case AssignmentStep.Activate when state.Approval is { } approval && state.Activation is null
                    && now >= approval.At && actor.Role == AssignmentRole.StaffAccessOfficer
                    && actor.Capabilities.HasFlag(AssignmentCapability.Activate):
                    state = state with { Revision = 3, Activation = decision };
                    return true;
                default:
                    return false;
            }
        }
    }
}

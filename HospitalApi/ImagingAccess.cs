using HospitalUsers.Models;

namespace HospitalApi;

/// <summary>Ánh xạ định danh giữa Hospital App và FHIR.</summary>
/// <param name="PatientId">Mã bệnh nhân bệnh viện.</param>
/// <param name="FhirPatientId">Mã logic FHIR Patient gồm phần ID.</param>
/// <param name="DisplayName">Tên hiển thị trong danh sách bác sĩ được phép xem.</param>
public sealed record ImagingPatient(string PatientId, string FhirPatientId, string DisplayName);
/// <summary>Thông tin định danh tối thiểu để ghi nhật ký.</summary>
/// <param name="Operation">Mã thao tác.</param>
/// <param name="PatientId">Mã bệnh nhân, nếu đã xác thực cú pháp.</param>
/// <param name="StudyId">Mã ImagingStudy, nếu phù hợp với thao tác.</param>
/// <param name="ImageId">Mã ảnh công khai, nếu phù hợp với thao tác.</param>
public sealed record ImagingAudit(string Operation, string? PatientId = null, string? StudyId = null,
    string? ImageId = null);

/// <summary>Hợp đồng truy vấn phân công và ghi nhật ký trước khi phát dữ liệu.</summary>
public interface IImagingAccess
{
    /// <summary>Đọc danh sách đã phân công và ghi nhật ký.</summary>
    /// <param name="doctor">Bác sĩ trong phiên.</param>
    /// <param name="now">Mốc UTC kiểm tra hiệu lực.</param>
    /// <param name="limit">Số dòng tối đa.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    Task<IReadOnlyList<ImagingPatient>?> ReadPatients(User doctor, DateTimeOffset now, int limit, CancellationToken ct);
    /// <summary>Lấy ánh xạ khi bác sĩ còn phân công.</summary>
    /// <param name="doctor">Bác sĩ trong phiên.</param>
    /// <param name="patientId">Mã bệnh nhân.</param>
    /// <param name="now">Mốc UTC kiểm tra hiệu lực.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    Task<ImagingPatient?> FindAssignedPatient(User doctor, string patientId, DateTimeOffset now, CancellationToken ct);
    /// <summary>Kiểm tra lại quyền và ghi kết quả trong cùng giao dịch.</summary>
    /// <param name="doctor">Bác sĩ trong phiên.</param>
    /// <param name="expected">Ánh xạ đã được dùng để đọc dữ liệu.</param>
    /// <param name="now">Mốc UTC tại lần kiểm tra cuối.</param>
    /// <param name="audit">Định danh của thao tác.</param>
    /// <param name="outcome">Mã kết quả.</param>
    /// <param name="reason">Mã lý do nội bộ.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    Task<bool> CompleteRead(User doctor, ImagingPatient expected, DateTimeOffset now, ImagingAudit audit,
        string outcome, string reason, CancellationToken ct);
    /// <summary>Đọc ánh xạ qua phiên quản trị đã xác thực.</summary>
    /// <param name="admin">Quản trị viên trong phiên.</param>
    /// <param name="patientId">Mã bệnh nhân được tra cứu.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    Task<ImagingPatient?> ReadMapping(User admin, string patientId, CancellationToken ct);
    /// <summary>Ghi quyết định từ chối truy cập.</summary>
    /// <param name="actorId">Mã nội bộ của người dùng.</param>
    /// <param name="audit">Thao tác và các định danh.</param>
    /// <param name="reason">Mã lý do từ chối.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    Task AuditDenied(int actorId, ImagingAudit audit, string reason, CancellationToken ct);
}

/// <summary>Mô tả nghiên cứu nội bộ dùng để kiểm tra và trình bày.</summary>
/// <param name="Id">Mã logic ImagingStudy.</param>
/// <param name="Subject">Tham chiếu Patient từ FHIR.</param>
/// <param name="Started">Thời điểm bắt đầu, nếu biết.</param>
/// <param name="Modalities">Các mã phương thức chụp.</param>
/// <param name="Instance">Thông tin ảnh có thể hiển thị.</param>
public sealed record ImagingStudy(string Id, string Subject, DateTimeOffset? Started, string[] Modalities,
    DicomInstance? Instance);
/// <summary>Các UID dùng để xác định ảnh trong Orthanc.</summary>
/// <param name="StudyUid">Study Instance UID.</param>
/// <param name="SeriesUid">Series Instance UID.</param>
/// <param name="SopInstanceUid">SOP Instance UID.</param>
public sealed record DicomInstance(string StudyUid, string SeriesUid, string SopInstanceUid);

/// <summary>Hợp đồng đọc siêu dữ liệu FHIR và ảnh từ Orthanc.</summary>
public interface IImagingArchive
{
    /// <summary>Trả tối đa số bản ghi yêu cầu, theo ngày giảm dần và ID tăng dần.</summary>
    /// <param name="fhirPatientId">Mã logic Patient.</param>
    /// <param name="limit">Số nghiên cứu tối đa.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    Task<IReadOnlyList<ImagingStudy>> ListStudies(string fhirPatientId, int limit, CancellationToken ct);
    /// <summary>Đọc một nghiên cứu từ FHIR.</summary>
    /// <param name="studyId">Mã logic ImagingStudy.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    Task<ImagingStudy?> FindStudy(string studyId, CancellationToken ct);
    /// <summary>Lấy dữ liệu PNG của khung ảnh đầu.</summary>
    /// <param name="instance">Bộ UID xác định ảnh.</param>
    /// <param name="maxBytes">Giới hạn dung lượng.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    Task<byte[]?> RenderFirstFrame(DicomInstance instance, int maxBytes, CancellationToken ct);
}

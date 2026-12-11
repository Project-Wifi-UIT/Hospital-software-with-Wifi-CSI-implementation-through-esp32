// Dinh nghia cac ban ghi du lieu cho luong giam sat cam bien WiFi CSI, ho so benh nhan va nhat ky duyet trong phien.
// Chi phuc vu hien thi giao dien va tra cuu benh nhan minh hoa; khong thay the du lieu SQL Server hoac JWT.
namespace HospitalUsers.Models;

// Thong diep su kien cam bien WiFi CSI nhan tu thiet bi bien ESP32.
public sealed record RoomEventEnvelope(
    // Dinh danh va phien ban luoc do duoc dich vu giam sat dung de phan biet su kien.
    string EventId,
    string SchemaVersion,
    // Phong va khoa duoc GetLatestEventsAsync dung de loc pham vi xem.
    string RoomId,
    string Department,
    // Loai va do tin cay duoc giao dien giam sat hien thi.
    string EventType,
    double Confidence,
    // Thiet bi va thoi diem duoc giao dien dung de hien nguon su kien.
    string DeviceId,
    DateTimeOffset OccurredAt,
    // Trang thai xac nhan duoc AcknowledgeEventAsync cap nhat.
    bool Acknowledged = false,
    string? AcknowledgedBy = null);

// Ho so tom tat cho cong tra cuu benh nhan (che do minh hoa).
public sealed record PatientProfile(
    // Ma va thong tin lien he duoc PatientPortalService va giao dien cong benh nhan su dung.
    string PatientId,
    string FullName,
    string Phone,
    string Email,
    // Thong tin dieu tri duoc PatientPortalForm hien thi.
    string RoomId,
    string Department,
    string AssignedDoctor,
    string AdmissionStatus,
    DateTime NextAppointment,
    string CareNotes);

// Ket qua dang nhap cong benh nhan va danh sach loi tung truong (neu co).
public sealed record PatientLoginResult(
    // LoginAsync tra ket qua va loi cho PatientLoginForm hien thi.
    bool Success,
    string Message,
    IReadOnlyDictionary<string, string>? Errors = null,
    PatientProfile? Patient = null);

// Ban ghi nhat ky cac yeu cau da duoc admin xu ly trong phien lam viec hien tai.
public sealed record ApprovalSessionLog(
    // AdminForm ghi thoi gian, nguoi xu ly va quyet dinh de hien lich su trong phien.
    DateTime Timestamp,
    string AdminStaffId,
    int TargetUserId,
    string TargetStaffId,
    string TargetName,
    string Decision,
    string? ApprovedRole);

namespace HospitalUsers.Models;

// Chuẩn envelope sự kiện cảm biến WiFi CSI từ thiết bị biên ESP32
public sealed record RoomEventEnvelope(
    string EventId,
    string SchemaVersion,
    string RoomId,
    string Department,
    string EventType,      // "possible-fall", "normal-motion", "room-empty", "sensor-offline"
    double Confidence,     // 0.0 -> 1.0
    string DeviceId,
    DateTimeOffset OccurredAt,
    bool Acknowledged = false,
    string? AcknowledgedBy = null);

// Hồ sơ bệnh nhân cho cổng tra cứu bệnh nhân
public sealed record PatientProfile(
    string PatientId,
    string FullName,
    string Phone,
    string Email,
    string RoomId,
    string Department,
    string AssignedDoctor,
    string AdmissionStatus,
    DateTime NextAppointment,
    string CareNotes);

public sealed record PatientLoginResult(
    bool Success,
    string Message,
    IReadOnlyDictionary<string, string>? Errors = null,
    PatientProfile? Patient = null);

// Nhật ký thao tác phê duyệt trong phiên làm việc của Admin
public sealed record ApprovalSessionLog(
    DateTime Timestamp,
    string AdminStaffId,
    string TargetStaffId,
    string TargetName,
    string Decision,
    string? ApprovedRole);
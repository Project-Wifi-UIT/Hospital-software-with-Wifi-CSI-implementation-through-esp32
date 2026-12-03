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

// Ho so benh nhan chuan HL7 FHIR R4 mo rong cho cong tra cuu benh nhan (du lieu gia lap).
public sealed record PatientProfile(
    // Ma va thong tin lien he co ban duoc PatientPortalService va giao dien cong benh nhan su dung.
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
    string CareNotes,
    // Cac truong cot loi bo sung theo tai nguyen HL7 FHIR R4 Patient.
    bool Active,
    string Gender,
    DateOnly BirthDate,
    IReadOnlyList<PatientIdentifier> Identifiers,
    IReadOnlyList<PatientTelecom> Telecoms,
    PatientAddress Address,
    PatientEmergencyContact EmergencyContact,
    PatientCommunication Communication,
    string GeneralPractitioner,
    string ManagingOrganization,
    // Thong tin bo tro cong benh nhan: trang thai cam bien phong, quyen dong thuan va lich su truy cap.
    PatientRoomSensorOverview RoomSensorOverview,
    IReadOnlyList<PatientConsentItem> Consents,
    IReadOnlyList<PatientAccessHistoryEntry> AccessHistory)
{
    // Dinh danh chinh (uu tien official, mac dinh tra ve PatientId).
    public string PrimaryIdentifier =>
        Identifiers.FirstOrDefault(i => string.Equals(i.Use, "official", StringComparison.OrdinalIgnoreCase))?.Value
        ?? PatientId;

    // Dinh danh phu gia lap (vi du ma the BHYT hoac ma ho so ngoai tru).
    public string SecondaryIdentifier =>
        Identifiers.FirstOrDefault(i => !string.Equals(i.Use, "official", StringComparison.OrdinalIgnoreCase))?.Value
        ?? "Chưa cấp";

    // Hien thi trang thai ho so than thien theo FHIR Patient.active.
    public string ActiveDisplayVi => Active ? "Đang hoạt động" : "Tạm ngưng";

    // Anh xa ma gioi tinh HL7 FHIR R4 sang tieng Viet than thien.
    public string GenderDisplayVi => Gender?.Trim().ToLowerInvariant() switch
    {
        "male" => "Nam",
        "female" => "Nữ",
        "other" => "Khác",
        _ => "Không xác định"
    };

    // Tinh tuoi hien tai dua tren BirthDate va ngay tham chieu (mac dinh hom nay).
    public int CalculateAge(DateOnly? asOf = null)
    {
        DateOnly today = asOf ?? DateOnly.FromDateTime(DateTime.Today);
        int age = today.Year - BirthDate.Year;
        if (BirthDate > today.AddYears(-age))
            age--;
        return Math.Max(0, age);
    }
}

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
    string TargetStaffId,
    string TargetName,
    string Decision,
    string? ApprovedRole);

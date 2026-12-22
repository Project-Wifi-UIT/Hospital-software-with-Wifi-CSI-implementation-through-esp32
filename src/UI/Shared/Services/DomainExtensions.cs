// Dich vu mo phong luong su kien WiFi CSI theo phan quyen ABAC va cong dang nhap benh nhan minh hoa.
// Tach biet hoan toan voi luong xac thuc JWT/SQL cua nhan vien va bac si.
using System.Text.RegularExpressions;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

// Hop dong doc danh sach su kien phong benh va xac nhan da tiep nhan canh bao.
public interface IMonitoringService
{
    Task<IReadOnlyList<RoomEventEnvelope>> GetLatestEventsAsync(User currentUser, bool breakGlassActive = false);
    Task<bool> AcknowledgeEventAsync(string eventId, User currentUser);
}

// Hop dong xac thuc cho cong thong tin benh nhan.
public interface IPatientAuthService
{
    Task<PatientLoginResult> LoginAsync(string identifier, string password);
    Task LogoutAsync();
    Task<PatientAuthActionResult> RegisterAsync(PatientRegisterRequest request);
    Task<PatientPasswordResetOtpResult> RequestPasswordResetAsync(string contact);
    Task<PatientAuthActionResult> VerifyResetOtpAsync(string contact, string otpCode);
    Task<PatientAuthActionResult> ResetPasswordAsync(string contact, string otpCode, string newPassword, string confirmPassword);
}

// Hop dong tra cuu ho so FHIR R4, quan ly dong thuan va lich su truy cap cho cong benh nhan.
// Hoan toan doc lap voi IAdminService/IAuthService cua nhan vien; de dang thay bang HTTP API khi backend san sang.
public interface IPatientPortalService
{
    Task<PatientProfile?> GetProfileAsync(string patientId);
    Task<IReadOnlyList<PatientConsentItem>> GetConsentsAsync(string patientId);
    Task<PatientProfile?> UpdateConsentAsync(string patientId, string consentId, bool granted);
    Task<IReadOnlyList<PatientAccessHistoryEntry>> GetAccessHistoryAsync(string patientId);
    Task<string> ExportFhirPatientJsonAsync(string patientId);
}

public interface IPatientAssistantResetService
{
    Task<int> ResetConversationAsync(string conversationId, CancellationToken cancellationToken = default);
}

public interface IPatientAssistantService
{
    Task<PatientAssistantResponse> AskAsync(string message, string? conversationId, CancellationToken cancellationToken = default);
}

// Dich vu du lieu su kien WiFi CSI minh hoa ho tro loc theo khoa va che do Break-glass.
public sealed class SimulatedMonitoringService : IMonitoringService
{
    // GetLatestEventsAsync doc events; AcknowledgeEventAsync cap nhat trang thai tiep nhan trong danh sach.
    private readonly List<RoomEventEnvelope> events =
    [
        new("EVT-2026-091", "1.0", "room-101", "Cấp cứu", "possible-fall", 0.94, "ESP32-CSI-101A", DateTimeOffset.Now.AddMinutes(-2)),
        new("EVT-2026-090", "1.0", "room-102", "Hồi sức", "normal-motion", 0.88, "ESP32-CSI-102B", DateTimeOffset.Now.AddMinutes(-8), true, "BV-1002"),
        new("EVT-2026-089", "1.0", "room-204", "Nội tổng hợp", "possible-fall", 0.87, "ESP32-CSI-204A", DateTimeOffset.Now.AddMinutes(-14)),
        new("EVT-2026-088", "1.0", "room-305", "Ngoại tổng hợp", "sensor-offline", 1.00, "ESP32-CSI-305C", DateTimeOffset.Now.AddMinutes(-25))
    ];

    // Tra ve su kien CSI moi nhat; Bac si va Dieu duong chi xem dung khoa minh tru khi bat Break-glass.
    public Task<IReadOnlyList<RoomEventEnvelope>> GetLatestEventsAsync(User currentUser, bool breakGlassActive = false)
    {
        if (!currentUser.IsAdmin && currentUser.ApprovalStatus != "APPROVED")
            return Task.FromResult<IReadOnlyList<RoomEventEnvelope>>([]);

        // role quyet dinh bo loc khoa; query luu tap su kien GetLatestEventsAsync sap xep va tra ve.
        string role = currentUser.IsAdmin ? "Admin" : (currentUser.ApprovedRole ?? "");
        IEnumerable<RoomEventEnvelope> query = events;
        if (!currentUser.IsAdmin && role is "Doctor" or "Nurse" && !breakGlassActive && !string.IsNullOrWhiteSpace(currentUser.Department))
        {
            query = query.Where(e => string.Equals(e.Department, currentUser.Department, StringComparison.OrdinalIgnoreCase));
        }

        return Task.FromResult<IReadOnlyList<RoomEventEnvelope>>(
            query.OrderByDescending(e => e.EventType == "possible-fall" && !e.Acknowledged)
                 .ThenByDescending(e => e.OccurredAt)
                 .ToList());
    }

    // Danh dau mot su kien da duoc nhan vien duoc duyet hoac Admin tiep nhan xu ly.
    public Task<bool> AcknowledgeEventAsync(string eventId, User currentUser)
    {
        if (!currentUser.IsAdmin && currentUser.ApprovalStatus != "APPROVED")
            return Task.FromResult(false);

        // idx la vi tri AcknowledgeEventAsync cap nhat trong events.
        int idx = events.FindIndex(e => e.EventId == eventId);
        if (idx < 0) return Task.FromResult(false);

        events[idx] = events[idx] with { Acknowledged = true, AcknowledgedBy = currentUser.StaffId };
        return Task.FromResult(true);
    }
}

// Dich vu cong benh nhan su dung du lieu gia lap chuan HL7 FHIR R4 (mock-ready cho backend API).
public sealed class PatientPortalService : IPatientAuthService, IPatientPortalService
{
    // LoginAsync dung thong bao nay khi thong tin benh nhan mau khong khop.
    public const string InvalidPatientCredentials = "Mã hồ sơ/Số điện thoại hoặc mật khẩu không chính xác.";

    private const string SensorDisclaimer =
        "Thiết bị hỗ trợ theo dõi chuyển động phòng bệnh — chỉ số tham khảo, không thay thế chẩn đoán y khoa.";

    // LoginAsync tang failedAttempts va dung lockedUntil de chan thu lai trong thoi gian khoa.
    private int failedAttempts;
    private DateTimeOffset? lockedUntil;
    private readonly PatientPortalAuthService authDelegate = new();

    // Kho ho so gia lap theo phien lam viec (cho phep cap nhat Consent va ghi AccessHistory nhat quan).
    private readonly Dictionary<string, (string Password, PatientProfile Profile)> patientsById;
    private readonly Dictionary<string, string> loginAliasToPatientId;

    public PatientPortalService()
    {
        patientsById = CreateSeedPatients();
        loginAliasToPatientId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (patientId, entry) in patientsById)
        {
            loginAliasToPatientId[patientId] = patientId;
            if (!string.IsNullOrWhiteSpace(entry.Profile.Phone))
                loginAliasToPatientId[entry.Profile.Phone] = patientId;
            if (!string.IsNullOrWhiteSpace(entry.Profile.Email))
                loginAliasToPatientId[entry.Profile.Email] = patientId;
        }
        // Giu tuong thich bi danh email cu cua tai khoan demo BN-202601.
        loginAliasToPatientId["minhchau.patient@gmail.com"] = "BN-202601";
    }

    // Tao 2 ho so benh nhan gia lap day du truong HL7 FHIR R4 va thong tin cong benh nhan.
    private static Dictionary<string, (string Password, PatientProfile Profile)> CreateSeedPatients()
    {
        var now = DateTimeOffset.Now;
        var profile1 = new PatientProfile(
            PatientId: "BN-202601",
            FullName: "Trần Thị Minh Châu",
            Phone: "0912345678",
            Email: "minhchau.patient@hospital-demo.vn",
            RoomId: "room-101",
            Department: "Khoa Cấp cứu",
            AssignedDoctor: "BS. CKII Nguyễn Hoàng Nam",
            AdmissionStatus: "Đang theo dõi nội trú",
            NextAppointment: DateTime.Now.AddDays(3).Date.AddHours(8).AddMinutes(30),
            CareNotes: "Theo dõi dấu hiệu sinh tồn định kỳ 4 giờ/lần; nghỉ ngơi tại phòng có thiết bị hỗ trợ phát hiện chuyển động bất thường.",
            Active: true,
            Gender: "female",
            BirthDate: new DateOnly(1992, 5, 14),
            Identifiers:
            [
                new PatientIdentifier("urn:hospital-demo:patient-id", "BN-202601", "Mã hồ sơ bệnh nhân", "official"),
                new PatientIdentifier("urn:hospital-demo:bhyt", "BHYT-DEMO-7901202601", "Mã thẻ BHYT (giả lập)", "secondary")
            ],
            Telecoms:
            [
                new PatientTelecom("phone", "0912345678", "mobile"),
                new PatientTelecom("email", "minhchau.patient@hospital-demo.vn", "home")
            ],
            Address: new PatientAddress(
                "home",
                "Số 128 Đường Hàn Thuyên (Địa chỉ mẫu)",
                "Phường Bến Nghé, Quận 1",
                "TP. Hồ Chí Minh",
                "Việt Nam",
                "700000"),
            EmergencyContact: new PatientEmergencyContact(
                FullName: "Trần Văn Minh",
                RelationshipCode: "C",
                RelationshipDisplay: "Anh ruột (Liên hệ khẩn cấp)",
                Phone: "0908112233",
                Address: "Cùng địa chỉ cư trú"),
            Communication: new PatientCommunication("vi-VN", "Tiếng Việt", Preferred: true),
            GeneralPractitioner: "BS. CKII Nguyễn Hoàng Nam (Khoa Cấp cứu)",
            ManagingOrganization: "Khoa Cấp cứu — Bệnh viện Đa khoa Thực hành (Mô phỏng)",
            RoomSensorOverview: new PatientRoomSensorOverview(
                RoomId: "room-101",
                DeviceStatusLabel: "Đang hoạt động hỗ trợ (Chế độ phòng bệnh)",
                SupportSummary: SensorDisclaimer,
                LastCheckedAt: now.AddMinutes(-3)),
            Consents:
            [
                new PatientConsentItem(
                    "CONSENT-CSI-01",
                    "Giám sát an toàn phòng bệnh",
                    "Đồng ý giám sát hỗ trợ chuyển động phòng bệnh",
                    "Cho phép thiết bị không tiếp xúc tại phòng hỗ trợ ghi nhận trạng thái chuyển động để điều dưỡng kiểm tra kịp thời (chỉ tham khảo).",
                    true,
                    now.AddDays(-2),
                    "policy-v1.2"),
                new PatientConsentItem(
                    "CONSENT-NOTIFY-02",
                    "Thông báo cá nhân",
                    "Đồng ý nhận nhắc lịch tái khám qua Email/SMS",
                    "Nhận thông báo lịch hẹn khám, thay đổi phòng điều trị và thông tin chăm sóc qua điện thoại hoặc email đã đăng ký.",
                    true,
                    now.AddDays(-2),
                    "policy-v1.2"),
                new PatientConsentItem(
                    "CONSENT-CONSULT-03",
                    "Chia sẻ hội chẩn nội bộ",
                    "Cho phép bác sĩ cùng khoa xem tóm tắt chăm sóc",
                    "Hỗ trợ ca trực ban đêm trong cùng khoa xem nhanh ghi chú chăm sóc mà không mở rộng ra ngoài phạm vi khoa điều trị.",
                    false,
                    now.AddDays(-1),
                    "policy-v1.2")
            ],
            AccessHistory:
            [
                new PatientAccessHistoryEntry(
                    "AUD-9041",
                    now.AddMinutes(-18),
                    "BS. CKII Nguyễn Hoàng Nam (BV-1001)",
                    "Bác sĩ phụ trách",
                    "Xem tóm tắt chăm sóc & lịch tái khám",
                    "Hồ sơ điều trị (Khoa Cấp cứu)",
                    "Cho phép (Allow)"),
                new PatientAccessHistoryEntry(
                    "AUD-9038",
                    now.AddHours(-2),
                    "ĐD. Lê Thị Hạnh (BV-1014)",
                    "Điều dưỡng trực khoa",
                    "Kiểm tra trạng thái hỗ trợ phòng room-101",
                    "Tổng quan phòng bệnh",
                    "Cho phép (Allow)"),
                new PatientAccessHistoryEntry(
                    "AUD-9025",
                    now.AddHours(-6),
                    "Cổng bệnh nhân (BN-202601)",
                    "Bệnh nhân",
                    "Tra cứu thông tin cá nhân FHIR R4",
                    "Tự xem hồ sơ của tôi",
                    "Cho phép (Allow)"),
                new PatientAccessHistoryEntry(
                    "AUD-9012",
                    now.AddDays(-1),
                    "Hệ thống kiểm soát truy cập (PDP v1.2)",
                    "Kiểm tra chính sách ABAC",
                    "Xác minh phạm vi khoa & quyền đồng thuận",
                    "Metadata chính sách",
                    "Cho phép (Allow)")
            ]);

        var profile2 = new PatientProfile(
            PatientId: "BN-202602",
            FullName: "Lê Quốc Bảo",
            Phone: "0987654321",
            Email: "quocbao.patient@hospital-demo.vn",
            RoomId: "room-204",
            Department: "Khoa Nội tổng hợp",
            AssignedDoctor: "BS. CKI Phạm Thu Hà",
            AdmissionStatus: "Đã xuất viện — Theo dõi ngoại trú",
            NextAppointment: DateTime.Now.AddDays(10).Date.AddHours(9).AddMinutes(0),
            CareNotes: "Hoàn tất đợt điều trị nội trú; tiếp tục uống thuốc theo đơn ngoại trú và tái khám đúng hẹn.",
            Active: false,
            Gender: "male",
            BirthDate: new DateOnly(1968, 11, 22),
            Identifiers:
            [
                new PatientIdentifier("urn:hospital-demo:patient-id", "BN-202602", "Mã hồ sơ bệnh nhân", "official"),
                new PatientIdentifier("urn:hospital-demo:bhyt", "BHYT-DEMO-7902202602", "Mã thẻ BHYT (giả lập)", "secondary")
            ],
            Telecoms:
            [
                new PatientTelecom("phone", "0987654321", "mobile"),
                new PatientTelecom("email", "quocbao.patient@hospital-demo.vn", "home")
            ],
            Address: new PatientAddress(
                "home",
                "Số 45 Đường Võ Văn Ngân (Địa chỉ mẫu)",
                "Phường Linh Chiểu, TP. Thủ Đức",
                "TP. Hồ Chí Minh",
                "Việt Nam",
                "713000"),
            EmergencyContact: new PatientEmergencyContact(
                FullName: "Lê Thị Lan",
                RelationshipCode: "C",
                RelationshipDisplay: "Vợ (Liên hệ khẩn cấp)",
                Phone: "0909445566",
                Address: "Cùng địa chỉ cư trú"),
            Communication: new PatientCommunication("vi-VN", "Tiếng Việt", Preferred: true),
            GeneralPractitioner: "BS. CKI Phạm Thu Hà (Khoa Nội tổng hợp)",
            ManagingOrganization: "Khoa Nội tổng hợp — Bệnh viện Đa khoa Thực hành (Mô phỏng)",
            RoomSensorOverview: new PatientRoomSensorOverview(
                RoomId: "room-204",
                DeviceStatusLabel: "Tạm dừng theo dõi (Bệnh nhân đã xuất viện)",
                SupportSummary: SensorDisclaimer,
                LastCheckedAt: now.AddDays(-1)),
            Consents:
            [
                new PatientConsentItem(
                    "CONSENT-CSI-01",
                    "Giám sát an toàn phòng bệnh",
                    "Đồng ý giám sát hỗ trợ chuyển động phòng bệnh",
                    "Chỉ áp dụng khi bệnh nhân đang lưu trú tại phòng bệnh có thiết bị hỗ trợ.",
                    false,
                    now.AddDays(-1),
                    "policy-v1.2"),
                new PatientConsentItem(
                    "CONSENT-NOTIFY-02",
                    "Thông báo cá nhân",
                    "Đồng ý nhận nhắc lịch tái khám qua Email/SMS",
                    "Nhận tin nhắn nhắc lịch tái khám ngoại trú trước ngày hẹn 48 giờ.",
                    true,
                    now.AddDays(-3),
                    "policy-v1.2"),
                new PatientConsentItem(
                    "CONSENT-CONSULT-03",
                    "Chia sẻ hội chẩn nội bộ",
                    "Cho phép bác sĩ cùng khoa xem tóm tắt chăm sóc",
                    "Cho phép bác sĩ Khoa Nội tổng hợp xem tóm tắt lịch sử điều trị khi bệnh nhân tái khám.",
                    true,
                    now.AddDays(-3),
                    "policy-v1.2")
            ],
            AccessHistory:
            [
                new PatientAccessHistoryEntry(
                    "AUD-8815",
                    now.AddDays(-1),
                    "BS. CKI Phạm Thu Hà (BV-1008)",
                    "Bác sĩ phụ trách",
                    "Hoàn tất tóm tắt xuất viện & hẹn tái khám",
                    "Hồ sơ điều trị (Khoa Nội tổng hợp)",
                    "Cho phép (Allow)"),
                new PatientAccessHistoryEntry(
                    "AUD-8809",
                    now.AddDays(-2),
                    "ĐD. Nguyễn Minh Tâm (BV-1021)",
                    "Điều dưỡng khoa",
                    "Hướng dẫn đơn thuốc ngoại trú",
                    "Ghi chú chăm sóc",
                    "Cho phép (Allow)"),
                new PatientAccessHistoryEntry(
                    "AUD-8790",
                    now.AddDays(-3),
                    "Cổng bệnh nhân (BN-202602)",
                    "Bệnh nhân",
                    "Kiểm tra lịch hẹn tái khám",
                    "Tự xem hồ sơ của tôi",
                    "Cho phép (Allow)")
            ]);

        return new Dictionary<string, (string Password, PatientProfile Profile)>(StringComparer.OrdinalIgnoreCase)
        {
            ["BN-202601"] = ("BenhNhan@2026", profile1),
            ["BN-202602"] = ("BenhNhan@2026", profile2)
        };
    }

    // Kiem tra dinh dang ma benh nhan (BN-xxxx), so dien thoai Viet Nam hoac email va do dai mat khau.
    public static Dictionary<string, string> ValidateInput(string identifier, string password)
    {
        // errors chua loi tra ve giao dien; id va cac co isPatientCode, isPhone, isEmail kiem tra dinh dang.
        var errors = new Dictionary<string, string>();
        string id = identifier.Trim();
        bool isPatientCode = Regex.IsMatch(id, @"\ABN-[0-9]{4,8}\z", RegexOptions.IgnoreCase);
        bool isPhone = Regex.IsMatch(id, @"\A0[35789][0-9]{8}\z");
        bool isEmail = Regex.IsMatch(id, @"\A[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\z", RegexOptions.IgnoreCase);

        if (!isPatientCode && !isPhone && !isEmail)
            errors["Identifier"] = "Nhập mã bệnh nhân (BN-xxxxxx), số điện thoại (10 số) hoặc email hợp lệ.";

        if (password.Length is < 6 or > 64)
            errors["Password"] = "Vui lòng nhập mật khẩu hoặc mã truy cập từ 6–64 ký tự.";

        return errors;
    }

    // Xac thuc thong tin benh nhan mau va ap dung khoa tam thoi neu nhap sai 5 lan lien tiep.
    public async Task<PatientLoginResult> LoginAsync(string identifier, string password)
    {
        if (lockedUntil.HasValue && lockedUntil.Value > DateTimeOffset.UtcNow)
        {
            // seconds duoc LoginAsync dung de thong bao thoi gian khoa con lai.
            int seconds = (int)Math.Ceiling((lockedUntil.Value - DateTimeOffset.UtcNow).TotalSeconds);
            return new(false, $"Bạn đã nhập sai quá nhiều lần. Vui lòng thử lại sau {seconds} giây.");
        }

        var errors = ValidateInput(identifier, password);
        if (errors.Count > 0)
            return new(false, "Vui lòng kiểm tra thông tin đăng nhập.", errors);

        await Task.Delay(250); // Mo phong do tre mang thuc te

        // key tra cuu loginAliasToPatientId; entry chua mat khau mau va ho so duoc LoginAsync tra ve.
        string key = identifier.Trim();
        if (loginAliasToPatientId.TryGetValue(key, out string? patientId)
            && patientsById.TryGetValue(patientId, out var entry)
            && entry.Password == password)
        {
            failedAttempts = 0;
            lockedUntil = null;
            return new(true, "Đăng nhập cổng bệnh nhân thành công.", Patient: entry.Profile);
        }

        failedAttempts++;
        if (failedAttempts >= 5)
        {
            lockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
            failedAttempts = 0;
            return new(false, "Tài khoản tạm khóa 5 phút do nhập sai liên tiếp 5 lần.");
        }

        return new(false, InvalidPatientCredentials);
    }

    public Task LogoutAsync() => Task.CompletedTask;

    public async Task<PatientAuthActionResult> RegisterAsync(PatientRegisterRequest request)
    {
        var result = await authDelegate.RegisterAsync(request);
        if (result.Success && result.PatientId is not null && authDelegate.TryGetAccountSnapshot(result.PatientId, out string password, out var profile))
        {
            patientsById[result.PatientId] = (password, profile);
            loginAliasToPatientId[result.PatientId] = result.PatientId;
            if (!string.IsNullOrWhiteSpace(profile.Phone))
                loginAliasToPatientId[profile.Phone] = result.PatientId;
            if (!string.IsNullOrWhiteSpace(profile.Email))
                loginAliasToPatientId[profile.Email] = result.PatientId;
        }
        return result;
    }

    public Task<PatientPasswordResetOtpResult> RequestPasswordResetAsync(string contact)
        => authDelegate.RequestPasswordResetAsync(contact);

    public Task<PatientAuthActionResult> VerifyResetOtpAsync(string contact, string otpCode)
        => authDelegate.VerifyResetOtpAsync(contact, otpCode);

    public async Task<PatientAuthActionResult> ResetPasswordAsync(string contact, string otpCode, string newPassword, string confirmPassword)
    {
        var result = await authDelegate.ResetPasswordAsync(contact, otpCode, newPassword, confirmPassword);
        if (result.Success && result.PatientId is not null && authDelegate.TryGetAccountSnapshot(result.PatientId, out string password, out _))
        {
            if (patientsById.TryGetValue(result.PatientId, out var existing))
            {
                patientsById[result.PatientId] = (password, existing.Profile);
            }
            failedAttempts = 0;
            lockedUntil = null;
        }
        return result;
    }

    // Tai lai ho so FHIR R4 hien tai theo ma benh nhan.
    public async Task<PatientProfile?> GetProfileAsync(string patientId)
    {
        await Task.Delay(80);
        return patientsById.TryGetValue(patientId.Trim(), out var entry) ? entry.Profile : null;
    }

    // Doc danh sach quyen dong thuan cua benh nhan.
    public async Task<IReadOnlyList<PatientConsentItem>> GetConsentsAsync(string patientId)
    {
        var profile = await GetProfileAsync(patientId);
        return profile?.Consents ?? [];
    }

    // Cap nhat trang thai mot muc dong thuan va ghi nhan vao lich su truy cap/tac dong trong phien.
    public async Task<PatientProfile?> UpdateConsentAsync(string patientId, string consentId, bool granted)
    {
        await Task.Delay(80);
        if (!patientsById.TryGetValue(patientId.Trim(), out var entry))
            return null;

        PatientProfile current = entry.Profile;
        DateTimeOffset updatedAt = DateTimeOffset.Now;
        PatientConsentItem? targetItem = null;

        var updatedConsents = current.Consents
            .Select(item =>
            {
                if (!string.Equals(item.ConsentId, consentId, StringComparison.OrdinalIgnoreCase))
                    return item;
                targetItem = item with { Granted = granted, UpdatedAt = updatedAt };
                return targetItem;
            })
            .ToArray();

        if (targetItem is null)
            return current;

        var newAudit = new PatientAccessHistoryEntry(
            AuditId: $"AUD-{Random.Shared.Next(9100, 9999)}",
            AccessedAt: updatedAt,
            ActorDisplay: $"Bệnh nhân ({current.PatientId})",
            ActorRole: "Bệnh nhân (Tự cập nhật)",
            Purpose: $"Cập nhật quyền đồng thuận: {(granted ? "Bật" : "Tắt")} \"{targetItem.Title}\"",
            Scope: $"Consent ({targetItem.ConsentId})",
            Decision: "Cho phép (Allow)");

        var updatedHistory = new[] { newAudit }.Concat(current.AccessHistory).ToArray();
        var updatedProfile = current with
        {
            Consents = updatedConsents,
            AccessHistory = updatedHistory
        };

        patientsById[current.PatientId] = (entry.Password, updatedProfile);
        return updatedProfile;
    }

    // Doc lich su truy cap ho so gan day cua benh nhan.
    public async Task<IReadOnlyList<PatientAccessHistoryEntry>> GetAccessHistoryAsync(string patientId)
    {
        var profile = await GetProfileAsync(patientId);
        return profile?.AccessHistory ?? [];
    }

    // Xuat tai nguyen JSON chuan HL7 FHIR R4 Patient cho ho so hien tai.
    public async Task<string> ExportFhirPatientJsonAsync(string patientId)
    {
        var profile = await GetProfileAsync(patientId);
        return profile is null ? "{}" : FhirPatientJsonSerializer.ToFhirR4Json(profile);
    }
}

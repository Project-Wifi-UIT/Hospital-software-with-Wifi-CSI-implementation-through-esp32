// Kho du lieu gia lap trong bo nho cho cong benh nhan, phan quyen tach biet hoan toan voi tai khoan nhan vien SQL.
// Seed dung 2 ho so FHIR R4 mau BN-202601 / BN-202602 giong UI/Services/DomainExtensions.cs de hai ben dong bo.
using System.Text.RegularExpressions;
using HospitalUsers.Models;

namespace HospitalApi;

// Ket qua dang nhap cong benh nhan (gom ca trang thai khoa tai khoan 5 phut).
internal sealed record PatientPortalLoginResult(
    bool Success,
    string Message,
    IReadOnlyDictionary<string, string>? Errors = null,
    PatientProfile? Patient = null,
    DateTimeOffset? BlockedUntil = null);

// Ket qua cap nhat consent: phan biet khong thay benh nhan (401) voi khong thay consentId (404).
internal sealed record PatientConsentUpdateResult(bool PatientFound, bool ConsentFound, PatientProfile? Profile);

// Hop dong kho cong benh nhan: dang nhap, doc ho so va cap nhat quyen dong y.
internal interface IPatientPortalStore
{
    IReadOnlyDictionary<string, string> ValidateInput(string identifier, string password);
    PatientPortalLoginResult Login(string identifier, string password);
    PatientProfile? GetProfile(string patientId);
    Task<PatientConsentUpdateResult> UpdateConsentAsync(string patientId, string consentId, bool granted, CancellationToken cancellationToken);
}

// Kho trong bo nho thread-safe chua 2 benh nhan mau, bi danh dang nhap va bo dem khoa 5 lan/5 phut theo muc tieu canonical.
internal sealed class PatientPortalStore : IPatientPortalStore
{
    // Login dung thong bao nay khi thong tin benh nhan mau khong khop.
    public const string InvalidPatientCredentials = "Mã hồ sơ/Số điện thoại hoặc mật khẩu không chính xác.";

    private const string SensorDisclaimer =
        "Thiết bị hỗ trợ theo dõi chuyển động phòng bệnh — chỉ số tham khảo, không thay thế chẩn đoán y khoa.";

    private readonly TimeProvider clock;
    // Kho ho so gia lap theo ma benh nhan (cho phep cap nhat Consent va ghi AccessHistory nhat quan).
    private readonly Dictionary<string, (string Password, PatientProfile Profile)> patientsById;
    private readonly Dictionary<string, string> loginAliasToPatientId = new(StringComparer.OrdinalIgnoreCase);
    // Bo dem khoa theo muc tieu canonical: patientId neu alias trung, nguoc lai la dinh danh da chuan hoa.
    private readonly Dictionary<string, (int Attempts, DateTimeOffset LockedUntil)> lockouts = new(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new();

    private readonly PatientPasswords? passwords;
    public PatientPortalStore(TimeProvider clock, PatientPasswords? passwords = null)
    {
        this.clock = clock;
        this.passwords = passwords;
        patientsById = CreateSeedPatients();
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

    // Tao 2 ho so benh nhan gia lap day du truong HL7 FHIR R4 va thong tin cong benh nhan (dong bo voi DomainExtensions.cs).
    private Dictionary<string, (string Password, PatientProfile Profile)> CreateSeedPatients()
    {
        var now = clock.GetUtcNow();
        var localNow = clock.GetLocalNow().LocalDateTime;
        var profile1 = new PatientProfile(
            PatientId: "BN-202601",
            FullName: "Trần Thị Minh Châu",
            Phone: "0912345678",
            Email: "minhchau.patient@hospital-demo.vn",
            RoomId: "room-101",
            Department: "Khoa Cấp cứu",
            AssignedDoctor: "BS. CKII Nguyễn Hoàng Nam",
            AdmissionStatus: "Đang theo dõi nội trú",
            NextAppointment: localNow.AddDays(3).Date.AddHours(8).AddMinutes(30),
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
                    "Xác minh phạm vi khoa & quyền đồng ý",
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
            NextAppointment: localNow.AddDays(10).Date.AddHours(9).AddMinutes(0),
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

    // Kiem tra dinh dang ma benh nhan (BN-xxxx), so dien thoai Viet Nam hoac email va do dai mat khau (dong bo ValidateInput ben UI).
    public IReadOnlyDictionary<string, string> ValidateInput(string identifier, string password)
    {
        // errors chua loi tra ve; id va cac co isPatientCode, isPhone, isEmail kiem tra dinh dang.
        var errors = new Dictionary<string, string>();
        string id = (identifier ?? "").Trim();
        bool isPatientCode = Regex.IsMatch(id, @"\ABN-[0-9]{4,8}\z", RegexOptions.IgnoreCase);
        bool isPhone = Regex.IsMatch(id, @"\A0[35789][0-9]{8}\z");
        bool isEmail = Regex.IsMatch(id, @"\A[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\z", RegexOptions.IgnoreCase);

        if (!isPatientCode && !isPhone && !isEmail)
            errors["Identifier"] = "Nhập mã bệnh nhân (BN-xxxxxx), số điện thoại (10 số) hoặc email hợp lệ.";

        if ((password ?? "").Length is < 6 or > 64)
            errors["Password"] = "Vui lòng nhập mật khẩu hoặc mã truy cập từ 6–64 ký tự.";

        return errors;
    }

    // Xac thuc thong tin benh nhan mau va ap dung khoa tam thoi 5 phut sau 5 lan sai lien tiep (theo muc tieu canonical).
    internal bool ChangePassword(string id, string version, (string Salt, string Hash) hash)
    {
        lock (gate)
        {
            if (!patientsById.ContainsKey(id) || passwords?.Save(id, version, hash) != true) return false;
            lockouts.Remove(id);
            return true;
        }
    }

    public PatientPortalLoginResult Login(string identifier, string password)
    {
        lock (gate)
        {
            string trimmed = (identifier ?? "").Trim();
            // Khoa theo muc tieu canonical de chong xoay bi danh qua BN-202601 / SĐT / email.
            string canonicalKey = loginAliasToPatientId.TryGetValue(trimmed, out string? resolved) ? resolved : trimmed.ToLowerInvariant();
            if (lockouts.TryGetValue(canonicalKey, out var locked) && locked.LockedUntil > clock.GetUtcNow())
                return new(false, "Tài khoản tạm khóa 5 phút do nhập sai liên tiếp 5 lần.", BlockedUntil: locked.LockedUntil);

            var errors = ValidateInput(identifier ?? "", password ?? "");
            if (errors.Count > 0)
                return new(false, "Vui lòng kiểm tra thông tin đăng nhập.", Errors: errors);

            if (loginAliasToPatientId.TryGetValue(trimmed, out string? patientId)
                && patientsById.TryGetValue(patientId, out var entry)
                && (passwords?.Matches(patientId, password ?? "", entry.Password) ?? entry.Password == password))
            {
                lockouts.Remove(canonicalKey);
                return new(true, "Đăng nhập cổng bệnh nhân thành công.", Patient: entry.Profile);
            }

            // Tang so lan sai lien tiep; dat 5 lan thi khoa 5 phut.
            int attempts = (lockouts.TryGetValue(canonicalKey, out var state) ? state.Attempts : 0) + 1;
            if (attempts >= 5)
            {
                var until = clock.GetUtcNow().AddMinutes(5);
                lockouts[canonicalKey] = (0, until);
                return new(false, "Tài khoản tạm khóa 5 phút do nhập sai liên tiếp 5 lần.", BlockedUntil: until);
            }
            lockouts[canonicalKey] = (attempts, DateTimeOffset.MinValue);
            return new(false, InvalidPatientCredentials);
        }
    }

    // Tai ho so FHIR R4 hien tai theo ma benh nhan.
    public PatientProfile? GetProfile(string patientId)
    {
        lock (gate)
            return patientsById.TryGetValue((patientId ?? "").Trim(), out var entry) ? entry.Profile : null;
    }

    // Cap nhat mot muc dong y va prepend ban ghi lich su truy cap vao dau AccessHistory (dong bo UpdateConsentAsync ben UI).
    public Task<PatientConsentUpdateResult> UpdateConsentAsync(string patientId, string consentId, bool granted, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (!patientsById.TryGetValue((patientId ?? "").Trim(), out var entry))
                return Task.FromResult(new PatientConsentUpdateResult(false, false, null));

            PatientProfile current = entry.Profile;
            DateTimeOffset updatedAt = clock.GetUtcNow();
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
                return Task.FromResult(new PatientConsentUpdateResult(true, false, current));

            var newAudit = new PatientAccessHistoryEntry(
                AuditId: $"AUD-{Random.Shared.Next(9100, 9999)}",
                AccessedAt: updatedAt,
                ActorDisplay: $"Bệnh nhân ({current.PatientId})",
                ActorRole: "Bệnh nhân (Tự cập nhật)",
                Purpose: $"Cập nhật quyền đồng ý: {(granted ? "Bật" : "Tắt")} \"{targetItem.Title}\"",
                Scope: $"Consent ({targetItem.ConsentId})",
                Decision: "Cho phép (Allow)");

            var updatedHistory = new[] { newAudit }.Concat(current.AccessHistory).ToArray();
            var updatedProfile = current with
            {
                Consents = updatedConsents,
                AccessHistory = updatedHistory
            };

            patientsById[current.PatientId] = (entry.Password, updatedProfile);
            return Task.FromResult(new PatientConsentUpdateResult(true, true, updatedProfile));
        }
    }
}

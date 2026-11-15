using System.Text.RegularExpressions;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

public interface IMonitoringService
{
    Task<IReadOnlyList<RoomEventEnvelope>> GetLatestEventsAsync(User currentUser, bool breakGlassActive = false);
    Task<bool> AcknowledgeEventAsync(string eventId, User currentUser);
}

public interface IPatientAuthService
{
    Task<PatientLoginResult> LoginAsync(string identifier, string password);
    Task LogoutAsync();
}

public sealed class SimulatedMonitoringService : IMonitoringService
{
    private readonly List<RoomEventEnvelope> events =
    [
        new("EVT-2026-091", "1.0", "room-101", "Cấp cứu", "possible-fall", 0.94, "ESP32-CSI-101A", DateTimeOffset.Now.AddMinutes(-2)),
        new("EVT-2026-090", "1.0", "room-102", "Hồi sức", "normal-motion", 0.88, "ESP32-CSI-102B", DateTimeOffset.Now.AddMinutes(-8), true, "BV-1002"),
        new("EVT-2026-089", "1.0", "room-204", "Nội tổng hợp", "possible-fall", 0.87, "ESP32-CSI-204A", DateTimeOffset.Now.AddMinutes(-14)),
        new("EVT-2026-088", "1.0", "room-305", "Ngoại tổng hợp", "sensor-offline", 1.00, "ESP32-CSI-305C", DateTimeOffset.Now.AddMinutes(-25))
    ];

    public Task<IReadOnlyList<RoomEventEnvelope>> GetLatestEventsAsync(User currentUser, bool breakGlassActive = false)
    {
        // Zero-Trust: Chỉ nhân sự đã duyệt hoặc Admin mới được đọc luồng sự kiện
        if (!currentUser.IsAdmin && currentUser.ApprovalStatus != "APPROVED")
            return Task.FromResult<IReadOnlyList<RoomEventEnvelope>>([]);

        string role = currentUser.IsAdmin ? "Admin" : (currentUser.ApprovedRole ?? "");

        // ABAC: Bác sĩ/Điều dưỡng chỉ thấy phòng thuộc khoa mình, trừ khi kích hoạt Break-glass hoặc là Admin/Edge_Engineer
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

    public Task<bool> AcknowledgeEventAsync(string eventId, User currentUser)
    {
        if (!currentUser.IsAdmin && currentUser.ApprovalStatus != "APPROVED")
            return Task.FromResult(false);

        int idx = events.FindIndex(e => e.EventId == eventId);
        if (idx < 0) return Task.FromResult(false);

        events[idx] = events[idx] with { Acknowledged = true, AcknowledgedBy = currentUser.StaffId };
        return Task.FromResult(true);
    }
}

public sealed class PatientPortalService : IPatientAuthService
{
    public const string InvalidPatientCredentials = "Mã hồ sơ/Số điện thoại hoặc mật khẩu không chính xác.";
    private int failedAttempts;
    private DateTimeOffset? lockedUntil;

    // Tài khoản bệnh nhân mẫu để kiểm thử giao diện end-to-end
    private static readonly Dictionary<string, (string Password, PatientProfile Profile)> DemoPatients =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["BN-202601"] = ("BenhNhan@2026", new PatientProfile(
                "BN-202601", "Trần Thị Minh Châu", "0912345678", "minhchau.patient@gmail.com",
                "room-101", "Cấp cứu", "BS. Nguyễn Hoàng Nam", "Đang theo dõi nội trú",
                DateTime.Now.AddDays(3).Date.AddHours(8).AddMinutes(30),
                "Theo dõi huyết áp định kỳ 4 giờ/lần; phòng lắp cảm biến giám sát té ngã WiFi CSI.")),
            ["0912345678"] = ("BenhNhan@2026", new PatientProfile(
                "BN-202601", "Trần Thị Minh Châu", "0912345678", "minhchau.patient@gmail.com",
                "room-101", "Cấp cứu", "BS. Nguyễn Hoàng Nam", "Đang theo dõi nội trú",
                DateTime.Now.AddDays(3).Date.AddHours(8).AddMinutes(30),
                "Theo dõi huyết áp định kỳ 4 giờ/lần; phòng lắp cảm biến giám sát té ngã WiFi CSI."))
        };

    public static Dictionary<string, string> ValidateInput(string identifier, string password)
    {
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

    public async Task<PatientLoginResult> LoginAsync(string identifier, string password)
    {
        if (lockedUntil.HasValue && lockedUntil.Value > DateTimeOffset.UtcNow)
        {
            int seconds = (int)Math.Ceiling((lockedUntil.Value - DateTimeOffset.UtcNow).TotalSeconds);
            return new(false, $"Bạn đã nhập sai quá nhiều lần. Vui lòng thử lại sau {seconds} giây.");
        }

        var errors = ValidateInput(identifier, password);
        if (errors.Count > 0)
            return new(false, "Vui lòng kiểm tra thông tin đăng nhập.", errors);

        await Task.Delay(250); // Mô phỏng độ trễ mạng thực tế

        string key = identifier.Trim();
        if (DemoPatients.TryGetValue(key, out var entry) && entry.Password == password)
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
}
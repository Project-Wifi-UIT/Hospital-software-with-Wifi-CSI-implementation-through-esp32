// Kiem tra khoa rieng cua thiet bi va phong thiet bi duoc phep gui.
// Thieu cau hinh thi tu choi; khong co khoa mac dinh de dung chung.
using System.Security.Cryptography;

namespace HospitalApi;

// Moi thiet bi co khoa rieng va danh sach phong duoc gui. Khong dung khoa chung.
public sealed class DeviceApiKeyValidator
{
    public const string HeaderName = "X-Device-Api-Key";
    private readonly Dictionary<string, (byte[] Key, HashSet<string> Rooms)> devices = new(StringComparer.Ordinal);
    // Doc danh sach thiet bi CSI va danh sach phong hop le tu cau hinh; sai dinh dang se chan khoi dong.
    public DeviceApiKeyValidator(IConfiguration configuration)
    {
        foreach (var entry in configuration.GetSection("CsiDevices").GetChildren())
        {
            string? id = entry["Id"];
            var rooms = (entry["Rooms"] ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (!CsiRules.IsName(id) || !TryDecodeKey(entry["Key"], out var key) || rooms.Length == 0 || rooms.Any(x => !CsiRules.IsName(x)))
                throw new InvalidOperationException("Invalid CSI device configuration.");
            devices.Add(id!, (key, rooms.ToHashSet(StringComparer.Ordinal)));
        }
    }
    // So sanh khoa thiet bi theo thoi gian hang so (FixedTimeEquals) de chong do tim theo thoi gian.
    public bool Verify(string? id, string? supplied)
    {
        if (id is null || !devices.TryGetValue(id, out var device) || !TryDecodeKey(supplied, out var bytes)) return false;
        return CryptographicOperations.FixedTimeEquals(device.Key, bytes);
    }
    // Kiem tra khoa thiet bi cho tuyen chuyen doi FHIR: neu co X-Device-Id thi doi chieu dung thiet bi, neu khong co thi so khop an toan voi danh sach thiet bi da cau hinh.
    public bool VerifyDeviceOrKey(string? id, string? supplied)
    {
        if (!string.IsNullOrWhiteSpace(id)) return Verify(id, supplied);
        if (devices.Count == 0 || !TryDecodeKey(supplied, out var bytes)) return false;
        bool matched = false;
        foreach (var entry in devices.Values)
            matched |= CryptographicOperations.FixedTimeEquals(entry.Key, bytes);
        return matched;
    }
    // Kiem tra thiet bi co duoc phep gui du lieu cho phong chi dinh hay khong.
    public bool Allows(string id, string room) => devices.TryGetValue(id, out var device) && device.Rooms.Contains(room);

    /// <summary>Liệt kê các thiết bị CSI tĩnh từ cấu hình cùng danh sách phòng được gắn kết.</summary>
    public IReadOnlyList<(string DeviceId, string[] Rooms)> ConfiguredDevices() =>
        devices.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => (pair.Key, pair.Value.Rooms.OrderBy(r => r, StringComparer.Ordinal).ToArray()))
            .ToArray();

    /// <summary>Đọc khóa gốc và danh sách phòng của một thiết bị tĩnh để kiểm tra chuyển đổi.</summary>
    internal bool TryGetConfiguredDevice(string id, out byte[] key, out string[] rooms)
    {
        if (devices.TryGetValue(id, out var device))
        {
            key = device.Key;
            rooms = device.Rooms.OrderBy(r => r, StringComparer.Ordinal).ToArray();
            return true;
        }
        key = [];
        rooms = [];
        return false;
    }

    // Yeu cau khoa la chuoi Base64 chuan 44 ky tu dai dien cho dung 32 byte ngau nhien.
    public static bool TryDecodeKey(string? text, out byte[] bytes)
    {
        bytes = new byte[32];
        return text?.Length == 44 && Convert.TryFromBase64String(text, bytes, out int written)
            && written == 32 && Convert.ToBase64String(bytes) == text;
    }
}

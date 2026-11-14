using System.Text.Json;
using System.Text;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Security;

namespace HospitalUsers.Services;

public sealed class CsiService(IUserRepository repository, IAuthService authService)
{
    // 1. Danh cho phan cung ESP32 day du lieu CSI len (xac thuc qua X-Device-Api-Key)
    public async Task<(bool Success, string Message)> IngestEsp32CsiAsync(
        string? deviceApiKey, string roomNumber, string csiData)
    {
        if (!DeviceApiKeyValidator.Verify(deviceApiKey))
            return (false, "Thông tin xác thực thiết bị (X-Device-Api-Key) không hợp lệ.");

        string room = roomNumber?.Trim() ?? "";
        string csi = csiData?.Trim() ?? "";
        if (!IsValidRoom(room))
            return (false, "Mã phòng không hợp lệ (1 - 50 ký tự ASCII chữ, số, '-' hoặc '_').");
        if (string.IsNullOrWhiteSpace(csi) || Encoding.UTF8.GetByteCount(csiData ?? "") > 65536)
            return (false, "Dữ liệu CSI rỗng hoặc vượt quá 64KB.");

        string fhirJson = JsonSerializer.Serialize(new
        {
            resourceType = "Observation",
            id = Guid.NewGuid().ToString("D"),
            status = "final",
            code = new
            {
                coding = new[]
                {
                    new { system = "urn:hospitalusers:csi", code = "CSI-WIFI", display = "Raw WiFi Channel State Information" }
                }
            },
            effectiveDateTime = DateTimeOffset.UtcNow.ToString("o"),
            valueString = csi
        });

        try { await repository.AddCsiRecordAsync(room, fhirJson); }
        catch { return (false, "Khong the luu du lieu CSI. Vui long thu lai."); }
        return (true, "Đã tiếp nhận và lưu bản ghi CSI chuẩn FHIR.");
    }

    // 2. Danh cho Doctor / Nurse doc du lieu CSI theo phong (kiem tra JWT + TokenVersion + ManagedRoom)
    public async Task<(IReadOnlyList<CsiRecord>? Records, string? Error)> GetRoomCsiAsync(
        string? jwtToken, string roomNumber, int limit = 20)
    {
        var session = await authService.ValidateSessionTokenAsync(jwtToken);
        if (!session.Success || session.User is null)
            return (null, session.Message);

        var user = session.User;
        if (user.ApprovalStatus != "APPROVED")
            return (null, "Tài khoản chưa được phê duyệt để xem luồng CSI.");

        string role = user.ApprovedRole ?? "";
        if (role is not ("Doctor" or "Nurse"))
            return (null, "Chỉ Bác sĩ (Doctor) hoặc Điều dưỡng (Nurse) mới được xem dữ liệu CSI.");

        string room = roomNumber?.Trim() ?? "";
        if (!IsValidRoom(room))
            return (null, "Mã phòng phải từ 1 đến 50 ký tự ASCII chữ, số, '-' hoặc '_'.");

        // Quy tac ABAC: Nurse chi duoc doc dung phong duoc phan cong trong ManagedRoom
        if (role == "Nurse")
        {
            if (string.IsNullOrWhiteSpace(user.ManagedRoom) ||
                !string.Equals(user.ManagedRoom.Trim(), room, StringComparison.Ordinal))
            {
                return (null, $"Điều dưỡng chỉ được phép xem dữ liệu phòng được phân công ({(string.IsNullOrWhiteSpace(user.ManagedRoom) ? "Chưa phân phòng" : user.ManagedRoom)}).");
            }
        }

        // Doctor duoc phep xem tat ca cac phong
        try { return (await repository.GetCsiRecordsByRoomAsync(room, Math.Clamp(limit, 1, 100)), null); }
        catch { return (null, "Khong the doc du lieu CSI. Vui long thu lai."); }
    }

    private static bool IsValidRoom(string room) =>
        room.Length is >= 1 and <= 50 &&
        room.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}

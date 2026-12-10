// Dich vu tiep nhan du lieu song WiFi CSI tu ESP32, chuyen doi sang chuan FHIR R4 Observation va doc theo phong.
// Ho tro kiem tra khoa thiet bi X-Device-Api-Key va kiem soat truy cap ABAC theo vai tro Bac si / Dieu duong.
using System.Text;
using HospitalUsers.Data;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services.FhirObservation;

namespace HospitalUsers.Services;

// Xu ly nghiep vu thu thap, chuyen doi FHIR va truy xuat ban ghi CSI trong HospitalUsers.
public sealed class CsiService(
    IUserRepository repository,
    IAuthService authService,
    IFhirObservationService? fhirObservationService = null)
{
    private readonly IFhirObservationService fhirService = fhirObservationService ?? new FhirObservationService();

    // 1. Chuyen doi du lieu CSI gan voi ma benh nhan sang chuoi JSON FHIR R4 Observation (khong luu SQL).
    public FhirObservationResult ConvertPatientCsiToFhir(CsiObservationInputDto input) =>
        fhirService.ConvertCsi(input);

    // 2. Danh cho phan cung ESP32 day du lieu CSI len theo phong (xac thuc qua X-Device-Api-Key va luu SQL).
    public async Task<(bool Success, string Message)> IngestEsp32CsiAsync(
        string? deviceApiKey, string roomNumber, string csiData)
    {
        // Kiem tra khoa thiet bi theo thoi gian hang so; tu choi ngay neu thieu hoac sai khoa.
        if (!DeviceApiKeyValidator.Verify(deviceApiKey))
            return (false, "Thông tin xác thực thiết bị (X-Device-Api-Key) không hợp lệ.");

        string room = roomNumber?.Trim() ?? "";
        string csi = csiData?.Trim() ?? "";

        // Kiem tra dinh dang ma phong (1 - 50 ky tu ASCII chu, so, dau gach ngang hoac gach duoi).
        if (!IsValidRoom(room))
            return (false, "Mã phòng không hợp lệ (1 - 50 ký tự ASCII chữ, số, '-' hoặc '_').");

        // Kiem tra chuoi CSI khong duoc rong va khong vuot qua 64 KiB UTF-8.
        if (string.IsNullOrWhiteSpace(csi) || Encoding.UTF8.GetByteCount(csiData ?? "") > CsiObservationInputDto.MaxCsiLength)
            return (false, "Dữ liệu CSI rỗng hoặc vượt quá 64KB.");

        // Dong goi du lieu CSI tho thanh tai nguyen FHIR R4 Observation truoc khi luu.
        string fhirJson = FhirObservationService.SerializeObservation(csi, DateTimeOffset.UtcNow);

        try { await repository.AddCsiRecordAsync(room, fhirJson); }
        catch { return (false, "Khong the luu du lieu CSI. Vui long thu lai."); }
        return (true, "Đã tiếp nhận và lưu bản ghi CSI chuẩn FHIR.");
    }

    // 3. Danh cho Doctor / Nurse doc du lieu CSI theo phong (kiem tra JWT + TokenVersion + ManagedRoom).
    public async Task<(IReadOnlyList<CsiRecord>? Records, string? Error)> GetRoomCsiAsync(
        string? jwtToken, string roomNumber, int limit = 20)
    {
        // Xac thuc phien JWT va doi chieu trang thai tai khoan moi nhat trong co so du lieu.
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

        // Quy tac ABAC: Dieu duong (Nurse) chi duoc doc dung phong duoc phan cong trong ManagedRoom.
        if (role == "Nurse")
        {
            if (string.IsNullOrWhiteSpace(user.ManagedRoom) ||
                !string.Equals(user.ManagedRoom.Trim(), room, StringComparison.Ordinal))
            {
                return (null, $"Điều dưỡng chỉ được phép xem dữ liệu phòng được phân công ({(string.IsNullOrWhiteSpace(user.ManagedRoom) ? "Chưa phân phòng" : user.ManagedRoom)}).");
            }
        }

        // Bac si (Doctor) da duoc duyet co quyen xem du lieu CSI cua tat ca cac phong.
        try { return (await repository.GetCsiRecordsByRoomAsync(room, Math.Clamp(limit, 1, 100)), null); }
        catch { return (null, "Khong the doc du lieu CSI. Vui long thu lai."); }
    }

    // Kiem tra ma phong chi chua ky tu ASCII chu, so, '-' hoac '_' voi do dai 1..50.
    private static bool IsValidRoom(string room) =>
        room.Length is >= 1 and <= 50 &&
        room.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}

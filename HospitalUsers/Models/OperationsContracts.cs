// Khai bao mau phan phong, ban ghi CSI va ket qua doc CSI.
// Du lieu nay khong phai ket luan y khoa va khong chua khoa thiet bi.
namespace HospitalUsers.Models;

// Mau du lieu gui giua ung dung va may chu. Khong chua khoa thiet bi hay mat khau.
// Gan phong quan ly cho dieu duong; gui ban ghi CSI tho va tra ve danh sach ban ghi theo phong.
public sealed record RoomAssignment(string? RoomNumber);
public sealed record CsiUpload(int SchemaVersion, string? DeviceId, string? SessionId,
    long Sequence, string? RoomNumber, DateTimeOffset CapturedAt, string? Data);
public sealed record CsiRecord(long Id, string DeviceId, string SessionId, long Sequence,
    string RoomNumber, DateTimeOffset CapturedAt, string Data);
public sealed record CsiResponse(bool Success, string Message, IReadOnlyList<CsiRecord>? Records = null);

// Khai bao mau phan phong, ban ghi CSI va ket qua doc CSI.
// Du lieu nay khong phai ket luan y khoa va khong chua khoa thiet bi.
namespace HospitalUsers.Models;

// Mau du lieu gui giua ung dung va may chu. Khong chua khoa thiet bi hay mat khau.
// Gan phong quan ly cho dieu duong; gui ban ghi CSI tho va tra ve danh sach ban ghi theo phong.
public sealed record RoomAssignment(string? RoomNumber);
public sealed record CsiUpload(int SchemaVersion, string? DeviceId, string? SessionId,
    long Sequence, string? RoomNumber, DateTimeOffset CapturedAt, string? Data);
[method: System.Text.Json.Serialization.JsonConstructor]
public sealed record CsiRecord(long Id, string DeviceId, string SessionId, long Sequence,
    string RoomNumber, DateTimeOffset CapturedAt, string Data)
{
    public CsiRecord(long id, string roomNumber, string fhirObservationJson, DateTime recordedAt)
        : this(id, "esp32", "fhir", 0, roomNumber,
            new DateTimeOffset(DateTime.SpecifyKind(recordedAt, DateTimeKind.Utc)), fhirObservationJson)
    {
        FhirObservationJson = fhirObservationJson;
        RecordedAt = recordedAt;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string FhirObservationJson { get; init; } = Data;
    [System.Text.Json.Serialization.JsonIgnore]
    public DateTime RecordedAt { get; init; } = CapturedAt.UtcDateTime;
}
public sealed record CsiResponse(bool Success, string Message, IReadOnlyList<CsiRecord>? Records = null);

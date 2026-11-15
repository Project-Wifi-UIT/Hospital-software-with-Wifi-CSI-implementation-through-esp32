// Khai bao cac mau du lieu dau vao va dau ra cho luong chuyen doi CSI sang chuan FHIR R4 Observation.
// Cac lop DTO nay dung chung giua HospitalUsers va HospitalApi, khong chua thong tin nhay cam hay thuc the SQL.
namespace HospitalUsers.DTOs.FhirObservation;

// Du lieu dau vao khi thiet bi gui chuoi bien do song WiFi CSI gan voi ma benh nhan de dich sang FHIR.
public sealed record CsiObservationInputDto
{
    // Gioi han do dai ma benh nhan theo chuan dinh danh FHIR (toi da 64 ky tu).
    public const int MaxPatientIdLength = 64;

    // Gioi han kich thuoc chuoi du lieu CSI (toi da 65536 byte / ky tu, tuc 64 KiB).
    public const int MaxCsiLength = 65536;

    public CsiObservationInputDto()
    {
    }

    public CsiObservationInputDto(string? patientId, string? csiAmplitudeString)
    {
        PatientId = patientId;
        CsiAmplitudeString = csiAmplitudeString;
    }

    // Ma dinh danh benh nhan (chi cho phep chu cai ASCII, chu so, dau cham va dau gach ngang).
    public string? PatientId { get; init; }

    // Chuoi bien do song WiFi CSI tho thu thap tu phan cung ESP32.
    public string? CsiAmplitudeString { get; init; }
}

// Phan hoi JSON tra ve sau khi chuyen doi thanh cong du lieu CSI sang ban ghi FHIR Observation.
public sealed record FhirObservationResponseDto
{
    // Thong bao ket qua xu ly cho thiet bi hoac ung dung goi API.
    public string Message { get; init; } = string.Empty;

    // Chuoi JSON bieu dien tai nguyen FHIR R4 Observation da duoc dong goi.
    public string Data { get; init; } = string.Empty;
}

// Du lieu dau vao khi Bac si (Doctor) gui thong tin va quan sat benh nhan tu giao dien WinForms.
public sealed record DoctorObservationInputDto(
    string? PatientId,
    string? ObservationData,
    string? PatientName = null,
    string? RoomNumber = null,
    string? ObservationType = null);

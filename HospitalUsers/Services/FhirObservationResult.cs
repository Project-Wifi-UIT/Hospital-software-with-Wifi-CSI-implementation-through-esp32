// Dinh nghia ket qua va trang thai dau ra cua dich vu chuyen doi du lieu CSI sang chuan y te FHIR.
// Khong dua ma trang thai HTTP hay doi tuong truy cap co so du lieu vao hop dong dich vu.
namespace HospitalUsers.Services.FhirObservation;

// Cac trang thai ket qua co the xay ra khi kiem tra va chuyen doi du lieu CSI sang FHIR Observation.
public enum FhirObservationOutcome
{
    // Chuyen doi thanh cong sang chuoi JSON chuan FHIR R4 Observation.
    Success,

    // Thieu ma benh nhan hoac ma benh nhan chi chua khoang trang.
    MissingPatientId,

    // Thieu du lieu bien do song CSI hoac chuoi CSI rong.
    MissingCsiData,

    // Ma benh nhan vuot qua 64 ky tu hoac chua ky tu ngoai tap cho phep (A-Z, a-z, 0-9, '.', '-').
    InvalidPatientId,

    // Chuoi du lieu CSI vuot qua gioi han kich thuoc cho phep (64 KiB).
    InvalidCsiLength
}

// Ban ghi ket qua tra ve tu dich vu chuyen doi FHIR, gom trang thai xu ly va chuoi JSON FHIR neu thanh cong.
public sealed record FhirObservationResult(
    FhirObservationOutcome Outcome,
    string? FhirJson = null)
{
    // Quy doi trang thai kiem tra FHIR thanh thong bao tieng Viet thong nhat giua API va giao dien.
    public string ToMessage(string dataLabel = "Dữ liệu CSI") => Outcome switch
    {
        FhirObservationOutcome.Success => "Đã chuyển đổi thành công sang chuẩn FHIR R4.",
        FhirObservationOutcome.MissingPatientId => "Mã bệnh nhân không được để trống.",
        FhirObservationOutcome.MissingCsiData => $"{dataLabel} không được để trống.",
        FhirObservationOutcome.InvalidPatientId => "Mã bệnh nhân không hợp lệ (tối đa 64 ký tự: chữ, số, dấu chấm và dấu gạch ngang).",
        FhirObservationOutcome.InvalidCsiLength => $"{dataLabel} vượt quá kích thước cho phép.",
        _ => $"Không thể chuyển đổi {dataLabel.ToLowerInvariant()}."
    };
}

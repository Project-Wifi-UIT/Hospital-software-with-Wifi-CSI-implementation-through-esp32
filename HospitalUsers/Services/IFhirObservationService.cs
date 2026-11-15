// Giao dien dich vu chuyen doi du lieu song WiFi CSI va quan sat benh nhan sang dinh dang chuan y te FHIR R4 Observation.
// Tach biet logic kiem tra va dong goi FHIR khoi tang giao tiep HTTP API va tang luu tru SQL.
using HospitalUsers.DTOs.FhirObservation;

namespace HospitalUsers.Services.FhirObservation;

// Hop dong dich vu chuyen doi du lieu CSI hoac quan sat cua Bac si sang chuoi JSON FHIR Observation.
public interface IFhirObservationService
{
    // Kiem tra tinh hop le cua dau vao CSI tu thiet bi va chuyen doi sang tai nguyen FHIR R4 Observation.
    FhirObservationResult ConvertCsi(CsiObservationInputDto input);

    // Kiem tra thong tin quan sat benh nhan do Bac si gui va dong goi FHIR R4 Observation kem nguoi thuc hien.
    FhirObservationResult ConvertDoctorObservation(DoctorObservationInputDto input, string doctorStaffId, string doctorFullName);
}

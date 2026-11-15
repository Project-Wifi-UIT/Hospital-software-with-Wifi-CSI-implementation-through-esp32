// Giao dien dich vu chuyen doi du lieu song WiFi CSI tho sang dinh dang chuan y te FHIR R4 Observation.
// Tach biet logic kiem tra va dong goi FHIR khoi tang giaook tiep HTTP API va tang luu tru SQL.
using HospitalUsers.DTOs.FhirObservation;

namespace HospitalUsers.Services.FhirObservation;

// Hop dong dich vu chuyen doi du lieu CSI cua benh nhan sang chuoi JSON FHIR Observation.
public interface IFhirObservationService
{
    // Kiem tra tinh hop le cua dau vao va chuyen doi sang tai nguyen FHIR R4 Observation.
    FhirObservationResult ConvertCsi(CsiObservationInputDto input);
}

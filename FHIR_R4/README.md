# FHIR R4 (`FHIR_R4/`)

Shared FHIR R4 contracts, observation converters, and clinical FHIR client used across `API/` (`HospitalApi`), `UI/` (`HospitalUsers`), and `DICOM/` (`Hospital.Imaging`):

- `FhirObservationContracts.cs` — Request/response DTOs for device CSI conversion (`POST /api/FhirObservation/receive-csi`) and doctor observations (`POST /api/fhir/observations`).
- `FhirPatientContracts.cs` — FHIR R4 `Patient` sub-records (identifiers, telecoms, address, emergency contact, consents, room sensor overview, access history) and `FhirPatientJsonSerializer` for the Patient Portal.
- `FhirObservationService.cs`, `IFhirObservationService.cs`, `FhirObservationResult.cs` — Validation and FHIR R4 `Observation` JSON conversion without requiring a separate FHIR database.
- `FhirClient.cs` — Azure FHIR / clinical `ImagingStudy` & `Binary` client used by `DICOM/Hospital.Imaging` and `API/ClinicalStore.cs`.

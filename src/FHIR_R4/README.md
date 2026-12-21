# FHIR R4 (`src/FHIR_R4/`)

Shared FHIR R4 contracts, observation converters, and clinical FHIR client used across `src/API/` (`HospitalApi`), `src/UI/` (`HospitalUsers`), `src/Shared/`, and `src/DICOM/` (`Hospital.Imaging`):

- `FhirObservationContracts.cs` — Request/response DTOs for device CSI conversion (`POST /api/FhirObservation/receive-csi`) and doctor observations (`POST /api/fhir/observations`).
- `FhirPatientContracts.cs` — FHIR R4 `Patient` sub-records (identifiers, telecoms, address, emergency contact, consents, room sensor overview, access history) and `FhirPatientJsonSerializer` for the Patient Portal.
- `FhirObservationService.cs`, `IFhirObservationService.cs`, `FhirObservationResult.cs` — Validation and FHIR R4 `Observation` JSON conversion without requiring a separate FHIR database.
- `FhirClient.cs` — Azure FHIR / clinical `ImagingStudy` & `Binary` client used by `src/DICOM/Hospital.Imaging` and `src/API/Clinical/ClinicalStore.cs`.

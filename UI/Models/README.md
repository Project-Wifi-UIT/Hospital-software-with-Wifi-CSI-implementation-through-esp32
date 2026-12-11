# Shared Contracts & Models (`UI/Models/`)

Core DTOs and domain models shared across `UI/` and `API/`:

- `User.cs` — Staff account domain model (`UserId`, `StaffId`, `ApprovalStatus`, `ApprovedRole`, `ManagedRoom`, `TokenVersion`).
- `ApiContracts.cs`, `OperationsContracts.cs`, `MonitoringAndPatientContracts.cs` — Authentication, admin, CSI, and monitoring DTOs.
- `ClinicalContracts.cs`, `HandoffContracts.cs` — Encrypted clinical envelopes, imaging study/DICOM contracts, and room handoff notes.
- *(Note: FHIR R4 observation DTOs live in `../../FHIR_R4/FhirObservationContracts.cs` and are linked into both `UI` and `API`.)*

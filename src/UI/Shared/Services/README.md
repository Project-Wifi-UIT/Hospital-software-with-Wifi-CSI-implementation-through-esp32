# Application Services (`UI/Services/`)

Client and shared business services:

- `HospitalApiClient.cs`, `HospitalApiClient.Imaging.cs` — HTTPS API client for auth, `/api/me`, admin, CSI, observations, and encrypted DICOM imaging.
- `AuthService.cs`, `AdminService.cs`, `PasswordAttempts.cs`, `Validation.cs`, `ServiceContracts.cs`, `CsiService.cs`, `DomainExtensions.cs` — Shared validation, lockout tracking, auth/admin orchestration, and CSI helpers.
- *(Note: FHIR R4 observation services live in `../../FHIR_R4/` and are linked into `UI/` and `API/`.)*

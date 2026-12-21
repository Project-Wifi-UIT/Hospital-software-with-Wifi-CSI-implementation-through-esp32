# Shared UI Services (`src/UI/Shared/Services/`)

Client HTTP and domain helper services for `HospitalUsers`:

- `HospitalApiClient.cs`, `HospitalApiClient.Departments.cs` — HTTPS API client for auth, `/api/me`, admin, CSI, observations, encrypted DICOM imaging, and department routing endpoints.
- `DomainExtensions.cs` — UI-side extension and service interfaces (`IPatientAssistantService`, `IPatientAssistantResetService`).
- *(Note: shared DTOs, validation, and `UserRepository` live in `../../../Shared/Shared.csproj`; patient portal services live in `../../Patient/Services/`.)*

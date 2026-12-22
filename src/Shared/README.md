# Shared Library (`src/Shared/`)

Shared class library (`Shared.csproj`, `net10.0`) referenced by `src/API/HospitalApi.csproj`, `src/UI/HospitalUsers.csproj`, and smoke test projects, replacing legacy cross-project `<Compile Include>` links:

- `Contracts/` — API, admin, clinical, handoff, operations, patient assistant, and department catalog contracts.
- `CSI/` — Shared CSI console and fleet DTOs (`ConsoleContracts.cs`).
- `Cryptography/` — Shared cryptographic envelope helpers.
- `Data/` — Parameterized SQL Server repository (`UserRepository.cs`) and embedded `patient-assistant-reference.json`.
- `FHIR/` — Shared FHIR R4 contracts and helpers.
- `Security/` — `PasswordHasher.cs`, `CompactJwe.cs`, and `DeviceApiKeyValidator.cs`.
- `Services/` — Shared validation and domain service helpers.

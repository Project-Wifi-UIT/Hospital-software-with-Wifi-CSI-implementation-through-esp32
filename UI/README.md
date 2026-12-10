# Windows Desktop Client (`UI/`)

Windows Forms (`net10.0-windows`, High-DPI `PerMonitorV2`) hospital desktop application (`HospitalUsers.csproj`):

- Connects exclusively over HTTPS to `API/` (`HospitalApi`) using encrypted JWT sessions and TOTP MFA.
- Links shared FHIR R4 DTOs/services from `../FHIR_R4/` and CP-ABE/AES-GCM cryptography from `../ABAC_CP_ABE/ClinicalCryptography.cs`.
- Subfolders: `Forms/` (WinForms screens), `Services/` (HTTP API client, auth, admin, validation), `Models/` (API & clinical contracts), `Data/` (`UserRepository`), `Security/` (`PasswordHasher`, `CompactJwe`), `Policies/` (confidentiality agreement), and `Diagnostics/` (UI & SQL test harnesses).

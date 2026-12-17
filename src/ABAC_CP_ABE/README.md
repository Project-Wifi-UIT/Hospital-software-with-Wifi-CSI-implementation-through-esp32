# ABAC & CP-ABE (`ABAC_CP_ABE/`)

Attribute-Based Access Control and Ciphertext-Policy Attribute-Based Encryption (CP-ABE) components for protected clinical records and DICOM envelopes:

- `HospitalAbe/` — Go CP-ABE CLI (`main.go`, `go.mod`, `go.sum`) providing `setup`, `issue-doctor`, `issue-recovery`, encrypt/decrypt operations used by `API` and `SmokeTest`.
- `ClinicalCryptography.cs` — Shared AES-GCM + CP-ABE envelope sealing and unsealing wrapper linked by both `API/HospitalApi.csproj` and `UI/HospitalUsers.csproj`.
- Policy & authority enforcement in `API/`: `ScopedAuthority.cs` (22 roles, 30 powers), `AssignmentAuthority.cs`, `ClinicalAssignment.cs`, `ClinicalAccess.cs`, and `ClinicalRotationWorker.cs`. See [docs/CLINICAL-ABAC-CPABE.md](../docs/CLINICAL-ABAC-CPABE.md) and [docs/AUTHORITY-HIERARCHY.md](../docs/AUTHORITY-HIERARCHY.md).

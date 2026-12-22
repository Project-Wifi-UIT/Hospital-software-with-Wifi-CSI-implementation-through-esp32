# ABAC & CP-ABE (`src/ABAC_CP_ABE/`)

Attribute-Based Access Control and Ciphertext-Policy Attribute-Based Encryption (CP-ABE) components for protected clinical records and DICOM envelopes:

- `HospitalAbe/` — Go CP-ABE CLI (`main.go`, `go.mod`, `go.sum`) providing `setup`, `issue-doctor`, `issue-recovery`, encrypt/decrypt operations used by `src/API/` and `tests/SmokeTest/`.
- `ClinicalCryptography.cs` — Shared AES-GCM + CP-ABE envelope sealing and unsealing wrapper (see also `src/Shared/Cryptography/`).
- Policy & authority enforcement in `src/API/Authorization/` and `src/API/Clinical/`: `ScopedAuthority.cs` (22 roles, 30 powers), `AssignmentAuthority.cs`, `ClinicalAssignment.cs`, `ClinicalAccess.cs`, and `ClinicalRotationWorker.cs`. See [docs/CLINICAL-ABAC-CPABE.md](../../docs/CLINICAL-ABAC-CPABE.md) and [docs/AUTHORITY-HIERARCHY.md](../../docs/AUTHORITY-HIERARCHY.md).

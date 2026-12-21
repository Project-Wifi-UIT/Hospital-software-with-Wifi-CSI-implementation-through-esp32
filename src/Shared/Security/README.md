# Security Helpers (`src/Shared/Security/`)

Shared cryptographic primitives compiled into `HospitalApp.Shared` (used by `src/UI/` and `src/API/`):

- `PasswordHasher.cs` — PBKDF2-SHA256 (`600,000` iterations, 16-byte random salt) password hashing and constant-time verification.
- `CompactJwe.cs` — Compact JWE AES-256-GCM encryption/decryption helpers.
- `DeviceApiKeyValidator.cs` — Device API key helper types.
- *(Note: CP-ABE/AES-GCM clinical envelope sealing lives in `../../ABAC_CP_ABE/ClinicalCryptography.cs`.)*

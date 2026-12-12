# Documentation (`docs/`)

Architecture guides, security contracts, authority hierarchy specifications, and test evidence:

- `AUTHORITY-HIERARCHY.md` — Complete 13-ticket, 22-role, 30-power `ScopedAuthority` architecture, routes, migrations `008`/`009`, and verification commands.
- `ROLE-ACCOUNTS.md` — **DEV / STAGING ONLY** directory of all 23 seeded test accounts (`StaffId`, password, DB role, `AuthorityRole`, capabilities, and SoD boundaries).
- `SCOPED-APPOINTMENTS.md` — Scoped appointment & delegation configuration and HTTP walkthrough.
- `CLINICAL-ABAC-CPABE.md`, `THONG-KE-THAY-DOI-ABAC-CPABE.md` — Clinical ABAC/CP-ABE encryption, Azure FHIR, and Orthanc integration guides.
- `OBSERVATION-AUDIT-LOCAL.md`, `AUDIT-EVIDENCE-HANDOVER.md` — Observation access audit, independent `HospitalEvidence` mTLS receipt verification, operational alert outbox, and handover checklist.
- `AUTHENTICATOR.md`, `FRIEND-INTEGRATION.md`, `ADMIN-ACCESS-*.md` — TOTP MFA, JWT/CSI integration, and Tailscale admin boundary contracts.
- `CLIENT-QUICKSTART.txt`, `PROJECT-REVIEW.md`, `REPORT-v0.9.0-legacy-desktop-jwt-cleanup.md` — Client quickstart and release reports.
- `evidence/2026-10-23/` and `issues/` — Historical UI verification captures and issue design notes.

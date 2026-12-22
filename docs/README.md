# Documentation (`docs/`)

Architecture guides, security contracts, authority hierarchy specifications, and test evidence:

- `AUTHORITY-HIERARCHY.md` — Complete 13-ticket, 22-role, 30-power `ScopedAuthority` architecture, routes, migrations `008`/`009`, and verification commands.
- `ROLE-ACCOUNTS.md` — **DEV / STAGING ONLY** directory of all 23 seeded test accounts (`StaffId`, password, DB role, `AuthorityRole`, capabilities, and SoD boundaries).
- `SCOPED-APPOINTMENTS.md` — Scoped appointment & delegation configuration and HTTP walkthrough.
- `CLINICAL-ABAC-CPABE.md`, `THONG-KE-THAY-DOI-ABAC-CPABE.md` — Clinical ABAC/CP-ABE encryption, Azure FHIR, and Orthanc integration guides.
- `OBSERVATION-AUDIT-LOCAL.md` and `adr/` (`0001`–`0004`) — Observation access audit across versioned reads, durable rate-limit summaries, independent `HospitalEvidence` mTLS receipt verification, operational alert outbox, and architecture decision records.
- `AUTHENTICATOR.md` and `ADMIN-ACCESS-IMPLEMENTATION.md` — TOTP MFA, JWT/CSI integration, and Tailscale admin boundary status.
- `CSI.md` — Wi-Fi CSI console, fleet monitoring, and LAN receiver architecture.
- `CLIENT-QUICKSTART.txt`, `PROJECT-REVIEW.md`, and `REPORT-v0.9.0-legacy-desktop-jwt-cleanup.md` — Client quickstart and release reports.
- `evidence/2026-10-23/` — Historical UI verification captures.

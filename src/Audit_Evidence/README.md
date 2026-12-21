# Audit & Evidence (`src/Audit_Evidence/`)

Independent Observation access audit receipt authority and cross-store verifier service:

- `HospitalEvidence/` — Standalone ASP.NET Core mTLS service (`HospitalEvidence.csproj`) pinning SHA-256 client certificates separately for `Submitter` (`POST /events`) and `Auditor` (`GET /audit/events`, `GET /audit/events/{id}`, `GET /audit/requests/{id}/outcomes`), signing/verifying rotatable HMAC-SHA256 receipts (`ReceiptAuthority.cs`), persisting to `HospitalEvidence/database/001-evidence.sql`, and running the read-only `verify <from:O> <until:O>` CLI (`AuditVerifier.cs`).
- Integrates with `src/API/Auditing/` (`ObservationAudit.cs`, `ObservationEvidence.cs`, `OperationalAlerts.cs`, `RateLimitRejectionAudit.cs`), `Database/010-clinical-record-access-events.sql`, and `Database/011-rate-limit-rejection-audit.sql`. See [docs/OBSERVATION-AUDIT-LOCAL.md](../../docs/OBSERVATION-AUDIT-LOCAL.md), [ADR 0003](../../docs/adr/0003-require-a-receipt-for-every-observation-version.md), and [ADR 0004](../../docs/adr/0004-summarize-overflow-rate-limit-rejections.md).

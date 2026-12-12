# Audit & Evidence (`Audit_Evidence/`)

Independent Observation access audit receipt authority and cross-store verifier service:

- `HospitalEvidence/` — Standalone ASP.NET Core mTLS service (`HospitalEvidence.csproj`) pinning SHA-256 client certificates separately for `Submitter` (`POST /events`) and `Auditor` (`GET /audit/events`, `GET /audit/events/{id}`, `GET /audit/requests/{id}/outcomes`), signing/verifying rotatable HMAC-SHA256 receipts (`ReceiptAuthority.cs`), persisting to `HospitalEvidence/database/001-evidence.sql`, and running the read-only `verify <from:O> <until:O>` CLI (`AuditVerifier.cs`).
- Integrates with `API/ObservationAudit.cs`, `API/ObservationEvidence.cs`, `API/OperationalAlerts.cs`, and `Database/010-clinical-record-access-events.sql`. See [docs/OBSERVATION-AUDIT-LOCAL.md](../docs/OBSERVATION-AUDIT-LOCAL.md) and [docs/AUDIT-EVIDENCE-HANDOVER.md](../docs/AUDIT-EVIDENCE-HANDOVER.md).

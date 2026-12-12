# Audit/Evidence Agent handover — Observation Access Audit & Evidence Feature

## Start here

Continue on branch `feature/observation-audit-evidence` (based on `main`,
Release 0.9.3), ported from `https://github.com/25520840-code/Cryptography-Project.git`
(`33046342`). It combines Hospital App's 0.9.3 codebase (22-role `ScopedAuthority`,
server-backed account management, HL7 FHIR R4 Patient Portal, and organized layout
`API/`, `UI/`,
`Audit_Evidence/`, `FHIR_R4/`, `DICOM/`, `ABAC_CP_ABE/`, `Database/`, `Server/`,
`SmokeTest/`, `docs/`) with the Observation Access Audit, Independent Evidence
Service (`HospitalEvidence`), WinForms support details, and Operational Alerts.

Keep any predeployment production backup outside Git with restricted local ACLs,
never commit credentials or server host specifics, and run local acceptance tests
before modifying any staging or production schema.

## Current files and evidence

| Area | Implementation in the repository |
| --- | --- |
| API | `API/AuditContracts.cs`, `API/ObservationAudit.cs`, `API/ObservationEvidence.cs`, `API/OperationalAlerts.cs`, `API/RateLimitRejectionAudit.cs`, and updates to `API/Program.cs`, `API/ClinicalAccess.cs`, `API/ClinicalEndpoints.cs`, `API/AssignmentAuthority.cs`, `API/WorkflowStore.cs`, `Server/start-api.py`. Covers current, head, and numbered version (`/records/{id}/versions/{number}`) Observation reads, supports both legacy grants and 22-role `ScopedAuthority` + emergency read modes using `ScopedAuthority.LockAtRelease` so external HTTPS receipt waits never deadlock `ScopedAuthority.SerializeAsync`, classifies expired vs revoked scoped assignments (`grant_expired` vs `permission_missing`), returns consistent `404 ACCESS_UNVERIFIED` denials for missing and inaccessible `ImagingStudy` reads, and implements bounded rate-limit queueing with count-only overflow summaries (`OpenProof`, in-process open-window rollback detection, authenticated delivery checkpoints, real post-response outcomes with in-process retry and late journal fallback, renewable SQL owner leases, SQL commit-slot reconciliation, legacy `"rate-limit-audit"` spool quarantine, per-row tolerant JSON spool decoding, derived `.lock` path collision validation, and shared foreground-priority background admission). Feature-gated by `Clinical:Enabled` + `Audit:Enabled` (and `Audit:Alerts:Enabled` for durable incident alerts). |
| Evidence service | `Audit_Evidence/HospitalEvidence/` contains an independent SQL store (`EvidenceStore.cs`), mTLS submitter/auditor certificate pin checks (`Program.cs`), rotatable HMAC-SHA256 receipt authority (`ReceiptAuthority.cs`), read-only comparison CLI (`AuditVerifier.cs`), and `Audit_Evidence/HospitalEvidence/database/001-evidence.sql`. Validates explicit `decision`, `outcome`, and `rate_limit_summary` event types (requiring `intervalEndUtc <= recordedAtUtc`), preserves configured URL path prefixes and exact UTC offsets, and reports malformed or mismatched records explicitly without expecting outcomes for summaries. |
| Hospital SQL | `Database/010-clinical-record-access-events.sql` creates `dbo.ClinicalRecordAccessEvents` (numbered after 0.9.1's `007`–`009` migrations). `Database/011-rate-limit-rejection-audit.sql` creates `dbo.RateLimitRejectionQueue`, `dbo.RateLimitOverflowSummaries`, `dbo.RateLimitAuditOwners`, and `dbo.RateLimitCommitSlots` with column-scoped `UPDATE` grants for `hospital_app`. Local Docker dev helpers live in `Database/Initialize-AuditDevSql.ps1` (applying `002`–`011`), `Database/Copy-AuditDevBaseline.ps1`, and `Database/Restore-AuditDevBaseline.ps1`. |
| WinForms | `UI/Forms/ClinicalRecordsForm.cs`, `UI/Services/ClinicalSupportDetails.cs`, and `UI/Services/HospitalApiClient.cs` add opaque support messages and a **Sao chép thông tin hỗ trợ** copy button (`Code | RequestId | UTC`) across current and numbered version reads. |
| Isolated tests | `.github/workflows/ci.yml` runs `SmokeTest/HospitalApi.SmokeTests` in three modes (default, `--all-hierarchy`, and `--audit-only`), `SmokeTest/EvidenceSmokeTests`, and `SmokeTest/ImagingSmokeTests -- --audit-support`. `SmokeTest/Program.cs` also defines standalone `--clinical-assignment`, `--rate-limit-sql <dir>` (LocalDB migration 010/011 and concurrent SQL queue checks), and `--verify-role-seed <repo-root>` modes. `SmokeTest/VersionReceiptChecks.cs`, `SmokeTest/RateLimitSummaryChecks.cs`, and `SmokeTest/OperationsAlertChecks.cs` execute under `--audit-only`. |
| Live SQL harness | `SmokeTest/Run-AuditMilestone.ps1` and `docs/OBSERVATION-AUDIT-LOCAL.md` describe the live synthetic local run against Docker SQL Server. The live SQL acceptance script and `HospitalEvidence.SmokeTests -- --sql` remain to be executed against local Docker SQL instances. |

## Resume the local milestone

1. **Provision local synthetic SQL instances (Docker Desktop):**
   Run `./Database/Initialize-AuditDevSql.ps1` in PowerShell 7 on Windows to start
   loopback-only `HospitalAuditSynthetic` (`127.0.0.1,22433`, migrations `002`–`011`)
   and `HospitalEvidenceDev` (`127.0.0.1,22434`, `001-evidence.sql`) with
   current-user DPAPI credentials under `%LOCALAPPDATA%\HospitalAuditDev\sql`.
2. **Run live SQL & end-to-end milestone checks:**
   - Run `SmokeTest/EvidenceSmokeTests` with `--sql` (supplying `AUDIT_TEST_EVIDENCE_SQL`,
     `AUDIT_TEST_HOSPITAL_WRITER_SQL`, `AUDIT_TEST_HOSPITAL_READER_SQL`, `AUDIT_TEST_HMAC`).
   - Build `artifacts/hospital-abe.exe` from `ABAC_CP_ABE/HospitalAbe` if not present,
     then run `./SmokeTest/Run-AuditMilestone.ps1 -UseProvisionedDev`.
3. **Obtain and verify a predeployment baseline backup before production rollout:**
   - Capture a checksummed `COPY_ONLY` full backup on the database server, stream it
     using `./Database/Copy-AuditDevBaseline.ps1 -SshTarget <ssh-user>@<tailscale-ip> -BackupName <baseline-backup>.bak`,
     and verify/restore it into a separate `HospitalAuditDev` instance with
     `./Database/Restore-AuditDevBaseline.ps1 -BackupPath <path-to-bak>`.
4. **Provision production secrets & migration (pending):**
   - Provision a durable API-only `Workflow__ProtectionKeys` directory for `AuditReplayProof`.
   - Keep active/retired `EVIDENCE_HMAC_<KeyId>` secrets outside Git; deploy `HospitalEvidence`
     separately with pinned mTLS certificates.
   - Add `010-clinical-record-access-events.sql` and `011-rate-limit-rejection-audit.sql`
     to `Server/deploy-authenticator.py` once the baseline restore and live Docker SQL
     acceptance tests pass.
5. **Later operations & lifecycle roadmap:**
   - Finding acknowledgment, explicit repair permission, and fresh verification before closure
     (admin sees only finding ID, type, detection time; auditor investigates history).
   - Retention policy: 15 days online and 90 days total measured from independent acknowledgment,
     separately encrypted ZIP archives verified before cleanup, automatic/auditor holds, and
     excluding production audit events from future dev copies.

## Existing verification commands

```powershell
dotnet build HospitalApp.slnx -c Release
dotnet run --no-build --project SmokeTest/HospitalApi.SmokeTests.csproj -c Release
dotnet run --no-build --project SmokeTest/HospitalApi.SmokeTests.csproj -c Release -- --all-hierarchy
dotnet run --no-build --project SmokeTest/HospitalApi.SmokeTests.csproj -c Release -- --clinical-assignment
dotnet run --no-build --project SmokeTest/HospitalApi.SmokeTests.csproj -c Release -- --audit-only
dotnet run --no-build --project SmokeTest/HospitalApi.SmokeTests.csproj -c Release -- --rate-limit-sql Database
dotnet run --no-build --project SmokeTest/EvidenceSmokeTests/HospitalEvidence.SmokeTests.csproj -c Release
dotnet run --no-build --project SmokeTest/ImagingSmokeTests/HospitalUsers.ImagingSmokeTests.csproj -c Release -- --audit-support
dotnet run --no-build --project SmokeTest/HospitalApi.SmokeTests.csproj -c Release -- --verify-role-seed .
```

## PR #20 merge requirements

Both policies below require implementation and passing regression tests in PR #20
before merge. Production provisioning and rollout are separate milestones.

### [Receipts for every encrypted version](adr/0003-require-a-receipt-for-every-observation-version.md)

Implemented across current, head, and numbered version Observation reads and covered by
`SmokeTest/VersionReceiptChecks.cs` under `--audit-only`.

- [x] Read `/records/{id}/versions/1` before and after a correction, then open version 2.
  For each read, verify that a missing or invalid receipt, or loss of either `Read`
  or `ReadHistory` during the wait, results in zero ciphertext bytes.
- [x] Check that the decision and outcome identify the logical Observation and resolved
  clinical version, including when two versions share an encryption policy. A failed
  lookup may record the requested number but must leave the resolved version absent.
- [x] Save version 3 while a receipt for version 2 is pending. Expect a numbered read
  to return version 2 if its identity, policy and access checks still pass. A latest-version
  read must stop when the head changes.
- [x] List `/records/{id}/versions` with `Read` and `ReadHistory` while receipts are unavailable.
  Check that the list returns metadata alone and that losing either permission blocks it.

### [Rate-limit summaries](adr/0004-summarize-overflow-rate-limit-rejections.md)

Implemented across `RateLimitAuditBuffer`, `RateLimitAuditWorker`, file and SQL stores,
and `HospitalEvidence`, and covered by `SmokeTest/RateLimitSummaryChecks.cs`,
`--rate-limit-sql Database`, and `SmokeTest/EvidenceSmokeTests`. The operational alert
counter tracks incidents and has different counting rules.

- [x] Fill the bounded queue for individual rejections. While independent delivery is
  delayed, expect `429 RATE_LIMITED` after a durable queue write or summary increment
  and `503 TEMPORARY_SERVICE_ERROR` if neither succeeds. Each response must have its
  own support ID. Overflow storage must omit individual support IDs.
- [x] Confirm that authorized reads can still obtain receipts during a burst of rejections.
  After a restart, reconcile individual records and summary counts with the total
  captured. Count each captured rejection exactly once.
- [x] Verify one independent receipt per closed summary, including after delivery retries.
  The verifier must compare the count and interval across both stores, report a mismatch
  if either changes, and expect no individual response outcome for a summary.

## Decisions to preserve

- Audit protected Observation reads across `/records/{id}`, `/records/{id}/head`, and
  `/records/{id}/versions/{number}`.
  Identified `ImagingStudy` reads bypass decision submission and are excluded from outcome
  recording, so they emit zero Observation audit events. Unclassified attempts can emit
  events with `resourceType` set to `unknown`.
  Clinical reasons stay internal; WinForms displays only the opaque public support code,
  request ID, and UTC time.
- Under `ScopedAuthority:Enabled=true`, `/records/{id}` and `/records/{id}/head` carry
  `ScopedAuthority.LockAtRelease` so `initial_read` and `final_read` HTTPS evidence waits
  never hold `ScopedAuthority.SerializeAsync` and never deadlock concurrent revocations.
- For individually audited requests, store separate immutable `decision` and `outcome`
  events under one `X-Request-ID`. Preserve both API recording time and independent
  HMAC acknowledgment time. Retry transient evidence errors at most once within the
  2-second budget for the same immutable `EventId`.
- A valid independent receipt can permit release during a hospital SQL journal outage if the
  final session/grant/policy check succeeds; missing receipts, TLS/pin rejection, verification
  failure, or failed final access checks block release with zero ciphertext bytes.
  In this revision, `OpenProof` blocks unauthenticated edits and in-process high-water tracking detects live rollback of open windows, while offline whole-storage snapshot rollback prior to window closure remains outside local detection without external synchronous attestation (intentionally excluded per ADR 0004).
- Legacy file spools (`"rate-limit-audit"`) are quarantined under `"rate-limit-audit-v2"` with only verified decisions migrated; earlier synthetic pre-sealed outcomes and unauthenticated summaries are never attested or drained automatically, and earlier development migration `011` SQL staging tables must be stopped, archived for investigation, and retired rather than drained by an old worker.
- Operational alert spooling (`OpsAlertQueue`) tracks up to `MaxTrackedRequests = 4096`
  distinct request IDs per incident. At capacity, each failing observation whose request ID
  is absent from `incident.Requests` increments `OverflowRequests`, so repeated overflow IDs
  can count more than once in `AffectedRequests` (`Requests.Count + OverflowRequests`).
  The allowlisted `AlertExcerpt` sent to `IOperationsReview` (production only, 10s deadline
  fallback) includes the generated `IncidentId` and an `Environment` label limited to
  `production`, `staging`, `development`, or `test`. SMTP retries use stable incident IDs
  and `Message-ID` values.

# Local Observation access audit

The protected current-record (`/records/{id}`), head (`/records/{id}/head`), and
numbered version (`/records/{id}/versions/{number}`) GET routes use the audit service
when `Clinical__Enabled=true` and `Audit__Enabled=true` (and cooperate safely with
`ScopedAuthority__Enabled=true` via `ScopedAuthority.LockAtRelease`). A decision is
acknowledged and verified by the independent store before a clinical response is
released. The API checks the current session, patient grant/appointment, and emergency
access again after the receipt wait. Each response outcome has its own event ID and shares
the decision's request ID. Metadata-only version history (`/records/{id}/versions`)
requires both `Read` and `ReadHistory` and remains outside the receipt requirement.
Audited rate-limited rejections capture durably before returning `429 RATE_LIMITED`
(or `503 TEMPORARY_SERVICE_ERROR` on capture failure), using a bounded individual queue
and count-only overflow summaries per UTC interval delivered asynchronously under
foreground-priority coordination. An HTTP success describes the server response.
Decryption happens in WinForms.

## Reproduce the local milestone

1. Keep the predeployment SQL backup outside the repository.
   `Database/Restore-AuditDevBaseline.ps1` restores that backup into `HospitalAuditDev`.
   The milestone requires the separate `HospitalAuditSynthetic` database on the local
   default instance or port `22433`. Use synthetic accounts and clinical content there
   for the deliberate missing-row test.
2. Apply `Database/010-clinical-record-access-events.sql` and
   `Database/011-rate-limit-rejection-audit.sql` (in order, after `002`–`009`) to that
   synthetic database. Provision `HospitalEvidenceDev` on a separately administered local
   SQL instance (`22434`), and apply
   `Audit_Evidence/HospitalEvidence/database/001-evidence.sql` there.
   The evidence service login needs the `evidence_writer` role in that database.
   (`Database/Initialize-AuditDevSql.ps1` automates both local Docker SQL fixtures.)
3. In PowerShell 7.4 or later, supply `AUDIT_TEST_HOSPITAL_SQL` for the synthetic
   hospital database, `AUDIT_TEST_HOSPITAL_WRITER_SQL` for the API journal user,
   `AUDIT_TEST_HOSPITAL_READER_SQL` for the auditor's read-only user, and
   `AUDIT_TEST_EVIDENCE_SQL` for the independent test instance. Supply
   `AUDIT_TEST_HMAC` as a Base64-encoded random 32-byte test key. Retain this key for
   verifying the synthetic receipts on later runs. Test environments use their own
   credentials. With `-UseProvisionedDev`, `SmokeTest/Run-AuditMilestone.ps1` imports
   DPAPI XML credentials automatically from `%LOCALAPPDATA%\HospitalAuditDev\sql`.
4. Build `artifacts/hospital-abe.exe` from `ABAC_CP_ABE/HospitalAbe` before running
   `SmokeTest/Run-AuditMilestone.ps1`. From the repository root, run the checks below.
   The milestone script creates a temporary certificate authority, HTTPS server
   certificate, and separate submitter and auditor client certificates. It starts
   the evidence service on loopback and scopes each child process's environment
   to its role.

```powershell
dotnet run -c Release --project SmokeTest/ImagingSmokeTests/HospitalUsers.ImagingSmokeTests.csproj -- --audit-support
dotnet run -c Release --project SmokeTest/HospitalApi.SmokeTests.csproj -- --audit-only
dotnet run -c Release --project SmokeTest/HospitalApi.SmokeTests.csproj -- --rate-limit-sql Database
dotnet run -c Release --project SmokeTest/EvidenceSmokeTests/HospitalEvidence.SmokeTests.csproj
./SmokeTest/Run-AuditMilestone.ps1
```

`--rate-limit-sql Database` exercises migrations `010` and `011`, column-scoped `UPDATE`
grants for `hospital_app`, runtime execution strictly as `hospital_app`, concurrent
`SqlRateLimitAuditStore` writers, `dbo.RateLimitAuditOwners` renewable owner leases,
`dbo.RateLimitCommitSlots` fixed-size privacy-preserving commit reconciliation,
open-summary and checkpoint proofs, live open-window rollback detection, and crash-recovery
reconciliation against a disposable `(localdb)\MSSQLLocalDB` database.

For the standalone SQL evidence checks, explicitly set `AUDIT_TEST_EVIDENCE_SQL`,
`AUDIT_TEST_HMAC`, `AUDIT_TEST_HOSPITAL_WRITER_SQL`, and `AUDIT_TEST_HOSPITAL_READER_SQL`
in the invoking environment, then run:

```powershell
dotnet run -c Release --project SmokeTest/EvidenceSmokeTests/HospitalEvidence.SmokeTests.csproj -- --sql
```

The milestone script requires the test operator to be able to delete **one synthetic
row** in the hospital database. It targets the event ID emitted by that invocation
and verifies the independent receipt before deleting. It then runs the read-only
auditor again and expects a finding naming the missing event. The resulting
discrepancy is intentional. The encrypted record and independent evidence survive.

## Investigate a test event

The auditor CLI compares a half-open UTC interval from both stores. Supply
`EVIDENCE_VERIFY_HOSPITAL_SQL` with read-only access to the hospital event table,
`EVIDENCE_VERIFY_URL`, `EVIDENCE_VERIFY_PFX` and its password using
`EVIDENCE_VERIFY_PFX_PASSWORD`. The local harness pins its ephemeral HTTPS
server with `EVIDENCE_VERIFY_SERVER_PIN`. The CLI does not receive the HMAC key.
Use ISO round-trip timestamps with seven fractional digits and an explicit UTC offset.

```powershell
dotnet Audit_Evidence/HospitalEvidence/bin/Release/net10.0/HospitalEvidence.dll verify 2026-12-02T00:00:00.0000000+00:00 2026-12-03T00:00:00.0000000+00:00
```

Exit code 0 means verification completed without findings for that interval.
Code 1 indicates findings. Code 2 means verification could not complete.
Request IDs in **Sao chép thông tin hỗ trợ** refer to individual attempts.
Closed `rate_limit_summary` events reconcile count and UTC interval across both stores
with no individual response outcomes and no individual support IDs.
Open overflow windows carry `OpenProof` and live in-process high-water count tracking;
offline whole-storage snapshot rollback prior to window closure is outside local detection
without external synchronous attestation, which is outside the receipt model defined by ADR 0004.
An integrity mismatch or missing hospital copy alone does not identify who
changed or deleted a row.

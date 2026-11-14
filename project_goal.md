# Wi-Fi Sensing Project Goals

## Branch update: FRIEND-INTEGRATION-01 (2026-11-14)

The owner explicitly requested integration of the friend's JWT, account-management
and CSI proposal, retaining SQL Server/TOTP, plus Vietnamese ASCII source comments.
This authorizes this bounded software implementation ahead of hardware validation.
See [the implemented contract and limitations](docs/FRIEND-INTEGRATION.md) and
[task record](docs/issues/friend-integration.md). The branch now contains a bounded
v1 raw-record upload/read surface, device-room checks, SQL migration 005 and tests.
It does not complete the original recorder/session/manifest pipeline or establish
hardware/clinical evidence. Earlier “no CSI routes/schema” observations below are
historical baseline statements, not the state of this branch. No deployment occurred.

## Context

The project currently contains a hospital authentication application and a local ESP32 CSI recorder prototype. The CSI recorder has useful reliability features, but it is stored under the ignored `output/` directory and is not yet integrated into the hospital system.

The reference document is:

- `D:\Doc\Project COCK\Wifi Sensing.pdf`
- *Hands-on Wireless Sensing with Wi-Fi: A Tutorial*
- Zheng Yang et al., arXiv:2206.09532v1

AI collaboration rules and handoff requirements are defined in [`AGENTS.md`](AGENTS.md).

The implementation must remain evidence-based. Do not claim clinical detection, fall detection, sleep monitoring, or occupancy inference until the corresponding dataset, validation, and evaluation exist.

## Current implementation assignment

- **Task:** `SERVER-CSI-INGEST-01`
- **Owner:** Codex (implementation); Agy (review); Copilot (contract and integration).
- **Status (2026-11-14):** Blocked / not implemented. Agy's review confirmed that the required prerequisite Steps 1–4 are incomplete; no ingestion implementation or deployment was performed.
- **Requested scope:** Implement this task only. The task ID currently occurs in `AGENTS.md` as an example, rather than a concrete assignment with approved contracts and a file list.
- **Inspection:** The API has no CSI ingestion module; `database/` contains account/profile/password-reset/authenticator scripts, but no CSI schema. The capture prototype remains under ignored `output/esp32-capture/`. Existing unrelated working-tree changes must be preserved.
- **Required inputs from Copilot and the owners:** Versioned request/response contract and limits; accepted session/record fields and provenance rules; reviewed storage schema and transaction/idempotency semantics; device identity and authorization contract supplied by the authentication/authorization owners; explicit files/modules permitted to change.
- **Expected acceptance once specified:** Focused coverage of valid, malformed, oversized, duplicate, unauthorized, and failed-write requests, with no partial persistence. Exact expected responses and duplicate/conflict behavior must be specified before implementation.
- **Validation plan:** Build the affected API and run focused ingestion tests against synthetic data and isolated storage, then run `git diff --check`. Do not send SMS, run production tests, or deploy as part of this assignment.
- **Stop condition:** Hand off the bounded implementation and validation evidence for review. Do not add UI, model training, patient linkage, or change authentication/authorization policy.
- **Changes in this inspection:** This task-status section only; implementation files and existing unrelated changes remain untouched.

### Agy review record (2026-11-14)

**Status:** Blocked / not implemented. Production files were not modified by the review.

**Critical sequence gate:** `SERVER-CSI-INGEST-01` has no implementation. There are no CSI session or ingestion routes in `HospitalApi/Program.cs`, no CSI schema or idempotency migration in `database/`, and no CSI ingestion coverage in `HospitalApi.SmokeTests/`. Complete the server sequence Steps 1–4 before implementation: track/reproduce the recorder, validate real hardware capture, finalize the versioned record/manifest contract, and add the reviewed database schema.

**Security and authorization gate:** The current bearer `SessionStore` authenticates interactive users, while `AdminNetworkBoundary` only protects admin routes. A separate capture-device/collector identity and authorization contract is required before exposing `/api/csi/*`. The contract must define raw-CSI and derived-event permissions, `401` versus `403` behavior, and audit events, with negative tests for unauthenticated users and unauthorized roles/devices.

**Throughput and integrity gates:** The global 16 KiB request-body limit and 120-request/minute per-IP limit cannot support unchunked CSI parts or per-packet HTTP ingestion. The contract must specify bounded chunk/batch sizes, endpoint-specific limits, rate behavior, idempotency keys such as session plus part/sequence range, and atomic no-partial-write semantics. It must also enforce schema-version checks, preserve unknown or missing telemetry as null, validate firmware/sequence provenance without fabrication, and reject malformed or unsupported records explicitly.

**Reproducibility and validation gate:** The authoritative recorder remains under ignored `output/`, firmware identity and legacy sequence extraction are unverified, and the required hardware, disconnect/reconnect, and three-hour endurance evidence is missing. Track the authoritative source/contracts and add focused tests for valid, malformed, oversized, duplicate/idempotent, unauthorized, and partial-write cases before claiming completion.

**Review commands and limitations:** Agy ran `git status --short --branch`, `git branch -a`, `git worktree list`, and recursive source searches across `HospitalApi/`, `HospitalApi.SmokeTests/`, `database/`, and `docs/`. Build, test, and hardware commands were not run because no CSI implementation exists. ESP32 flash, camera synchronization, and three-hour USB endurance remain unverified.

## Primary goal

Build a reproducible, privacy-aware Wi-Fi CSI sensing pipeline that can:

1. Capture complete CSI records from ESP32 hardware.
2. Validate data quality, timing, sequence integrity, and packet loss.
3. Generate deterministic, labelled datasets.
4. Train and evaluate a clearly defined sensing task.
5. Integrate approved derived events—not unrestricted raw CSI—into the hospital application.

## Team ownership and work plan

The application work is divided by responsibility. Each owner must keep their changes focused, document public contracts, and add tests for behavior they introduce.

### Anh Khoa — Authentication

**Responsibility:** Prove who the user is and manage the user's authenticated session.

Tasks:

- Implement and maintain registration, login, logout, password reset, OTP, MFA, and session/token handling.
- Define authentication API request/response contracts and error states.
- Protect credentials and recovery codes; never log passwords, OTP values, or secrets.
- Add account-state handling for pending, active, locked, disabled, and recovery flows.
- Add unit, API, SQL, and client-flow tests for successful and failed authentication.
- Document local development, SMTP/test delivery, configuration, and recovery behavior.

**Acceptance criteria:**

- A user can complete the supported registration, login, OTP/MFA, logout, and recovery flows.
- Invalid, expired, reused, and rate-limited credentials or OTPs are rejected.
- Sessions are invalidated correctly on logout, reset, lockout, and account disablement.
- Authentication tests do not require real patient data or production secrets.

### Dang Khoa — Authorization

**Responsibility:** Decide what an authenticated user, service, or device is allowed to do.

Tasks:

- Define roles, permissions, resource ownership, and administrative boundaries.
- Implement server-side authorization policies for API routes, CSI data, derived events, patient-linked data, and administration.
- Separate authentication failures (`401`) from authorization failures (`403`).
- Add least-privilege rules for raw CSI, processed features, derived events, audit data, and configuration.
- Add device/service authorization for approved ESP32 capture clients and ingestion jobs.
- Add authorization audit events and tests for role escalation, cross-user access, tenant/zone access, and disabled accounts.
- Document the permission matrix and migration/seed behavior.

**Acceptance criteria:**

- Every protected endpoint has an explicit authorization policy.
- Users cannot access resources outside their role, ownership, zone, or assigned scope.
- Raw CSI requires stricter permission than approved derived events.
- Authorization tests cover allow, deny, missing-claim, expired-session, and privilege-escalation cases.
- Denied actions are auditable without exposing sensitive payloads.

### Khoi — User interface

**Responsibility:** Build the hospital client experience and connect it to approved backend contracts.

Tasks:

- Implement login, registration, OTP/MFA, password recovery, session-expiry, and logout screens.
- Implement role-aware navigation and controls without treating client-side hiding as security.
- Build the approved hospital workflow for viewing derived sensing events; do not expose raw CSI by default.
- Display validation, loading, timeout, retry, `401`, and `403` states clearly.
- Keep UI state, API models, and error messages synchronized with Anh Khoa's authentication contracts and Dang Khoa's authorization rules.
- Add UI tests for navigation, field validation, session expiry, role-based visibility, denied requests, resizing, and accessibility.
- Document how to run the client with local API and test configuration.

**Acceptance criteria:**

- The client completes authentication and recovery flows against the documented API.
- The UI responds safely to expired sessions and denied permissions.
- Role-based controls are consistent with server authorization but do not replace server checks.
- UI tests cover the supported screen sizes and the main success/failure paths.
- No password, OTP, token, raw CSI, or patient-identifying data is written to screenshots or logs.

### Shared integration rules

1. Anh Khoa publishes the identity/session contract before dependent integration work.
2. Dang Khoa publishes the role and permission matrix using the identity claims supplied by Anh Khoa.
3. Khoi may use mocked contracts while backend work is in progress, then must run integration tests against the real API.
4. API contract changes require an updated test, client model, and documentation entry.
5. Authentication proves identity; authorization enforces access; UI presentation must not be used as an access-control boundary.
6. Cross-cutting work—database migrations, deployment configuration, security review, privacy decisions, and final integration tests—must be reviewed by all three owners.

### You — Server and ESP32

**Responsibility:** Own the server platform, CSI data contracts, database/storage integration, deployment, ESP32 firmware, and the USB capture path. Coordinate with Anh Khoa for identity/session integration and Dang Khoa for authorization policy decisions.

#### Current implementation status

**Already present on the server:**

- ASP.NET Core API host with `/health`, public status page, authentication endpoints, bearer sessions, rate limits, generic error handling, and request-size limits.
- Authenticator-app registration/login/recovery flow with SQL persistence, recovery codes, account lockout, session revocation, and smoke/SQL checks.
- Basic administrator boundary using `IsAdmin` plus a Tailscale network restriction.
- Deployment scripts and documentation for the current API release.

**Still missing on the server:**

- CSI session, raw-record, annotation, and derived-event database schema.
- Versioned CSI ingestion contract and endpoint for approved ESP32 devices or recorder jobs.
- Query endpoints for approved derived events and session health.
- Device identity/credential verification and replay/idempotency handling for uploads.
- Fine-grained authorization integration for raw CSI, processed features, derived events, zones, and administration. Dang Khoa must define the permission matrix; you must provide the server enforcement points.
- Audit events for CSI access, ingestion, correction, export, and deletion.
- End-to-end server tests covering valid payloads, malformed payloads, duplicate uploads, oversized data, unauthorized devices, and partial-write prevention.

**Already present in the ESP32/capture prototype:**

- USB-first Python recorder that preserves raw received bytes before parsing.
- Bounded writer queue, rotation, hashes, manifests, disk reserve checks, interruption/recovery inspection, annotations, and explicit failure states.
- Parser tests for malformed data, sequence observations, queue drops, truncation telemetry, damaged parts, and missing parts.
- Revised receiver telemetry for metadata, firmware queue drops, truncation, processed records, serial errors, and UDP errors.

**Still missing or unverified on ESP32:**

- The authoritative firmware, recorder, and tests are under ignored `output/`; a clean checkout cannot reproduce them.
- No confirmed ESP32 build, flash, USB capture, device identity, or supported ESP-IDF environment has been validated.
- The current 512-byte copied CSI limit and original-byte preservation boundary still need hardware verification.
- Sequence provenance, actual packet rate, firmware queue behavior, and radio-loss interpretation are not experimentally validated.
- No accepted three-hour capture has been completed.
- USB disconnect, reconnect, disk-full, process interruption, restart/recovery, clock discontinuity, and annotation synchronization remain pending.
- No approved offline export from capture manifests to the server's CSI/session contract exists.

#### Your next tasks

1. **Track and reproduce the ESP32 implementation — Critical**
   - Move the authoritative files from ignored `output/` into a tracked source location, or make the ignore rule intentionally track the required files.
   - Pin the supported ESP32 model, ESP-IDF version, Python dependencies, firmware build identity, serial settings, and sender/receiver configuration.
   - Add a clean-checkout build and capture guide.

2. **Validate firmware and recorder on real hardware — Critical**
   - Build and flash the sender and receiver.
   - Capture through the documented USB path and record device/firmware/build metadata.
   - Measure received rate, memory use, queue pressure, truncation, malformed records, and serial errors.
   - Confirm that the receiver's metadata and health counters match the host manifest.

3. **Finish capture reliability acceptance — Critical**
   - Run a minimum three-hour capture.
   - Test USB disconnect/reconnect, process termination, restart, disk-full, external-disk removal, malformed input, and interrupted final parts.
   - Require explicit `complete`, `complete_with_drops`, `complete_no_valid_csi`, or `failed` outcomes with recovery evidence.
   - Document what is measured versus what remains unknown; do not call sequence gaps radio loss without proof.

4. **Define the server CSI data contract and database — Critical**
   - Create migrations and repositories for sessions, device/build metadata, raw-record references or approved uploads, annotations, derived events, provenance, and audit records.
   - Keep raw CSI separate from patient-identifying data.
   - Define size limits, retention/deletion behavior, immutable-record rules, schema versioning, and idempotency keys.

5. **Implement secure CSI ingestion and query APIs — Critical**
   - Add authenticated device/session creation and bounded upload endpoints.
   - Validate device identity, schema version, timestamps, sequence provenance, lengths, checksums, and duplicate requests before writing.
   - Reject malformed or unauthorized data without partial writes.
   - Add read endpoints for session health and approved derived events; keep raw CSI restricted.
   - Apply Dang Khoa's authorization matrix at every server boundary.

6. **Connect capture output to the server safely — High**
   - Build an offline exporter or uploader that preserves manifest provenance and can resume safely.
   - Support retry, duplicate detection, interruption recovery, and explicit server acknowledgement.
   - Do not upload camera footage or patient-identifying information until privacy and retention decisions are approved.

7. **Deploy and observe the server path — High**
   - Add configuration and migration steps for the CSI schema.
   - Add structured operational metrics for accepted, rejected, duplicate, delayed, and failed uploads without logging raw CSI or secrets.
   - Verify the API behind the existing deployment and document rollback behavior.

#### Your completion criteria

- A clean checkout builds the server, recorder, and firmware with documented versions.
- A real ESP32 capture produces a verified manifest and passes the long-session acceptance tests.
- A versioned CSI session can be uploaded, resumed, deduplicated, queried, and audited.
- Invalid, oversized, replayed, unauthorized, and partially written requests are rejected safely.
- Raw CSI access is restricted; derived-event access follows Dang Khoa's permission matrix.
- Server, recorder, and hardware validation results are recorded with exact commands and outcomes.

## Required work

### 1. Track and reproduce the CSI implementation — Critical

- Move the authoritative CSI firmware, recorder, tests, and documentation out of ignored `output/`, or explicitly configure Git to track them.
- Document ESP32 model, ESP-IDF/toolchain version, firmware build, flashing, serial configuration, and host dependencies.
- Keep ESP32-to-ESP32 ESP-NOW over USB serial as the primary capture baseline; do not use 4 MB flash / 32 MB RAM routers or EOL OpenWrt firmware (such as TP-Link TL-WR740N, OpenWrt 19.07.10 EOL 2022) as an OpenWrt packet injector, CSI forwarder, or hospital/lab gateway. Any router/AP introduced for isolated lab networking or API forwarding must run actively supported firmware (e.g., OpenWrt 23.05+ or vendor-supported builds with security updates), have at least 16 MB flash and 128 MB RAM, and enforce WPA2/WPA3 and VLAN isolation.
- Ensure a clean checkout can build and run the capture tooling.

**Acceptance criteria**

- A clean checkout contains all required CSI source files.
- The documented build and capture commands work on a clean machine.
- Firmware and recorder versions are written into every recording manifest.

### 2. Define the CSI record contract — Critical

- Preserve raw CSI bytes and all radio metadata required for analysis.
- Record device ID, firmware version, channel, bandwidth, RSSI, rate, timestamps, sequence values, original length, stored length, and truncation status.
- Reject unsupported record formats explicitly.
- Define the accepted CSI length and byte encoding.

**Acceptance criteria**

- A schema document and machine-readable manifest exist.
- Golden-record tests verify parsing and byte-for-byte preservation.
- Truncated, malformed, unsupported, and incomplete records are clearly classified.

### 3. Validate loss and sequence accounting — Critical

- Determine whether sequence numbers are sender-provided, receiver-generated, or otherwise defined.
- Separate firmware queue drops, host queue drops, malformed records, serial/transport failures, truncation, duplicates, reordering, resets, and sequence-gap candidates.
- Test counter reset, wraparound, duplicate, reorder, and malformed telemetry cases.

**Acceptance criteria**

- The manifest distinguishes each loss category.
- Documentation does not describe sequence gaps as radio loss unless this is experimentally proven.
- Automated fixtures cover all counter edge cases.

### 4. Validate timing and long-session reliability — High

- Preserve UTC and monotonic host timestamps.
- Define synchronization markers and measure their uncertainty.
- Test USB disconnect, reconnect, process interruption, disk-full, malformed input, restart, and recovery.
- Perform a real multi-hour ESP32 capture.

**Acceptance criteria**

- A three-hour capture completes within memory and disk limits.
- Recovery produces a manifest identifying complete, incomplete, dropped, and failed portions.
- Synchronization limitations and measured error bounds are documented.

### 5. Build an evidence-aware annotation workflow — High

- Define the first sensing task and supported labels.
- Store label source, zone, timestamp, uncertainty, notes, confirmation state, and correction history.
- Keep user labels, camera observations, phone observations, and unknown/occluded intervals separate.
- Do not convert camera or phone observations into confirmed clinical labels automatically.

**Acceptance criteria**

- Labels can be reviewed and corrected without modifying raw recordings.
- Unknown and uncertain periods are preserved.
- Annotation fixtures and reviewer-correction tests pass.

### 6. Implement deterministic preprocessing and dataset generation — High

- Keep raw recordings immutable.
- Implement versioned amplitude and phase preprocessing, calibration, filtering, windowing, and feature extraction.
- Generate datasets with recording provenance and preprocessing version.
- Prevent subject/session leakage between training and test sets.

**Acceptance criteria**

- Reprocessing the same input produces the same output.
- Every derived sample links to its raw recording and label provenance.
- Dataset generation fails explicitly for invalid or incomplete inputs.
- Train/test splits are session- or subject-independent.

### 7. Establish model baselines and evaluation — Critical

- Select one initial sensing task before implementing advanced models.
- Implement a simple baseline before CNN, RNN, CNN-RNN, or adversarial models.
- Define handling for unknown, uncertain, and out-of-distribution samples.
- Report precision, recall, F1, confusion matrix, false alarms, missed events, latency, and held-out results.

**Acceptance criteria**

- Training and evaluation are reproducible from documented commands.
- Results use held-out sessions or subjects.
- No clinical or operational claim is made without measured evidence.

### 8. Integrate derived sensing events with the hospital system — Critical

- Define a versioned API contract for CSI sessions and derived events.
- Add authenticated ingestion and query endpoints only after the sensing schema is stable.
- Validate device identity, timestamps, sequence data, payload size, and malformed input.
- Add database migrations and repository/service layers.
- Keep raw CSI/session data separate from patient-identifying data.
- Add authorization, audit logging, and failure handling.
- Add a minimal dashboard or workflow only for approved derived events.

**Acceptance criteria**

- API, database, and client behavior are covered by automated tests.
- Unauthorized users cannot access CSI or derived events.
- Invalid payloads are rejected without partial writes.
- Raw CSI is not exposed to users unless explicitly authorized.

### 9. Implement privacy and governance controls — High

- Define consent and monitored-area rules.
- Document retention, deletion, backup, export, and cloud-transfer behavior.
- Define who may access raw CSI, processed features, and derived events.
- Keep real patient data out of fixtures, test recordings, screenshots, and reports.
- Record privacy decisions in project documentation.

**Acceptance criteria**

- Retention and deletion behavior is implemented or explicitly blocked with a documented decision.
- Access-control tests cover raw data and derived events.
- Test data contains no real patient information.

## Recommended implementation order

1. Choose the first sensing task and product boundary.
2. Track and reproduce the CSI capture implementation.
3. Finalize the CSI record contract and loss accounting.
4. Run hardware, disconnect, synchronization, and endurance validation.
5. Build annotation, preprocessing, and dataset generation.
6. Train a baseline and publish evaluation results.
7. Design and implement secure hospital ingestion.
8. Complete privacy, retention, authorization, and operational documentation.

## Out of scope until explicitly approved

- Clinical diagnosis or treatment decisions.
- Claims of fall, sleep, respiration, heartbeat, or patient monitoring accuracy.
- Automatic conversion of camera or phone observations into confirmed labels.
- Advanced deep-learning architectures before a validated baseline.
- Patient identity linkage before privacy and authorization requirements are approved.

## Required validation commands

Run the smallest relevant checks after each change. The current CSI recorder test command is:

```powershell
python -m unittest discover -s output/esp32-capture/implementation -p test_capture.py -v
```

Also run the applicable project builds:

```powershell
dotnet build HospitalApi/HospitalApi.csproj -c Release
dotnet build HospitalUsers/HospitalUsers.csproj -c Release
dotnet build HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release
git diff --check
```

Record command results and distinguish code failures from environment failures such as locked build artifacts.

## Admin account access workstream — gated

Source: `output/admin-account-access/concepts_brief.md` (2026-11-14). This is a working hypothesis awaiting explicit owner readiness confirmation and EGM review. It does not authorize creating accounts, sending SMS, collecting identity documents, changing production authentication or authorization policy, or deploying a new access path.

### Product boundary

- Provide an admin interface for creating, approving, deactivating/deleting accounts, and assigning approved roles.
- Keep privileged admin UI operations behind a private Tailscale network restriction and server-enforced administrator authorization. Client-side button hiding is not a security boundary.
- Keep ordinary registration and login on the intended Cloudflare path.
- Require applicants to match an existing hospital staff record and verify the phone number already stored for that record. SMS verification proves control of the registered number; it does not grant a clinical role.
- Permit self-registered, phone-verified applicants to access only hospital news/general information until an administrator approves the role.
- Offer optional authenticator enrollment after successful login and from Settings. Support standard TOTP codes compatible with Microsoft Authenticator and Google Authenticator; confirm a generated code before enabling enrollment.
- Treat email-based recovery evidence and live video review as a proposed, protected process only. Do not store real identity documents or credentials in source control or test fixtures.

### Decisions required before production behavior

- GUI platform and exact Tailscale/private-network enforcement, including the privileged API boundary.
- SMS provider, delivery configuration, resend/rate limits, outage behavior, and test-account policy.
- Login requirements after authenticator enrollment and whether SMS remains a fallback.
- Staff-record matching, mismatch responses, phone changes, and record ownership.
- Account deletion versus deactivation, audit retention, last-administrator protection, and first-administrator provisioning.
- Password flow and first-login setup.
- Recovery evidence submission, reviewer authorization, retention, audit trail, session revocation, and factor-reset procedure.
- News/general-information destination and restrictions before role approval.
- Authentication ownership confirmation with Anh Khoa.

### Codex task list

#### `ADMIN-ACCESS-01` — Prepare the proposed access contract

- **Status (2026-11-14):** Revised under `ADMIN-ACCESS-01R`; Agy accepted the documentation revision and Copilot verified the handoff. Policy approval is not claimed. The historical smoke failure is addressed by `ADMIN-SMOKE-01` below, pending review.
- **Deliverable:** [`docs/ADMIN-ACCESS-CONTRACT.md`](docs/ADMIN-ACCESS-CONTRACT.md), covering independent account/phone/role/TOTP states, trusted-record matching, privileged operations, response semantics, source-observed gaps, and unresolved owner decisions.
- **Validation:** Source review against the brief, API/service models and login/registration forms; `git diff --check` and explicit whitespace checking for the new document. No production code, models, database, accounts, SMS or deployment changed.
- **Owner:** Codex
- **Reviewer:** Agy; Copilot integration check
- **Inputs:** this section, `output/admin-account-access/concepts_brief.md`, `AGENTS.md`, existing authentication/authorization contracts, and the current `HospitalUsers/Forms/LoginForm.cs` and `RegisterForm.cs` flows.
- **Change:** Document proposed account states, staff-record matching inputs, phone-verification states, role-approval states, admin operations, TOTP enrollment states, and explicit `401`/`403`/validation/error responses. Mark unresolved policy decisions as blocked rather than inventing defaults.
- **Expected files:** a focused contract/design document under `docs/` plus only the directly related test fixtures or API model files if needed.
- **Acceptance:** every flow distinguishes authentication from authorization; no applicant can self-assign a role; admin operations include server-side authorization and private-network enforcement requirements; unresolved decisions are listed.
- **Validation:** Rebuilt smoke validation failed at `AuthenticatorChecks.cs:78`; the `--no-build` pass used a stale binary. Explicit whitespace checking is required because the deliverables are untracked; `git diff --check` alone is insufficient.
- **Stop:** do not change production login, registration, recovery, role policy, routing, or deployment behavior.

#### `ADMIN-ACCESS-02` — Inventory existing implementation and define seams

- **Status (2026-11-14):** Documentation revised under the explicit `ADMIN-ACCESS-02R` assignment; Agy accepted the revision and Copilot completed integration validation. Inventory now distinguishes direct-SQL and HTTP/UI tests, startup/constructor bypass paths, optional post-login/Settings enrollment, non-admin information wiring and endpoint assurance. No policy or production implementation is approved.
- **Evidence:** API and client Release builds exited 0 with zero warnings/errors; rebuilt smoke run exited 0 with 80 baseline checks. See `docs/ADMIN-ACCESS-INVENTORY.md` for exact commands, documentation checks and limits. These tests do not prove proposed SMS/information/enrollment workflows.
- **Status reconciliation:** Earlier blanket gates in this file and `docs/ADMIN-ACCESS-CONTRACT.md` are superseded for this explicitly requested inventory revision. `ADMIN-ACCESS-03`, `ADMIN-ACCESS-04` and production implementation remain blocked on owner decisions.
- **Owner:** Codex
- **Reviewer:** Agy
- **Prerequisite:** `ADMIN-ACCESS-01R` is accepted as documentation. The explicit assignment permits inventory revisions while preserving unresolved SMS/TOTP, trusted staff-source and lifecycle decisions; implementation remains gated. Do not implement from unresolved policy assumptions.
- **Inputs:** `ADMIN-ACCESS-01` contract and existing API, database, client, and test code.
- **Change:** Identify reusable services, database tables, policies, screens, and tests; specify the smallest modules that would change for staff matching, admin account management, private-network checks, and optional TOTP enrollment.
- **Expected files:** the contract/design document and, if appropriate, a short implementation-gap document under `docs/`.
- **Acceptance:** each proposed code change maps to an existing module or a clearly named new module; no duplicate authentication logic is proposed; authentication and authorization ownership boundaries remain explicit.
- **Validation:** `dotnet build HospitalApi/HospitalApi.csproj -c Release`; `dotnet build HospitalUsers/HospitalUsers.csproj -c Release`; `git diff --check`.
- **Stop:** do not implement unresolved policy decisions or connect an SMS provider.

#### `ADMIN-ACCESS-03` — Implement test-only contract coverage after approval

- **Owner:** Codex
- **Reviewer:** Agy; Anh Khoa for authentication behavior; Dang Khoa for authorization behavior
- **Status (2026-11-14):** `ADMIN-ACCESS-03R` and `ADMIN-ACCESS-03-DECISION-CLOSURE` documentation are accepted by Agy and verified by Copilot. Test implementation remains blocked by unresolved D02.1–D02.9 matching rules, the D05 role matrix and controls, additional row-specific gates, and pending authentication/authorization/UI reviews.
- **Prerequisite:** `ADMIN-ACCESS-01` and `ADMIN-ACCESS-02` accepted, with the owner confirming the material decisions above.
- **Change:** Add focused tests for staff-record mismatch, arbitrary-phone rejection, phone verification without role approval, approved-role access, admin-only operations, private-network denial, optional TOTP enrollment confirmation, replay/expiry/rate limits, and safe error responses.
- **Expected files:** existing API/client test projects and only the production modules directly required by the approved contract.
- **Acceptance:** tests use synthetic staff records and test delivery/storage only; no real phone, identity document, credential, or production endpoint is used; unauthorized requests fail without partial state changes.
- **Validation:** the smallest affected test command(s), applicable `dotnet build` commands, and `git diff --check`, with exact results recorded.
- **Stop:** do not send SMS, create a production account, collect recovery evidence, or deploy.

#### `ADMIN-ACCESS-04` — Implement the approved slice only

- **Owner:** Codex
- **Reviewer:** Agy; Copilot final integration check
- **Prerequisite:** `ADMIN-ACCESS-03` passes and the human owner approves the implementation slice.
- **Change:** Implement only the explicitly approved API/database/client modules, migrations, audit events, and documentation. Preserve existing working-tree authenticator changes and avoid unrelated CSI/UI work.
- **Acceptance:** focused tests pass; admin API authorization and private-network restrictions are enforced server-side; audit and error handling do not expose secrets or identity documents; migration/rollback and deployment implications are documented.
- **Validation:** affected builds/tests, `git diff --check`, `git status --short`, and a complete diff review.
- **Stop:** hand off with changed files, commands/results, assumptions, security/privacy considerations, and unverified hardware/external-service checks. Do not expand scope.

### Agy review of `ADMIN-ACCESS-01` (2026-11-14)

**Status:** Needs owner decision; blocked for Codex implementation. Agy made no file changes and did not use SMS, production services, or identity evidence.

- **High — Authentication conflict:** The proposed optional SMS-first flow and SMS fallback are incompatible with the current `AuthenticatorService` behavior, which requires TOTP setup or an authenticator credential for login/session issuance. The owner must choose SMS challenge-backed login/session issuance or mandatory TOTP before implementation. Tests must cover pending users, admin-created users, skipped enrollment, and post-enrollment fallback.
- **High — No trusted staff source:** Registration currently accepts applicant-supplied name, phone, role, and staff ID; the current data model has no authoritative staff directory or Social ID association. Define the authoritative source and atomic server-side record-linking flow before allowing SMS. Add synthetic tests for arbitrary-phone rejection, name/code/Social ID mismatch, duplicate linking, and phone-record changes without revealing which field failed.
- **Medium — Smoke-test boundary mismatch:** The private network gate rejects requests that do not arrive through the approved Tailscale socket, while existing admin smoke tests use loopback and expect `200`, `403`, and `400`. Add injectable/testable network-boundary configuration or dedicated boundary tests covering loopback/Cloudflare `404` concealment and valid Tailscale `401`/`403` enforcement.

Additional owner decisions remain open for first/last administrator protection, lifecycle and session revocation, recovery evidence and factor reset, complete audit coverage, SMS provider/rate/outage behavior, test-account policy, and pending-role news access.

### Agy validation update for `ADMIN-ACCESS-01` (2026-11-14)

- **High:** Rebuilt `HospitalApi.SmokeTests` fails at `AuthenticatorChecks.cs:78`; the passing `--no-build` result used a stale binary. The contract must treat this as a baseline regression until reproduced and fixed or explicitly explained.
- **High:** Current session validation does not support SMS-only users and does not revoke sessions on lockout, disablement, deletion, role change, or administrator changes. The contract now requires lifecycle, role, administrator, and revocation-stamp checks.
- **High:** Public staff matching must not reveal employee existence through different success/failure responses. Matched and unmatched attempts require indistinguishable responses and a mandatory negative test.
- **Medium:** Existing SQL role-decision constraints and the WinForms `OtpForm` Gmail-delivery coupling must be documented as implementation seams.
- **Low:** `git diff --check` does not validate untracked deliverables; explicit whitespace validation is required. The prior task status was stale and has been reconciled above.

#### Codex revision task — `ADMIN-ACCESS-01R`

- **Status (2026-11-14):** Complete as a documentation revision; Agy accepted it and Copilot completed integration review. `ADMIN-ACCESS-02` and later work remain blocked by owner decisions; the smoke repair is recorded separately under `ADMIN-SMOKE-01`.
- **Changes:** Only `docs/ADMIN-ACCESS-CONTRACT.md` and this task-status document. Recorded actual rebuilt validation; specified lifecycle/role/admin/revocation checks and required negative tests; reconciled public matching/error semantics with indistinguishable responses and decoy/no-dispatch requirements; mapped SQL role predicates and the legacy Gmail delivery UI. No production source, API model, migration, provider, account, or deployment changed.
- **Actual validation:** `dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release` rebuilt, printed 14 PASS lines, then terminated with an unhandled exception at `AuthenticatorChecks.cs:78` (`Password plus TOTP creates administrator session`); PowerShell reported exit code `-532462766`. Later checks were not reached. The combined assertion expects an admin-route 200 over loopback, which conflicts with the private socket boundary; its output alone does not establish whether login succeeded. Agy's stale `--no-build` pass is not evidence for current source. No test repair was attempted.
- **Documentation validation:** Explicit UTF-8 whitespace check over both untracked documents passed (only intentional two-space Markdown line breaks allowed; no tabs, other trailing whitespace or extra blank EOF lines). `git diff --check` passed; `git status --short` and complete document/revision-diff review confirmed unrelated entries were preserved.
- **Remaining gates:** SMS/TOTP model, trusted staff source, recovery, lifecycle/stamp implementation, network-boundary test seam, and owner authorization/privacy policy remain unresolved. Baseline failure remains open for a separately authorized repair. No hardware, manual account, SQL-integration or external-service validation is claimed.
- **Owner:** Codex
- **Reviewer:** Agy; Copilot integration check
- **Inputs:** `docs/ADMIN-ACCESS-CONTRACT.md`, this section, `output/admin-account-access/concepts_brief.md`, and Agy's review evidence.
- **Change:** Revise only the contract and task-status documentation. Address all five Agy findings: record the rebuilt smoke-test failure and stale `--no-build` limitation; specify lifecycle/role/administrator/revocation checks; require indistinguishable staff-match responses and decoy/no-dispatch tests; map the SQL role-decision constraint and `OtpForm` Gmail coupling; and use explicit whitespace validation for untracked documents.
- **Acceptance:** The contract and `project_goal.md` agree on status and gates; unresolved SMS/TOTP, trusted staff-source, recovery, lifecycle, network-boundary, and owner-policy decisions remain explicitly blocked; no production code, API model, migration, SMS provider, account, or deployment is changed.
- **Validation:** Run the rebuilt smoke suite and record its actual result; run an explicit whitespace check over both untracked documents; run `git diff --check`, `git status --short`, and review the complete documentation diff/status.
- **Stop:** Do not start `ADMIN-ACCESS-02`, implement SMS/TOTP, alter session behavior, change admin authorization, or add production tests until the owner decisions are approved.

### `ADMIN-SMOKE-01` — Repair the existing admin smoke baseline

- **Authorization:** User request, “Improve smoke test.” This is a bounded repair of existing behavior, not approval of the proposed SMS/account workflow.
- **Owner:** Codex; reviewer: Agy; integration: Copilot.
- **Status (2026-11-14):** Revised after Agy's Major logout finding; Agy accepted the source/documentation review and Copilot completed integration validation.
- **Inputs:** Existing authenticator smoke suite, `AdminNetworkBoundary`, and the reproduced line-78 loopback/private-boundary mismatch.
- **Files:** `HospitalApi.SmokeTests/AuthenticatorChecks.cs`, new `HospitalApi.SmokeTests/AdminBoundaryChecks.cs` and `HospitalApi.SmokeTests/README.md`, a minimal optional service-composition callback in `HospitalApi/Program.cs`, and this status document. Unrelated working-tree changes are preserved.
- **Acceptance/result:** Separate token issuance/profile/admin checks; real loopback 404 concealment, including forwarded-header spoofing; simulated private-socket 401/403/200/400 behavior; unchanged state on denied staff writes; 17 address/configuration cases; normal production composition ignores the test-only header. Production boundary and policies are unchanged.
- **Validation:** `dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release` rebuilt and exited 0: 58 API/authenticator checks + 17 boundary cases + 2 normal-pipeline spoofing checks (77 total). The first repaired run uncovered Windows Event Log write denial during the intentional outage case; console-only logging in the test host resolved that environment dependency. The expected IOException now produces the asserted 503. `git diff --check`, explicit whitespace checks for new files and `git status --short` were reviewed.
- **Implications:** No migrations, external services, accounts, SMS, package dependencies or deployment changes. Private socket metadata is simulated only in test middleware; real Tailscale/Cloudflare, SQL persistence, hardware and manual client acceptance remain unverified.
- **Stop:** Hand off the existing-behavior test repair. Owner decisions for SMS/TOTP, staff records, lifecycle and recovery remain gated; do not start `ADMIN-ACCESS-02` or implement those policies.

#### `ADMIN-SMOKE-01` review revision

- **Scope:** Address the Major vacuous logout assertion and two documentation/logging nits. Owner: Codex; review: Agy/Copilot. Only `HospitalApi.SmokeTests/AuthenticatorChecks.cs`, `HospitalApi.SmokeTests/AdminBoundaryChecks.cs`, their README, the follow-up status in `docs/ADMIN-ACCESS-CONTRACT.md`, and this status document changed in this revision. Production sources and unrelated work remain untouched.
- **Result:** Replaced the loopback admin-queue logout assertion with an exact `/api/me` 401 exception check after a successful client profile read. Separately verified a captured token gives 200 before logout, the logout endpoint acknowledges success, and the same token gives 401 afterward. Disabled Event Log through configuration in the normal-composition check host, without injecting test middleware. Cross-referenced current smoke evidence from the contract without claiming integration acceptance.
- **Validation:** `dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release` rebuilt and exited 0: 61 API/authenticator checks + 17 boundary cases + 2 normal-pipeline checks (80 total). This supersedes the earlier 77-check run's vacuous logout coverage. Copilot reran the command and reproduced exit 0 with the same 80 checks. `git diff --check`, explicit whitespace checks on all five revised files, and `git status --short --branch` passed/reviewed.
- **Implications and stop:** No schema, API compatibility, authorization, deployment or credential changes. No SQL integration, external services, hardware or manual user testing performed. Review and integration are complete; all downstream owner-policy gates remain unchanged.

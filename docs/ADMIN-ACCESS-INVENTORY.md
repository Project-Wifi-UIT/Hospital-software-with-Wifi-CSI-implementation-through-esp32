# Admin account access implementation inventory

Task: `ADMIN-ACCESS-02`, revision `ADMIN-ACCESS-02R`
Owner: Codex; reviewer: Agy; integrator: Copilot.
Status: revision complete for review; documentation only, no implementation authorized.
Inputs: `project_goal.md`, `AGENTS.md`, `CONTRIBUTING.md`,
`docs/ADMIN-ACCESS-CONTRACT.md`, and
`output/admin-account-access/concepts_brief.md`.

This inventory maps the proposed work to the current seams. It is not an
authorization policy, wire contract, migration, or deployment plan. The
authentication owner is Anh Khoa, the authorization owner is Dang Khoa, and
client presentation is owned by Khoi. Unresolved policy defaults remain
unselected.

## Current seams and evidence

| Area | Existing source evidence | Gap and likely seam |
| --- | --- | --- |
| Registration and identity input | `HospitalUsers/Forms/RegisterForm.cs`, `Models/Registration`, `Services/AuthService.RegisterAsync`, `HospitalApi/AuthenticatorService.Register` accept applicant name, staff code, email, phone, department, requested role and password. | These are claims, not a trusted staff directory. Add a server-side staff-record resolver/linking component after the authoritative source and matching rules are approved. Do not make the form's phone or role authoritative. |
| Password/TOTP login | `HospitalApi/AuthenticatorService.Login` verifies the password, then always creates `totp-login` or `totp-setup-required`; only `Verify` issues a `SessionStore` session. `database/004-authenticator.sql` stores credentials, replay state, lockout and recovery-code hashes. | The proposed SMS-first/optional-TOTP model conflicts with the current mandatory-TOTP session path. Decide whether SMS verification can issue a limited or full session, and when TOTP becomes required, before changing `AuthenticatorService`, `SessionStore`, or client contracts. |
| Challenges | `HospitalApi/AuthenticatorChallenges` provides five-minute, purpose-bound, one-use in-memory TOTP challenges. `HospitalApi/OtpStore` is a separate legacy email/delivery-ticket store; `/api/auth/otp/send` and `/resend` currently return 410. | SMS challenges need an approved provider abstraction, stored-phone binding, purpose, expiry, retry/resend limits, outage behavior and persistence semantics. Do not repurpose the 410 email routes silently. |
| Sessions | `HospitalApi/SessionStore` stores hashed bearer tokens, staff ID, expiry and optional credential version; `Program.cs` reloads the user and authenticator and compares `SessionVersion`. Logout and password/authenticator changes revoke sessions. | Lifecycle, role, administrator and phone changes do not currently have a revocation stamp. Extend the session contract only after deciding account states, cross-instance invalidation, 401/403 behavior and atomicity. |
| Account data | `HospitalUsers/Models/User.cs` and `database/002-profile.sql` contain `IsAdmin`, `ApprovalStatus`, `ApprovedRole`, approval metadata and applicant phone. Existing statuses are `PENDING`, `APPROVED`, `REJECTED`; approved roles are `Doctor`, `Nurse`, `Edge_Engineer`. | Add lifecycle, trusted-record linkage, phone-version/verification and administrator-change state only through an approved migration. Do not overload `ApprovalStatus` to represent identity verification or account activity. |
| Existing approval | `IAdminService`, `AdminService`, `AdminForm`, and `UserRepository.DecideRequestAsync` support pending review. SQL requires a pending non-admin target, an admin actor and (for approval) equality between requested and approved role; update and `ApprovalAudit` insert share a transaction. | Role approval constraints must be reviewed before supporting record-backed role assignment, promotion, reassignment, rejection/reapplication or self/last-admin protection. Server checks, not the role combo box, are authoritative. |
| Admin routes and boundary | `HospitalApi/Program.cs` gates `/api/admin` and `/admin` before forwarded headers, returning 404 unless `AdminNetworkBoundary.Allows` accepts the configured Tailscale IPv4 local socket and a Tailscale peer. The admin group then requires `IsAdmin`. | Preserve both gates. The private listener, tailnet ACLs/grants, IPv6 treatment and GUI platform remain deployment/owner decisions. Direct API calls must receive the same enforcement as the GUI. |
| Client API seam | `HospitalUsers/Services/HospitalApiClient.cs` implements `IAuthenticatorAuthService` and `IAdminService`, tracks a bearer token, treats a challenge as incomplete login, and restricts private admin URLs to Tailscale IPv4 port 18082. | Add typed challenge/state fields and operations only after API review. Keep client visibility separate from server authorization and preserve 404/401/403 handling. |
| Client challenge UI | `LoginForm` and `RegisterForm` call `OtpForm.Complete`; `OtpForm` sends non-`totp-*` tickets to `OtpDeliveryForm`, which is the legacy Gmail/email path. `AuthenticatorForm` handles TOTP setup/login/recovery. | Add a dedicated stored-phone/SMS challenge presentation or a typed replacement seam. It must not accept an arbitrary destination or treat `ApiResult.Success` as a completed login when a challenge remains. |
| Recovery | `ForgotPasswordForm` calls `BeginRecoveryAsync`, completes the current TOTP/recovery-code flow, then calls `ResetPasswordAsync`; `AuthenticatorService.Recovery` is identifier-based and can issue a decoy challenge for an unknown user. | The proposed email-to-admin evidence workflow is not implemented. Add protected submission, reviewer authorization, retention, audit, factor reset and session-revocation modules only after policy approval. Never place identity images or credentials in fixtures/logs. |
| Audit | `database/002-profile.sql` has `ApprovalAudit`; `database/004-authenticator.sql` has `AuthenticatorAudit`. Approval and authenticator repository operations write their own events. | Define the event taxonomy, actor/target scope, transaction boundary, retention and redaction before adding lifecycle, phone, recovery, account or role events. |
| Tests | `HospitalApi.SmokeTests/AuthenticatorChecks.cs` uses in-memory users/credentials; `AdminBoundaryChecks.cs` covers socket cases and a test-only private-socket middleware; `AuthenticatorSqlChecks.cs` covers disposable SQL authenticator behavior. | Add synthetic staff/provider/revocation fixtures and negative coverage after the contract is approved. Existing smoke tests do not prove live Tailscale, Cloudflare, SQL production state, SMS delivery or manual client acceptance. |

## Proposed change-to-module map

| Proposed future change | Existing module to extend | Clearly named new module if approved | Dependencies and test seam |
| --- | --- | --- | --- |
| Trusted staff-record matching | `IUserRepository`, `AuthenticatorService.Register`, `AuthService` | `IStaffDirectory`/`StaffRecordResolver` plus a repository adapter for the authoritative source | Staff owner must define source, code/name/Social ID matching, normalization, duplicate linking, phone changes and indistinguishable matched/unmatched responses. Test with synthetic records and a fake provider; unmatched paths must dispatch zero SMS. |
| Stored-phone verification | `HospitalApi` challenge service and `HospitalUsers` auth contracts | `ISmsChallengeSender`, `StoredPhoneVerificationService`, and persistent challenge records if multi-instance durability is required | Requires provider, sender identity, stored phone version, purpose, expiry, resend/rate limits and outage semantics. Test arbitrary-phone rejection, changed-phone invalidation, replay, expiry, decoy and provider failure. |
| SMS/TOTP login model seam | `AuthenticatorService`, `AuthenticatorChallenges`, `SessionStore`, `ApiResult`/`OperationResult` | `LoginFactorPolicy` or an equivalent reviewed factor-orchestration service | Anh Khoa and owner must decide password-plus-SMS session scope, optional enrollment timing, post-enrollment fallback, recovery codes and whether admin accounts are exempt. Test pending/news access, admin-created first login, skipped enrollment and post-enrollment login. |
| Account lifecycle and session revocation | `User`, `UserRepository`, `SessionStore`, authenticated filter in `Program.cs` | `AccountLifecycleService` and a durable account/revocation repository | Decide provisioning/active/locked/disabled/deleted semantics, stamp propagation and 401 versus 403. Retain a token while changing each state; next use must fail without data or mutation. |
| Admin creation/deactivation/deletion | `IAdminService`, `AdminService`, `UserRepository`, `AdminForm`, `HospitalApiClient` | `AdminAccountService` and explicit lifecycle endpoints/DTOs | Requires actor scope, duplicate/linking behavior, soft versus hard delete, retention, last-admin protection and initial-password/setup policy. Test atomic mutation plus audit and no credential disclosure. |
| Role approval constraints | `AdminService`, `UserRepository.DecideRequestAsync`, `AdminForm`, `002-profile.sql` | `RoleApprovalPolicy` only if current predicates cannot express the approved matrix | Dang Khoa and owner must decide permitted transitions, promotion authority, reapplication and record-backed roles. Preserve server-side checks; add tests for self-escalation, stale decisions and permission downgrade. |
| Private Tailscale boundary and test seam | `AdminNetworkBoundary`, `ApiHost` middleware, `HospitalApiClient`, `AdminBoundaryChecks` | `IAdminNetworkPolicy`/test transport abstraction only if configuration injection is approved | Preserve production 404 concealment and socket-based checks. Test loopback/forwarded-header spoofing, simulated private 401/403/200/400, missing config, IPv4/IPv6 and normal production composition. Live tailnet/ACL/deployment remains unverified. |
| Recovery workflow | `ForgotPasswordForm`, `IAuthenticatorAuthService`, `AuthenticatorService` | `RecoveryRequestService`, protected evidence store, reviewer workflow and factor-reset service | Human owner, Anh Khoa and Dang Khoa must define channel, evidence, reviewers, retention, uncertainty handling, reset and revocation. Test only synthetic metadata/fake evidence handles; never real documents. |
| Audit events | Existing `ApprovalAudit` and `AuthenticatorAudit` repositories | `AuditEventWriter`/shared audit schema if events must be queried consistently | Define event names, actor/target, redaction, retention and transaction scope. Test denied and successful mutations, no secrets/tokens/OTP/TOTP seeds/images, and no audit row on rolled-back state. |
| Client challenge handling | `HospitalApiClient`, `LoginForm`, `RegisterForm`, `OtpForm`, `AuthenticatorForm` | `SmsChallengeForm` or a typed `ChallengeRouter` | Khoi and Anh Khoa must approve response fields and cancellation/retry behavior. Test challenge-not-session, stored-number display masking, resend/expiry/error mapping, and admin/public route selection. |

## Pending users' news/general-information access seam

This is a proposed implementation seam, not an approved destination or permission
policy. `HospitalUsers/Forms/MainForm.cs` currently displays profile and approval
status, an access notice, and an admin button. It does not retrieve hospital
news. `HospitalApi/Program.cs` exposes the public status page and `/health`, an
authenticated `/api/me`, and admin operations; neither the status page nor the
profile endpoint is the proposed news/general-information resource.

| Layer | Existing or proposed implementation seam | Dependencies and verification |
| --- | --- | --- |
| Resource | Proposed `HospitalInformationService` with an `IHospitalInformationRepository` for approved news/general-information items. A read-only `/api/information` route group is a candidate, not a selected URL or wire contract. | The human owner must select the destination, content source, published fields, permitted operations and restrictions. Do not treat patient, raw CSI, derived-event or administrative data as general information. No resource or repository exists under these proposed names yet. |
| Server authorization | Attach a proposed `PendingInformationAccessPolicy` endpoint filter/authorization handler to the approved information routes in `HospitalApi/Program.cs`, reusing the existing authenticated group and server-loaded identity. Dang Khoa owns its rules; Anh Khoa owns the session/phone-verification inputs. | The proposed flow permits an authenticated, phone-verified applicant with pending role approval to see only the owner-approved information resource set. `ApprovalStatus` alone cannot prove phone control or an active account. Define lifecycle, current phone-version checks, approved-user access and 401/403 behavior before implementing. The current authenticator-required session filter must not be bypassed to invent SMS-only access. |
| API/client | Extend `HospitalUsers/Services/HospitalApiClient.cs` with a typed information-read operation after contract review; add a proposed `HospitalInformationView` to `MainForm` and use the completed-login navigation in `LoginForm`. Reuse existing authentication services rather than adding a second login implementation. | Khoi owns navigation, loading, empty/error and session-expiry presentation. Endpoint/DTO names and the actual screen or external destination remain undecided. A hidden clinical/admin button is not authorization: direct API access must enforce the same restrictions. No new API model or screen is added here. |
| Tests | Proposed `PendingInformationChecks` in `HospitalApi.SmokeTests`, using synthetic identity/phone/lifecycle states and a fake `IHospitalInformationRepository`. Existing HTTP client seams are `HospitalApi.SmokeTests/AuthenticatorChecks.cs:157-168` and `HospitalUsers/Diagnostics/SelfTest.cs:102-121`; see the test distinctions below. | After policy approval, verify allowed information reads, missing/revoked-session 401, approved 403 semantics, direct attempts at restricted resources, phone/lifecycle changes and approval transitions. API-backed WinForms error presentation and `HospitalInformationView` require a new `ApiUiWorkflowTest` seam; the current SQL UI harness cannot prove them. None of these proposed information tests exist yet. |

The destination, content restrictions, public-versus-authenticated publishing,
behavior for rejected/locked/disabled accounts, and approved-user permissions
remain blocked on owner decisions. The proposed names above identify where an
approved design could be implemented; they do not select those decisions or
authorize new routes, policy defaults, schemas, authentication or SMS behavior.

## Client transport selection and direct-SQL boundary

`HospitalUsers/Program.cs` chooses the transport before constructing the forms:

- `--admin URL` creates `HospitalApiClient(URL, privateAdmin: true)` and
  `LoginForm(..., adminOnly: true)`. The client validates the private Tailscale
  IPv4/port-18082 address; server socket and administrator checks still apply.
- Ordinary startup reads `HOSPITAL_API_URL`; `hospital-client.json` supplies
  `ApiUrl` only when that value is blank. If the configuration file exists,
  startup validates the selected URL as HTTPS. With no API URL configured,
  startup falls back to `StableApiUrl`.
- `CLIENT_DISTRIBUTION` builds force `StableApiUrl` before configuration
  selection; the JSON file does not override that already populated URL. This differs from ordinary builds.
<!-- v0.9.0 - Xoa HOSPITAL_DB_CONNECTION va database connection choice khoi startup bullets; startup luon su dung API -->
<!-- v0.9.0 - Startup luon dung API; chi test-only Diagnostics.TestAuthService dung HOSPITAL_DB_CONNECTION -->
- Ordinary startup always uses the API (`HOSPITAL_API_URL` -> `hospital-client.json` `ApiUrl` -> `StableApiUrl`); it never constructs `AuthService(new UserRepository(...))`. Parameterless `LoginForm()`/`RegisterForm()` default to `new HospitalApiClient(Program.StableApiUrl)` (not SQL). `MainForm`/`AdminForm` no longer build a direct-SQL `AdminService` (v0.9.0). `HOSPITAL_DB_CONNECTION` is used only by the test-only diagnostics `Diagnostics.TestAuthService` over `UserRepository` in `UiWorkflowTest`/`SqlIntegrationTest`.

Direct SQL bypasses API bearer sessions, challenge orchestration, HTTP policy
filters and the API's private-network enforcement; repository constraints still
apply. In v0.9.0 the only remaining direct-SQL path is that test-only `TestAuthService` seam; no production startup or form constructor reads `HOSPITAL_DB_CONNECTION`.

## Service wiring, session scope and actual test seams

`ServiceContracts.cs` currently defines authentication and administration
interfaces, not non-admin information reads. A proposed
`IHospitalInformationService` there would expose only approved read operations,
implemented by `HospitalApiClient` and explicitly injected through completed
login navigation into `MainForm`/`HospitalInformationView`. Currently `LoginForm`
passes only `service as IAdminService` into `MainForm`; that is not suitable
wiring for non-admin information. Do not make news access depend on `IsAdmin`,
or use the SQL fallback to fill a missing information service.

`HospitalApiClient.VerifyOtpAsync` passes `login: true` into `AuthRequestAsync`
only for purposes `login` and `totp-login`. Only that path stores a returned
bearer token after checking for a user/token and absence of a remaining
challenge. A future SMS purpose will not automatically establish a client
session. Typed purpose/result semantics, token adoption and enrollment results
need a reviewed service/client contract; enrollment must not accidentally
replace a session or turn a challenge response into successful login.

The `/api` filter in `HospitalApi/Program.cs` currently requires a current
authenticator credential and matching `SessionVersion` for every grouped
request. A phone-verified, SMS-only pending user cannot pass it. An approved
future design must separate common session validity (identity, expiry,
lifecycle, phone version and revocation) from endpoint-specific assurance and
permissions. Explicitly allow limited sessions only at the approved information
resource; do not globally remove the authenticator check. Preserve the stronger
existing protection for `/api/me` and privileged routes until owners explicitly
approve alternatives. `/api/me` currently returns a full profile, so it cannot
silently become the limited-session bootstrap endpoint. Any minimal bootstrap
representation, assurance levels, 401/403 mapping and enrollment eligibility
remain decisions for Anh Khoa and Dang Khoa. Admin socket/IsAdmin enforcement
must remain independent of session factor choices.

Test evidence must distinguish these paths:

| Test entry point | Actual path and limitations |
| --- | --- |
| `--authenticator-ui-test` (`Diagnostics/AuthenticatorUiTest.cs`) | Renders the Authenticator (TOTP) WinForms screens via the API-client seam; rendering/UI-dispatch only — server session and HTTP 401/403 semantics are owned by `HospitalApi.SmokeTests`, not this test. |
| `Run-UiIntegrationTests.ps1` / `--ui-test` | The script connects to an isolated SQL fixture through SSH and sets `HOSPITAL_DB_CONNECTION`; `Diagnostics/UiWorkflowTest.cs` constructs `AuthService(UserRepository)`. These are direct-SQL form workflows, not `HospitalApiClient` or HTTP 401/403 tests. This task did not run that script or connect to its fixture. |
<!-- v0.9.0 - Them row cho --authenticator-ui-test vao test evidence table -->
| `HospitalApi.SmokeTests/AuthenticatorChecks.cs:157-168` | Instantiates `HospitalApiClient`, verifies challenge completion, profile access and logout against the loopback API. These are service-client checks, not WinForms interaction tests. Subsequent checks separately verify server revocation. |
| `HospitalUsers/Diagnostics/SelfTest.cs:102-121` | Injects `HospitalApiClient` into `LoginForm` for a refused connection and, only when `HOSPITAL_TEST_API_URL` is supplied, an invalid-login response from that API. It does not cover authenticated WinForms 401/403 resource handling or an information view. No live self-test was run here. |
| Proposed `Diagnostics/ApiUiWorkflowTest.cs` | New, explicitly named seam to inject a test HTTP-backed client into actual WinForms navigation with an isolated API fixture. After policy approval, cover expired-session 401, insufficient-permission 403, limited information rendering, loading/error states and absence of protected data. `HospitalInformationView` and this test seam do not exist yet. |

## Optional post-login and Settings TOTP enrollment seams

The current setup endpoint is a pre-session, challenge/enrollment-token flow,
not an authenticated Settings operation. The following are proposed extension
points only; the final factor, fallback and reauthentication policies are open.

| Layer/module | Existing behavior and proposed extension seam |
| --- | --- |
| `HospitalApi/Program.cs` | Current `/api/auth/authenticator/setup` is mapped outside the authenticated group. Proposed authenticated enrollment begin/confirm routes must bind the logged-in account, require approved assurance/reauthentication and rate limits, and prevent cross-account setup. Exact paths and eligibility of limited sessions are undecided; no route is added. |
| `AuthenticatorService`, `IAuthenticatorRepository`, `SqlAuthenticatorRepository` | Reuse secret protection, verification, replay checks and transactional persistence. Current `HasEnrollment`/`Enable` require an administrative enrollment token; `Register` couples enrollment to registration. A reviewed authenticated-setup orchestration/persistence seam is needed rather than treating Settings access as possession of an admin token. Confirmation must precede enabling the factor; abandoned/expired setup must not change active credentials. |
| `database/004-authenticator.sql` | Existing `AuthenticatorCredentials`, `AuthenticatorEnrollment`, `AuthenticatorRecoveryCodes` and `AuthenticatorAudit` are storage seams. Review pending-enrollment binding/expiry, atomic activation, recovery-code issuance and audit requirements before any migration; this task proposes no schema change. |
| `HospitalUsers/Services/ServiceContracts.cs` | `IAuthenticatorAuthService.BeginAuthenticatorSetupAsync(challengeId, enrollmentToken)` describes the existing bootstrap. Proposed authenticated begin/confirm/status operations need distinct reviewed semantics; do not repurpose the bootstrap signature to infer session authority. |
| `HospitalUsers/Services/HospitalApiClient.cs` | Add bearer-authenticated enrollment operations only after contract approval, preserving challenge-not-session behavior and the `VerifyOtpAsync` purpose coupling noted above. Handle expiry, rejection, cancellation and any explicitly approved session renewal without logging seeds or codes. |
| `LoginForm`, `AuthenticatorForm`, `MainForm`, Settings/navigation | After the approved next successful login, `LoginForm` would offer enrollment and then navigate to the permitted destination. Reuse `AuthenticatorForm` QR/code presentation only after adapting its bootstrap assumptions. `MainForm` needs explicit service injection and a new Settings/enrollment navigation seam; there is no implemented Settings path. |
| Skip/prompt behavior and tests | The brief proposes a skippable prompt after the next successful login and enrollment from Settings. Skipping must not enroll a factor, grant roles or expand session scope; continue to the permitted destination. Prompt recurrence, persistence of dismissal, timing, post-enrollment SMS fallback, factor replacement and reauthentication remain owner decisions. Future API/client/UI fixtures must distinguish skip, cancel, expiry, confirmation, retry and next-login prompting; current mandatory-TOTP tests do not validate these proposals. |

## Documentation status reconciliation

The explicit `ADMIN-ACCESS-02R` assignment authorized this inventory revision
despite earlier blanket documentation gates. Agy accepted the revision and
Copilot verified the builds, smoke suite, whitespace, diff, and status checks.
`ADMIN-ACCESS-03`, `ADMIN-ACCESS-04` and production implementation remain
blocked by owner decisions.

The related contract cross-reference now records `ADMIN-ACCESS-02` as
documentation complete while preserving the policy and implementation gates.
The inventory and related status documentation are complete; no production
policy or implementation is approved.
contract wording in a separately scoped edit. This cross-reference records the
discrepancy rather than claiming all three files were updated or accepted.

## Compatibility, migration and deployment implications

* No migration, API model, provider, account, policy or deployment change is
  made by this inventory.
* Existing `Users` columns and `ApprovalAudit` are insufficient for trusted
  staff linkage, phone-version verification, lifecycle state, revocation,
  recovery review or full account administration. Any schema change needs a
  reviewed forward migration, rollback/backup plan, least-privilege grants
  and compatibility behavior for old clients.
* Existing clients expect `ApiResult`/`OperationResult`, 410 legacy OTP
  responses, and a successful login only when a session token and user are
  returned. New challenge states must be additive or versioned; changing
  existing meanings without a client rollout would be incompatible.
* The current in-memory `SessionStore` is process-local. Durable revocation or
  multiple API instances requires an approved shared store or database design.
* The current private listener/port and Tailscale address checks are candidates,
  not proof of deployed routing. Cloudflare, tailnet ACLs, TLS, listener
  configuration and manual client acceptance require separate validation.

## Explicit blockers and owner decisions

1. **Trusted source and matching:** staff-record owner plus Anh Khoa; Dang
   Khoa decides permitted reads/updates. Define authoritative source, matching,
   phone changes, duplicate ownership and public indistinguishability.
2. **Factor model:** Anh Khoa and the human owner must choose SMS-first versus
   mandatory TOTP, optional enrollment timing, fallback and admin exceptions.
3. **SMS operations:** Anh Khoa/server owner must select provider, test-number
   policy, delivery failure, expiry, resend/rate limits and outage behavior.
4. **Authorization:** Dang Khoa and the human owner must define role matrix,
   promotion, first/last administrator protection, pending/news access and
   lifecycle permissions.
5. **Recovery/privacy:** human owner, Anh Khoa and Dang Khoa must approve the
   evidence channel, reviewers, retention, reset procedure and revocation.
   An image alone is not proof of ownership.
6. **Boundary/deployment:** human/server owner, Dang Khoa and Khoi must decide
   GUI platform, private routing, allowed devices, IPv6 and tailnet grants.
7. **Client/API contract:** API/authentication/authorization owners with Khoi
   must define error envelopes, challenge fields, retries, concurrency and
   rollout compatibility.
8. **Manual test account:** human owner must provide an isolated synthetic
   staff record, controlled test phone, permissions and cleanup plan. No
   public verification bypass is approved.
9. **Baseline evidence:** the smoke command currently has documented 80-check
   success after the separate `ADMIN-SMOKE-01` repair, but this proves only
   synthetic/in-process behavior. SQL integration, real SMS, live Tailscale,
   Cloudflare, hardware and manual acceptance remain unverified.

## ADMIN-ACCESS-02 validation evidence (revision ADMIN-ACCESS-02R)

Executed locally on 2026-11-14 from `D:\Project\Hospital App`, on
`feature/private-admin-client` at HEAD `e61b2c2` with pre-existing working-tree
changes. Both builds and the smoke command were rerun for this expanded revision
with the results below. These are fresh revision-validation results, not reconstructed evidence
of the original inventory author's commands. No server connection was needed.

| Exact command/check | Observed result | What it establishes |
| --- | --- | --- |
| `dotnet build HospitalApi/HospitalApi.csproj -c Release` | Exit 0; build succeeded, 0 warnings, 0 errors. | Current API checkout builds; no inventory proposal is implemented by this build. |
| `dotnet build HospitalUsers/HospitalUsers.csproj -c Release` | Exit 0; build succeeded, 0 warnings, 0 errors. | Current Windows client checkout builds; not a manual UI acceptance test. |
| `dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release` | Exit 0; 61 authenticator/API checks, 17 socket-boundary cases and 2 normal-pipeline spoofing checks passed (80 total). | Reproduces the separate `ADMIN-SMOKE-01` baseline with a build, without `--no-build`. Does not validate pending-information access, SMS-only sessions or other proposed inventory behavior. |
| `git diff --check` | Exit 0; no whitespace errors. | Tracked diff check only; this untracked inventory requires the explicit check below. |
| Explicit PowerShell UTF-8/whitespace check below | Exit 0; PASS for `docs/ADMIN-ACCESS-INVENTORY.md` and `project_goal.md`. | Checks both changed untracked documents, including trailing whitespace and final newline. |
| `git status --short --branch` | Exit 0; branch `feature/private-admin-client...origin/feature/private-admin-client`; inventory and goal remain untracked; before/after status entries unchanged. | No files staged or committed. Other reported changes predate this revision and were preserved. |

The smoke run intentionally logs `API failure: IOException` during the simulated
database outage. The corresponding 503 assertion passed; this is not a live SQL
failure. Baseline build/test success is distinct from inventory validation:
the inventory was reviewed against `MainForm`, `Program.cs`, the access contract
and the task requirements to map resource, authorization, API/client and test
seams while retaining explicit owner decisions. No new-feature test coverage or
policy approval is inferred from the 80 baseline checks.

Exact explicit whitespace validation, run after editing this file:

```powershell
foreach ($path in @('docs/ADMIN-ACCESS-INVENTORY.md', 'project_goal.md')) {
$text = [IO.File]::ReadAllText((Join-Path (Get-Location) $path), [Text.UTF8Encoding]::new($false, $true))
$lines = $text -split '\r?\n'
for ($i = 0; $i -lt $lines.Length; $i++) {
    if ($lines[$i].Contains("`t") -or ($lines[$i] -match '\s+$' -and $lines[$i] -notmatch '\S {2}$')) {
        throw "Whitespace error at ${path}:$($i + 1)"
    }
}
if ($text -notmatch '\S\r?\n$') { throw 'Missing final newline or extra blank EOF line' }
Write-Output "PASS UTF-8/whitespace: $path"
}
```

The check permits intentional two-space Markdown hard breaks. Before and after
the revision, `git status --short --branch` reported:

```text
## feature/private-admin-client...origin/feature/private-admin-client
A  .postman/resources.yaml
 M HospitalApi.SmokeTests/AuthenticatorChecks.cs
 M HospitalApi/Program.cs
A  postman/globals/workspace.globals.yaml
?? AGENTS.md
?? HospitalApi.SmokeTests/AdminBoundaryChecks.cs
?? HospitalApi.SmokeTests/README.md
?? HospitalApi/deployment/inspect-admin-candidates.py
?? docs/ADMIN-ACCESS-CONTRACT.md
?? docs/ADMIN-ACCESS-INVENTORY.md
?? project_goal.md
?? reports/build_learning_report.py
?? reports/evidence/2026-10-18/
```

Only this inventory and the related `ADMIN-ACCESS-02` status in `project_goal.md`
were edited for this expanded revision; unchanged status codes alone would not
prove unchanged contents. Production sources, tests, models, migrations and the
access contract were intentionally not changed. Proposed module names are
mapping assumptions, not existing features or selected owner policies.
No migration, compatibility or deployment effect follows from this document.
SQL integration, SMS delivery, real Tailscale/Cloudflare routing, hardware and
manual user acceptance were not exercised. All owner-policy blockers above
remain open. Stop here for Agy review; do not start implementation.

## Handoff boundary

This deliverable intentionally changes documentation only. It does not modify
production code, API models, migrations, auth or authorization policy, SMS
configuration, accounts or deployment. Implementation stops until the listed
owners approve the missing decisions and a bounded follow-up task names the
authorized files.

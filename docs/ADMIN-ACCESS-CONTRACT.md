# Admin account access contract

Task: `ADMIN-ACCESS-01`, revision `ADMIN-ACCESS-01R`
Owner: Codex; review: Agy, then Copilot integration check
Date: 2026-11-14
Status: Revision complete; Agy accepted it and Copilot completed integration review;
policy approval remains blocked. The `ADMIN-SMOKE-01` follow-up passed locally and
in Copilot integration with 80 checks after the logout revision.

## Scope and source authority

This document implements the documentation assignment in `project_goal.md`,
under **Admin account access workstream — gated**. Its source is
`output/admin-account-access/concepts_brief.md` (2026-11-14), a working hypothesis.
The brief is currently ignored by Git; this document records the relevant
requirements for a reviewer using a clean checkout. No production behavior,
API model, database, routing, or deployment is changed by this document.

Authentication belongs to Anh Khoa; authorization belongs to Dang Khoa; client
presentation belongs to Khoi. Proposed state names below are conceptual, not
new database enum values or an approved wire protocol. Endpoint names, DTOs,
and migrations require the subsequent contract review.

## Existing behavior verified from source

| Source | Current behavior and gap |
| --- | --- |
| `HospitalUsers/Forms/RegisterForm.cs` | Collects name, staff ID, email, phone, department, requested role, password, confirmation and consent. Calls `IAuthService`; delegates challenge completion to `OtpForm`. These client fields are not a trusted staff directory. |
| `HospitalUsers/Forms/LoginForm.cs` | Calls login, completes a returned challenge, then opens the main form. Admin mode checks `IsAdmin` and opens `AdminForm`; this is presentation, not the authorization boundary. |
| `HospitalUsers/Services/ServiceContracts.cs` | Existing `IAuthService`, `IOtpAuthService`, `IAuthenticatorAuthService` and `IAdminService` are reuse points. The legacy OTP interface names do not establish SMS delivery. |
| `HospitalApi/AuthenticatorService.cs` | Registration starts TOTP setup; existing users without a credential require an enrollment token. TOTP/recovery verification issues sessions. This differs from optional enrollment after a later login. |
| `HospitalUsers/Models/ApiContracts.cs` | `ApiResult` carries success/message, field errors, challenges and optional session data. `UserProfile` exposes `ApprovalStatus`, `ApprovedRole`, `RequestedRole` and `IsAdmin`; it has no proposed phone-verification state. |
| `HospitalApi/Program.cs` | Authenticated requests validate bearer sessions against current user/credential data. Admin requests additionally require `IsAdmin`. A socket-based network gate executes before forwarded headers and returns 404 outside the private boundary. OTP send/resend currently return 410. Existing loopback smoke tests therefore cannot exercise admin `200`/`403`/`400` responses while the boundary is enabled. |
| `HospitalUsers/Services/AdminService.cs` and `HospitalUsers/Data/UserRepository.cs` | Supports pending requests and approval/rejection. `DecideRequestAsync` currently requires `ApprovalStatus='PENDING'`, `IsAdmin=0`, and (unless rejecting) `VaiTroDeNghi=@role`; an admin cannot currently assign a role different from the applicant's request or change it after approval. Creation/deactivation/deletion are absent from `IAdminService`. |
| `HospitalUsers/Forms/OtpForm.cs` | Routes non-`totp-*` delivery tickets to the deprecated Gmail `OtpDeliveryForm`; this is not an SMS challenge UI and must not be assumed to implement the proposed SMS flow. |

These are local source observations, not evidence of deployed behavior or live
tailnet configuration. Existing authenticator work must be preserved.

The SQL role-decision seam is the conditional update in
`UserRepository.DecideRequestAsync` (lines 138–150), not just the UI role list.
It requires a pending non-admin target, an existing administrator actor, and
the requested role to equal the approved role unless rejecting. The update and
audit insert share a transaction. `database/002-profile.sql` additionally limits
approved roles to `Doctor`, `Nurse`, and `Edge_Engineer`. Supporting a different
record-backed role or later reassignment needs an approved policy and reviewed
repository/schema changes; removing these predicates is not authorized here.

The UI delivery seam is `OtpForm.Complete` (lines 65–79): `totp-*` purposes go
to `AuthenticatorForm`, while a remaining delivery ticket opens
`OtpDeliveryForm`, which calls `SendOtpAsync(ticket, txtEmail.Text)`. This legacy
email/Gmail workflow cannot be reused as an arbitrary-phone entry screen.
An approved SMS UI must bind to the server-selected stored number and a typed
challenge purpose; it must not let the caller choose a delivery destination.
No UI or service interface change is made in this revision.

## Independent state dimensions

Do not collapse identity verification, role approval and factor enrollment into
one `approved` flag. SMS proves control of a stored number, not employment,
clinical privileges or administrator authority.

| Dimension | Proposed states | Authority and constraints |
| --- | --- | --- |
| Staff match | unmatched, matched | Server matches an authoritative staff record; applicant claims cannot establish a match. Exact matching rules are unresolved. |
| Account lifecycle | provisioning, active, locked, disabled | Lifecycle policy is owned by authentication/authorization. Approval alone cannot unlock or reactivate an account. Deletion semantics remain unresolved. |
| Registered phone | unverified, challenge pending, verified | Verification is bound to the account, stored phone version and purpose. Changing the record's phone cannot inherit the old verification. Phone-change procedure is blocked. |
| Role approval | pending, approved, rejected | An authorized admin checks the staff record and assigns a permitted role. An applicant's requested role is never an access grant. Reapplication after rejection is unresolved. |
| Authenticator | not enrolled, enrollment pending, enrolled | Only confirmation of a generated TOTP enables the factor. Showing a QR code or starting setup is insufficient. Cancellation/expiry leaves the factor unenrolled. |
| Recovery | requested, under review, unresolved, authorized, completed | Evidence submission does not authorize reset. Uncertain cases remain pending; reviewer powers and completion rules need approval. |

Proposed access conditions must be checked by the server on every protected
operation. Session validation must bind to account lifecycle state, approval and
role state, administrator status, and a revocation stamp. Lockout, disablement,
deletion, role changes, and administrator changes must revoke active sessions
immediately or cause the next request to fail with `401`/`403`; a bearer token
must not remain valid solely because its expiry time has not elapsed. A valid
authenticated session plus verified registered phone permits
only news/general information while role approval is pending. Staff operations
also require an active account and an approved role permitted for that resource.
The news resource set and denied-account behavior must be specified before
implementation. Neither a phone-verification challenge nor an enrollment token
is an authenticated application session.

### Session enforcement requirements for later implementation

Current `SessionStore.Session` holds staff ID, expiry and credential version.
`AuthenticatorService.SessionVersion` binds password credentials and the
authenticator credential ID, not a lifecycle/role/admin revocation stamp.
The `Program.cs` filter reloads the user and credential, so a missing user
already produces 401 and current `IsAdmin=false` denies admin operations.
These checks do not constitute lifecycle-driven session revocation: lockout
is checked during factor verification, not on each existing-session request,
and role/admin changes do not invalidate the session credential version.
There is no implemented disabled-account state or SMS-only session path.

The proposed contract requires these checks before every protected operation:

1. Validate the token, expiry and current account existence. Reject missing or
   revoked identity with 401, including an outdated revocation stamp.
2. Consult authoritative lifecycle state and reject a locked, disabled or
   deleted account. Lifecycle changes must invalidate existing sessions; no
   cached permission or unexpired token may bypass that change.
3. Re-evaluate phone verification, approval state and current role/scope for the
   requested resource. A valid identity lacking permission receives 403.
4. For admin operations, re-evaluate current administrator authority and the
   private socket boundary. Neither role approval nor SMS grants admin status.
5. Lifecycle, approval/role and administrator changes must advance the
   revocation stamp atomically with the state change, or provide equivalent
   immediate invalidation. Reauthentication must load the updated permissions.

The stamp storage, cross-instance propagation, account-state representation,
concurrency semantics and exact lockout policy remain owner decisions. Required
future synthetic tests retain an issued token while applying each lockout,
disablement, deletion, approval/role change and administrator change; assert
denial on its next use with no protected data or mutation. Test stale stamps,
permission downgrades, and SMS-only sessions separately after policy approval.
These are acceptance requirements, not tests implemented or run in this task.

## Registration and first-login transitions

1. The applicant supplies the primary staff code and matching information.
   The authoritative record contains the name, registered phone and Social ID
   association. Whether the applicant supplies a Social ID value, and how it is
   compared, are unresolved; do not add document upload or public lookup.
2. The server resolves the trusted record. Name normalization, code uniqueness,
   required fields and duplicate-account handling need owner decisions. Public
   failures must not reveal the stored phone, Social ID or which private field
   matched. Matched and unmatched attempts must have indistinguishable response
   status, body shape and practical timing; a decoy challenge may be used, but
   must not dispatch SMS. Any applicant-entered phone is only a proposed
   matching input and can never replace the SMS destination.
3. Only a matched record can initiate a challenge to its stored phone. Bind the
   challenge to the record/version, intended account, purpose and expiry. Failed
   delivery must not mark a number verified. Expired, reused or wrong-purpose
   challenges must fail without an account or role transition.
4. Successful verification permits the proposed limited-access state, with role
   approval pending. Account creation timing, password setup and transaction
   boundaries remain decisions for the authentication owner.
5. An authorized admin reviews the record and grants only a permitted role.
   Phone verification cannot promote the applicant; role approval cannot stand
   in for phone verification. Permissions are derived from server state.

For an admin-created account, link the existing record and its stored phone;
the authorized admin can preapprove the role. First-login SMS verification is
still required before staff access. Initial password delivery/setup is blocked
pending a decision. Do not send passwords by SMS or expose stored credentials.

The owner's prior no-SMS request for one existing administrator is not a general
public bypass. Existing SSH-issued authenticator setup is separate from this
proposal; any enduring exception/provisioning policy requires explicit review.

## Optional authenticator enrollment

After the next successful login following registration, offer enrollment and
allow the user to skip it. Also make enrollment available in Settings. Skipping
leaves future verification using SMS under the proposed flow; it grants no new
permissions. Prompt recurrence and the exact definition of the next login are
open UI/authentication decisions.

Start enrollment only for the authenticated account with the required
reauthentication policy (not yet decided). Bind the pending secret to that
account and expire abandoned setup. Confirm a standard TOTP code compatible
with Microsoft Authenticator/Google Authenticator before committing enrollment.
Preserve replay protection and avoid exposing secrets in logs or audit records.
Which factors are required after enrollment, whether SMS remains a fallback,
and recovery-code behavior must be approved before changing current TOTP code.

## Privileged operations and network boundary

Every privileged operation requires both an authenticated, authorized
administrator and the approved private network path. Tailscale membership,
client mode, request headers, and possession of a staff role do not independently
grant administrator rights. Enforce the boundary on API requests, including
direct calls that bypass the GUI. Cloudflare must not expose privileged actions.

| Operation | Proposed server requirements | Open decision |
| --- | --- | --- |
| Create account | Resolve trusted staff record; assign only authorized role; require first-login phone verification | Provisioning, duplicates, admin-creation authority |
| Review/approve/reject | Read current record; verify actor permission and target state; atomically record decision and audit | Role matrix, review scope, reapplication, stale-decision response |
| Change role | Check permitted source/target roles and actor scope; prevent self-assigned escalation | Promotion authority, session refresh/revocation |
| Deactivate/delete | Check actor and target permissions; record action without exposing credentials | Soft versus hard deletion, retention, last-admin protection |
| Review recovery/reset factors | Restrict reviewer access; require approved evidence workflow; audit decision | Submission channel, evidence retention, session revocation and reset procedure |

Mutations must not partially update role/account state when validation or storage
fails. Concurrency and audit transaction semantics must be defined before
implementation. Passwords, OTPs, bearer tokens, TOTP seeds and identity images
must never enter application logs, audit payloads or synthetic fixtures.

The current IPv4 socket boundary and private desktop mode are implementation
candidates. Final GUI platform, listener configuration, tailnet grants/ACLs,
IPv6 treatment and deployment validation are still decisions. Preserve existing
404 concealment outside the private boundary unless explicitly reviewed.

## Proposed response semantics

This table is a review contract, not a change to existing routes. Reuse the
existing `ApiResult` envelope where appropriate; machine-readable error codes,
new state fields and client compatibility require a reviewed model update.
Do not return tokens on a challenge-only or failed response.

| Condition | Proposed HTTP response | State/result rule |
| --- | --- | --- |
| Missing, invalid, expired or revoked session on reachable protected route | 401 | No protected data or mutation; client requests login. |
| Authenticated identity lacks required role/scope | 403 | No mutation; authentication success does not imply permission. |
| Privileged request outside private network boundary | Existing 404 | Network gate applies before session/role checks; no privileged route disclosure. |
| Malformed fields or invalid/expired/reused challenge | 400 | Safe validation errors; no secret values or partial transition. |
| Syntactically valid staff-match attempt, matched or unmatched | Same public status and response contract; exact status/message blocked | Same observable body, headers and practical timing; no match flag, private field errors or record-specific masked destination. |
| Duplicate or stale state-changing request | Proposed 409; semantics blocked | No second grant/create/reset; define idempotent retry behavior first. |
| Body exceeds configured limit | 413 | Reject before mutation; new operation limits remain to be specified. |
| Attempt/resend limit exceeded | 429 | No verification or approval; thresholds and retry metadata need approval. |
| SMS/provider/storage unavailable | 503 for operations where it cannot reveal matching; public matching behavior blocked | A matched-only provider error must not reveal existence. No false verification; retry must not create duplicate delivery/state. |
| Challenge initiated | Proposed 200 challenge response | Opaque purpose-bound challenge and expiry, no full phone/Social ID; not a login session. |
| Verification/enrollment/approval succeeds | Proposed 200; account creation 201 | Return only committed state; session issuance is a separate authenticated transition. |

Current 410 email-OTP endpoints must not be silently repurposed as SMS routes.
Current admin decision errors use 400, not the proposed conflict semantics.
An SMS-capable session contract must be reviewed because today's session filter
requires an authenticator credential. Client `Success` alone must not be treated
as a completed login when a challenge is returned.

### Mandatory staff-matching negative coverage

For equivalent syntactically valid attempts, compare matched records, unknown
codes and name/phone/Social ID mismatches. Public status, response content and
shape, headers, challenge format/expiry and practical timing must not expose
which record exists or which field matched. Exact timing tolerance and delivery
failure treatment need approval; a different error for unmatched staff is not
an acceptable default. Pure syntax validation may reject malformed input
without consulting staff existence.

Use a fake delivery sink and synthetic records to assert that matched attempts
dispatch only to the stored number, never an applicant-supplied replacement.
Unmatched attempts and decoy challenges must dispatch zero messages. If a decoy
is issued, its verify/resend/expiry paths must preserve the public contract,
never create an account/session/role grant, and never trigger delivery. Include
provider-outage and rate-limit comparisons so those paths cannot become an
existence oracle. Also require duplicate-link and changed-phone-version tests
to prove no partial linking or inherited phone verification. This mandatory
coverage is specified only; implementation and policy choices remain blocked.

## Review gate after rebuilt validation (2026-11-14)

Agy's rebuilt validation found that the API smoke suite fails at
`AuthenticatorChecks.cs:78` (`Password plus TOTP creates administrator session`)
when run with `dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release`.
The corresponding `--no-build` run passed against a stale binary and is not
evidence that the current source passes. The global `git diff --check` result
also does not cover these untracked documents unless they are added with
intent-to-add or checked explicitly.

Codex reproduced this on 2026-11-14 with the same `dotnet run` command, without
`--no-build`: 14 checks printed PASS, then the line-78 assertion failed and the
process terminated with an unhandled exception (PowerShell reported exit code
`-532462766`). The test uses in-memory repositories and a loopback API; no
SQL-integration flag or external service was used. Later checks were not reached.
The stale-binary pass is Agy's reported observation, not a new Codex validation.

The failing assertion combines `adminLogin.Success` and an expected 200 from
`GET /api/admin/pending`. Source inspection shows the suite binds loopback,
while `AdminNetworkBoundary` requires a Tailscale local socket address; that
path is denied with 404 before auth filters. This explains the route-expectation
mismatch but the assertion output does not independently prove login failed or
succeeded. Preserve the baseline regression until the authorized test-seam
repair is reviewed and the rebuilt suite passes; do not disable the boundary or
treat a stale executable as evidence. No test or production source was edited
in `ADMIN-ACCESS-01R`. Follow-up: `ADMIN-SMOKE-01` repaired the test harness and
its logout assertions; the rebuilt suite now passes 80 checks locally. See
`HospitalApi.SmokeTests/README.md` and `project_goal.md` for current evidence.
This local result does not claim approval of owner policies. `ADMIN-SMOKE-01`
is accepted as a test/documentation repair after Agy review and Copilot
integration validation.

`ADMIN-ACCESS-02` is accepted as a documentation-only inventory revision;
implementation work remains blocked until the owner decides the SMS/TOTP login
model and trusted staff source, and until the network-boundary test seam,
session revocation requirements, indistinguishable staff-match responses,
current SQL/admin constraints, and SMS UI coupling are mapped into an approved
implementation plan. Required tests must cover non-Tailscale 404 concealment,
valid Tailscale `401`/`403`/`200`/`400` behavior, lifecycle revocation,
arbitrary-phone and staff-mismatch rejection, duplicate linking, phone-record
changes, and decoy/no-dispatch behavior.

## Decisions and approval dependencies

| Decision | Required owner input |
| --- | --- |
| Authoritative staff source, matching and phone changes | Staff-record owner plus Anh Khoa; Dang Khoa for read/update permissions |
| Password provisioning and login factors before/after TOTP | Anh Khoa; human owner approval |
| SMS provider, delivery failures, expiry, resend/rate limits | Anh Khoa and server owner; approved test-number policy |
| Role matrix, promotion, first/last admin protection | Dang Khoa and human owner |
| Pending/news access and rejected/locked/disabled behavior | Dang Khoa, Anh Khoa and Khoi |
| GUI platform, private routing and allowed devices | Human/server owner, Dang Khoa and Khoi |
| Deletion, audit and recovery evidence retention | Human owner and authorization/authentication owners |
| Recovery evidence channel, reviewers, factor resets and session revocation | Human owner, Anh Khoa and Dang Khoa; an image alone is insufficient |
| Manual test account, test phone, permissions and cleanup | Human owner; isolated synthetic staff record; no public bypass |
| Error envelope, retries, concurrency and API compatibility | API/authentication/authorization owners with Khoi |

No real identity evidence is to be collected under this task. Recovery by email
and optional live video review remain proposals until a protected submission,
review and retention process is approved. No clinical or CSI access follows from
this account contract without a separate authorization policy.

## Review coverage and handoff

| ADMIN-ACCESS-01 acceptance | Coverage |
| --- | --- |
| Authentication distinguished from authorization | Independent state dimensions; separate phone and role transitions |
| Applicant cannot self-assign a role | Registration transitions and server-only role decisions |
| Admin operations require server authorization and private network | Privileged operations and response precedence |
| Unresolved decisions explicitly listed | Decision table and blocked transitions throughout |

For the earlier `ADMIN-ACCESS-01R` documentation handoff, only this document and
the assignment status in `project_goal.md` were changed.
No API models or fixtures are necessary for this documentation-only task.
Review sources: the dated brief and the code files listed above. Revision
validation: the rebuilt smoke command above failed as recorded; `git diff
--check` passed. Explicit UTF-8 whitespace validation over this document and
`project_goal.md` passed, allowing only intentional two-space Markdown hard
breaks and rejecting tabs, other trailing whitespace and extra blank EOF lines.
Both files are untracked, so their complete contents and before/after revision
diffs were reviewed separately; Git's tracked diff alone is insufficient.
`git status --short` confirmed unrelated working-tree entries were preserved.
No manual account test,
SMS delivery, production access, hardware test or deployment is claimed.

Database migration/API compatibility/deployment implications: none for this
document. Subsequent implementation requires approved contracts and migration
planning. `ADMIN-ACCESS-01R` is complete and accepted as a documentation revision;
`ADMIN-ACCESS-01` is complete as a proposed contract, but policy approval is
not claimed. `ADMIN-ACCESS-02` is complete and accepted as a documentation
inventory revision. `ADMIN-ACCESS-03R` is complete and accepted as an
approval-record revision; test implementation remains blocked. `ADMIN-ACCESS-04`
remains blocked by
the owner decisions above, including SMS/TOTP, trusted staff source, recovery,
lifecycle and network-boundary policy. This task stops at documentation
handoff.

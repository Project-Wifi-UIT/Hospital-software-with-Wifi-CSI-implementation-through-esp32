# ADMIN-ACCESS-03 decision record and synthetic test plan

Task: `ADMIN-ACCESS-03-DECISION-FILL-2`, executable contract draft and examples for the `ADMIN-ACCESS-03` approval record.
Owner: Codex; reviewer: Agy; integrator: Copilot.
Date: 2026-11-14.
Status: owner-approved D02 matching rules and D05 role matrix recorded.
Test implementation remains blocked on pending contract reviews and the
additional row-specific gates below. This is an ADMIN-ACCESS-03 approval-recording
revision, not a PREP handoff or test implementation.

Sources: the owner's ADMIN-ACCESS-03 approval, ADMIN-ACCESS-03R, ADMIN-ACCESS-03-DECISION-CLOSURE and ADMIN-ACCESS-03-DECISION-FILL assignments, `project_goal.md`, `AGENTS.md`,
`CONTRIBUTING.md`, `ADMIN-ACCESS-CONTRACT.md` and `ADMIN-ACCESS-INVENTORY.md`.
The ADMIN-ACCESS-03 owner assignment explicitly approves the boundaries recorded below.
Earlier provisional entries are retained as history, not as a denial of the new
approval. Reviewer acceptance and implementation completion are not inferred.

## Owner approval record — 2026-11-14

Approver for every D01–D10 entry below: **Project owner (the user in this
conversation)**. Approval date: **2026-11-14**. Evidence: the latest
`ADMIN-ACCESS-03` assignment headed “Use the approved D01–D10 decisions supplied
by the project owner.” Status: **Approved boundaries for synthetic tests only**.
Agy, Anh Khoa and Dang Khoa remain reviewers; Copilot remains integrator. Their
separate approvals are not claimed. The following text preserves the supplied
boundaries without adding policy defaults.

| Decision | Approved boundary |
| --- | --- |
| D01 | Ordinary login: password + SMS before TOTP enrollment. TOTP: optional after next successful login and in Settings; skipping is allowed. After enrollment use password + TOTP without automatic SMS fallback. Administrators require TOTP. |
| D02 | Staff directory: one authoritative administrator-maintained directory, synthetic records only, unique staff code, approved name matching, versioned phone. |
| D03 | SMS tests: fake provider only; six-digit code, five-minute expiry, five failed attempts, 60-second resend cooldown, five sends/account/hour, resend does not reset failures, matched/decoy limits and responses are equivalent. |
| D04 | Lifecycle: separate activity, phone verification, and role approval; disable instead of delete initially; password/factor/phone/role/admin changes revoke sessions on the next request; logout revokes the presented session. |
| D05 | Roles: account administration is separate from clinical permissions; explicit matrix; no self-promotion; last active administrator cannot be disabled/demoted; protections are transactional. |
| D06 | Recovery: no factory reset; single-use recovery codes plus separately approved assisted recovery; identity-card image alone is insufficient; no evidence uploads until reviewer/retention/reset permissions are defined. |
| D07 | Pending access: read-only announcements, opening hours, and general contacts; no staff directory, patient data, CSI, admin, or clinical permissions. |
| D08 | Network/GUI: Windows admin client, dedicated Tailscale listener, approved-device tailnet rules, server-side admin authorization, IPv4-only initially, IPv6 denied. |
| D09 | Direct SQL: excluded from new account flows; API required for distributed clients; retain only isolated diagnostics if needed. |
| D10 | Errors/writes: generic staff matching, purpose-bound challenges, transactional account/audit updates, idempotent retries, no verification merely from delivery, and no logging OTPs, tokens, TOTP seeds, or identity evidence. |

### D02 and D05 approval completion — 2026-11-14

Status for every rule and matrix entry in this section: **APPROVED**.
Approver: **Project owner (the user in this conversation)**. Date: **2026-11-14**.
Evidence: the `ADMIN-ACCESS-03-DECISION-FILL` assignment supplying the approved
D02 rules and D05 matrix. This records owner approval, not Anh Khoa's or Dang
Khoa's contract review, test execution or production implementation permission.
The prior unresolved D02/D05 templates are superseded by this section.

### D02 approved matching and directory rules

Staff code is required and is the primary unique key. The authoritative
administrator-maintained directory and synthetic-only record boundary remain.

| Field | Approved owner rule | Dependent tests (details/reviews remain gated) |
| --- | --- | --- |
| D02.1 Case sensitivity | Name matching is case-insensitive. | ST01, ST03 |
| D02.2 Whitespace trimming/collapsing | Trim and collapse whitespace. | ST01, ST03 |
| D02.3 Unicode/Vietnamese diacritics | Use Unicode NFC normalization. Preserve and require matching Vietnamese diacritics. | ST01, ST03 |
| D02.4 Name order | Compare separate given-name/family-name fields in stored order. | ST01, ST03 |
| D02.5 Social ID input and matching | Social ID is required and uses the same normalization. | ST01, ST03, ST04 |
| D02.6 Phone input and stored-phone authority | Applicant phone input may be compared, but SMS goes only to the versioned directory phone. Only matched records may dispatch SMS. | ST01, ST02, ST03, ST04 |
| D02.7 Phone-version changes | Directory phone changes invalidate prior verification and require new OTP. | ST04, CH01, LC01, AT01 |
| D02.8 Duplicate-link behavior | Duplicate staff/account links are rejected; no automatic merge. | ST04, AT01, ER01 |
| D02.9 Public response indistinguishability | Matched, unmatched, and decoy responses use identical public status, body schema, headers, challenge shape, timing, and 429 behavior. Only matched records may dispatch SMS. | ST03, CH01, CH02, ER01 |

These entries record the supplied rules without adding normalization algorithms,
phone-input requirements or public response values beyond the owner's wording.
No real Social ID, phone record or identity evidence is used by this task.

### D05 approved role → operation → target-scope matrix

Account administration remains separate from clinical permissions. The role
names below are the approved names, not an inferred mapping to current `IsAdmin`.
All rows are subject to D05.1–D05.4 and the existing D01–D10 boundaries.

| Exact role name | Allowed operations | Target scope | Denied operations / boundaries |
| --- | --- | --- | --- |
| Main admin | Account creation/disablement, approved non-clinical role assignment, factor management, and account audit. | Within the hospital tenant. | No self-promotion or self-role changes; role assignment is limited to approved non-clinical roles. This grant does not confer clinical permissions or authorize blocked assisted recovery. |
| Authorization admin | Role approval/rejection and permission management. | Within assigned hospital scope. | Cannot create administrators; no self-promotion or self-role changes. |
| Engineer admin | Code/deployment diagnostics only. | Non-production or explicitly assigned systems. | No user, clinical, or administrator access; no self-promotion or self-role changes. |
| Test admin | Synthetic test accounts and UI diagnostics only. | Synthetic test accounts and UI diagnostics. | No real patient, clinical, or administrator authority; no self-promotion or self-role changes. |

| Control field | Approved owner rule | Dependent tests (details/reviews remain gated) |
| --- | --- | --- |
| D05.1 Self-promotion prevention | No self-promotion or self-role changes. | RB01, RB02, AT01, ER01 |
| D05.2 First-administrator provisioning | Human project owner provisions out-of-band; mandatory TOTP, approval reason, timestamp, target, and audit; no self-provisioning. | RB02, AT01, ER01 |
| D05.3 Last-active-administrator protection | Last active administrator cannot be disabled or demoted. Serialize concurrent last-administrator changes. | RB02, LC01, AT01, ER01 |
| D05.4 Transaction and audit requirements | Account/role/admin changes and audit writes are atomic. Rollback leaves no state or audit row. Audit records actor, target, old/new values, reason, timestamp, and correlation ID. Redact passwords, OTPs, tokens, TOTP seeds, and identity evidence. | RB01, RB02, LC01, AT01, ER01 |

Recording first-administrator provisioning and diagnostics permissions does not
authorize provisioning an account, changing a system or deploying in this task.

### FILL-2 executable contract draft and synthetic examples

Status: **PROPOSED — owner confirmation and contract reviews pending**.
Author: Codex, 2026-11-14. Source: `ADMIN-ACCESS-03-DECISION-FILL-2` requests
concrete definitions and examples; it does not supply the missing parameter
values or approve Codex's choices. The approved rules above remain intact.
This section offers explicit candidate values for review, not approved policy
or executable tests. All examples are hypothetical expected results, not runs.
Where an example depends on a candidate below, its expected result is also
PROPOSED. No current `IsAdmin` flag or SQL predicate determines these choices.

#### D02 candidate input and comparison contract

- Registration supplies separate required `familyName` and `givenName` strings;
  no `fullName` alias. Compare the tuple `(familyName, givenName)` to the stored
  tuple in exactly that order. Do not concatenate, reorder or infer name parts.
- Candidate normalizer: NFC, trim leading/trailing Unicode White_Space code
  points, collapse each internal White_Space run to one U+0020, then compare
  with ordinal case-insensitive comparison. The whitespace set is U+0009–000D,
  U+0020, U+0085, U+00A0, U+1680, U+2000–200A, U+2028, U+2029, U+202F,
  U+205F and U+3000. Do not strip diacritics or transliterate. Empty normalized
  fields fail matching. Required staff code is compared exactly to the unique
  stored code; no case/format aliases are introduced.
- Required `socialId` is a string, never a number. Apply the same normalizer,
  then require exactly 12 ASCII digits (`[0-9]{12}`) and compare exactly to the
  stored normalized string. Keep leading zeroes. Hyphens, dots, slashes and
  internal whitespace are rejected, not removed. This proposed fixture format
  is not a claim about legal identity validation or permission to collect IDs.
- Optional `phone` is compared when present: proposed canonical format is `+`
  followed by 8–15 ASCII digits, first digit nonzero, with outer whitespace
  trimmed and no internal separators. Omission is allowed. A mismatch or invalid
  supplied phone fails the internal match and produces a decoy with zero SMS;
  it is not silently ignored. Only the versioned directory phone can be the
  fake delivery destination. No real carrier lookup or phone normalization is
  implied; phone-format policy still requires owner confirmation.
- A phone-version change invalidates every unconsumed challenge bound to the
  previous version, clears prior/pending phone-verification proof and prevents
  pending verification from committing. Existing account sessions become
  invalid on their next request under D04, regardless of factor used. New OTP
  against the new directory version is required. Verification and phone update
  must compare versions within the same transaction; stale commits fail.
- A staff code may link to at most one account and an account to at most one
  staff code. A new request for an already linked pair or conflicting pair is
  rejected internally, uses the generic public response and dispatches zero
  SMS. No merge. A retry with the same idempotency key and identical request
  replays the prior result without a second link, audit or dispatch; it is not
  a new duplicate-link attempt. Changed payload under that key fails safely.

#### D02.9 candidate public response and timing contract

For syntactically valid registration/challenge issuance or resend attempts,
matched, unmatched, duplicate-link and decoy cases return HTTP `202` with exactly
these fields (no match flag, phone hint or delivery acknowledgement):

```json
{"status":"pending","challengeId":"<32 lowercase hexadecimal characters>","expiresInSeconds":300}
```

Every class receives an opaque random challenge ID from the same distribution;
IDs need not be equal, but lengths, alphabet and generation are equal. A decoy
cannot verify. Candidate verification failure, including invalid/expired/stale
or decoy codes, is HTTP `400` with `{"status":"verification_failed"}`; successful
proof is outside issuance parity and cannot be fabricated for a decoy. Session
bootstrap responses remain separately blocked. Invalid input format uses HTTP
`400` with `{"status":"invalid_request"}` independent of directory existence.

For all classes, application response headers are `Content-Type: application/json`
and `Cache-Control: no-store`, with no match-dependent headers or cookies. The
same transport policy must generate Date/framing headers independent of class;
compare header names and rules, not per-request timestamps or random IDs.
Rate-limited attempts return HTTP `429`, `{"status":"rate_limited"}` and integer
`Retry-After` seconds computed identically from the next permitted attempt.
No challenge issuance or dispatch occurs on 429. Use the approved 60-second
cooldown and five-issuance-per-hour budget for real and decoy keys alike: fixed
one-hour window starts with first issuance, cooldown from latest issuance,
and Retry-After is the ceiling of the maximum remaining applicable wait.
Matched keys use the account or unlinked staff key; unmatched keys use a
non-reversible keyed digest of the supplied staff code in test storage. These
key/window details are proposals, not new approved rate policy. Resend never
resets the approved five-failure budget. Parity is compared at equal histories.

Candidate timing oracle: for issuance/resend/failed verification/429, release
responses at request-start + 500 ms under a controllable clock, regardless of
match class; fake work must complete within that budget. Virtual-time tolerance
is 0 ms; a future isolated HTTP harness may allow ±25 ms around 500 ms and at
most 25 ms difference between paired class observations. A budget overrun is a
failed timing check, never a silent tolerance increase. No real-network timing
claim follows. Fake delivery timeout/failure cannot alter the public issuance
response or prove verification; all classes retain the same deadline. Owners
must approve these envelopes, scopes, timing values and outage semantics.

#### D02 accepted/rejected synthetic examples

Fixture S1: staff `SYN-001`, family `Nguyễn`, given `Thị An`, social ID
`000000000001`, fake destination `+999000000001`, phone version 7, initially
unlinked. These invented strings must never be sent to a real provider. Unless
specified, all other fields match S1. “Reject” means internal match/proof/link
rejection; the public response follows the generic contract above.

| Field | Accepted example / expected state | Rejected example / expected state |
| --- | --- | --- |
| D02.1 | Family `NGUYỄN`, given `THỊ AN` match. | Family `Trần` does not match. |
| D02.2 | Family `  Nguyễn  ` and given ` Thị   An ` normalize to the stored tuple. | Given `ThịAn` remains distinct; no word-boundary insertion. |
| D02.3 | Decomposed family `Nguye\u0302\u0303n` (escapes denote code points) normalizes to `Nguyễn`. | `Nguyen` loses required diacritics and fails. |
| D02.4 | `{familyName: Nguyễn, givenName: Thị An}` matches. | Swapping those fields fails; a `fullName`-only payload is invalid. |
| D02.5 | ` 000000000001 ` normalizes and matches, preserving leading zeroes. | Missing ID, `000-000000001`, `000 000000001`, or `000000000002` fails format or association. |
| D02.6 | Phone omitted or `+999000000001`: a matched eligible issuance dispatches once to the directory destination. | `+999000000002` yields a decoy, zero SMS, no verified state; never send to submitted mismatched phone. |
| D02.7 | New challenge C8 against version 8 can verify with its own correct OTP. | After version 7 → 8, challenge C7, pending version-7 proof and any prior phone-verification proof are invalid; old session fails on next request. Exact 401/403 mapping remains gated by LC01. |
| D02.8 | S1 → A1 links once in an empty store; identical idempotent retry creates no additional link/audit/dispatch. | New-key S1 → A1, S1 → A2 or S2 → A1 attempt after the link yields generic 202, zero SMS and no merge/write. |
| D02.9 | Matched S1 and unknown SYN-404 return the specified 202 shape/headers at 500 ms; only S1 dispatches. After equal histories, both return 429 with equal Retry-After (60 after immediate resend; 3360 at t=240 after issuances at 0,60,120,180,240 seconds). | Any match flag, destination hint, differing status/schema/header rule, decoy dispatch, timing beyond the stated tolerance, or differing 429 budget/result fails parity. |

#### D05 candidate operation/target matrix

All cells below are PROPOSED additions requiring owner/Dang Khoa review.
Target set is exhaustive for this draft: `Doctor`, `Nurse`, `Edge_Engineer`,
`Main admin`, `Authorization admin`, `Engineer admin`, `Test admin`. A role label
is not a clinical permission: patient/clinical operation permissions are NOT
specified or granted here. In particular, permitting account creation for a
Doctor does not approve that role or any clinical access.

Candidate scope: every actor and target has one tenant ID and one department
ID. Main admin account operations are restricted to equal tenant IDs, including
that tenant's departments. Authorization admin receives an explicit set of
`(tenantId, departmentId)` pairs; both the target's current and resulting pair
must be in that set, with no wildcard, parent-tenant inheritance or automatic
cross-tenant/department access. Scope changes require separate authority and
are not granted here. Engineer system assignment is an explicit system-ID set;
it cannot confer account permissions. Test admin acts only in an isolated
synthetic tenant with records marked synthetic, never on a live tenant.

| Actor | Create accounts with target role | Approve/reject target role | Disable accounts with target role | Demote / assign target role |
| --- | --- | --- | --- | --- |
| Main admin | Doctor, Nurse, Edge_Engineer as pending accounts only; no administrator role. | Edge_Engineer only. Doctor/Nurse and all administrator roles not granted. | Doctor, Nurse, Edge_Engineer, Main admin, Authorization admin, Engineer admin, Test admin in same tenant; last-admin and self-change controls apply. | Assign Edge_Engineer to a pending non-admin account only; no Doctor/Nurse assignment, administrator promotion or administrator demotion. |
| Authorization admin | None. | Doctor, Nurse, Edge_Engineer within assigned pairs; no administrator role. | None. | Assign Doctor, Nurse, Edge_Engineer to non-admin accounts within assigned pairs; no administrator target role and no administrator demotion. This records role approval only, no inferred clinical operation permissions. |
| Engineer admin | None. | None. | None. | None for all seven target roles. Diagnostics only on permitted systems. |
| Test admin | Doctor, Nurse, Edge_Engineer in isolated synthetic tenant only. | Doctor, Nurse, Edge_Engineer in isolated synthetic tenant only. | Doctor, Nurse, Edge_Engineer in isolated synthetic tenant only. | Assign those three synthetic labels to non-admin synthetic accounts only; no administrator promotion/demotion or authority. |

Candidate explicit answer: Main admin cannot create/promote administrator roles
through these flows. No role here receives an administrator-demotion operation;
future grants require approval and must preserve last-admin protection. Test
admin fixture operations above exercise synthetic state only; they do not grant
real role authority. Permission management by Authorization admin remains
limited to a separately reviewed permission catalogue; no clinical permissions
are inferred from the label or this matrix. Factor-management actions remain
subject to unresolved recovery/enrollment contracts, not a reset bypass.

Candidate “active administrator” for protection: an enabled, role-approved,
TOTP-enrolled Main admin in the tenant, not disabled or suspended. Count durable
account state, not logged-in sessions or network reachability. Authorization,
Engineer and Test admin do not count because this candidate reserves tenant
account administration to Main admin. This definition and suspension terminology
require owner confirmation; do not adopt them from existing SQL.

Candidate first-admin bootstrap: only authenticated out-of-band human project
owner authority, no public/self-service path. Atomically lock a tenant bootstrap
record, require its never-provisioned marker plus zero existing Main admins,
verify mandatory TOTP enrollment and persist first Main admin, completed marker
and redacted audit in one transaction. Duplicate/new-key or concurrent second
bootstrap fails with no state/audit write; same-key identical retry returns the
previous result without new writes. Later loss/disablement of an admin never
reopens bootstrap. In an initially empty synthetic tenant, two simultaneous
requests yield exactly one account, one completed marker and one audit row.
Injected failure at any step yields none of these. No account is provisioned
as part of this documentation assignment.

Serialize last-admin changes under the same per-tenant transactional lock and
recount eligible admins inside the transaction. With two eligible Main admins,
two requests disabling different targets may commit only one; the other leaves
state/audit unchanged. With one, disable/demotion is rejected. Self-promotion
and self-role changes are always rejected; existing rules do not imply a new
self-disable permission. Exact self-disable behavior needs owner confirmation.

Account/role/admin mutation, revocation version update, idempotency result and
audit insertion are a single atomic unit in this candidate. Audit actor, target,
old/new values, reason, timestamp and correlation ID are mandatory; old/new
values contain only permitted non-secret fields, never passwords, OTPs, tokens,
TOTP seeds or identity evidence. Failure/denial rolls back all staged changes
and audit rows. Same-key retry does not duplicate audit; key reuse with changed
payload fails without mutation. Redacted operational error logging is distinct
from a committed audit row and must not contain input secrets or identity data.

#### D05 accepted/rejected synthetic examples

All examples use fake actors, storage and tenants; expected outcomes for the
expanded matrix above are PROPOSED pending review. No clinical access is tested
or granted by an account-role label.

| Actor row | Accepted example | Rejected example |
| --- | --- | --- |
| Main admin | MA1 in T-SYN-A creates a pending Nurse account in department D1 or assigns Edge_Engineer to a pending non-admin in D2 of the same tenant. | MA1 creates/promotes Main admin, assigns Doctor, changes its own role, or disables an account in T-SYN-B: no state/audit write. |
| Authorization admin | AA1 assigned only (T-SYN-A,D1) approves a pending Nurse label in D1. | Approval in (T-SYN-A,D2) or (T-SYN-B,D1), administrator creation/assignment or self-role change: no state/audit write. |
| Engineer admin | EA1 reads code/build diagnostics for assigned fake system SYS-1. | EA1 accesses an unassigned production system, creates a user, approves Nurse or reads patient data: denied, no account mutation. |
| Test admin | TA1 creates synthetic Doctor-labelled fixture A7 and runs UI diagnostics in isolated T-SYN-TEST. | Same operation on a real-tenant record or creation/assignment of any administrator role: denied; no real authority or write. |

#### FILL-2 unresolved approval checklist

- [ ] Project owner + Anh Khoa: confirm D02 field shape/order, normalizer details,
  Social ID format/separators, phone mismatch rule, duplicate-response and
  idempotency distinction, invalidation targets and response/timing/rate values.
- [ ] Project owner + Dang Khoa: confirm every expanded operation/target cell,
  department/tenant scope, administrator creation/promotion exclusions, active-
  admin definition, self-disable behavior and bootstrap/concurrency contract.
- [ ] Anh Khoa, Dang Khoa and Khoi: review authentication, authorization and UI
  contracts and accepted/rejected examples respectively; all reviews pending.
- [ ] Agy reviews revised evidence/mapping; Copilot identifies the eventual test
  slice after approval. No test implementation is unblocked by this draft.

### Decision-to-test status after owner completion

| Rows | Status after D02/D05 completion |
| --- | --- |
| ST01–ST04 | PARTIALLY GATED pending FILL-2 definitions/examples approval and review: matching, stored-phone authority, indistinguishability/decoy no-dispatch, version changes and duplicate links now have approved rules. Contract review and implementation gates remain. |
| RB01–RB02 | PARTIALLY GATED pending FILL-2 matrix/examples approval and review: role/scope matrix, self-change denial, first/last-admin and concurrency protections are recorded. This does not clear pending-session or exact HTTP-response gates. |
| CH01–CH02, NW01, AT01, ER01 | Applicable D02/D05 boundaries are approved but executable details remain gated, including parity, role boundaries and atomic/redacted audit assertions. Other listed contracts, actual module seams and reviews remain prerequisites; no whole-row execution readiness is claimed. |
| CH03–CH05 | BLOCKED: Settings reauthentication, prompt/skip persistence and admin-created initial password; existing enrollment/session contract gates remain. |
| PA01–PA02 and LC01 | BLOCKED: limited-session bootstrap representation, visibility and exact 401/403 rules, despite resolved D02/D05 dependencies. |
| RC02 | EXCLUDED / BLOCKED: assisted recovery requires separate approval. Factory reset and evidence uploads remain BLOCKED. |

No test row is authorized for implementation by this documentation-only task.
ADMIN-ACCESS-03 implementation remains BLOCKED pending the remaining contracts
and Anh Khoa/Dang Khoa/Khoi reviews. No existing baseline check is evidence that the
newly recorded policy is implemented.

### Owner/reviewer completion checklist

- [x] Record the supplied D02 rules, including required staff code, with owner approval metadata.
- [x] Record the supplied D05 role/operation/scope matrix and administrator/audit controls with owner approval metadata.
- [ ] Resolve CH03–CH05 Settings, prompt persistence and initial-password contracts without changing approved D01 factor requirements.
- [ ] Resolve PA01–PA02/LC01 bootstrap, visibility and exact 401/403 contracts.
- [ ] Obtain Anh Khoa's authentication and Dang Khoa's authorization contract reviews; record reviewer names, dates and outcomes. Both remain pending.
- [ ] Have Agy review this record and Copilot define the bounded test slice after applicable gates close.

Recovery evidence uploads and factory reset remain BLOCKED. RC02 assisted
recovery is excluded pending its separate approval. No recovery authority is
inferred from the Main admin factor-management permission.

The following rows are additionally gated; their unresolved portions are
excluded from an executable test slice until the named contracts are supplied.
Approved principles remain approved, but do not determine these missing details.

| Test rows | Excluded or additionally gated scope | Required contract input / owner |
| --- | --- | --- |
| CH03–CH05 | Settings reauthentication, prompt/skip persistence, detailed post-enrollment behavior and admin-created initial-password flow. | Anh Khoa, with Khoi for UI: reauthentication requirements, prompt recurrence and persistence, enrollment/session transition behavior, and initial-password provisioning/change sequence. Password + TOTP after enrollment, no automatic SMS fallback and admin TOTP remain approved; no additional defaults are inferred. |
| PA01–PA02 and LC01 | Limited-session bootstrap representation, approved-user visibility and exact 401/403 behavior. | Anh Khoa and Dang Khoa, with Khoi for client handling: session/response representation, permitted bootstrap fields, approved-user information visibility, and status mapping for each session/resource state. Next-request revocation remains approved; these missing response/session details are not invented. |
| RC02 | Assisted recovery and evidence handling are excluded pending separate approval; evidence uploads remain blocked. | Anh Khoa, Dang Khoa and project owner: authorized reviewers, retention/deletion, reset permissions and evidence criteria/channel. No factory reset; an identity-card image alone is insufficient. |

Anh Khoa, Dang Khoa and Khoi contract reviews remain pending. Agy reviews this
documentation revision and Copilot integrates it; neither role substitutes for
the outstanding owner contracts. No test may silently omit a gated assertion
and report the corresponding workflow as covered.

The current application also has no SMS-first/directory/information workflow
implementation to exercise. Fake providers and storage may replace external
dependencies; a newly invented fake policy engine would not prove the actual
application satisfies the contract. A bounded test implementation must identify
the real module under test, or explicitly label contract specifications as
pending/red until that module exists. Do not present model-only success as API
or production coverage. No production behavior is added under this assignment.

Current handoff: approval recording complete; synthetic test implementation
not started pending the remaining row-specific contracts and
contract reviews above. No production service,
SMS delivery, evidence upload, account, migration or deployment was used.

## Authority and status definitions

- **Approved:** an explicitly authorized decision, with scope and source stated.
  Approval of a principle does not approve its unspecified implementation.
- **Provisional:** a proposed direction awaiting concrete owner confirmation.
- **Unresolved:** no usable decision or exact parameters have been supplied.
- **Blocked:** the associated work must not proceed because approval is absent
  or a dependency remains unresolved. This is not an invented deny/allow policy.

No production behavior is authorized by this record. Historically, no tests, routes, migrations,
providers, accounts, recovery workflow or deployment changes are authorized by
PREP. Authentication belongs to Anh Khoa, authorization to Dang Khoa, UI to Khoi,
and platform/network integration to the project owner with Copilot. The human
owners approve product and privacy decisions.

## Historical PREP decision register (superseded by the approval record above)

| ID / decision | Status and current evidence | Exact input still required / responsible owner |
| --- | --- | --- |
| D00 Documentation preparation | Approved: current `ADMIN-ACCESS-03-PREP` assignment authorizes this record and plan only. | Agy reviews this document; Copilot integrates the handoff. No implementation approval is implied. |
| D01 Login and optional TOTP | Provisional: SMS-first with optional TOTP, supplied as a provisional input. | Anh Khoa + human owner: specify password requirements; first-login sequence for self/admin-created accounts; session scope after SMS; post-enrollment login factors and SMS fallback; TOTP confirmation/replay rules; prompt timing/recurrence, skip persistence, Settings reauthentication and admin exceptions. |
| D02 Authoritative staff source | Unresolved. “All” does not identify an authoritative source. | Staff-record owner + Anh Khoa, with Dang Khoa for permissions: name the system/table/service and record owner; define stable staff key, name/phone/Social ID association, normalization and matching rules, missing/duplicate record handling, record versions, phone changes, linking uniqueness and synchronization. Specify public indistinguishability requirements including timing tolerance. |
| D03 SMS operations | Unresolved. | Anh Khoa + server/human owner: provider and adapter contract, stored destination binding/format, expiry, attempt/resend limits and their scopes, cooldowns, concurrency, delivery acknowledgement, retry/idempotency, timeout/outage behavior and decoy no-dispatch rules. Supply synthetic test parameters, not a real number or credentials. |
| D04 Lifecycle and revocation | Unresolved. | Anh Khoa + Dang Khoa + human owner: state names/transitions and actor permissions; lockout versus disablement/deletion; which changes revoke which sessions; revocation stamp/version and propagation deadline; cross-instance semantics, restoration rules, HTTP outcomes and transaction boundaries. |
| D05 Roles and administrator protection | Unresolved: proposed admin roles are not precisely defined. | Dang Khoa + human owner: enumerate roles, operations, resource scopes, delegation/promotion rights, self-change rules, staff-record constraints, first-admin provisioning, last-admin protection and concurrent decision semantics. Do not equate an unspecified admin role with current `IsAdmin`. |
| D06 Recovery / factory reset | Blocked: no factory reset is approved. Other recovery/factor-reset policy is unresolved. | Human owner + Anh Khoa + Dang Khoa: define whether any recovery action is permitted, what “factory reset” means in this context, permitted factor/password resets, authorized reviewers, proof criteria, uncertainty handling, evidence channel, retention/deletion, audit and session invalidation. No reset permission or new prohibition mechanism is implemented here. |
| D07 Pending-user access | Approved in principle only: access is allowed in principle by the current input. Destination and restrictions unresolved; implementation blocked. | Human owner + Dang Khoa + Khoi, with Anh Khoa for assurance: select destination/content source, exact resources/fields/actions and audience, phone/session prerequisites, denied states, approved-user behavior and response semantics. Decide how limited sessions bootstrap without exposing the full `/api/me` profile. |
| D08 Private network and GUI | Approved in principle only. Exact routing, ACLs, allowed devices and IPv6 behavior unresolved; implementation blocked. | Server/human owner + Dang Khoa + Khoi: select GUI/platform and private/public route map; bind addresses/ports and transport; tailnet grants/ACLs, device eligibility and revocation; trusted proxies; IPv6 handling; expected denial behavior. Do not infer policy from address-range membership alone. |
| D09 Direct-SQL entry points | Blocked for future SMS/pending flow design until scoped. Current paths exist; they are not a substitute for API enforcement. | Human owner + Anh Khoa + Dang Khoa + Khoi: explicitly retire or exclude direct-SQL startup/parameterless forms from the new flows; specify supported distribution/configuration and test entry points. |
| D10 Errors, atomicity and audit | Unresolved implementation contract. Safe errors/no partial writes are required test objectives. | API/authentication/authorization owners: assign public error envelopes/statuses and redaction; define transaction/commit boundaries, audit atomicity, external-delivery versus durable-write ordering, retries, concurrent updates and idempotency. Resolve enumeration-safe provider errors without reporting false verification. |

To close a decision, the responsible owners must record: decision ID, exact
selected behavior and parameters, approved resource/role/state matrices where
applicable, approver names, approval date and evidence/reference. Blank or “all”
answers do not close a decision. No signatures or approval dates are inferred.

## Synthetic fixture and evidence rules

All rows below are planned, not implemented or executed. Future fixtures use
invented staff keys and opaque synthetic Social ID associations, an in-memory
staff directory, fake delivery sink, controllable clock and failure-injectable
test storage. No real identity images, credentials, phone deliveries, live
accounts or production endpoints are used. Any test-only cryptographic material
must be ephemeral and must not be logged. Delivery calls are recorded by a fake
adapter and cannot contact a provider. Numeric limits/time tolerances are loaded
only from approved test parameters; this plan assigns none.

For each future case record: decision IDs/version, initial state, request,
expected response, expected committed state/audit, delivery count/destination
and observed result. Compare before/after state for denied or failed writes.
Never use a swallowed exception, missing UI button, or unrelated network 404 as
proof of authentication/authorization. A positive control must establish that
the intended resource/session is usable before testing its revocation/denial.

## Synthetic test matrix

The seam names prefixed “proposed” are inventory candidates, not added modules
or finalized API paths. Every row is blocked for implementation until its listed
decisions and the bounded `ADMIN-ACCESS-03` test assignment are approved. Expected
outcomes below are test objectives; any policy-dependent value remains unset.

| Test ID / area | Synthetic arrangement and objective | Future module/API/client seam | Required decisions |
| --- | --- | --- | --- |
| ST01 Staff matching | Matching record control; unknown key, mismatched name/association and malformed input. Assert the approved resolver result, no unauthorized link and safe public response. | Proposed `IStaffDirectory` / `StaffRecordResolver`; `AuthenticatorService.Register`, `IUserRepository`. | D02, D10 |
| ST02 Arbitrary phone | Submit a different destination while matching other fields. No dispatch to the supplied number; only an approved matched record can select its stored destination. | Proposed `StoredPhoneVerificationService`, `ISmsChallengeSender`, registration/challenge entry point. | D02, D03 |
| ST03 Indistinguishability / decoys | Compare syntactically valid matched/unmatched attempts, including provider outage, resend, verify and issuance/endpoint rate limits. Assert approved equality of status/body/headers/challenge shape, timing tolerance and `429` behavior; unmatched/decoy paths dispatch zero SMS and never grant a session or link. | Resolver + challenge orchestration + fake delivery sink; reviewed response envelope and rate-limit seam. | D02, D03, D10 |
| ST04 Phone version / linking | Change the stored phone version after challenge issue; submit duplicate and concurrent record-link requests. Assert approved invalidation/uniqueness and no partial linking. | Staff adapter, challenge store, user-link repository/transaction seam. | D02, D03, D04, D10 |
| CH01 SMS proof | Correct, wrong-purpose, incorrect, expired and replayed code; exact expiry/attempt/resend boundaries; concurrent verification. Assert approved single-use/limit behavior, no verification on failure and no unintended privilege. | Proposed SMS challenge service/store, existing `AuthenticatorChallenges` as a reuse candidate; future auth endpoints. | D01, D03, D10 |
| CH02 Delivery outage | Inject timeout, provider rejection, uncertain delivery and retry. Verify approved public errors and delivery/write ordering; no false verified state or unintended repeated dispatch. | Fake `ISmsChallengeSender`, challenge persistence/orchestration. | D03, D10 |
| CH03 Enrollment / confirmation | Begin enrollment from an eligible logged-in account; test account binding, confirmation, cancel, expiry, replay and concurrency. Pending QR material alone never enables a factor. | Proposed authenticated begin/confirm routes in `Program.cs`; `AuthenticatorService`, `IAuthenticatorRepository` / `SqlAuthenticatorRepository`, schema-004 storage seam. | D01, D04, D10 |
| CH04 Skip / prompt / Settings | At the approved post-login point, skip or cancel and retain only existing allowed scope; revisit via Settings; exercise prompt recurrence and confirmation. No role/session expansion on skip. | `ServiceContracts.cs`, `HospitalApiClient`, `LoginForm`, `AuthenticatorForm`, `MainForm`, proposed Settings navigation and `ApiUiWorkflowTest`. | D01, D07, D09 |
| CH05 Login / fallback coupling | Compare self/admin-created first login, optional enrollment and subsequent approved factor/fallback paths. Challenge-only results must not become sessions; enrollment must not accidentally overwrite a login token. | `AuthenticatorService.Login/Verify`, `SessionStore`, client `VerifyOtpAsync` / `AuthRequestAsync`, proposed `LoginFactorPolicy`. | D01, D03, D04 |
| PA01 Pending information | Phone-verified pending account reads only owner-approved information. Unverified, expired-session and disallowed-state cases receive approved failures without restricted fields; phone proof does not approve a role. | Proposed `HospitalInformationService`, `PendingInformationAccessPolicy`, information routes, authenticated `/api` filter. | D01, D04, D07, D10 |
| PA02 Limited UI / bootstrap | Exercise information loading/empty/error states and actual HTTP 401/403 UI behavior. Limited tokens cannot obtain a full `/api/me` profile or privileged resource merely by logging in. | Proposed `IHospitalInformationService` in `ServiceContracts.cs`, `HospitalApiClient`, `MainForm` / `HospitalInformationView`, new `ApiUiWorkflowTest`. | D01, D07, D09, D10 |
| RB01 Role access | Approved-role control plus pending/rejected and out-of-scope identities; attempt self-assignment and forged role fields. Assert the approved resource/operation matrix server-side. | `AdminService`, proposed `RoleApprovalPolicy`, `UserRepository.DecideRequestAsync`, resource endpoint policies. | D04, D05, D07 |
| RB02 Admin boundaries | Private-path authenticated non-admin and unauthenticated callers; authorized admin control; delegated roles, self-promotion and simultaneous last-admin changes according to approved matrix. | `/api/admin` filters, `IAdminService`, proposed `AdminAccountService`, repository transaction/audit seam. | D04, D05, D08, D10 |
| LC01 Session revocation | Establish usable tokens, then lock/disable/delete/change roles/admin/phone/factors per approved lifecycle. Reuse the same tokens across instances and after restoration; enforce approved timing/scope without stale privileges. | `SessionStore`, `/api` filter, proposed lifecycle/revocation repository and `AccountLifecycleService`. | D01, D04, D05, D10 |
| RC01 Recovery boundaries | Synthetic recovery metadata only; unapproved reset attempts must not trigger a new reset capability. Define executable outcomes only after recovery scope is approved; do not add a factory-reset path. | Existing `AuthenticatorService.Recovery/Reset`, `ForgotPasswordForm`; proposed `RecoveryRequestService` and reviewer authorization seam. | D06, D04, D05, D10 |
| RC02 Factor reset / evidence | If separately approved, test reviewer scope, insufficient evidence, replay and reset atomicity using opaque fake evidence handles; assert agreed session invalidation/redaction. No document collection or image fixtures. | Proposed reviewer/evidence-store adapters; authenticator repository, lifecycle and audit seams. | D06, D04, D10 |
| NW01 Socket enforcement | Loopback/public/LAN, spoofed forwarded headers, wrong/missing binding, IPv4/mapped/IPv6 cases and authorized private controls. Keep network denial distinct from 401/403 on reachable routes. | `AdminNetworkBoundary`, `Program.cs`, `AdminBoundaryChecks`, test-only transport metadata. | D08, D05, D10 |
| NW02 Routing / client bypass | Private/public client selection, forbidden device and revoked-device simulation, config precedence and direct-SQL entry-point exclusions. Synthetic ACL decisions cannot prove actual tailnet enforcement. | `HospitalUsers/Program.cs`, `HospitalApiClient`, form construction/navigation; proposed network-policy fixture. | D08, D09 |
| AT01 Partial writes | Fail each approved write/audit step, race updates, replay request and lose acknowledgement after commit. Assert all-or-nothing state or specified idempotent result; verify fake dispatch count against the approved external-side-effect contract, redacted audit payloads/logs, and zero audit rows for rolled-back transactions. | Failure-injectable staff/challenge/account/authenticator repositories, audit writer/log sink and orchestration services. | D02, D03, D04, D05, D06 as applicable, D10 |
| ER01 Safe errors | Malformed/oversized input, unavailable storage/provider, invalid session, denied scope and issuance/endpoint rate limits. Assert exact reviewed response/envelope including approved `429` behavior, with no secret, private match detail, protected record, stack trace, or unredacted audit/log payload; no partial mutation and no audit row after rollback. | `Program.cs` error/size/rate handling, service results and `HospitalApiClient` error mapping; proposed fake-storage/provider/log tests. | D03, D07, D10 |

## Existing versus future evidence

The current 80-check `ADMIN-SMOKE-01` baseline tests existing TOTP/session and
network behavior. It does not validate SMS-first login, optional enrollment,
staff directory matching, new roles or the proposed information resource.
The ADMIN-ACCESS-03 approval-recording revision ran the existing baseline and
both builds successfully, as recorded below. Those results are baseline evidence,
not tests of unimplemented SMS, staff-directory, pending-information or new
enrollment workflows. ADMIN-ACCESS-03-DECISION-FILL-2 performs documentation
validation only;
it does not rerun or expand that baseline.

`HospitalApi.SmokeTests/AuthenticatorChecks.cs` contains HTTP client checks;
`HospitalUsers/Diagnostics/UiWorkflowTest.cs` and `SqlIntegrationTest.cs` use `TestAuthService` (test-only `IAuthService` seam) for SQL integration tests.
<!-- v0.9.0 - Su dung TestAuthService (IAuthService seam) over UserRepository SQL fixture -->
`Run-UiIntegrationTests.ps1` / `--ui-test` / `--sql-test` use the test-only `TestAuthService` (an `IAuthService` seam) over a real `UserRepository` SQL fixture — NOT a production `AuthService`.
The new API-backed UI seam named in this matrix is required before claiming
coverage of `HospitalInformationView`, Settings or these navigation behaviors.
Test-storage transaction results will not establish SQL migration correctness.
Fake socket/ACL results will not establish live Tailscale or Cloudflare behavior.

## Historical PREP gate to ADMIN-ACCESS-03

Owners must resolve D01–D10 at the required level of detail, including the
remaining details beneath the D07/D08 in-principle approvals. Agy reviews the
decision-to-test mapping; Anh Khoa and Dang Khoa review their contracts; Copilot
defines the approved test slice, files and acceptance criteria. No test that
depends on a missing decision may choose a default or silently skip it and
claim success. If factory reset remains unapproved, it stays excluded rather
than being inferred from a recovery approval.

The next authorization must distinguish tests from production work. This record
does not authorize `ADMIN-ACCESS-04`, provider integration, a migration, a real
account, a recovery workflow or deployment. Privacy, retention and content
restrictions remain decisions, not fixtures to invent.

## Validation and handoff

Only `docs/ADMIN-ACCESS-03-DECISIONS-TEST-PLAN.md` is changed by Codex for
ADMIN-ACCESS-03-DECISION-FILL-2, the contract-draft and examples documentation revision.
`project_goal.md`, source, tests, inventory and contract files remain untouched
by this revision; no cross-reference change is necessary.
There are no database, API compatibility or deployment effects. No real
service, hardware or manual account test was performed.

Recorded validation from the preceding ADMIN-ACCESS-03 approval-recording run
(2026-11-14; not rerun for ADMIN-ACCESS-03-DECISION-FILL-2):

| Exact command/check | Observed result |
| --- | --- |
| `dotnet build HospitalApi/HospitalApi.csproj -c Release` | Exit 0; build passed, zero warnings and zero errors. |
| `dotnet build HospitalUsers/HospitalUsers.csproj -c Release` | Exit 0; build passed, zero warnings and zero errors. |
| `dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release` | Exit 0; 80 existing baseline checks passed: 17 socket-boundary, 2 normal-pipeline spoofing and 61 authenticator/API checks. The intentional storage-outage case logged `API failure: IOException` and passed its expected 503 assertion. |
| `git diff --check` | Exit 0; existing test-file LF-to-CRLF warning only. Untracked documentation is not covered by this command. |
| Explicit UTF-8/whitespace validation | Passed strict UTF-8 decoding, no tabs/trailing whitespace, final newline and no extra blank EOF line. |
| `git status --short --branch` | Exit 0; `feature/private-admin-client`; decision record untracked and pre-existing working-tree entries preserved. |

These builds and baseline tests establish no coverage of unimplemented SMS,
staff-directory, pending-information or new enrollment workflows. No new
synthetic contract tests were implemented or executed.

ADMIN-ACCESS-03-DECISION-FILL-2 documentation checks, from the repository root:

```powershell
$path = 'docs/ADMIN-ACCESS-03-DECISIONS-TEST-PLAN.md'
$text = [IO.File]::ReadAllText((Join-Path (Get-Location) $path), [Text.UTF8Encoding]::new($false, $true))
$lines = $text -split '\r?\n'
for ($i = 0; $i -lt $lines.Length; $i++) {
    if ($lines[$i].Contains("`t") -or $lines[$i] -match '\s+$') {
        throw "Whitespace error at ${path}:$($i + 1)"
    }
}
if ($text -notmatch '\S\r?\n$') { throw 'Missing final newline or extra blank EOF line' }
Write-Output "PASS UTF-8/whitespace: $path"
git diff --check
git status --short --branch
```

Results: explicit UTF-8/whitespace check passed; `git diff --check` exited 0;
`git status --short --branch` exited 0 on `feature/private-admin-client`, with
this new file untracked and all pre-existing entries preserved. Git diff does
not check untracked files, hence the explicit content check. No files staged or
committed. ADMIN-ACCESS-03-DECISION-FILL-2 ends at this documentation handoff. Synthetic test
implementation remains blocked on the remaining
row-specific contracts and pending Anh Khoa/Dang Khoa/Khoi reviews above.
ADMIN-ACCESS-04 is not started or authorized by this revision.

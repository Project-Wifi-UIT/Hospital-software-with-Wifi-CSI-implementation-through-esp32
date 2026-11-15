# FRIEND-INTEGRATION-01

Owner: Codex. Status: implementation in progress.

The owner requested integration of both supplied helpers, account management and CSI,
and Vietnamese ASCII usage comments across project-owned source. This explicitly
authorizes implementing the proposed software before hardware validation; it does
not establish hardware or clinical accuracy or authorize deployment.

Inputs: tmp proposal, current TOTP API, SQL Server migrations and smoke suite.
Expected changes: HospitalApi security/session/operations code, shared models and
client methods, role selection, database/005-account-csi.sql, focused tests,
documentation, and source comments. Preserve unrelated README/report changes.

Contract: JWT is issued only after existing TOTP/recovery verification. Server
retains session revocation and reloads account/MFA state on every protected call.
Admin operations stay under /api/admin and the private socket boundary. Only
approved Doctors/Nurses read CSI; Nurses are restricted to their assigned room.
Each configured device key maps to one device and an explicit room list.
CSI v1 stores bounded raw text, capture time, device, session and sequence; no
clinical/FHIR accuracy claim. Device/session/sequence identifies retries; altered
content is a conflict. Data and audit writes commit together.

Acceptance: missing keys fail closed; TOTP preserved; logout/reset/suspension/revoke
invalidate access; staff cannot administer; malformed/oversized/unauthorized CSI
is rejected; duplicate writes are idempotent; failed writes do not partially persist.

Validation: dotnet build HospitalUsers/HospitalUsers.csproj -c Release;
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release;
git diff --check. SQL integration requires an isolated SQL Server and is reported
separately from in-memory evidence. Stop after code, comments and validation handoff;
no deployment, real accounts or hardware operation.

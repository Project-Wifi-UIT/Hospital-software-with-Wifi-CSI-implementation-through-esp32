# Local API smoke checks

The current branch also runs `OperationsChecks` (JWT validation, session revocation,
account management, bounded CSI uploads/reads), `--all-hierarchy` (22-role `ScopedAuthority`
suites), `--clinical-assignment`, `--verify-role-seed`, `--audit-only` (`ObservationAuditChecks`,
`OperationsAlertChecks`, `VersionReceiptChecks`, `RateLimitSummaryChecks`), `--rate-limit-sql Database`,
`EvidenceSmokeTests/HospitalEvidence.SmokeTests.csproj`, and
`ImagingSmokeTests/HospitalUsers.ImagingSmokeTests.csproj -- --audit-support`. `OperationsSqlChecks`
is part of the explicit `--sql-integration` mode and requires migrations 002–005 on matching
disposable databases; `Run-AuditMilestone.ps1` runs live synthetic Observation audit verification.
See [local Observation audit guide](../../docs/OBSERVATION-AUDIT-LOCAL.md) and
[API deployment guide](../../src/API/README.md).

Run from the repository root with .NET 10:

```powershell
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release -- --audit-only
dotnet run --project tests/SmokeTest/HospitalApi.SmokeTests.csproj -c Release -- --rate-limit-sql Database
git diff --check
```

Run without `--no-build` when validating source changes. A stale executable
previously hid the mismatch between loopback tests and the private admin gate.
The default command uses synthetic users, in-memory storage and temporary
loopback servers. It does not use SQL, SMTP, SMS or production services.
`--sql-integration` is a separate opt-in mode and was not run for this task.

## Network boundary coverage

The suite separates token issuance, authenticated profile access and admin
route authorization. Real loopback requests must receive 404 even with an
administrator token or a forged Tailscale `X-Forwarded-For` header.

Private-path tests register `PrivateSocketTestFilter` through the optional
in-process `ApiHost.Build` service-composition callback. This filter exists only
in the test executable and simulates socket metadata for marked test requests.
The production `AdminNetworkBoundary` middleware still runs: it is not replaced
by an allow-all decision. The normal API entry point never supplies the callback
and never interprets the test header. Two tests instantiate that normal pipeline
and assert the test header plus forged forwarded address still produce 404.

On the simulated private path, tests verify missing/invalid sessions yield 401,
staff yield 403, valid admins receive 200, invalid decisions yield 400, and
denied staff writes leave the pending account and audit count unchanged.
Direct boundary cases cover configuration failures, missing socket metadata,
wrong local binding, LAN/public peers, address-range edges, mapped IPv4 and IPv6.
This does not verify real Tailscale routing, ACLs, Cloudflare or deployment.

Logout checks use `/api/me`, outside the admin network boundary. The desktop
client must read its profile before logout and receive an `HttpRequestException`
with status 401 afterward. A separately captured bearer token must read the
profile successfully, receive a successful `/api/auth/logout` response, and then
receive 401 when reused against `/api/me`. This checks server-side revocation
independently of client token clearing; an admin-route 404 cannot satisfy it.

## Diagnostics and limitations

Test HTTP clients disable proxies/redirects and have a bounded timeout. Unexpected
POST content types report method/path/status without dumping tokens or response
bodies. Concurrent request counter increments are atomic. The main test host
uses console logging so expected outage handling does not require Windows Event
Log permissions. The normal-pipeline check host disables Event Log via
`--Logging:EventLog:LogLevel:Default=None`, without installing test middleware
or passing a service-composition callback. Production logging is unchanged.

Validation after the November 2026 logout review exited 0 with 61 authenticator/API checks,
17 boundary cases and 2 normal-pipeline spoofing checks passing (80 total), superseding the
prior 77-check run whose logout assertion could pass solely because the admin route was inaccessible.
<!-- v0.9.0 - Cap nhat so luong check tren nhanh release/0.9.0: 63+17+2+79 = 161 -->
A 2026-11-21 run on `release/0.9.0-legacy-desktop-jwt-cleanup` (after removing the
legacy desktop self-test path) exited 0 with 63 JWT/account/CSI checks, 17 boundary
cases, 2 normal-pipeline spoofing checks and 79 authenticator/API checks passing
(161 total). The expected `API failure: IOException` log still comes from the
simulated database read failure and its 503 assertion still passed.
The expected `API failure: IOException` log comes from the simulated database
read failure; its 503 assertion passed. An earlier run reached this check but
failed because the Windows Event Log provider could not write; test-host logging
was corrected before the successful run. No failure was replaced with a pass.

No package dependency, schema, public API contract, login rule, role policy or
deployment configuration changed. The only production-source addition is an
optional test service-composition callback; existing callers are unchanged.
SQL persistence, live services, hardware and a real manual user session remain
unverified. SMS/TOTP and lifecycle design gates in `project_goal.md` remain open.

# Hospital API deployment

[Cấu hình và thử hồ sơ bảo mật với ABAC, CP-ABE, Azure FHIR và Orthanc](../docs/CLINICAL-ABAC-CPABE.md).

Current integration notes: see `Database/005-account-csi.sql` for CSI schema and
session versioning, and [local Observation audit guide](../docs/OBSERVATION-AUDIT-LOCAL.md)
for Observation audit and `HospitalEvidence` verification.
The integration is locally tested with synthetic storage; SQL and deployment
validation remain separate. The historical deployment instructions below are not
sufficient for this branch without those additions.

> **Authenticator update:** current source uses authenticator app codes and recovery codes. Follow [the current authentication contract and VM deployment guide](../docs/AUTHENTICATOR.md). The email OTP implementation and SMTP runbook below describe the previous release and are retained for migration/rollback reference; email send/resend endpoints now return 410. Deploy the matching updated Windows client.

## Overview

The Windows Forms client sends HTTPS requests to [api.uitenglishclub.link](https://api.uitenglishclub.link). A named Cloudflare Tunnel forwards traffic to the ASP.NET Core API at `http://127.0.0.1:18081` on Ubuntu. The API uses SQL Server at `127.0.0.1:1433` and sends OTP mail through SMTP. The Windows client needs only the public HTTPS URL and an authorized account.

This is the deployment arrangement documented for the project; it is not a live availability check. [HospitalApi.csproj](./HospitalApi.csproj) builds a `net10.0` ASP.NET Core application with Microsoft.Data.SqlClient and MailKit. It compiles shared repository, model, password hashing, authentication, administration, and validation source files from `HospitalUsers`; those types are not separate implementations owned by this directory.

## Interface

| Source / public boundary | Contract |
| --- | --- |
| [Program.cs](./Program.cs): `Program.Main`, `ApiHost.Build` | Starts the HTTP application and registers the [endpoint reference](#endpoint-reference). `Build` accepts optional `IUserRepository`, `TimeProvider`, and `IOtpEmailSender` substitutions. `--check-otp-config` builds the host without serving HTTP, checks SMTP settings and password-reset procedure access, prints booleans, and returns exit code 0 only when both checks pass. |
| [OtpAuthService.cs](./OtpAuthService.cs): `BeginRegistration`, `BeginLogin`, `BeginRecovery`, `Send`, `Resend`, `Verify`, `Reset` | Coordinates validation and the delivery-ticket → OTP challenge → registration/session/recovery-grant workflow. Each operation returns an `ApiResult` and HTTP status. |
| [OtpStore.cs](./OtpStore.cs): `OtpPayload`, `OtpIssue`, `OtpStore` | Holds OTP challenges, send histories, delivery tickets, and recovery grants. Exposes `Issue`, `Peek`, `Consume`, `CreateDeliveryTicket`, `DeliveryTicket`, `CreateRecoveryGrant`, `RecoveryGrant`, `Cancel`, `InvalidateUser`, and `CredentialVersion`. |
| [SessionStore.cs](./SessionStore.cs): `SessionStore`, `Session` | `Create`, `Find`, `Revoke`, and `RevokeUser` manage bearer sessions with staff ID, credential version, and expiry. |
| [OtpMail.cs](./OtpMail.cs): `IOtpEmailSender`, `SmtpOtpEmailSender`, `OtpMailQueue` | `IsConfigured`/`SendAsync` define the mail boundary. `Enqueue` submits real recipients to the background worker; a null recipient is a recovery decoy that does not send email. |
| [Deployment helpers](./deployment/README.md) | Ubuntu environment loading, Gmail configuration, API user service, and the historical Quick Tunnel unit. |

Request/response records and database/service contracts come from the compile-linked `HospitalUsers` files listed in `HospitalApi.csproj`. Runtime database access uses `HOSPITAL_DB_CONNECTION`; SMTP uses `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD`, and `SMTP_FROM` (`ApiHost.Build`, `SmtpOtpEmailSender`).

## Invariants

- `ApiHost.Build` sets the request-body limit to 16,384 bytes, processes one forwarded proxy hop with the framework's loopback trust defaults, and applies per-IP fixed-window rate limits: 120 requests/minute globally and 12/minute on the seven explicitly marked registration/login/recovery/OTP/reset endpoints. Rejection returns 429; logout uses only the global limiter.
- `ApiHost.Build` sets `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`. `/health` reports process liveness without querying SQL or SMTP. The `/api` protected group reloads the account and verifies the session credential version; its `/admin` subgroup additionally requires `IsAdmin`.
- `OtpStore.Issue` creates six-digit codes valid for five minutes, with at least 60 seconds between sends and at most five sends/hour per purpose and recipient key. `OtpAuthService.Send` uses the supplied email as the key; `Resend` uses the real recipient email or the previous challenge ID for a recovery decoy. It caps live challenges at 10,000 and send-history keys at 20,000. `Consume` requires the matching purpose and permits at most five failed attempts; successful consumption removes the challenge.
- `OtpStore.CreateDeliveryTicket` and `CreateRecoveryGrant` each cap their store at 10,000 and expire tokens after five minutes. Tickets/grants and sessions use SHA-256 token digests; challenge codes use a per-process HMAC key (`OtpStore.Digest`, `SessionStore.Digest`). All these stores are in memory and guarded by locks.
- `SessionStore.Create` caps sessions at 10,000 with an eight-hour expiry. `OtpStore.CredentialVersion` binds sessions and login/recovery challenges to the account salt, password hash, and lowercased email. A process restart discards these sessions and outstanding OTP state.
- `OtpAuthService.BeginRegistration` validates and hashes the password before storing a pending payload, clearing its plaintext password/confirmation fields. `Verify` inserts the account only after valid registration OTP. `BeginRecovery`/`Send` create non-delivering decoys for unknown or mismatched recovery accounts so the challenge response does not confirm account existence.
- `OtpAuthService.Reset` validates the new password and confirmation, rejects reuse of the current password, consumes the recovery grant, conditionally updates the stored password, and then revokes that user's sessions and OTP state.
- `OtpMailQueue` has a 1,000-item bounded channel and uses nonblocking `TryWrite`. Queue rejection cancels the new challenge and returns 503. The worker skips invalidated/expired challenges and cancels a challenge if delivery fails. An accepted challenge response does not establish email delivery.
- `SmtpOtpEmailSender.IsConfigured` checks only username, password, and sender presence. `SendAsync` defaults to `smtp.gmail.com:587`, uses implicit TLS on port 465 and STARTTLS otherwise, and sets a 15-second SMTP timeout.

## Side Effects

- `OtpAuthService` calls the shared repository to read accounts, create verified registrations, update last-login timestamps, and reset password hashes. `ApiHost.Build` invokes the shared `AdminService` for pending-account reads and approval/rejection changes.
- `OtpStore` and `SessionStore` allocate cryptographic randomness and mutate process-local state; `OtpMailQueue.ExecuteAsync` asynchronously sends mail through `IOtpEmailSender`. SMTP failures cancel the corresponding challenge and log only the exception type.
- `Program.Main` starts the HTTP server via `RunAsync`. Middleware registered by `ApiHost.Build` emits response headers and maps unexpected exceptions to a generic 503 response with exception-type-only logging. `Program.Main --check-otp-config` contacts SQL through `UserRepository.CanResetPasswordAsync`; it does not test SMTP delivery.

## Use the existing deployment

On Windows, install the .NET 10 SDK and run these commands from the repository root in PowerShell. If using Visual Studio, install its .NET desktop development workload.

```powershell
curl.exe --fail --show-error https://api.uitenglishclub.link/health
.\Launcher\Start-InternetApp.ps1 -ApiUrl 'https://api.uitenglishclub.link'
```

The launcher builds and runs `HospitalUsers`. It selects the HTTPS base URL in this order: `-ApiUrl`, `HOSPITAL_API_URL`, the ignored `api-url.local.txt`, then `https://api.uitenglishclub.link`. If a stale override points to a different hostname, update or remove it. For the packaged Windows client, follow [Client quickstart](../docs/CLIENT-QUICKSTART.txt).

<!-- v0.9.0 - Dang nhap bang ma TOTP tu ung dung authenticator; endpoint email OTP cu tra 410 -->
Sign in with an authorized account and a TOTP code from an authenticator app (the old email OTP endpoints now return 410). New registrations stay pending until an administrator approves them. An administrator can use **Quản trị yêu cầu** to review, approve, or reject a pending account. The browser root page shows API status. Open the desktop app for registration, sign-in, and administration.

## Deploy or update the API on Ubuntu

For opt-in scoped appointments, the complete 22-role hospital authority hierarchy, and dev/staging role test accounts, see [SCOPED-APPOINTMENTS.md](../docs/SCOPED-APPOINTMENTS.md), [AUTHORITY-HIERARCHY.md](../docs/AUTHORITY-HIERARCHY.md), and [ROLE-ACCOUNTS.md](../docs/ROLE-ACCOUNTS.md).

These steps assume an x64 Ubuntu host with Python 3, systemd, Docker, and the named tunnel connector on the same host as the API. Build from the organization repository's `main` branch using a .NET 10 SDK. For private administration, connect over the team's authorized SSH or Tailscale route.

### 1. Prepare SQL Server

For the existing host, start the `hospital-sql` container if needed. Confirm that the published host port is `127.0.0.1:1433`, the database is `QuanLyNguoiDung`, and the application login and database user are both `hospital_app`. Save and verify a database backup before applying missing migrations.

```bash
sudo docker ps -a --filter name=hospital-sql
sudo docker port hospital-sql 1433/tcp
```

For a new host, [create a SQL Server Developer container](https://learn.microsoft.com/en-us/sql/linux/quickstart-install-connect-docker) named `hospital-sql`. Use a persistent volume at `/var/opt/mssql` and bind `127.0.0.1:1433:1433`. Restore a verified backup or follow [Initialize an empty test database](#initialize-an-empty-test-database). Start the Docker service and configure the container to start at boot if the deployment should survive a host restart.

Run missing migrations in order from the repository root on Ubuntu. These commands use the existing container's administrator environment and stop on SQL errors.

```bash
sql_admin() {
  sudo docker exec -i hospital-sql bash -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b'
}
sql_admin < database/002-profile.sql && sql_admin < database/003-password-reset.sql
```

The wrapper scripts in `database/` expect the host's separate backup script. The commands above run the checked-in SQL directly after the backup step.

As the Ubuntu user running the API, save the following entries in `~/.config/hospital-sql/app.env`. Use `install -d -m 700 ~/.config/hospital-sql`, create the file in a private editor, and set mode `600`. Use the existing application password, or the one you created for a fresh test database.

```dotenv
DB_DATABASE=QuanLyNguoiDung
DB_USER=hospital_app
DB_PASSWORD=<application SQL password>
```

### 2. Publish and install the API

From the repository root on the build machine, publish a self-contained Linux x64 release.

```powershell
dotnet publish .\API\HospitalApi.csproj -c Release -r linux-x64 --self-contained true -o .\test-output\api-linux
```

Transfer the entire publish directory to Ubuntu over SSH as a new directory under `~/hospital-api/releases/`, for example `~/hospital-api/releases/build-001`. Have a checkout of the same source revision on Ubuntu for the launcher, unit and migration files. From that checkout, run the following as the API account. Substitute the directory you uploaded.

```bash
release="$HOME/hospital-api/releases/build-001"
test -f "$release/HospitalApi" && chmod 755 "$release/HospitalApi"
install -m 700 Server/start-api.py "$HOME/hospital-api/start-api.py"
install -d -m 700 "$HOME/.config/systemd/user"
sed "s|/home/khim|$HOME|g" Server/hospital-api.service \
  > "$HOME/.config/systemd/user/hospital-api.service"
```

The launcher runs `~/hospital-api/current/HospitalApi`. On a new host, create `current` as a symlink with `ln -s "$release" "$HOME/hospital-api/current"`. For an existing symlink, record its old target with `readlink "$HOME/hospital-api/current"` and switch it with `ln -sfnT "$release" "$HOME/hospital-api/current"`. If `current` is an existing directory, preserve it under a separate backup name while the API is stopped before creating the symlink. Keep the previous release for rollback and check its compatibility with any applied schema changes.

### 3. Configure SMTP and start the API

Run the Gmail helper locally on Ubuntu with a Gmail account that supports app passwords. The helper prompts for the app password and sends a test message to the sender before saving the configuration.

```bash
python3 Server/configure-smtp.py --sender 'your-sender@gmail.com'
python3 "$HOME/hospital-api/start-api.py" --check-otp-config
sudo loginctl enable-linger "$(id -un)"
systemctl --user daemon-reload
systemctl --user enable --now hospital-api.service
systemctl --user restart hospital-api.service
curl --fail --show-error http://127.0.0.1:18081/health
```

The config check should report `SMTP configured: True` and `password-reset procedure accessible: True`. It checks settings and database permissions. Verify actual delivery with the test message and the desktop workflow. For another SMTP provider, create `~/.config/hospital-api/smtp.env` with mode `600` and set `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD`, `SMTP_FROM`, and `HOSPITAL_EMAIL_DOMAINS`. The app uses implicit TLS on port 465 and STARTTLS on other ports. The allowed domains refer to user email addresses and are independent of the public API hostname.

### 4. Route the named Cloudflare Tunnel

For the existing tunnel, check its connector is healthy and its published application route is `api.uitenglishclub.link` → `http://127.0.0.1:18081`. Use the existing connector service. Keep the published route on the hostname root so that both `/health` and `/api/*` reach the API.

For a new remotely managed tunnel, add your domain to Cloudflare, then go to **Networking → Tunnels**. Create a tunnel, install `cloudflared` on the Ubuntu host, and run the Linux service installation command provided by the dashboard. Add a **Published application** route for your hostname with service type **HTTP** and origin `127.0.0.1:18081`. Confirm that Cloudflare created the corresponding DNS record. Use your new public HTTPS URL in the Windows launcher and package command. [Cloudflare Tunnel setup](https://developers.cloudflare.com/tunnel/get-started/).

The dashboard's service installation typically creates `cloudflared.service`. For that installation, check it with `sudo systemctl status cloudflared` and `sudo journalctl -u cloudflared -n 50 --no-pager`. If the named connector uses another unit, use its actual name and systemd scope. Keep its tunnel token on the server. The checked-in `Tunnel/hospital-bootstrap-tunnel.service` starts the historical Quick Tunnel. See [bootstrap history](../Tunnel/server-bootstrap/README.md).

The desktop client uses the hospital API's bearer token after OTP. A Cloudflare Access browser sign-in or interstitial on the API routes prevents the unmodified desktop client from reaching the API.

### 5. Verify from Windows or a separate network

```powershell
$api = 'https://api.uitenglishclub.link'
curl.exe --fail --show-error "$api/health"
curl.exe -sS -o NUL -w '%{http_code}' "$api/api/me"
.\Launcher\Start-InternetApp.ps1 -ApiUrl $api
```

Expect HTTP 200 and JSON with `"status":"ok"` from `/health`, and HTTP 401 from `/api/me` without a token. Open the public root in a browser to confirm it displays the API status page. Using approved test accounts and a mailbox you control, verify registration OTP, sign-in OTP, profile retrieval, admin approval, and password recovery. An authorized administrator can promote an existing test account from Ubuntu with `sudo bash Database/promote-admin.sh BV-1024` after replacing the example ID with the exact registered staff ID.

| Symptom | Check |
| --- | --- |
| Local health request fails | Run `systemctl --user status hospital-api.service` and `journalctl --user -u hospital-api.service -n 50 --no-pager`. Check the `current` release, executable permissions and private configuration. |
| Local health works, but the public URL fails | Check the Cloudflare DNS record, connector status and the published HTTP origin port. A Cloudflare 1033 points to the connector. A tunnel 502 with an origin error points to origin reachability. See [Cloudflare Tunnel troubleshooting](https://developers.cloudflare.com/tunnel/troubleshooting/). |
| Health works, but sign-in or OTP fails | Check SQL, the two migrations, the launcher config check, allowed email domains, SMTP delivery and the spam folder. Check that the Windows launcher is using the named hostname. |
| Existing client session stops working after deployment | Sign in again. Restarting the API clears in-memory sessions and OTP challenges. |

### Initialize an empty test database

Use this only for a fresh coursework/test instance with an empty container. As a SQL administrator, create the base schema and a dedicated login. Save the block to a private temporary SQL file outside Git. Replace the example password with a generated password (double any single quote within it). Apply the file with `sql_admin < /path/to/private-file.sql` using the function above, remove the temporary file, and run both migrations.

```sql
CREATE LOGIN hospital_app WITH PASSWORD = N'<replace with a strong, unique password>';
GO
CREATE DATABASE QuanLyNguoiDung;
GO
USE QuanLyNguoiDung;
CREATE USER hospital_app FOR LOGIN hospital_app;
CREATE TABLE dbo.Users (
    UserId INT IDENTITY PRIMARY KEY,
    TenDangNhap NVARCHAR(20) NOT NULL UNIQUE,
    MatKhauBam NVARCHAR(64) NOT NULL,
    Salt NVARCHAR(32) NOT NULL,
    HoTen NVARCHAR(50) NOT NULL,
    Email NVARCHAR(100),
    NgayTao DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
    LanDangNhapCuoi DATETIME2
);
GRANT SELECT, INSERT ON dbo.Users TO hospital_app;
GRANT UPDATE ON dbo.Users (LanDangNhapCuoi) TO hospital_app;
GO
```

## Endpoint reference

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/`, `/health` | Public status page and process liveness |
| POST | `/api/auth/register`, `/api/auth/login`, `/api/auth/forgot-password` | Begin registration, sign-in or password recovery |
| POST | `/api/auth/otp/send`, `/api/auth/otp/verify`, `/api/auth/otp/resend` | Send, verify or resend an OTP challenge |
| POST | `/api/auth/reset-password` | Finish password recovery |
| POST | `/api/auth/logout` | Revoke the bearer session |
| GET | `/api/me` | Get the signed-in user's profile (plus `transitionStatus` & `pendingReasons` when `ScopedAuthority:Enabled=true`) |
| GET | `/api/admin/pending` | List pending registrations (legacy mode; returns `403` or `426` in scoped mode) |
| POST | `/api/admin/users/{id:int}/decision` | Approve or reject a registration (legacy mode; returns `403` or `426` in scoped mode) |
| GET/POST | `/api/admin/authority/appointments`, `/owner/*` | Scoped 22-role appointment lifecycle, Owner bootstrap, verified transfer & 2-person recovery |
| POST | `/api/clinical/patients/{patientId}/care-assignments/*`, `/handovers/*`, `/bed-transfer`, `/care-teams/*` | Per-permission care assignments (`ReadImaging`, `Write`, `Read`, `Update`, `ReadHistory`), handovers & team batches |
| POST | `/api/clinical/rooms/{room}/shift-assignments/*`, `/handovers/*` | Room-scoped nursing shift assignments, routine `ChargeNurse` cover & CSI window enforcement |
| POST/GET | `/api/clinical/emergency-access/*`, `/api/admin/oversight/emergency-alerts/*` | Fail-closed <=30-minute read-only emergency access, 24h independent review & escalation |
| POST/GET | `/api/admin/oversight/cases/*`, `/api/admin/reports/*` | Case-scoped investigations (`PrivacyAlternate` conflict fallback) & small-cell suppressed aggregate reports/exports |
| POST/GET | `/api/admin/maintenance/*`, `/api/admin/devices/*` | Separated Host/DB named maintenance, `PrivacyOfficer` data-exposure approval & ESP32 lifecycle/destination-confirmed room remaps |
| POST/GET | `/api/admin/transition/*` | Account/MFA transition assessment, `PendingVerification` queue, single-room ESP32 carry-forward & 2-source rollback audit/remediation |

Protected calls use `Authorization: Bearer <accessToken>`, and scoped administrative actions also require a single `X-Authority-Appointment` header. See [AUTHORITY-HIERARCHY.md](../docs/AUTHORITY-HIERARCHY.md) and [ROLE-ACCOUNTS.md](../docs/ROLE-ACCOUNTS.md) for all 22 roles, 30 powers, dev/staging test credentials, and `database/seed-role-accounts.sql`. Sessions expire after eight hours and are stored in memory (`SessionStore.Create`). The request limits and loopback proxy boundary are specified in [Invariants](#invariants).

## Verification

Run isolated API/OTP, hierarchy, LocalDB SQL, and role-seed checks without contacting live staging/production servers:

```powershell
dotnet run --project .\SmokeTest\HospitalApi.SmokeTests.csproj -c Release
dotnet run --project .\SmokeTest\HospitalApi.SmokeTests.csproj -c Release -- --all-hierarchy
dotnet run --project .\SmokeTest\HospitalApi.SmokeTests.csproj -c Release -- --audit-only
dotnet run --project .\SmokeTest\HospitalApi.SmokeTests.csproj -c Release -- --rate-limit-sql Database
dotnet run --project .\SmokeTest\HospitalApi.SmokeTests.csproj -c Release -- --dicom-release-sql Database
dotnet run --project .\SmokeTest\HospitalApi.SmokeTests.csproj -c Release -- --verify-role-seed .
```

[Historical SQL and UI test evidence](../reports/evidence/2026-10-13/README.md).

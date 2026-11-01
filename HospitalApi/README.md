# Hospital API and Internet desktop mode

The existing hospital application now supports:

```text
WinForms -> HTTPS Cloudflare Tunnel -> ASP.NET Core API -> local SQL Server
```

The API reuses validation, password hashing, database queries, and approval audit
transactions from the desktop project. It runs on Ubuntu and does not reference
Windows Forms. The live database remains SQL Server, not PostgreSQL.

## Use the application

On this laptop, run the existing `Start-App.ps1`: it detects `api-url.local.txt`
and delegates to `Start-InternetApp.ps1`. No SQL password is retrieved over SSH
in Internet mode. Alternatively, run in PowerShell:

```powershell
Set-Location -LiteralPath 'D:\Doc\[Network Programming]\BaiTap2.2'
.\Start-InternetApp.ps1 -ApiUrl 'https://lodging-celebration-rough-for.trycloudflare.com'
```

Use your existing employee ID/email and password. Registration creates a pending
account. A pending employee can sign in and view their own profile. An existing
admin can open **Quản trị yêu cầu**, select a pending account, select its requested
role, and approve or reject it. Profiles display approval changes on the next login.
The application does not implement patient records or CSI streams.

WinForms chooses API mode when `HOSPITAL_API_URL` is set; otherwise it retains
the original database mode for the assignment. `Start-App.ps1 -UseLegacyDatabase`
explicitly selects that older mode; its original LAN address may need updating
because the home PC's LAN address changed. Use API mode for Internet access.

The public root page is a browser-friendly API status page, not a browser version
of WinForms. Its primary action shows an in-page online notification; a discreet
technical health link remains available for diagnostics. It intentionally shows
only service availability and a prototype disclaimer.
WinForms must still run on Windows. Anyone using the public HTTPS API does not
need Tailscale; Tailscale remains useful for private server administration.

## Public status check

Open the [friendly API status page](https://api.uitenglishclub.link/) to see the
service name, online state, and an in-page `API is online` notification. For a
technical connectivity check, use the separate
[minimal health endpoint](https://api.uitenglishclub.link/health). `/health`
reports process liveness only; it does not test database readiness and is not a
clinical-system or patient-care status indicator.

## Endpoints

| Method | Path | Access | Purpose |
|---|---|---|---|
| GET | `/` | Public | Browser-friendly service status page with a link to `/health` |
| GET | `/health` | Public | Process liveness (does not test database readiness) |
| POST | `/api/auth/register` | Public, rate limited | Validate and create a pending employee |
| POST | `/api/auth/login` | Public, rate limited | Authenticate and issue an 8-hour bearer session |
| POST | `/api/auth/logout` | Public, idempotent | Revoke the supplied bearer session |
| GET | `/api/me` | Logged in | Current user's database profile |
| GET | `/api/admin/pending` | Admin | Pending registrations |
| POST | `/api/admin/users/{id}/decision` | Admin | Approve requested role or reject |

Use `Authorization: Bearer <accessToken>` for authenticated calls. Public profile
DTOs contain neither salt nor password hash fields. Admin identity is never taken
from client JSON. Each protected request reloads the user from SQL Server, so
removing an admin flag also removes that session's admin access immediately.

Sessions are random 256-bit tokens, stored on the server as SHA-256 digests with
8-hour expiry. WinForms keeps its token in memory. Logout invalidates the token;
restarting the API invalidates all sessions. There are at most 10,000 active
sessions per process. This single-process design is suitable for the project demo;
multiple API instances would require a shared session store.

The API limits request bodies to 16 KiB, authentication requests to 12 per minute
per IP, and all requests to 120 per minute per IP. It trusts forwarded headers
only from the loopback tunnel proxy. TLS ends at Cloudflare; the API listener is
loopback-only. Database credentials stay in Ubuntu's existing private
`~/.config/hospital-sql/app.env` and are loaded into the server process by
`deployment/start-api.py`. No credentials are included in the desktop API config.

## Ubuntu deployment

- Tailscale address: `100.125.141.13`.
- API: `/home/khim/hospital-api/current/HospitalApi`.
- Launcher: `/home/khim/hospital-api/start-api.py`.
- API origin: `http://127.0.0.1:18081`.
- SQL Server: `127.0.0.1:1433` (not publicly exposed).
- Cloudflare binary: `/home/khim/hospital-public-bootstrap/cloudflared`.
- systemd user services: `hospital-api.service`, `hospital-bootstrap-tunnel.service`.
- Linger was verified as `yes`, allowing user services to start at boot and run after logout.

On Ubuntu:

```bash
systemctl --user status hospital-api.service hospital-bootstrap-tunnel.service
journalctl --user -u hospital-api.service --no-pager -n 50
curl http://127.0.0.1:18081/health
```

To stop public access:

```bash
systemctl --user stop hospital-bootstrap-tunnel.service
```

To restart the API (users must log in again):

```bash
systemctl --user restart hospital-api.service
```

Keep the PC powered on, awake, and connected. Its database container must also
be running. User-service definitions are supplied in `deployment/` for this
specific `khim` home directory. The build is self-contained Linux x64, so a
separate .NET installation is not required on Ubuntu.

## Temporary address

Current public address:
https://lodging-celebration-rough-for.trycloudflare.com

Quick Tunnel addresses change when cloudflared restarts and have no uptime
guarantee. This is a public demonstration deployment. A stable deployment needs
a domain and a named Cloudflare Tunnel. Find the new URL after a tunnel restart:

```bash
journalctl --user -u hospital-bootstrap-tunnel.service --no-pager -n 100 | grep trycloudflare.com
```

Update `api-url.local.txt` on Windows or pass the new URL to
`Start-InternetApp.ps1 -ApiUrl`. That local URL file is ignored by Git.

## Verification on 2026-10-12

- Desktop build: no errors or warnings.
- API HTTP integration suite: 26 checks with a memory database, including
  authorization, forged admin requests, revoked sessions/admin flags, expiry,
  null JSON input, safe database failures, and rate limiting.
- Existing desktop checks plus API failure and public HTTPS login handling:
  29 checks. Screenshots/log are in `test-output/internet-api`.
- Live SQL Server: registration, duplicate rejection, login, own profile,
  non-admin denial, forged admin denial, and logout were verified on Ubuntu.
- External HTTPS: health succeeds; profile/admin without a token return 401;
  unknown-account login returns 401. The actual WinForms handler was exercised
  against the public HTTPS endpoint with an invalid account.
- One real test account remains pending: `BV-TC1343B`, named **Kiểm Tra Kết Nối**.
  Its randomly generated test password was discarded; it is not an admin.
- Real admin approval through the production database still needs a manual
  check with your existing admin login. No employee credentials were requested
  or copied into testing scripts.

Run API tests:

```powershell
dotnet run --project '.\HospitalApi.SmokeTests\HospitalApi.SmokeTests.csproj'
```

Publish for Ubuntu:

```powershell
dotnet publish '.\HospitalApi\HospitalApi.csproj' -c Release -r linux-x64 --self-contained true -o '.\test-output\api-linux'
```

Sources: [ASP.NET Core trusted proxies](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0),
[Cloudflare Quick Tunnels](https://developers.cloudflare.com/tunnel/get-started/quick-tunnels/).

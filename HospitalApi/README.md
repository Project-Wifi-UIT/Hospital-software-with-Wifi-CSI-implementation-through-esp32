# Hospital API deployment

The Windows Forms client sends HTTPS requests to [api.uitenglishclub.link](https://api.uitenglishclub.link). A named Cloudflare Tunnel forwards traffic to the ASP.NET Core API at `http://127.0.0.1:18081` on Ubuntu. The API uses SQL Server at `127.0.0.1:1433` and sends OTP mail through SMTP. The Windows client needs only the public HTTPS URL and an authorized account.

## Use the existing deployment

On Windows, install the .NET 10 SDK and run these commands from the repository root in PowerShell. If using Visual Studio, install its .NET desktop development workload.

```powershell
curl.exe --fail --show-error https://api.uitenglishclub.link/health
.\Start-InternetApp.ps1 -ApiUrl 'https://api.uitenglishclub.link'
```

The launcher builds and runs `HospitalUsers`. It selects the HTTPS base URL in this order: `-ApiUrl`, `HOSPITAL_API_URL`, the ignored `api-url.local.txt`, then `https://api.uitenglishclub.link`. If a stale override points to a different hostname, update or remove it. `.\Start-App.ps1` delegates to this launcher unless you select `-UseLegacyDatabase`. For the packaged Windows client, follow [Client quickstart](../docs/CLIENT-QUICKSTART.txt).

Sign in with an authorized account, request the email OTP, then verify it to open the profile. New registrations are pending after email verification. An administrator can use **Quản trị yêu cầu** to review, approve, or reject a pending account. The browser root page shows API status. Open the desktop app for registration, sign-in, and administration.

## Deploy or update the API on Ubuntu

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
dotnet publish .\HospitalApi\HospitalApi.csproj -c Release -r linux-x64 --self-contained true -o .\test-output\api-linux
```

Transfer the entire publish directory to Ubuntu over SSH as a new directory under `~/hospital-api/releases/`, for example `~/hospital-api/releases/build-001`. Have a checkout of the same source revision on Ubuntu for the launcher, unit and migration files. From that checkout, run the following as the API account. Substitute the directory you uploaded.

```bash
release="$HOME/hospital-api/releases/build-001"
test -f "$release/HospitalApi" && chmod 755 "$release/HospitalApi"
install -m 700 HospitalApi/deployment/start-api.py "$HOME/hospital-api/start-api.py"
install -d -m 700 "$HOME/.config/systemd/user"
sed "s|/home/khim|$HOME|g" HospitalApi/deployment/hospital-api.service \
  > "$HOME/.config/systemd/user/hospital-api.service"
```

The launcher runs `~/hospital-api/current/HospitalApi`. On a new host, create `current` as a symlink with `ln -s "$release" "$HOME/hospital-api/current"`. For an existing symlink, record its old target with `readlink "$HOME/hospital-api/current"` and switch it with `ln -sfnT "$release" "$HOME/hospital-api/current"`. If `current` is an existing directory, preserve it under a separate backup name while the API is stopped before creating the symlink. Keep the previous release for rollback and check its compatibility with any applied schema changes.

### 3. Configure SMTP and start the API

Run the Gmail helper locally on Ubuntu with a Gmail account that supports app passwords. The helper prompts for the app password and sends a test message to the sender before saving the configuration.

```bash
python3 HospitalApi/deployment/configure-smtp.py --sender 'your-sender@gmail.com'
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

The dashboard's service installation typically creates `cloudflared.service`. For that installation, check it with `sudo systemctl status cloudflared` and `sudo journalctl -u cloudflared -n 50 --no-pager`. If the named connector uses another unit, use its actual name and systemd scope. Keep its tunnel token on the server. The checked-in `deployment/hospital-bootstrap-tunnel.service` starts the historical Quick Tunnel. See [bootstrap history](../server-bootstrap/README.md).

The desktop client uses the hospital API's bearer token after OTP. A Cloudflare Access browser sign-in or interstitial on the API routes prevents the unmodified desktop client from reaching the API.

### 5. Verify from Windows or a separate network

```powershell
$api = 'https://api.uitenglishclub.link'
curl.exe --fail --show-error "$api/health"
curl.exe -sS -o NUL -w '%{http_code}' "$api/api/me"
.\Start-InternetApp.ps1 -ApiUrl $api
```

Expect HTTP 200 and JSON with `"status":"ok"` from `/health`, and HTTP 401 from `/api/me` without a token. Open the public root in a browser to confirm it displays the API status page. Using approved test accounts and a mailbox you control, verify registration OTP, sign-in OTP, profile retrieval, admin approval, and password recovery. An authorized administrator can promote an existing test account from Ubuntu with `sudo bash database/promote-admin.sh BV-1024` after replacing the example ID with the exact registered staff ID.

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
| GET | `/api/me` | Get the signed-in user's profile |
| GET | `/api/admin/pending` | List pending registrations for an administrator |
| POST | `/api/admin/users/{id}/decision` | Approve or reject a registration as an administrator |

Protected calls use `Authorization: Bearer <accessToken>`. The server rechecks the account and admin access on protected requests. Sessions expire after eight hours and are stored in memory. The API trusts forwarded headers from its loopback connector and limits authentication requests to 12 per minute per client IP and all requests to 120 per minute per IP.

Run isolated API/OTP checks without contacting the deployed SQL Server or SMTP service:

```powershell
dotnet run --project .\HospitalApi.SmokeTests\HospitalApi.SmokeTests.csproj -c Release
```

[Historical SQL and UI test evidence](../reports/evidence/2026-10-13/README.md).

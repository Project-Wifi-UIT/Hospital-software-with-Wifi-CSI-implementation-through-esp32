# API deployment helpers

## Overview

These Python scripts and systemd user-unit templates configure and launch the Ubuntu API. Follow the [API deployment runbook](../../src/API/README.md) for installation, database migrations, named Cloudflare Tunnel routing, and rollback. The tunnel unit in this directory is the historical temporary Quick Tunnel, not the named connector used by that runbook.

## Interface

| File / entry point | Contract |
| --- | --- |
| [start-api.py](./start-api.py): `quoted`, module entry point | Reads `~/.config/hospital-sql/app.env`, requires `DB_PASSWORD`, and defaults `DB_DATABASE` to `QuanLyNguoiDung` and `DB_USER` to `hospital_app`. Builds `HOSPITAL_DB_CONNECTION` for SQL Server at `127.0.0.1:1433`. |
| [start-api.py](./start-api.py): `allowed`, `HOSPITAL_API_RELEASE` | Optionally imports `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_FROM`, `SMTP_PASSWORD`, and `HOSPITAL_EMAIL_DOMAINS` from `~/.config/hospital-api/smtp.env`. Runs `~/hospital-api/current/HospitalApi`, or `~/hospital-api/releases/<HOSPITAL_API_RELEASE>/HospitalApi` when the selector is set, forwarding all CLI arguments. |
| [configure-smtp.py](./configure-smtp.py): `--sender` | Prompts privately for a Gmail app password, authenticates with Gmail over STARTTLS, sends a message to the sender, then saves SMTP configuration. Requires a sender ending in `@gmail.com` without CR/LF and a 16-character ASCII alphanumeric password after spaces are removed. |
| [hospital-api.service](./hospital-api.service): `ExecStart` | Runs the Python API launcher as a user service. Replace its `/home/khim` installation path for another account as described in the runbook. |
| [../tunnel/hospital-bootstrap-tunnel.service](../tunnel/hospital-bootstrap-tunnel.service): `ExecStart` | Runs `cloudflared tunnel --no-autoupdate --url http://127.0.0.1:18081` from a fixed installation path. This template exposes a temporary public address. |

## Invariants

- `start-api.py:config` and `start-api.py:allowed` parse simple `KEY=value` lines; they do not trim whitespace or interpret shell quotes. The SQL parser skips empty/comment lines. Only the listed SMTP keys are imported.
- `start-api.py:quoted` doubles embedded double quotes in quoted SQL connection values. The connection enables encryption with `TrustServerCertificate=True`, a five-second connection timeout, and no connection retries.
- `start-api.py:ASPNETCORE_URLS` fixes the origin at `http://127.0.0.1:18081`; startup also selects `Production`, default `Warning` logging, and `DOTNET_EnableDiagnostics=0`.
- `start-api.py:smtp_file` rejects any group/other permission bits on an existing `smtp.env`. It does not enforce permissions on the SQL file. A missing SMTP file is permitted; inherited SMTP environment values are retained unless overwritten by that file.
- `start-api.py:HOSPITAL_API_RELEASE` is an unvalidated path selector and must come from trusted deployment configuration.
- `configure-smtp.py:smtp.send_message` must succeed before configuration is saved. `os.fchmod` sets the saved file to mode `0600`; `folder.mkdir` requests `0700` only when creating the directory. The saved email-domain allowlist is `hospitalX.vn,gmail.com`.
- Both units use `Restart=on-failure`, `RestartSec=10`, and `NoNewPrivileges=true`; the API unit additionally sets `UMask=0077`. The tunnel's `After`/`Wants` directives express startup ordering and dependency, not an API health check.

## Side Effects

- `configure-smtp.py:smtp.send_message` makes a live SMTP connection and sends a real verification email. `stream.write` overwrites the private SMTP file, including its app password and domain allowlist.
- `start-api.py:os.environ` places SQL/SMTP configuration in the process environment; `os.chdir` changes the working directory and `os.execv` replaces the launcher with the selected API binary.
- Activating `hospital-api.service:ExecStart` starts the API. Activating `hospital-bootstrap-tunnel.service:ExecStart` opens the temporary public tunnel. Neither script installs or enables these units by itself.

## Verification

There is no separate automated test target for these helpers. The [API runbook](../../src/API/README.md) documents live checks. In particular, forwarding `--check-otp-config` through `start-api.py` queries SQL permissions and checks SMTP settings; it does not send mail. Running `configure-smtp.py --sender <gmail-address>` performs real authentication and delivery and writes configuration. These deployment operations were not executed during documentation verification.

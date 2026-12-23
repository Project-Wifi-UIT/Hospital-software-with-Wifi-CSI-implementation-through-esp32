# Authenticator app authentication

The API uses TOTP and issues encrypted JWT sessions (compact JWE, AES-256-GCM).
Apply [migration 005](../database/005-account-csi.sql) and configure a private
`HOSPITAL_JWT_KEY` before starting the API. Sessions end on logout or restart.
The API rechecks current account and MFA state on each protected request.

Staff sign-in uses password plus RFC 6238 TOTP or a saved recovery code. Only the optional email password recovery paths require SMTP. Pair Google Authenticator, Microsoft Authenticator, or another compatible app using the locally generated QR code or manual key. Codes use SHA-1, six digits, and 30-second steps, accepting two adjacent time steps (±60 seconds) for clock drift. Accepted steps cannot be reused, including across API restarts. Keep the VM clock synchronized.

## User flow

Existing accounts need an administrator-issued, 15-minute single-use setup token. On `ubuntu-server`, an administrator verifies staff identity and runs:

```bash
sudo python3 ~/hospital-api/issue-authenticator.py BV-1024
```

Enter your normal password in the updated Windows client, enter the setup token, scan the QR code, and confirm a six-digit code. Save the ten recovery codes shown once. Sign in again with a fresh authenticator code. Setup alone does not create a session. Never send the setup token, QR, manual key, or recovery codes in chat or screenshots.

New registration requires a valid authenticator code before the account and credential are inserted together. Registration stays `PENDING` and does not grant admin privileges or clinical roles. Email remains contact information and is not marked verified. The administrator still verifies staff identity and approves the requested role.

Login accepts password plus an app code or an unused recovery code. The updated client accepts a fresh authenticator step or an unused recovery code for an immediate five-minute password-reset token. The legacy forgot-password challenge still accepts only recovery codes. Each recovery code has 128 random bits and is stored only as a SHA-256 digest. Recovery codes are one-use even when requests race. Password reset revokes old sessions and challenges bound to the old password. Keep remaining recovery codes until used; they continue to work with the new password.

### Mail-assisted password recovery

- On the staff sign-in screen choose **Quên mật khẩu → Authenticator** for the direct path. The client starts `POST /api/auth/recovery/authenticator` and verifies the exact `totp-self-reset` purpose. The proof never creates a login session.
- For approved non-admin staff with MFA enrolled, choose **Gửi OTP qua email**. The API uses the account's registered address. After verification, keep the form open. The review window lasts five minutes. An administrator on the private dashboard selects **Duyệt đặt lại mật khẩu**, checks identity independently, then approves or declines. Use **Làm mới** to refresh. Scoped deployments require an active ManageAccounts appointment covering the target under the existing account-management rules. Self-approval and root targets are excluded.
- The employee chooses **Kiểm tra phê duyệt** to redeem the private ticket once. The review ID alone is insufficient. A denied or expired request requires starting over. The employee sets a new password and signs in with MFA. Resetting a password leaves the authenticator pairing intact.
- The public staff mail routes are POST `/api/auth/recovery/{send,verify,claim}`. Private GET `/api/admin/users/recovery` and POST `/api/admin/users/recovery/{id}` list and decide reviews. The old email sign-in OTP routes remain retired.
- On the patient portal enter the verified email, verify the code, and set a password. The client uses POST `/api/patient/auth/recovery/{send,verify,reset}` and restores the patient ID for sign-in. This uses the existing demo portal and requires `PatientAssistant__Enabled=true`. The server never treats a seeded contact or demo alias as verified.
- In a private service environment file set `Recovery__Gmail__Sender` and `Recovery__Gmail__AppPassword` for Gmail SMTP with STARTTLS on port 587. After verifying ownership offline, set one unique `Recovery__Patients__<canonical patient ID>` per approved mailbox. Leave sample IDs unbound. Never commit the environment file. Set `Recovery__PatientDataDirectory` to a stable absolute private directory outside releases. Preserve and back up patient-passwords.json across upgrades. A missing file restores the original demo credentials. This single-instance demo store is unsuitable for real patient enrollment.
- OTP lifetime is five minutes with five attempts, a 60-second resend delay, and at most five sends per account per hour. Grants, queued mail, and pending reviews expire on restart. SMTP errors are logged without message contents. Use the smoke suite's `--recovery` option with a fake mailbox.

If both authenticator and recovery codes are lost, verify identity through the project team's administrative process before explicitly resetting:

```bash
sudo python3 ~/hospital-api/issue-authenticator.py BV-1024 --reset
```

Reset deletes the old authenticator and recovery codes, invalidates sessions on their next request, and issues a new token. It does not change the account's password or privileges. Setup-token issuance and reset are recorded in `AuthenticatorAudit`; codes/secrets are not logged.

## API contract

| POST route | Request | Result |
| --- | --- | --- |
| `/api/auth/register` | Existing `Registration` fields | `totp-registration` challenge with `authenticatorSecret` and `authenticatorUri`; no account/session yet |
| `/api/auth/login` | `identifier`, `password` | `totp-login` challenge if enrolled; otherwise `totp-setup-required`, without a secret/session |
| `/api/auth/authenticator/setup` | `challengeId`, `enrollmentToken` | `totp-enrollment` challenge and setup secret/URI after password and administrative token checks |
| `/api/auth/otp/verify` | `challengeId`, `code`, exact `purpose` | Enrollment: recovery codes once; login: session/profile; recovery: password-reset grant |
| `/api/auth/forgot-password` | `identifier` | `totp-recovery` challenge; known/unknown accounts have the same response shape/message |
| `/api/auth/reset-password` | `recoveryToken`, `password`, `confirmation` | Reset password through the existing restricted stored procedure |
| `/api/auth/otp/send`, `/api/auth/otp/resend` | Any former email payload | HTTP 410; no mail is sent |

Challenges expire after five minutes, allow at most five verification attempts, are bound to purpose/password version/authenticator version, and are consumed once. Five failed second-factor attempts lock that account for five minutes, even with fresh challenges or after API restart. Existing per-IP and global rate limits remain. Sessions last eight hours and end on process restart. Protected routes reload both account and MFA state. TOTP is not phishing-resistant: enter codes only in the trusted desktop client.

For login, five consecutive incorrect passwords within the attempt window lock password verification for five minutes. Staff ID and email share the same account counter. Successful password verification clears previous password failures. The password counters are held in the API process and reset on restart. Password and TOTP lock responses include `blockedUntil` with HTTP 429. Existing clients can continue to send the JWT as an opaque Bearer token.

## VM deployment

The package contains a self-contained Linux API, SQL checks, migrations and deployment helpers. Run on `ubuntu-server` after uploading and extracting the package:

```bash
sudo python3 ~/hospital-authenticator-package/deployment/deploy-authenticator.py
```

The installer first creates a uniquely named disposable SQL database with the restricted application login, applies migrations 002–009, runs SQL-backed checks, and drops only that test database. It then takes and verifies a live COPY_ONLY backup, applies migrations 004–009, creates a private AES-256 key if none exists, checks the new release's configuration and switches the release symlink. It restores the previous launcher/symlink if startup fails. Existing clients must be updated together with the API. No accounts are automatically paired and MFA is never bypassed for rollout.

`--check-auth-config` checks the key, MFA schema and password-reset procedure. `--check-otp-config` remains an alias. The launcher sets `HOSPITAL_MFA_KEY_FILE` to `~/.config/hospital-api/authenticator.key`; the API refuses to authenticate if the key is missing or not private. Secrets use AES-256-GCM bound to staff ID. Back up this key separately alongside database backups; losing it requires verified re-enrollment. Do not rotate/delete it casually. Preserve the pre-upgrade backup and original API release until the new workflow has been validated.

## Validation

```powershell
dotnet run --project HospitalApi.SmokeTests/HospitalApi.SmokeTests.csproj -c Release
dotnet build HospitalUsers/HospitalUsers.csproj -c Release
dotnet run --project HospitalUsers/HospitalUsers.csproj -c Release -- --authenticator-ui-test test-output/authenticator-ui
```

The smoke checks use isolated storage, a controlled clock and synthetic credentials; they do not establish live SQL behavior. The deployment package runs the additional SQL-backed suite against its disposable database before production migration. No SMTP calls or real email messages are part of either suite.

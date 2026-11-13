# Admin access implementation status

Source concept: `output/admin-account-access/concepts_brief.md`.

## Implemented boundary

`AdminNetworkBoundary` checks actual socket addresses before forwarded headers. Requests under `/admin` and `/api/admin` require a local address equal to `HOSPITAL_ADMIN_TAILSCALE_IP` and a peer within the Tailscale IPv4 address range. Missing configuration denies access. Existing authenticated-session and IsAdmin checks remain required on the admin API.

This requires a separate Tailscale listener in addition to the loopback listener used by Cloudflare. Set the exact server Tailscale IPv4 address; configure tailnet grants/ACLs to admit only administrator devices. Address-range membership alone does not grant application administrator permissions. IPv6 admin connections are currently denied.

The deployment launcher optionally reads `~/.config/hospital-api/admin.env` (mode 0600) containing `HOSPITAL_ADMIN_TAILSCALE_IP=SERVER_TAILSCALE_IPV4`. It adds `http://SERVER_TAILSCALE_IPV4:18082` alongside the existing loopback listener. This direct connection relies on Tailscale encryption; restrict tailnet grants/ACLs to administrator devices. The configuration must use the server's actual Tailscale address. No server configuration has been changed.

## Private desktop admin mode

Launch `HospitalUsers.exe --admin http://SERVER_TAILSCALE_IPV4:18082`. The client validates an IPv4 Tailscale address and port 18082, disables HTTP proxies and redirects, hides registration, and opens the admin form only after an administrator signs in. The server still enforces permissions. The existing admin form currently supports pending-role decisions; creation/deletion are unfinished.

For the owner's existing administrator account, run `sudo python3 issue-authenticator.py STAFF_ID --admin-only` in the administrator's SSH terminal after installing the authenticator schema and key configuration. The command requires an existing IsAdmin account and issues a short-lived setup token. Sign in with the account password, enter that token when prompted, then enroll Microsoft or Google Authenticator and confirm its code. Keep the token in the private SSH terminal. This process sends no SMS. It does not create or promote an administrator, and it has not been executed on the server during this implementation.

The owner's admin account uses authenticator verification without SMS. Ordinary users retain the proposed SMS-first flow, which is not yet implemented.

## Remaining implementation

- Trusted staff directory, registered-phone matching and role approval against records.
- SMS provider integration, challenge expiry, single use, resend limits and delivery failure behavior.
- Phone-verified pending accounts restricted to hospital news and general information.
- Optional authenticator enrollment on next login and in Settings.
- Admin account creation and deletion/deactivation with audit records.
- Admin GUI updates and connection selection.
- Reviewed recovery procedure with private evidence handling.
- Configured private listener, TLS, tailnet restrictions and deployment.
- A real manual test account using a phone controlled by the tester.

## Manual acceptance sequence

Use synthetic staff details and the tester's own registered phone. Do not create a public verification bypass.

1. Open registration through Cloudflare. Register against the seeded staff record and receive SMS at its stored phone.
2. Verify SMS and confirm news/information access while staff permissions remain pending.
3. Attempt admin access through Cloudflare and confirm denial, including with an admin login.
4. Connect through authorized Tailscale access, sign in as admin and approve the role from the staff record.
5. Sign in as the test user and confirm the approved features are available.
6. Skip the authenticator prompt and verify a later login with SMS.
7. Enable an authenticator through Settings, confirm its code and exercise a subsequent login.
8. Create a second account as admin with a preapproved role; confirm first-login SMS is still required before staff access.

These are pending manual checks. No smoke test or manual completion result is claimed.

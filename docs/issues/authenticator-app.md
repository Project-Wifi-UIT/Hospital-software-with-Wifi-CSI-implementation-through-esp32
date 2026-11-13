# Replace email OTP with an authenticator app

Owner: Codex (implementation); hospital project maintainers (account identity verification).

Problem: users cannot access the mailboxes required by email OTP. Sign-in and recovery must not depend on SMTP.

Acceptance: password plus RFC 6238 TOTP; local QR/manual enrollment; encrypted per-user secrets; atomic replay protection and account attempt limits; hashed single-use recovery codes; no email authentication fallback. Existing accounts need a short-lived single-use token issued over SSH before pairing. New registration pairs an authenticator and remains pending administrator approval; email is contact information, not a verified identity claim. Reset uses a recovery code and revokes sessions. Lost devices/codes require administrator identity verification and explicit reset.

Contract: `/api/auth/login` returns a `totp-login` or `totp-setup-required` challenge, never a session after password alone. `/api/auth/authenticator/setup` accepts the password-verified challenge and administrative enrollment token. `/api/auth/otp/verify` accepts the challenge, purpose and TOTP/recovery code. Registration returns a `totp-registration` setup challenge. `/api/auth/forgot-password` returns an indistinguishable `totp-recovery` challenge for known/unknown accounts; only a recovery code yields a reset grant. Email send/resend routes return 410. Responses may include `AuthenticatorSecret`/`AuthenticatorUri` only during setup and `RecoveryCodes` once after successful enrollment.

Validation: RFC vectors; API flows against isolated storage; registration/admin authorization; expired/cross-purpose/replayed challenges; TOTP replay across parallel challenges and restarts; attempt locking; recovery replay; bootstrap replay/expiry/password binding; secret encryption and fail-closed configuration; client build. Validate SQL on an isolated disposable database before production migration. Publish matching client/API together; existing clients need updating.

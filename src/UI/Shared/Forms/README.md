# Shared Forms (`src/UI/Shared/Forms/`)

High-DPI (`PerMonitorV2`) Windows Forms screens shared across staff sign-in and verification flows:

- `AppForm.cs` — Base DPI-aware resizable form with responsive sidebar collapse (`SidebarCollapseWidth96`).
- `LoginForm.cs`, `RegisterForm.cs`, `AuthenticatorForm.cs`, `OtpForm.cs`, `OtpDeliveryForm.cs`, `ForgotPasswordForm.cs`, `ConfidentialityForm.cs` — Sign-in, registration, TOTP/recovery verification, and confidentiality consent.
- *(Role-specific screens live under `../../Worker/Forms/`, `../../Admin/Forms/`, `../../Patient/Forms/`, and `../../CSI/`.)*

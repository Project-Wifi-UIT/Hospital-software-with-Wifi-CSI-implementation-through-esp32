# Windows Desktop Client (`src/UI/`)

Windows Forms (`net10.0-windows`, High-DPI `PerMonitorV2`) hospital desktop application (`HospitalUsers.csproj`):

- Connects exclusively over HTTPS to `src/API/` (`HospitalApi`) using encrypted JWT sessions and TOTP MFA.
- References shared contracts, security helpers, and data access from `../Shared/Shared.csproj`.
- Subfolders:
  - `UI/` — Centralized light clinical design system (`UiTheme`, `HospitalButton`, `HospitalTextBox`, `HospitalCardPanel`, `HospitalIcons`, `StatusBadge`).
  - `Shared/` — Base DPI-aware forms (`AppForm`, `LoginForm`, `RegisterForm`, `AuthenticatorForm`, `OtpForm`, `ForgotPasswordForm`, `ConfidentialityForm`) and API client services (`HospitalApiClient`, `HospitalApiClient.Departments`).
  - `Patient/` — Split-screen Patient Portal auth suite (`PatientAuthSplitForm`, `PatientLoginForm`, `PatientRegisterForm`, `PatientResetPasswordForm`), `PatientPortalForm` (+ `.Guidance.cs`), `PatientPortalApiService`, and `PatientPortalAuthService` (mock auth/demo flows are gated off when built with `-p:ClientDistribution=true`).
  - `Worker/` — Staff dashboard (`MainForm`), observations (`PatientObservationForm`), imaging (`ImagingStudiesForm`), clinical records, permissions, and handoff screens.
  - `Admin/` — Private Tailscale admin queue and server-backed account management (`AdminForm`, `AdminDashboardForm`, `AccountManagementForm`, `LogDetailForm`).
  - `CSI/` — CSI room monitoring console (`CsiForm`, `CsiClient`, `Navigation`).
  - `Policies/` — Embedded confidentiality agreement.
  - `Diagnostics/` — Automated UI, dashboard, department workflow, and SQL harnesses (`--admin-dashboard-test`, `--authenticator-ui-test`, `--ui-test`, `--sql-test`).

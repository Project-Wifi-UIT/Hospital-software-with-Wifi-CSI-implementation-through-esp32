# Windows Forms UI (`UI/Forms/`)

High-DPI (`PerMonitorV2`) Windows Forms screens for authentication, clinical workflows, imaging, and private administration:

- `AppForm.cs` — Base DPI-aware resizable form.
- `LoginForm.cs`, `RegisterForm.cs`, `AuthenticatorForm.cs`, `OtpForm.cs`, `OtpDeliveryForm.cs`, `ForgotPasswordForm.cs`, `ConfidentialityForm.cs` — Sign-in, registration, TOTP/recovery verification, and confidentiality consent.
- `MainForm.cs`, `AdminForm.cs` — Staff profile dashboard (with status reload) and private Tailscale admin queue.
- `PatientObservationForm.cs`, `PatientLoginForm.cs` — Doctor FHIR R4 observation submission and patient portal demo.
- `ImagingStudiesForm.cs`, `DicomPreview.cs`, `ClinicalKeyFile.cs`, `ClinicalRecordsForm.cs`, `ClinicalPermissionsForm.cs`, `HandoffForm.cs` — Encrypted CP-ABE/DICOM viewer, clinical records, permissions, and nursing room handoff UI.

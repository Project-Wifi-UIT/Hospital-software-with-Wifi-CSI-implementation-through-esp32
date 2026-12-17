# Desktop Diagnostics & Harnesses (`UI/Diagnostics/`)

Isolated test harnesses invoked via CLI flags on `HospitalUsers.exe`:

- `AuthenticatorUiTest.cs` (`--authenticator-ui-test`) — Captures Authenticator UI states.
- `SqlIntegrationTest.cs` (`--sql-test`) & `UiWorkflowTest.cs` (`--ui-test`) — Isolated SQL/UI verification harnesses using test-only `TestAuthService.cs`.

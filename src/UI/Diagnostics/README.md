# Desktop Diagnostics & Harnesses (`src/UI/Diagnostics/`)

Isolated test harnesses invoked via CLI flags on `HospitalUsers.exe`:

- `AuthenticatorUiTest.cs` (`--authenticator-ui-test`) — Captures Authenticator UI states.
- `DepartmentWorkflowChecks.cs` — Automated checks for Vietnamese department guidance workflows.
- `SqlIntegrationTest.cs` (`--sql-test`) & `UiWorkflowTest.cs` (`--ui-test`, `--admin-dashboard-test`) — Isolated SQL/UI verification harnesses using test-only `TestAuthService.cs`.

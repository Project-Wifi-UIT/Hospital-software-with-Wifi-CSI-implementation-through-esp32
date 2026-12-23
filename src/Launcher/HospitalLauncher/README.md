# Hospital App Launchers 1.0.0

See the [Windows download links](../../../README.md#install-hospital-app-on-windows-x64). The two public clients have fixed sign-in screens. Patient opens the patient portal. Worker accepts approved, non-admin doctor and nurse accounts. The API remains responsible for authentication and permissions.

## Build and verify

From the repository root on Windows x64 with the .NET 10 SDK and PowerShell 7.6 or later, run

```powershell
.\scripts\Publish-Launcher.ps1
pwsh -NoProfile -File .\tests\Launcher\Test-Launcher.ps1
.\artifacts\launcher\win-x64\HospitalPatientLauncher.exe --verify-bundle
.\artifacts\launcher\win-x64\HospitalWorkerLauncher.exe --verify-bundle
```

The script checks the product, version and embedded client SHA-256. Verification does not install or run the client. Publish only the two named Launcher executables from this directory. Keep intermediate build files private.

For the separately distributed private client, run `.\scripts\Publish-Client.ps1 -Audience Private`. Provision `artifacts/client-download/win-x64/HospitalUsers.exe` through the authorized internal channel. See [private access](../../../README.md#engineers-administrators-and-other-specialist-roles).

## Update behavior

Each app has its own desktop shortcut and version directories under `%LOCALAPPDATA%\HospitalApp\Patient` or `%LOCALAPPDATA%\HospitalApp\Worker`. An old download hands off to a newer installed launcher. The latest installed launcher checks the public GitHub release before opening its client. A failed update check leaves the local app available. The legacy Hospital App shortcut is separate.

For future updates, increment the three-part version in both client and Launcher projects and publish a stable GitHub release tagged `vX.Y.Z`. Keep the asset names unchanged. The Launcher checks the matching release URL, GitHub SHA-256 digest, Windows product and version before starting a new Launcher. Each new Launcher installs the client it contains. To roll back, publish a corrected build with a higher version.

Use `-ReleaseRepository owner/repo` at build time to target a different publicly readable release repository. No GitHub credentials are embedded. These binaries are unsigned. Digest checks do not establish publisher identity.

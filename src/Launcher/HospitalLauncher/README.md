# Hospital App launcher — 1.0.0

`HospitalLauncher.exe` is a self-contained Windows x64 executable with a bundled client. It installs per user under `%LOCALAPPDATA%\HospitalApp`, creates a Desktop shortcut, and checks the configured repository's latest public GitHub Release each time it opens.

Double-click `HospitalLauncher.exe` for standard sign-in. For private sign-in on an authorized Tailscale workstation, run the following in the Launcher folder.

```powershell
$serverIp = Read-Host 'Hospital server Tailscale IPv4'
.\HospitalLauncher.exe --admin "http://${serverIp}:18082"
```

The private address applies to this launch only. The shortcut opens the standard client. Authentication, appointments and server authorization still apply. See [Research Studio setup](../../CSI/ResearchStudio/README.md) for live receivers and optional camera prerequisites.

The Launcher downloads a client only when it is newer than both the installed and bundled versions. An update requires a three-part version tag such as `v1.0.0`, an asset named `HospitalUsers.exe`, and a valid `sha256:` asset digest from GitHub. The launcher verifies the downloaded file before moving it into its version directory. Interrupted or invalid downloads leave existing installed files intact. If GitHub cannot be reached, the launcher uses an installed or bundled client when available. It does not update an already running client in place.

Build from the repository root with .NET 10 SDK on Windows:

```powershell
./scripts/Publish-Launcher.ps1
```

The script publishes the client and launcher, embeds the client, and verifies its version and SHA-256 through `HospitalLauncher.exe --verify-bundle`. The verification command does not install files, create shortcuts, contact GitHub, or start the client. Output files are under `artifacts/launcher/win-x64/`:

- `HospitalLauncher.exe`: the download for users installing or reopening the app.
- `client/HospitalUsers.exe`: upload this as the release asset named `HospitalUsers.exe` so installed launchers can update.

The default release repository is `Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32`; override it with `-ReleaseRepository owner/repo` when building. That repository's releases must be publicly readable: the launcher does not embed GitHub credentials.

The launcher uses HTTPS and release asset hashes. The hashes do not replace publisher code signing; these executables are unsigned. Cross-machine installation and live update behavior require separate validation. The client connection indicator checks API `/health`, not SQL or hardware health.

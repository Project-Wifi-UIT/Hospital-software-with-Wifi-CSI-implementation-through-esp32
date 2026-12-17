# Launcher & Client Packaging (`Launcher/`)

Windows desktop launcher, auto-updater, and packaging/run scripts:

- `HospitalLauncher/` — Self-contained Windows x64 launcher (`HospitalLauncher.csproj`) that installs `HospitalUsers.exe` per user under `%LOCALAPPDATA%\HospitalApp`, creates a Desktop shortcut, and verifies SHA-256 digests against GitHub Releases.
- `Publish-Client.ps1` — Publishes standalone single-file `HospitalUsers.exe` (`ClientDistribution=true`) and prints its SHA-256 digest.
- `Publish-Launcher.ps1` — Bundles the published client into `HospitalLauncher.exe` and verifies the embedded bundle version/hash.
- `Start-InternetApp.ps1` — Builds and launches `UI/HospitalUsers.csproj` connected to the configured HTTPS `HospitalApi` endpoint.

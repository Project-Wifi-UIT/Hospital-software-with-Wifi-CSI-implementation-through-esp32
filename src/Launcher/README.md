# Launcher & Client Packaging (`src/Launcher/`)

Windows desktop launcher, auto-updater, and packaging/run scripts:

- `HospitalLauncher/` — Self-contained Windows x64 launcher (`HospitalLauncher.csproj`) that installs `HospitalUsers.exe` per user under `%LOCALAPPDATA%\HospitalApp`, creates a Desktop shortcut, and verifies SHA-256 digests against GitHub Releases.
- `../../scripts/Publish-Client.ps1` — Publishes standalone single-file `HospitalUsers.exe` (`ClientDistribution=true`) from `src/UI/HospitalUsers.csproj` and prints its SHA-256 digest.
- `../../scripts/Publish-Launcher.ps1` — Bundles the published client into `HospitalLauncher.exe` and verifies the embedded bundle version/hash.
- `../../scripts/Start-InternetApp.ps1` — Builds and launches `src/UI/HospitalUsers.csproj` connected to the configured HTTPS `HospitalApi` endpoint.

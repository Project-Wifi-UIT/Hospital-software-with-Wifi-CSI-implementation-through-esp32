# Scripts (`scripts/`)

Windows build, packaging, and launch scripts for the reorganized repository layout:

- `Publish-Client.ps1` — Publishes standalone single-file `HospitalUsers.exe` from `src/UI/HospitalUsers.csproj` with `-p:ClientDistribution=true` and prints its SHA-256 digest.
- `Publish-Launcher.ps1` — Builds the client and bundles it into `src/Launcher/HospitalLauncher/HospitalLauncher.csproj`, outputting under `artifacts/launcher/win-x64/` and verifying the embedded bundle hash.
- `Start-InternetApp.ps1` — Builds and launches `src/UI/HospitalUsers.csproj` against the configured HTTPS `HospitalApi` endpoint.

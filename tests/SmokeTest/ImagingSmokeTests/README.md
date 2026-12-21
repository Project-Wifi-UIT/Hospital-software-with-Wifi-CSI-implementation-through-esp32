# WinForms Imaging Smoke Tests (`tests/SmokeTest/ImagingSmokeTests/`)

Automated WinForms desktop smoke suite (`HospitalUsers.ImagingSmokeTests.csproj`) running against a loopback fixture API and `hospital-abe.exe`:

- Verifies Doctor vs. Nurse visibility of the imaging viewer button, study date rendering, CP-ABE decryption/rendering in memory, wrong-key rejection, `503` retry recovery, idle `404` revocation auto-clear without re-downloading pixels, and `401` session expiration cleanup (16 checks).
- Run: `dotnet run --project tests/SmokeTest/ImagingSmokeTests/HospitalUsers.ImagingSmokeTests.csproj -c Release -- <path-to-hospital-abe.exe>`

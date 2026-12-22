# DICOM Imaging & Orthanc (`src/DICOM/`)

DICOM imaging library, operator import CLI, and encrypted Orthanc gateway deployment assets:

- `Hospital.Imaging/` — Shared DICOM fixture generator, UID validator, and mTLS/transport helpers (`Hospital.Imaging.csproj`, links `../../FHIR_R4/FhirClient.cs`).
- `HospitalImagingImporter/` — Authenticated operator CLI that validates DICOM patient bindings before uploading through `HospitalApi`.
- Orthanc container/plugin deployment assets now live under `../../infra/orthanc/` (`orthanc-encrypted-storage.py`, `orthanc-clinical-gateway.lua`, `orthanc-clinical.compose.yml`, `orthanc.Dockerfile`, `install-orthanc-private-proxy.sh`).

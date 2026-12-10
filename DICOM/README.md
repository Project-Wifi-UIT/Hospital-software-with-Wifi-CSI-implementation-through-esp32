# DICOM Imaging & Orthanc (`DICOM/`)

DICOM imaging library, operator import CLI, and encrypted Orthanc gateway deployment assets:

- `Hospital.Imaging/` — Shared DICOM fixture generator, UID validator, and mTLS/transport helpers (`Hospital.Imaging.csproj`, links `../../FHIR_R4/FhirClient.cs`).
- `HospitalImagingImporter/` — Authenticated operator CLI that validates DICOM patient bindings before uploading through `HospitalApi`.
- `Orthanc/` — Encrypted Orthanc storage plugin, Lua clinical gateway, Dockerfile, compose stack, and private proxy setup (`orthanc-encrypted-storage.py`, `orthanc-clinical-gateway.lua`, `orthanc-clinical.compose.yml`, `orthanc.Dockerfile`, `install-orthanc-private-proxy.sh`).

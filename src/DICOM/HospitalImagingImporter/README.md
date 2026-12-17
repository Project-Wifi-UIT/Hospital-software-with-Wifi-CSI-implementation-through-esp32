# HospitalImagingImporter (`DICOM/HospitalImagingImporter/`)

Authenticated operator CLI (`HospitalImagingImporter.csproj`) for safely importing DICOM studies into encrypted Orthanc storage through `HospitalApi`:

- `Program.cs` — Validates DICOM patient metadata (`--validate-only` or full import) and submits original DICOM bytes only through an authenticated `HospitalApi` session.
- `OperatorMapping.cs` — Maps hospital patient identifiers to FHIR/DICOM bindings before upload.

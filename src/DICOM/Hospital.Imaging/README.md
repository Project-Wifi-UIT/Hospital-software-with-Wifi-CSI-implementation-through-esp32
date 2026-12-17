# Hospital.Imaging (`DICOM/Hospital.Imaging/`)

Shared .NET 10 imaging library (`Hospital.Imaging.csproj`) providing:

- `DicomFixture.cs` — Synthetic DICOM fixture generation and parsing for smoke tests and staging validation.
- `DicomUids.cs` — DICOM Study/Series/SOP Instance UID validation and helpers.
- `ImagingTransport.cs` — mTLS certificate loading, trusted CA handling, and non-redirect HTTP handlers for Orthanc/FHIR transport.
- Links `../../FHIR_R4/FhirClient.cs` for FHIR `ImagingStudy`/`Binary` operations.

# Orthanc Encrypted Storage & Gateway (`infra/orthanc/`)

Deployment and container assets for running Orthanc with encrypted DICOM envelopes and private mTLS access:

- `orthanc.Dockerfile`, `orthanc.Dockerfile.dockerignore`, `orthanc-clinical.compose.yml` — Container build and Docker Compose stack.
- `orthanc-encrypted-storage.py` — Orthanc Python plugin storing encrypted DICOM envelopes instead of raw pixels.
- `orthanc-clinical-gateway.lua` — Lua gateway script enforcing clinical request rules inside Orthanc.
- `install-orthanc-private-proxy.sh` — Private reverse-proxy/mTLS setup script for Ubuntu hosts.

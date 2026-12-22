# Tunnel (`infra/tunnel/`)

Cloudflare Tunnel unit and bootstrap health endpoint for exposing `HospitalApi` publicly while keeping `/admin` and `/api/admin` restricted to private Tailscale sockets:

- `hospital-bootstrap-tunnel.service` — Systemd service unit for the historical Quick Tunnel bootstrap setup.
- `server-bootstrap/` — Minimal Python health server (`health_server.py`) and bootstrap setup notes.

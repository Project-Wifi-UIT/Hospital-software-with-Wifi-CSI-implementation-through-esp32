# Public server connectivity test

**Superseded:** the tunnel now serves the hospital API on port 18081. The old
Python health service has been disabled. Follow `../HospitalApi/README.md` for
the active deployment and its current URL; the instructions below describe
the earlier connectivity test only.

Installed on the home Ubuntu PC on 2026-10-12 (Asia/Saigon).

- Tailscale administration address: `100.125.141.13`.
- Server directory: `/home/khim/hospital-public-bootstrap`.
- Local endpoint: `http://127.0.0.1:18080`.
- Public test URL at installation: https://coat-interesting-franklin-stops.trycloudflare.com
- `/health`: returns `{"status":"ok","stage":"connectivity-test"}`.

This is a public connectivity test, not the hospital API. Only `/` and `/health`
are served; the server does not serve files, database contents, or authentication.
The WinForms client still uses its existing database connection.

The official Cloudflare `cloudflared` Linux amd64 binary is installed in the
server directory. Two systemd user services manage the endpoint and tunnel:

```bash
systemctl --user status hospital-bootstrap-health.service hospital-bootstrap-tunnel.service
```

For services to start at boot and continue after logout, run locally on Ubuntu:

```bash
sudo loginctl enable-linger khim
loginctl show-user khim -p Linger
```

At installation `Linger=no`; enabling it requires local administrator
authentication. Expect `Linger=yes` after the command. Keep the PC powered on,
connected to the Internet, and awake; a suspended PC cannot serve requests.

Find the current URL after a tunnel restart:

```bash
journalctl --user -u hospital-bootstrap-tunnel.service --no-pager -n 100 | grep trycloudflare.com
```

Stop both services and disable automatic startup:

```bash
systemctl --user disable --now hospital-bootstrap-tunnel.service hospital-bootstrap-health.service
```

Start again:

```bash
systemctl --user enable --now hospital-bootstrap-health.service hospital-bootstrap-tunnel.service
```

Verified from outside Ubuntu: HTTPS home page and health endpoint return 200,
and an unlisted source-file path returns 404. Database ports were not opened.

Quick Tunnels are for testing, have no uptime guarantee, and generate a new
hostname on restart. A persistent public deployment needs a domain and a named
tunnel, plus an ASP.NET Core API for hospital registration/login/approval and
an update to WinForms to call that API. Tailscale is used for private administration.

References:
- https://developers.cloudflare.com/tunnel/get-started/quick-tunnels/
- https://developers.cloudflare.com/tunnel/downloads/

# Historical connectivity bootstrap

The October 2026 bootstrap used `health_server.py` at `127.0.0.1:18080` and a
temporary Cloudflare Quick Tunnel to test public connectivity. The tracked
`HospitalApi/deployment/hospital-bootstrap-tunnel.service` also uses a Quick Tunnel.

For the hospital application, use the named tunnel at
[api.uitenglishclub.link](https://api.uitenglishclub.link). It routes to the
ASP.NET Core API on `127.0.0.1:18081`. The [API deployment guide](../../../src/API/README.md)
covers the Windows client, Ubuntu services, SQL Server, SMTP and the Cloudflare route.

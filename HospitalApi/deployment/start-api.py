"""Keep the existing SQL password on Ubuntu; never transfer it to Windows."""
import os
import sys
import ipaddress
from pathlib import Path

server_dir = Path.home() / "hospital-api"
config = {}
for line in (Path.home() / ".config/hospital-sql/app.env").read_text().splitlines():
    if line and not line.startswith("#") and "=" in line:
        key, value = line.split("=", 1)
        config[key] = value
if not config.get("DB_PASSWORD"):
    raise SystemExit("Database password configuration is missing on Ubuntu.")

def quoted(value):
    return '"' + value.replace('"', '""') + '"'

os.environ["HOSPITAL_DB_CONNECTION"] = (
    "Server=tcp:127.0.0.1,1433;Database=" + quoted(config.get("DB_DATABASE", "QuanLyNguoiDung"))
    + ";User ID=" + quoted(config.get("DB_USER", "hospital_app"))
    + ";Password=" + quoted(config["DB_PASSWORD"])
    + ";Encrypt=True;TrustServerCertificate=True;Connect Timeout=5;ConnectRetryCount=0;"
)
os.environ["ASPNETCORE_URLS"] = "http://127.0.0.1:18081"
admin_config = Path.home() / ".config/hospital-api/admin.env"
if admin_config.exists():
    if admin_config.stat().st_mode & 0o077:
        raise SystemExit("admin.env must be accessible only by its owner (chmod 600).")
    admin_values = {}
    for line in admin_config.read_text().splitlines():
        if line and not line.startswith("#") and "=" in line:
            key, value = line.split("=", 1)
            admin_values[key] = value.strip()
    value = admin_values.get("HOSPITAL_ADMIN_TAILSCALE_IP", "")
    try:
        address = ipaddress.IPv4Address(value)
    except ipaddress.AddressValueError:
        raise SystemExit("admin.env requires the server's Tailscale IPv4 address.")
    if address not in ipaddress.IPv4Network("100.64.0.0/10"):
        raise SystemExit("Admin listener address must be a Tailscale IPv4 address.")
    os.environ["HOSPITAL_ADMIN_TAILSCALE_IP"] = str(address)
    # This direct listener is carried by Tailscale's encrypted transport.
    # Restrict it to administrator devices using tailnet grants/ACLs.
    os.environ["ASPNETCORE_URLS"] += f";http://{address}:18082"
else:
    os.environ.pop("HOSPITAL_ADMIN_TAILSCALE_IP", None)
os.environ.setdefault("HOSPITAL_MFA_KEY_FILE", str(Path.home() / ".config/hospital-api/authenticator.key"))
os.environ["ASPNETCORE_ENVIRONMENT"] = "Production"
os.environ["Logging__LogLevel__Default"] = "Warning"
os.environ["DOTNET_EnableDiagnostics"] = "0"
release = os.environ.get("HOSPITAL_API_RELEASE")
binary = server_dir / ("releases/" + release + "/HospitalApi" if release else "current/HospitalApi")
os.chdir(binary.parent)
os.execv(str(binary), [str(binary)] + sys.argv[1:])

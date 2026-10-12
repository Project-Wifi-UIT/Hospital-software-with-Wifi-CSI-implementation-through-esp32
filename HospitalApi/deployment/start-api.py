"""Keep the existing SQL password on Ubuntu; never transfer it to Windows."""
import os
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
os.environ["ASPNETCORE_ENVIRONMENT"] = "Production"
os.environ["Logging__LogLevel__Default"] = "Warning"
os.environ["DOTNET_EnableDiagnostics"] = "0"
binary = server_dir / "current/HospitalApi"
os.chdir(binary.parent)
os.execv(str(binary), [str(binary)])

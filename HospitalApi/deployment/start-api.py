"""Keep the existing SQL password on Ubuntu; never transfer it to Windows."""
import os
import sys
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
smtp_file = Path.home() / ".config/hospital-api/smtp.env"
if smtp_file.exists():
    if smtp_file.stat().st_mode & 0o077:
        raise SystemExit("smtp.env must be private: chmod 600 ~/.config/hospital-api/smtp.env")
    allowed = {"SMTP_HOST", "SMTP_PORT", "SMTP_USERNAME", "SMTP_FROM", "SMTP_PASSWORD", "HOSPITAL_EMAIL_DOMAINS"}
    for line in smtp_file.read_text().splitlines():
        if "=" in line:
            key, value = line.split("=", 1)
            if key in allowed:
                os.environ[key] = value
os.environ["ASPNETCORE_ENVIRONMENT"] = "Production"
os.environ["Logging__LogLevel__Default"] = "Warning"
os.environ["DOTNET_EnableDiagnostics"] = "0"
release = os.environ.get("HOSPITAL_API_RELEASE")
binary = server_dir / ("releases/" + release + "/HospitalApi" if release else "current/HospitalApi")
os.chdir(binary.parent)
os.execv(str(binary), [str(binary)] + sys.argv[1:])

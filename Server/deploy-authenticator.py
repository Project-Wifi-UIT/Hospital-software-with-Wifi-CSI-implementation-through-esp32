# Kiem tra ban cap nhat tren database thu truoc khi doi ban chay.
# Co sao luu va quay lai ban cu neu loi; chi chay khi da duoc phep trien khai.
"""Verified VM upgrade. Run with sudo in SSH; secrets stay on Ubuntu."""
import datetime
import base64
import json
import os
from pathlib import Path
import pwd
import secrets
import shutil
import subprocess
import sys
import time
import urllib.error
import urllib.request

os.umask(0o077)

# Yeu cau chay bang sudo tu tai khoan khim va dong ho he thong da dong bo NTP (cho TOTP).
if os.geteuid() != 0 or os.environ.get("SUDO_USER") != "khim":
    raise SystemExit("Run as khim using sudo python3.")
if subprocess.run(["timedatectl", "show", "-p", "NTPSynchronized", "--value"], capture_output=True, text=True, check=True).stdout.strip() != "yes":
    raise SystemExit("Synchronize the VM clock before enabling authenticator codes.")
home = Path("/home/khim")
package = Path(__file__).resolve().parent.parent
account = pwd.getpwnam("khim")
stamp = datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ")
suffix = secrets.token_hex(4)
work = Path("/var/snap/docker/common/hospital-authenticator") / (stamp + "-" + suffix)
work.mkdir(parents=True, mode=0o700)
os.chmod(work.parent, 0o700)
# Cac ham tien ich chay lenh he thong, truy van sqlcmd trong container va cai tep dung quyen.
def run(args, **kwargs):
    return subprocess.run(args, check=True, **kwargs)
def sql(text):
    result = subprocess.run(["docker", "exec", "-i", "hospital-sql", "bash", "-c",
        'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b'],
        input=text, text=True, capture_output=True)
    if result.returncode:
        (work / "sql-error.txt").write_text(result.stdout + result.stderr)
        raise RuntimeError(f"SQL operation failed; private diagnostics: {work / 'sql-error.txt'}")
    return result.stdout
def as_user(args, extra=None):
    env = {"HOME": str(home), "XDG_RUNTIME_DIR": "/run/user/1000"}
    env.update(extra or {})
    return run(["runuser", "-u", "khim", "--", "env", *[f"{k}={v}" for k,v in env.items()], *args])
def owned_dir(path):
    path.mkdir(parents=True, exist_ok=True, mode=0o700)
    path.chmod(0o700)
    os.chown(path, account.pw_uid, account.pw_gid)
def install(source, target, mode=0o700):
    shutil.copyfile(source, target)
    os.chmod(target, mode)
    os.chown(target, account.pw_uid, account.pw_gid)
def connection(user, password, database):
    quote = lambda value: '"' + value.replace('"', '""') + '"'
    return 'Server=tcp:127.0.0.1,1433;Database=' + quote(database) + ';User ID=' + quote(user) + ';Password=' + quote(password) + ';Encrypt=True;TrustServerCertificate=True;'
# Doc cau hinh hien tai, xac nhan symlink phien ban dang chay va kiem tra du goi cai dat.
config = dict(line.split("=",1) for line in (home / ".config/hospital-sql/app.env").read_text().splitlines() if "=" in line and not line.startswith("#"))
if config.get("DB_DATABASE", "QuanLyNguoiDung") != "QuanLyNguoiDung" or config.get("DB_USER", "hospital_app") != "hospital_app":
    raise SystemExit("Unexpected database configuration; stop for inspection.")
current = home / "hospital-api/current"
if not current.is_symlink():
    raise SystemExit("Expected an existing release symlink; stop for inspection.")
old_release = current.resolve()
old_launcher = (home / "hospital-api/start-api.py").read_bytes()
# Kiem tra khoa truoc khi cham vao database; khong tu tao khoa mac dinh.
security_file = home / ".config/hospital-api/security.env"
if not security_file.is_file() or security_file.stat().st_mode & 0o077:
    raise SystemExit("Prepare private security.env with HOSPITAL_JWT_KEY before deployment.")
security_values = dict(line.split("=", 1) for line in security_file.read_text().splitlines() if "=" in line and not line.startswith("#"))
try:
    jwt_text = security_values["HOSPITAL_JWT_KEY"]
    jwt_key = base64.b64decode(jwt_text, validate=True)
    if len(jwt_key) != 32 or base64.b64encode(jwt_key).decode() != jwt_text:
        raise ValueError()
except (KeyError, ValueError):
    raise SystemExit("HOSPITAL_JWT_KEY must encode 32 random bytes as canonical Base64.")
migrations = ("002-profile.sql", "003-password-reset.sql", "004-authenticator.sql", "005-account-csi.sql",
              "006-hospital-workflow.sql", "007-dicom-release-audit.sql", "008-scoped-account-audit.sql",
              "009-authority-audit.sql")
for required in ("api/HospitalApi", "tests/HospitalApi.SmokeTests", *(f"database/{name}" for name in migrations)):
    if not (package / required).is_file():
        raise SystemExit(f"Package incomplete: {required}")
for executable in (package / "api/HospitalApi", package / "tests/HospitalApi.SmokeTests"):
    executable.chmod(0o755)
# Tao database thu tam (HospitalMfaTest_*), chay migration 002-009 va bo kiem thu SQL roi xoa.
test_database = "HospitalMfaTest_" + suffix
created_test = False
try:
    sql(f"""
IF DB_ID(N'{test_database}') IS NOT NULL THROW 50000, 'Disposable database already exists', 1;
CREATE DATABASE [{test_database}];
GO
""")
    created_test = True
    sql(f"""
USE [{test_database}];
CREATE USER hospital_app FOR LOGIN hospital_app;
CREATE TABLE dbo.Users(UserId int IDENTITY PRIMARY KEY,TenDangNhap nvarchar(20) NOT NULL UNIQUE,
MatKhauBam nvarchar(64) NOT NULL,Salt nvarchar(32) NOT NULL,HoTen nvarchar(50) NOT NULL,Email nvarchar(100),
NgayTao datetime2 NOT NULL DEFAULT SYSDATETIME(),LanDangNhapCuoi datetime2);
GRANT SELECT,INSERT ON dbo.Users TO hospital_app;
GRANT UPDATE ON dbo.Users(LanDangNhapCuoi) TO hospital_app;
GO
""")
    for migration in migrations:
        sql((package / "database" / migration).read_text().replace("[QuanLyNguoiDung]", "[" + test_database + "]"))
    inspected = json.loads(run(["docker", "inspect", "hospital-sql"], capture_output=True, text=True).stdout)[0]
    container_env = dict(v.split("=",1) for v in inspected["Config"]["Env"] if "=" in v)
    test_env = os.environ.copy()
    test_env["HOSPITAL_TEST_DB_CONNECTION"] = connection("hospital_app", config["DB_PASSWORD"], test_database)
    test_env["HOSPITAL_TEST_ADMIN_CONNECTION"] = connection("sa", container_env["MSSQL_SA_PASSWORD"], test_database)
    run([str(package / "tests/HospitalApi.SmokeTests"), "--sql-integration"], env=test_env)
finally:
    if created_test:
        sql(f"ALTER DATABASE [{test_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{test_database}];")
# Sao luu database that, ap dung migration 004-009 va dam bao khoa ma hoa MFA da ton tai.
print("Disposable SQL integration checks passed; preparing live backup.", flush=True)
backup_inside = "/var/opt/mssql/backup/migration/pre-authenticator-" + stamp + "-" + suffix + ".bak"
sql(f"BACKUP DATABASE [QuanLyNguoiDung] TO DISK=N'{backup_inside}' WITH COPY_ONLY, INIT, CHECKSUM; RESTORE VERIFYONLY FROM DISK=N'{backup_inside}' WITH CHECKSUM;")
run(["docker", "cp", "hospital-sql:" + backup_inside, str(work / "pre-authenticator.bak")])
for migration in migrations[2:]:
    sql((package / "database" / migration).read_text())
owned_dir(home / ".config")
owned_dir(home / ".config/hospital-api")
key = home / ".config/hospital-api/authenticator.key"
if not key.exists():
    sql("USE [QuanLyNguoiDung]; SET NOCOUNT ON; IF EXISTS(SELECT 1 FROM dbo.AuthenticatorCredentials) THROW 50000, 'Enrolled accounts exist but MFA key is missing; restore the original key', 1;")
    fd = os.open(key, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    with os.fdopen(fd, "wb") as stream:
        stream.write(secrets.token_bytes(32))
    os.chown(key, account.pw_uid, account.pw_gid)
if len(key.read_bytes()) != 32 or key.stat().st_mode & 0o077:
    raise RuntimeError("Existing MFA key is invalid or not private; refusing to replace it.")
# Chep ban API moi vao thu muc releases/, kiem tra cau hinh roi chuyen symlink va xac nhan /health; loi thi tu rollback.
owned_dir(home / "hospital-api")
owned_dir(home / "hospital-api/releases")
release_name = "authenticator-" + stamp + "-" + suffix
release = home / "hospital-api/releases" / release_name
shutil.copytree(package / "api", release)
for directory, dirs, files in os.walk(release):
    os.chown(directory, account.pw_uid, account.pw_gid)
    for name in files:
        os.chown(Path(directory)/name, account.pw_uid, account.pw_gid)
(release / "HospitalApi").chmod(0o755)
launcher_candidate = home / "hospital-api/start-api-authenticator.py"
install(package / "deployment/start-api.py", launcher_candidate)
as_user(["python3", str(launcher_candidate), "--check-auth-config"], {"HOSPITAL_API_RELEASE": release_name})
switched = False
try:
    as_user(["systemctl", "--user", "stop", "hospital-api.service"])
    (work / "previous-start-api.py").write_bytes(old_launcher)
    (work / "previous-release.txt").write_text(str(old_release))
    install(launcher_candidate, home / "hospital-api/start-api.py")
    temporary_link = current.with_name("current-authenticator-" + suffix)
    temporary_link.symlink_to(release)
    os.replace(temporary_link, current)
    switched = True
    as_user(["systemctl", "--user", "start", "hospital-api.service"])
    healthy = False
    for _ in range(30):
        try:
            with urllib.request.urlopen("http://127.0.0.1:18081/health", timeout=3) as response:
                healthy = json.load(response).get("status") == "ok"
            if healthy:
                break
        except (OSError, ValueError):
            pass
        time.sleep(1)
    if not healthy:
        raise RuntimeError("New API health check failed")
    request = urllib.request.Request("http://127.0.0.1:18081/api/auth/otp/send", data=b'{}', headers={"Content-Type":"application/json"})
    try:
        urllib.request.urlopen(request, timeout=5)
        raise RuntimeError("Legacy email authentication still enabled")
    except urllib.error.HTTPError as exc:
        if exc.code != 410:
            raise
except BaseException:
    as_user(["systemctl", "--user", "stop", "hospital-api.service"])
    (home / "hospital-api/start-api.py").write_bytes(old_launcher)
    os.chmod(home / "hospital-api/start-api.py", 0o700)
    os.chown(home / "hospital-api/start-api.py", account.pw_uid, account.pw_gid)
    if switched:
        rollback_link = current.with_name("current-rollback-" + suffix)
        rollback_link.symlink_to(old_release)
        os.replace(rollback_link, current)
    as_user(["systemctl", "--user", "start", "hospital-api.service"])
    raise
install(package / "deployment/issue-authenticator.py", home / "hospital-api/issue-authenticator.py")
print("AUTHENTICATOR_DEPLOYED: SQL checks passed; API now requires authenticator codes.")
print("Private verified pre-upgrade backup:", work / "pre-authenticator.bak")
print("Preserve the private authenticator.key together with database backups.")
print("Issue a setup token in this SSH terminal: sudo python3 ~/hospital-api/issue-authenticator.py YOUR-STAFF-ID")

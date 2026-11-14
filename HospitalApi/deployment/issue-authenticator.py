# Cap ma lien ket ung dung xac thuc sau khi quan tri xac minh nhan vien.
# Ma hien trong terminal rieng; khong dua vao chat, anh chup hay nhat ky.
"""Run with sudo in the administrator's SSH terminal. Never capture tokens in chat/logs."""
import argparse
import hashlib
import os
import re
import secrets
import subprocess

# Nhan ma nhan vien, tuy chon --admin-only hoac --reset, roi sinh token kich hoat 15 phut.
parser = argparse.ArgumentParser(description="Issue a 15-minute, single-use authenticator setup token after verifying staff identity.")
parser.add_argument("staff_id")
parser.add_argument("--admin-only", action="store_true", help="Require an existing administrator account; issue setup without SMS")
parser.add_argument("--reset", action="store_true", help="Revoke an existing authenticator, all recovery codes and sessions after identity verification")
args = parser.parse_args()
if os.geteuid() != 0:
    raise SystemExit("Run using sudo python3 in your SSH terminal.")
if not re.fullmatch(r"BV-[A-Z0-9]{4,7}", args.staff_id):
    raise SystemExit("Supply the exact staff ID, for example BV-1024.")
token = secrets.token_hex(32).upper()
digest = hashlib.sha256(token.encode()).hexdigest().upper()
# Ghi ban bam SHA-256 cua token va nhat ky trong giao dich; neu --reset thi xoa khoa MFA cu.
sql = f"""
USE [QuanLyNguoiDung];
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @id int=(SELECT UserId FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE TenDangNhap=N'{args.staff_id}');
IF @id IS NULL THROW 50000, 'Staff account not found', 1;
"""
if args.admin_only:
    sql += "IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@id AND IsAdmin=1) THROW 50000, 'Administrator account required', 1;\n"
if args.reset:
    sql += "DELETE dbo.AuthenticatorCredentials WHERE UserId=@id; INSERT dbo.AuthenticatorAudit(UserId,Action) VALUES(@id,'ADMIN_RESET');\n"
else:
    sql += "IF EXISTS(SELECT 1 FROM dbo.AuthenticatorCredentials WHERE UserId=@id) THROW 50000, 'Account already enrolled; use explicit --reset only after verifying identity', 1;\n"
sql += f"""
DELETE dbo.AuthenticatorEnrollment WHERE UserId=@id;
INSERT dbo.AuthenticatorEnrollment(UserId,TokenHash,ExpiresAt) VALUES(@id,'{digest}',DATEADD(minute,15,SYSUTCDATETIME()));
INSERT dbo.AuthenticatorAudit(UserId,Action) VALUES(@id,'SETUP_TOKEN_ISSUED');
COMMIT;
"""
result = subprocess.run(["docker", "exec", "-i", "hospital-sql", "bash", "-c",
    'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b'],
    input=sql, text=True, capture_output=True)
if result.returncode:
    print(result.stderr or result.stdout)
    raise SystemExit("Token not issued.")
print(f"Staff ID: {args.staff_id}\nOne-time setup token (expires in 15 minutes):\n{token}")
print("In the updated desktop app, sign in with your password and enter this token to pair your authenticator.")

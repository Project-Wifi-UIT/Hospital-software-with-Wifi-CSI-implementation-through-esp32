# Chi doc trang thai tai khoan quan tri mau tren Ubuntu.
# Khong tao tai khoan, khong doi quyen va khong cap ma xac thuc.
"""Read-only account readiness report; never prints credentials or setup tokens."""
import os
import subprocess

if os.geteuid() != 0:
    raise SystemExit('Run sudo python3 inspect-admin-candidates.py in your SSH terminal.')

# Truy van chi doc trang thai tai khoan mau BV-T000..BV-T005 va tinh trang lien ket TOTP.
sql = """
USE [QuanLyNguoiDung];
SET NOCOUNT ON;
IF OBJECT_ID('dbo.AuthenticatorCredentials') IS NULL
    THROW 50000, 'Authenticator migration is missing', 1;
WITH Candidates(StaffId) AS (
    SELECT StaffId FROM (VALUES (N'BV-T000'),(N'BV-T001'),(N'BV-T002'),
        (N'BV-T003'),(N'BV-T004'),(N'BV-T005')) v(StaffId)
)
SELECT c.StaffId,
    CASE WHEN u.UserId IS NULL THEN 'MISSING' ELSE 'EXISTS' END AS AccountState,
    COALESCE(CONVERT(varchar(5),u.IsAdmin),'N/A') AS IsAdmin,
    COALESCE(u.ApprovalStatus,'N/A') AS ApprovalStatus,
    CASE WHEN a.UserId IS NULL THEN 'NOT_ENROLLED' ELSE 'ENROLLED' END AS Authenticator
FROM Candidates c LEFT JOIN dbo.Users u ON u.TenDangNhap=c.StaffId
LEFT JOIN dbo.AuthenticatorCredentials a ON a.UserId=u.UserId
ORDER BY c.StaffId;
"""
result = subprocess.run(['docker', 'exec', '-i', 'hospital-sql', 'bash', '-c',
    'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b -W'],
    input=sql, text=True, capture_output=True)
print(result.stdout)
if result.returncode:
    print(result.stderr)
    raise SystemExit('Read-only account inspection failed.')
print('No accounts were created, promoted, reset or enrolled. No SMS was sent.')

#!/usr/bin/env bash
set -Eeuo pipefail
if [[ $EUID -ne 0 ]]; then
    echo 'Run: sudo bash /home/khim/hospital-server/promote-admin.sh BV-XXXX'
    exit 1
fi
staff_id=${1:-}
if [[ ! "$staff_id" =~ ^BV-[A-Z0-9]{4,7}$ ]]; then
    echo 'Give the exact staff ID of an existing account, such as BV-1024.'
    exit 2
fi
docker exec -i hospital-sql bash -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b -l 10' <<SQL
USE QuanLyNguoiDung;
IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE TenDangNhap=N'$staff_id')
BEGIN
    RAISERROR('The specified staff account was not found.', 16, 1);
    RETURN;
END;
UPDATE dbo.Users SET IsAdmin=1 WHERE TenDangNhap=N'$staff_id';
PRINT 'Administrator access enabled for the specified account.';
GO
SQL

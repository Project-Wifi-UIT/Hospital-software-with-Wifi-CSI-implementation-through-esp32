#!/usr/bin/env bash
# Sao luu roi cai thu tuc doi mat khau tren Ubuntu.
# Can tep backup-sql.sh va cau hinh Docker cua may chu.
set -Eeuo pipefail
# Kiem tra quyen root, sao luu DB roi nap tep 003-password-reset.sql vao container hospital-sql.
if [[ $EUID -ne 0 ]]; then
    echo 'Run with sudo bash ~/hospital-server/apply-password-reset.sh'
    exit 1
fi
script_dir=$(cd -- "$(dirname -- "$0")" && pwd)
test -f "$script_dir/003-password-reset.sql"
bash "$script_dir/backup-sql.sh"
docker exec -i hospital-sql bash -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b -l 15' \
    < "$script_dir/003-password-reset.sql"
echo 'Password-reset procedure installed. Existing accounts were preserved.'

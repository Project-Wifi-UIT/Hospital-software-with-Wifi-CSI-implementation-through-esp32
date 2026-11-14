#!/usr/bin/env bash
# Sao luu roi ap dung cap nhat ho so tren Ubuntu.
# Can quyen quan tri; script nay thay doi database that khi duoc chay.
set -Eeuo pipefail
# Kiem tra quyen root truoc khi sao luu va chay migration mo rong ho so.
if [[ $EUID -ne 0 ]]; then
    echo 'Run: sudo bash /home/khim/hospital-server/apply-profile.sh'
    exit 1
fi
script_dir=$(cd -- "$(dirname -- "$0")" && pwd)
test -f "$script_dir/002-profile.sql"
# Keep a verified backup immediately before extending the schema.
# Tao ban sao luu da kiem tra ngay truoc khi mo rong bang Users.
bash /home/khim/hospital-server/backup-sql.sh
docker exec -i hospital-sql bash -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b -l 15' \
    < "$script_dir/002-profile.sql"
echo 'Profile schema update complete. Existing users were preserved.'

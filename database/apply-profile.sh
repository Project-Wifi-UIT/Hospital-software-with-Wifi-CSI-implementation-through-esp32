#!/usr/bin/env bash
set -Eeuo pipefail
if [[ $EUID -ne 0 ]]; then
    echo 'Run: sudo bash /home/khim/hospital-server/apply-profile.sh'
    exit 1
fi
script_dir=$(cd -- "$(dirname -- "$0")" && pwd)
test -f "$script_dir/002-profile.sql"
# Keep a verified backup immediately before extending the schema.
bash /home/khim/hospital-server/backup-sql.sh
docker exec -i hospital-sql bash -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b -l 15' \
    < "$script_dir/002-profile.sql"
echo 'Profile schema update complete. Existing users were preserved.'

#!/usr/bin/env bash
# Mo container SQL rieng de thu loi ket noi va giao dien.
# Tu don container thu khi ket thuc; khong dung container hospital-sql dang phuc vu.
# Temporary SQL fixture. Run interactively with sudo; never stops hospital-sql.
# Chi chay thu nghiem voi container rieng tren cong 15433; tuyet doi khong dung hospital-sql.
set -Eeuo pipefail
[[ $EUID -eq 0 && ${SUDO_USER:-} != root && -n ${SUDO_USER:-} ]] || { echo 'Run with sudo from your normal account.'; exit 1; }
owner=$SUDO_USER
owner_home=$(getent passwd "$owner" | cut -d: -f6)
work="$owner_home/hospital-sql-test"
name=hospital-course-sql-test
[[ ! -e "$work" ]] || { echo 'Existing hospital-sql-test folder: check the previous test first.'; exit 1; }
if docker inspect "$name" >/dev/null 2>&1; then echo 'Test container already exists; refusing to replace it.'; exit 1; fi
# Lay dung image SQL Server cua hospital-sql va tao mat khau ngau nhien tam thoi cho bai thu.
image=$(docker inspect --format '{{.Config.Image}}' hospital-sql)
install -d -m 700 -o "$owner" -g "$(id -gn "$owner")" "$work"
umask 077
secret="Qa!$(openssl rand -hex 24)"
printf 'ACCEPT_EULA=Y\nMSSQL_PID=Developer\nMSSQL_SA_PASSWORD=%s\n' "$secret" > "$work/container.env"
printf '%s' "$secret" > "$work/password.txt"
chown "$owner:$(id -gn "$owner")" "$work/password.txt"
created=false
# Ham don dep bat buoc khi thoat: xoa container thu va xoa tep mat khau tam.
cleanup() {
  if $created; then docker rm -f "$name" >/dev/null 2>&1 || true; fi
  rm -f -- "$work/password.txt" "$work/container.env"
  printf 'finished\n' > "$work/state"
}
trap cleanup EXIT
docker run -d --name "$name" --label hospital.course.fixture=true --env-file "$work/container.env" -p 127.0.0.1:15433:1433 "$image" >/dev/null
created=true
sql() { docker exec -i "$name" bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b' ; }
# Cho toi da 180 giay de SQL Server trong container khoi dong xong roi tao schema mau.
ready=false
for i in $(seq 1 90); do
  if printf 'SELECT 1;\nGO\n' | sql >/dev/null 2>&1; then ready=true; break; fi
  sleep 2
done
$ready || { echo 'SQL startup timed out.'; exit 1; }
sql >/dev/null <<'SQL'
CREATE DATABASE QuanLyNguoiDung;
GO
USE QuanLyNguoiDung;
CREATE TABLE dbo.Users (
 UserId INT IDENTITY PRIMARY KEY, TenDangNhap NVARCHAR(20) NOT NULL UNIQUE,
 MatKhauBam NVARCHAR(64) NOT NULL, Salt NVARCHAR(32) NOT NULL,
 HoTen NVARCHAR(50) NOT NULL, Email NVARCHAR(100), NgayTao DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
 LanDangNhapCuoi DATETIME2, KhoaPhong NVARCHAR(30), VaiTroDeNghi VARCHAR(20), SoDienThoai VARCHAR(10),
 DongYBaoMat BIT NOT NULL DEFAULT 0, IsAdmin BIT NOT NULL DEFAULT 0,
 ApprovalStatus VARCHAR(20) NOT NULL DEFAULT 'PENDING', ApprovedRole VARCHAR(20),
 ManagedRoom NVARCHAR(50) NOT NULL DEFAULT '', TokenVersion INT NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX UX_Users_Email ON dbo.Users(Email) WHERE Email IS NOT NULL;
GO
SQL
printf 'ready\n' > "$work/state"
chmod 644 "$work/state"
echo 'READY: isolated SQL on loopback port 15433. Keep this terminal open; automatic cleanup in 15 minutes.'
# Cho lenh stop/start/finish tu bai thu UI trong toi da 15 phut truoc khi tu dong don.
end=$((SECONDS+900))
while ((SECONDS < end)); do
  if [[ -f "$work/control" ]]; then
    command=$(cat "$work/control"); rm -f -- "$work/control"
    case "$command" in
      stop) docker stop -t 10 "$name" >/dev/null; printf 'stopped\n' > "$work/state" ;;
      start) docker start "$name" >/dev/null
        for i in $(seq 1 60); do
          if printf 'SELECT 1;\nGO\n' | sql >/dev/null 2>&1; then printf 'ready\n' > "$work/state"; break; fi
          sleep 2
        done ;;
      finish) exit 0 ;;
    esac
  fi
  sleep 1
done

#!/usr/bin/env python3
"""
Bộ kiểm thử SQL dùng một lần (LocalDB hoặc SQL Server kiểm thử) cho database/imaging-operator.py.

Kịch bản tạo cơ sở dữ liệu tạm (và tạo instance LocalDB tạm trên Windows khi không truyền --server),
áp dụng các migration 002..006, kiểm chứng kiểm tra đầu vào, thêm/cập nhật ánh xạ bệnh nhân giả lập,
cấp/thu hồi/cấp lại phân công có thời hạn cho bác sĩ thường đã duyệt, rollback nguyên tử khi ghi audit lỗi,
và giữ nguyên quyền chỉ đọc của tài khoản `hospital_app`, sau đó tự động dọn sạch tài nguyên tạm.

Cách chạy trên Windows LocalDB:
  python database/test-imaging-operator.py --migration-006 <đường_dẫn/006-imaging-access.sql>

Cách chạy trên SQL Server container kiểm thử (ví dụ cổng 15433):
  SQLCMDPASSWORD=... python3 database/test-imaging-operator.py --server 127.0.0.1,15433
"""

from __future__ import annotations

import argparse
from pathlib import Path
import secrets
import subprocess
import sys


REPO_DB_DIR = Path(__file__).resolve().parent
OPERATOR_SCRIPT = REPO_DB_DIR / "imaging-operator.py"


def configure_utf8_streams() -> None:
    """Đảm bảo stdout/stderr hiển thị UTF-8 tiếng Việt ổn định trên mọi terminal."""
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")


def run_sqlcmd(server: str, sql: str, *, trusted: bool, sql_user: str) -> str:
    """
    Thực thi trực tiếp lô lệnh T-SQL qua sqlcmd trên máy chủ kiểm thử dùng một lần.

    Tham số:
      server: Tên instance LocalDB hoặc địa chỉ SQL Server kiểm thử.
      sql: Chuỗi T-SQL đưa vào stdin.
      trusted: True nếu dùng xác thực Windows tích hợp (-E), False nếu dùng tài khoản SQL.
      sql_user: Tên đăng nhập SQL khi trusted=False.
    """
    cmd = ["sqlcmd", "-S", server, "-C", "-I", "-b", "-W", "-s", "|"]
    cmd.append("-E" if trusted else f"-U{sql_user}")
    result = subprocess.run(cmd, input=sql, text=True, encoding="utf-8", errors="replace", capture_output=True)
    if result.returncode != 0:
        raise RuntimeError(f"sqlcmd thất bại ({result.returncode}):\n{result.stdout}\n{result.stderr}")
    return result.stdout


def run_operator(
    args: list[str],
    *,
    server: str,
    database: str,
    trusted: bool,
    sql_user: str,
) -> subprocess.CompletedProcess[str]:
    """
    Gọi tiện ích database/imaging-operator.py hướng vào cơ sở dữ liệu kiểm thử.

    Tham số:
      args: Danh sách đối số lệnh con và cờ truyền cho imaging-operator.py.
      server: Máy chủ SQL kiểm thử.
      database: Tên database tạm.
      trusted: Cờ bật xác thực tích hợp (-E).
      sql_user: Tài khoản SQL khi trusted=False.
    """
    base = [
        sys.executable,
        str(OPERATOR_SCRIPT),
        "--server",
        server,
        "--database",
        database,
    ]
    if trusted:
        base.append("--trusted")
    else:
        base.extend(["--sql-user", sql_user])
    return subprocess.run(base + args, text=True, encoding="utf-8", errors="replace", capture_output=True)


def assert_ok(proc: subprocess.CompletedProcess[str], label: str) -> None:
    """Khẳng định tiến trình con kết thúc với mã 0."""
    if proc.returncode != 0:
        raise AssertionError(f"LỖI [{label}] mong đợi mã 0, nhận {proc.returncode}:\n{proc.stdout}\n{proc.stderr}")
    print(f"PASS: {label}")


def assert_fails(proc: subprocess.CompletedProcess[str], label: str, expected_substr: str | None = None) -> None:
    """Khẳng định tiến trình con từ chối thực thi (mã khác 0) và tùy chọn khớp chuỗi thông báo."""
    if proc.returncode == 0:
        raise AssertionError(f"LỖI [{label}] mong đợi thất bại, nhưng trả về 0:\n{proc.stdout}")
    combined = (proc.stdout or "") + "\n" + (proc.stderr or "")
    if expected_substr and expected_substr not in combined:
        raise AssertionError(f"LỖI [{label}] thiếu chuỗi {expected_substr!r} trong:\n{combined}")
    print(f"PASS: {label}")


def scalar(server: str, database: str, query: str, *, trusted: bool, sql_user: str) -> str:
    """Đọc một giá trị đơn từ truy vấn SQL trên database kiểm thử."""
    sql = f"SET NOCOUNT ON;\nUSE [{database}];\n{query}\nGO\n"
    out = run_sqlcmd(server, sql, trusted=trusted, sql_user=sql_user)
    lines = [line.strip() for line in out.splitlines() if line.strip() and not line.strip().startswith("-")]
    return lines[-1] if lines else ""


def main() -> int:
    """Chạy toàn bộ kịch bản kiểm thử trên SQL dùng một lần và dọn dẹp ở khối finally."""
    configure_utf8_streams()
    parser = argparse.ArgumentParser(
        description="Chạy kiểm thử SQL dùng một lần cho tiện ích database/imaging-operator.py."
    )
    parser.add_argument(
        "--server",
        default=None,
        help="Máy chủ SQL Server kiểm thử có sẵn; nếu bỏ trống sẽ tự tạo và xóa một LocalDB tạm trên Windows.",
    )
    parser.add_argument(
        "--sql-user",
        default="sa",
        help="Tên đăng nhập SQL khi truyền --server không bật --trusted (mặc định: sa).",
    )
    parser.add_argument(
        "--trusted",
        action="store_true",
        help="Dùng xác thực tích hợp (-E) khi kết nối tới --server.",
    )
    parser.add_argument(
        "--migration-006",
        default=str(REPO_DB_DIR / "006-imaging-access.sql"),
        help="Đường dẫn tới tệp migration 006-imaging-access.sql (mặc định: database/006-imaging-access.sql).",
    )
    args = parser.parse_args()

    migration_006 = Path(args.migration_006)
    if not migration_006.is_file():
        raise SystemExit(f"Không tìm thấy tệp migration 006 tại: {migration_006}")

    suffix = secrets.token_hex(4)
    localdb_instance = None
    if args.server is None:
        localdb_instance = f"ImagingOpTest_{suffix}"
        subprocess.run(["sqllocaldb", "create", localdb_instance, "-s"], check=True, capture_output=True, text=True)
        server = f"(localdb)\\{localdb_instance}"
        trusted = True
        sql_user = "sa"
    else:
        server = args.server
        trusted = args.trusted
        sql_user = args.sql_user

    test_db = f"HospitalMfaTest_{suffix}"
    db_created = False
    try:
        run_sqlcmd(
            server,
            f"CREATE DATABASE [{test_db}];\nGO\n",
            trusted=trusted,
            sql_user=sql_user,
        )
        db_created = True

        # Khởi tạo bảng dbo.Users gốc và người dùng hospital_app WITHOUT LOGIN để kiểm tra quyền tối thiểu.
        run_sqlcmd(
            server,
            f"""
USE [{test_db}];
CREATE USER hospital_app WITHOUT LOGIN;
CREATE TABLE dbo.Users (
    UserId INT IDENTITY PRIMARY KEY,
    TenDangNhap NVARCHAR(20) NOT NULL UNIQUE,
    MatKhauBam NVARCHAR(64) NOT NULL,
    Salt NVARCHAR(32) NOT NULL,
    HoTen NVARCHAR(50) NOT NULL,
    Email NVARCHAR(100),
    NgayTao DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
    LanDangNhapCuoi DATETIME2
);
GRANT SELECT, INSERT ON dbo.Users TO hospital_app;
GRANT UPDATE ON dbo.Users (LanDangNhapCuoi) TO hospital_app;
GO
""",
            trusted=trusted,
            sql_user=sql_user,
        )

        # Chạy lần lượt migration 002..005 trong repo và migration 006 từ --migration-006.
        for sql_path in (
            REPO_DB_DIR / "002-profile.sql",
            REPO_DB_DIR / "003-password-reset.sql",
            REPO_DB_DIR / "004-authenticator.sql",
            REPO_DB_DIR / "005-account-csi.sql",
            migration_006,
        ):
            content = sql_path.read_text(encoding="utf-8").replace("[QuanLyNguoiDung]", f"[{test_db}]")
            run_sqlcmd(server, content, trusted=trusted, sql_user=sql_user)

        # Tạo các tài khoản nhân viên mẫu đại diện cho từng vai trò và trạng thái duyệt.
        run_sqlcmd(
            server,
            f"""
USE [{test_db}];
INSERT dbo.Users(TenDangNhap, HoTen, MatKhauBam, Salt, IsAdmin, ApprovalStatus, ApprovedRole)
VALUES
    ('BV-A999', N'Admin Active', 'unused', 'unused', 1, 'APPROVED', 'Doctor'),
    ('BV-A998', N'Admin Suspended', 'unused', 'unused', 1, 'SUSPENDED', 'Doctor'),
    ('BV-D101', N'Doctor Approved', 'unused', 'unused', 0, 'APPROVED', 'Doctor'),
    ('BV-D102', N'Doctor Two', 'unused', 'unused', 0, 'APPROVED', 'Doctor'),
    ('BV-N103', N'Nurse Approved', 'unused', 'unused', 0, 'APPROVED', 'Nurse'),
    ('BV-P104', N'Doctor Pending', 'unused', 'unused', 0, 'PENDING', 'Doctor'),
    ('BV-S105', N'Doctor Suspended', 'unused', 'unused', 0, 'SUSPENDED', 'Doctor'),
    ('BV-R106', N'Doctor Rejected', 'unused', 'unused', 0, 'REJECTED', 'Doctor');
GO
""",
            trusted=trusted,
            sql_user=sql_user,
        )

        def op(cli_args: list[str]) -> subprocess.CompletedProcess[str]:
            return run_operator(cli_args, server=server, database=test_db, trusted=trusted, sql_user=sql_user)

        # 1. Kiểm tra hiển thị hướng dẫn --help ở cấp gốc và lệnh con.
        assert_ok(
            subprocess.run(
                [sys.executable, str(OPERATOR_SCRIPT), "--help"],
                text=True,
                encoding="utf-8",
                errors="replace",
                capture_output=True,
            ),
            "Hiển thị hướng dẫn --help cấp gốc thành công",
        )

        # 2. Kiểm tra từ chối đầu vào sai quy cách.
        assert_fails(op(["seed-patient", "--patient-id", "DEMO-P001", "--fhir-patient-id", "Patient/fhir-p1", "--display-name", "Synth"]), "Từ chối tiền tố Patient/ trong FHIR logical ID")
        assert_fails(op(["seed-patient", "--patient-id", "DEMO P001", "--fhir-patient-id", "fhir-p1", "--display-name", "Synth"]), "Từ chối khoảng trắng trong PatientId")
        assert_fails(op(["seed-patient", "--patient-id", "P001", "--fhir-patient-id", "fhir-p1", "--display-name", "Synth"]), "Từ chối mã thiếu tiền tố DEMO-")
        assert_fails(op(["seed-patient", "--patient-id", "DEMO-P001", "--fhir-patient-id", "fhir-p1"]), "Từ chối thêm mới bệnh nhân khi thiếu --display-name")
        assert_fails(op(["grant", "--staff-id", "BAD-1", "--patient-id", "DEMO-P001", "--minutes", "10"]), "Từ chối mã nhân viên sai định dạng")
        assert_fails(op(["grant", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001", "--minutes", "0"]), "Từ chối thời lượng 0 phút")
        assert_fails(op(["grant", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001", "--minutes", "20000"]), "Từ chối thời lượng vượt quá 7 ngày")
        assert_fails(op(["grant", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001", "--starts-at", "2026-11-28T05:00:00", "--minutes", "10"]), "Từ chối mốc thời gian thiếu offset UTC")
        assert_fails(op(["grant", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001", "--starts-at", "2026-11-28T05:00:00Z", "--expires-at", "2026-11-28T05:00:00Z"]), "Từ chối starts_at == expires_at")

        # 3. Thêm mới và cập nhật bệnh nhân giả lập (gồm tiếng Việt có dấu qua UTF-16LE hex).
        assert_ok(op(["seed-patient", "--patient-id", "DEMO-P001", "--fhir-patient-id", "fhir-p1", "--display-name", "Bệnh nhân mẫu 01"]), "Thêm bệnh nhân giả lập DEMO-P001")
        assert_ok(op(["seed-patient", "--patient-id", "DEMO-P002", "--fhir-patient-id", "fhir-p2", "--display-name", "Synthetic Patient 02"]), "Thêm bệnh nhân giả lập DEMO-P002")
        assert_fails(op(["seed-patient", "--patient-id", "DEMO-P002", "--fhir-patient-id", "fhir-p1"]), "Từ chối ánh xạ trùng FhirPatientId sang PatientId khác")
        assert_ok(op(["seed-patient", "--patient-id", "DEMO-P001", "--fhir-patient-id", "fhir-p1-v2"]), "Cập nhật FhirPatientId cho DEMO-P001 mà vẫn giữ DisplayName")

        if scalar(server, test_db, "SELECT FhirPatientId FROM dbo.ImagingPatients WHERE PatientId='DEMO-P001'", trusted=trusted, sql_user=sql_user) != "fhir-p1-v2":
            raise AssertionError("FhirPatientId của DEMO-P001 chưa được cập nhật thành fhir-p1-v2")
        print("PASS: Xác nhận FhirPatientId đã cập nhật trong dbo.ImagingPatients")

        # 4. Từ chối cấp quyền cho các tài khoản không đủ điều kiện hoặc bệnh nhân chưa seed.
        for bad_staff, label in (
            ("BV-D999", "tài khoản không tồn tại"),
            ("BV-A999", "tài khoản quản trị viên"),
            ("BV-N103", "tài khoản điều dưỡng"),
            ("BV-P104", "bác sĩ đang chờ duyệt"),
            ("BV-S105", "bác sĩ bị tạm khóa"),
            ("BV-R106", "bác sĩ bị từ chối"),
        ):
            assert_fails(op(["grant", "--staff-id", bad_staff, "--patient-id", "DEMO-P001", "--minutes", "30"]), f"Từ chối grant cho {label}")
        assert_fails(op(["grant", "--staff-id", "BV-D101", "--patient-id", "DEMO-MISSING", "--minutes", "30"]), "Từ chối grant cho bệnh nhân chưa được seed")
        assert_fails(op(["grant", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001", "--minutes", "30", "--actor-staff-id", "BV-A998"]), "Từ chối grant khi actor quản trị bị tạm khóa")

        # 5. Cấp quyền hợp lệ với bác sĩ thường đã duyệt và actor quản trị đang hoạt động.
        assert_ok(op(["grant", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001", "--minutes", "30", "--actor-staff-id", "BV-A999"]), "Cấp phân công có thời hạn cho bác sĩ thường đã duyệt")
        admin_uid = scalar(server, test_db, "SELECT UserId FROM dbo.Users WHERE TenDangNhap='BV-A999'", trusted=trusted, sql_user=sql_user)
        audit_row = scalar(
            server,
            test_db,
            "SELECT TOP 1 CONCAT(ActorUserId,'|',Operation,'|',PatientId,'|',COALESCE(StudyId,'NULL'),'|',COALESCE(ImageId,'NULL'),'|',Outcome,'|',Reason) FROM dbo.ImagingAudit ORDER BY Id DESC",
            trusted=trusted,
            sql_user=sql_user,
        )
        expected_audit = f"{admin_uid}|assignment-grant|DEMO-P001|NULL|NULL|allowed|grant:BV-D101"
        if audit_row != expected_audit:
            raise AssertionError(f"Bản ghi audit grant không khớp: {audit_row!r} != {expected_audit!r}")
        print("PASS: Đã ghi audit grant vào dbo.ImagingAudit không kèm dữ liệu bệnh nhân thô")

        # 6. Thu hồi và cấp lại phân công.
        assert_fails(op(["revoke", "--staff-id", "BV-D102", "--patient-id", "DEMO-P001"]), "Từ chối thu hồi khi chưa có phân công")
        assert_ok(op(["revoke", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001"]), "Thu hồi phân công đang hiệu lực")
        assert_fails(op(["revoke", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001"]), "Từ chối thu hồi lặp lại khi đã thu hồi")

        revoked_val = scalar(server, test_db, "SELECT CASE WHEN a.RevokedAtUtc IS NULL THEN 'NULL' ELSE 'SET' END FROM dbo.ImagingCareAssignments a JOIN dbo.Users u ON u.UserId=a.DoctorUserId WHERE u.TenDangNhap='BV-D101' AND a.PatientId='DEMO-P001'", trusted=trusted, sql_user=sql_user)
        if revoked_val != "SET":
            raise AssertionError("RevokedAtUtc chưa được gán khi thu hồi")
        print("PASS: Đã ghi nhận RevokedAtUtc khi thu hồi")

        assert_ok(op(["grant", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001", "--minutes", "45"]), "Cấp lại phân công thay thế cửa sổ mới và xóa RevokedAtUtc")
        regrant_state = scalar(server, test_db, "SELECT CASE WHEN a.RevokedAtUtc IS NULL AND DATEDIFF(MINUTE, a.StartsAtUtc, a.ExpiresAtUtc)=45 THEN 'ACTIVE45' ELSE 'BAD' END FROM dbo.ImagingCareAssignments a JOIN dbo.Users u ON u.UserId=a.DoctorUserId WHERE u.TenDangNhap='BV-D101' AND a.PatientId='DEMO-P001'", trusted=trusted, sql_user=sql_user)
        if regrant_state != "ACTIVE45":
            raise AssertionError(f"Trạng thái sau cấp lại không đúng: {regrant_state}")
        print("PASS: Cấp lại đã xóa RevokedAtUtc và thay thế cửa sổ thời gian")

        # 7. Kiểm tra rollback toàn bộ giao dịch nếu bước ghi ImagingAudit thất bại.
        run_sqlcmd(
            server,
            f"""
USE [{test_db}];
GO
CREATE TRIGGER dbo.TR_ImagingAudit_BlockTest ON dbo.ImagingAudit AFTER INSERT AS
BEGIN
    THROW 50001, 'Simulated audit failure', 1;
END;
GO
""",
            trusted=trusted,
            sql_user=sql_user,
        )
        try:
            assert_fails(op(["revoke", "--staff-id", "BV-D101", "--patient-id", "DEMO-P001"]), "Thu hồi thất bại khi ghi audit lỗi")
            still_active = scalar(server, test_db, "SELECT CASE WHEN a.RevokedAtUtc IS NULL THEN 'ACTIVE' ELSE 'REVOKED' END FROM dbo.ImagingCareAssignments a JOIN dbo.Users u ON u.UserId=a.DoctorUserId WHERE u.TenDangNhap='BV-D101' AND a.PatientId='DEMO-P001'", trusted=trusted, sql_user=sql_user)
            if still_active != "ACTIVE":
                raise AssertionError("Lỗi ghi audit không rollback thao tác thu hồi phân công!")
            print("PASS: Lỗi ghi audit đã rollback thu hồi phân công nguyên tử")

            assert_fails(op(["grant", "--staff-id", "BV-D102", "--patient-id", "DEMO-P002", "--minutes", "15"]), "Cấp phân công thất bại khi ghi audit lỗi")
            grant_count = scalar(server, test_db, "SELECT COUNT(*) FROM dbo.ImagingCareAssignments a JOIN dbo.Users u ON u.UserId=a.DoctorUserId WHERE u.TenDangNhap='BV-D102' AND a.PatientId='DEMO-P002'", trusted=trusted, sql_user=sql_user)
            if grant_count != "0":
                raise AssertionError("Lỗi ghi audit không rollback thao tác cấp phân công!")
            print("PASS: Lỗi ghi audit đã rollback cấp phân công nguyên tử")
        finally:
            run_sqlcmd(server, f"USE [{test_db}];\nDROP TRIGGER dbo.TR_ImagingAudit_BlockTest;\nGO\n", trusted=trusted, sql_user=sql_user)

        # 8. Xác nhận tài khoản hospital_app giữ nguyên quyền chỉ đọc trên ánh xạ/phân công và chỉ thêm trên audit.
        perm_check = run_sqlcmd(
            server,
            f"""
SET NOCOUNT ON;
USE [{test_db}];
EXECUTE AS USER = 'hospital_app';
SELECT COUNT(*) FROM dbo.ImagingPatients;
SELECT COUNT(*) FROM dbo.ImagingCareAssignments;
BEGIN TRY
    INSERT dbo.ImagingPatients(PatientId, FhirPatientId, DisplayName) VALUES ('DEMO-BAD', 'fhir-bad', N'Bad');
    THROW 50002, 'hospital_app unexpectedly inserted into ImagingPatients', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() = 50002 THROW;
END CATCH;
BEGIN TRY
    INSERT dbo.ImagingCareAssignments(DoctorUserId, PatientId, StartsAtUtc, ExpiresAtUtc)
    VALUES (1, 'DEMO-P001', SYSUTCDATETIME(), DATEADD(MINUTE, 10, SYSUTCDATETIME()));
    THROW 50003, 'hospital_app unexpectedly inserted into ImagingCareAssignments', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() = 50003 THROW;
END CATCH;
BEGIN TRY
    UPDATE dbo.ImagingCareAssignments SET RevokedAtUtc = SYSUTCDATETIME();
    THROW 50004, 'hospital_app unexpectedly updated ImagingCareAssignments', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() = 50004 THROW;
END CATCH;
INSERT dbo.ImagingAudit(ActorUserId, Operation, PatientId, StudyId, ImageId, Outcome, Reason)
VALUES (1, 'patient-list', NULL, NULL, NULL, 'allowed', 'smoke-check');
REVERT;
SELECT 'READONLY_OK' AS Result;
GO
""",
            trusted=trusted,
            sql_user=sql_user,
        )
        if "READONLY_OK" not in perm_check:
            raise AssertionError(f"Kiểm tra quyền chỉ đọc của hospital_app thất bại:\n{perm_check}")
        print("PASS: hospital_app giữ nguyên chỉ đọc trên bảng ánh xạ/phân công và chỉ thêm trên audit")

        # 9. Kiểm tra lệnh status chỉ đọc.
        status_proc = op(["status", "--audit-limit", "10"])
        assert_ok(status_proc, "Lệnh status thực thi thành công")
        if "DEMO-P001" not in status_proc.stdout or "BV-D101" not in status_proc.stdout or "ACTIVE" not in status_proc.stdout:
            raise AssertionError(f"Kết quả status thiếu thông tin mong đợi:\n{status_proc.stdout}")
        print("PASS: Đầu ra status hiển thị đầy đủ bệnh nhân, cửa sổ phân công và quyền")

        print("ALL IMAGING OPERATOR SQL VALIDATIONS PASSED.")
        return 0
    finally:
        if db_created:
            try:
                run_sqlcmd(
                    server,
                    f"IF DB_ID(N'{test_db}') IS NOT NULL BEGIN ALTER DATABASE [{test_db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{test_db}]; END;\nGO\n",
                    trusted=trusted,
                    sql_user=sql_user,
                )
            except Exception as exc:
                print(f"Cảnh báo dọn dẹp database {test_db}: {exc}", file=sys.stderr)
        if localdb_instance is not None:
            subprocess.run(["sqllocaldb", "stop", localdb_instance, "-k"], capture_output=True)
            subprocess.run(["sqllocaldb", "delete", localdb_instance], capture_output=True)


if __name__ == "__main__":
    sys.exit(main())

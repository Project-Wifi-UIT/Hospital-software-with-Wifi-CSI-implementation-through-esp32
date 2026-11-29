#!/usr/bin/env python3
"""
Tiện ích dòng lệnh trên Ubuntu dành cho người vận hành để thiết lập ánh xạ bệnh nhân giả lập
và cấp/thu hồi phân quyền chăm sóc có thời hạn cho bác sĩ trong cơ sở dữ liệu hình ảnh y tế.

Điều kiện tiên quyết:
  - Đã chạy migration 006 (database/006-imaging-access.sql) trên cơ sở dữ liệu QuanLyNguoiDung.
  - Chỉ sử dụng mã bệnh nhân giả lập và tên hiển thị giả lập; không dùng dữ liệu bệnh nhân thật.
  - Chạy bằng quyền root trên Ubuntu qua `sudo python3` để thao tác với container Docker
    `hospital-sql` (hoặc truyền `--server` / `--database` khi kiểm thử trên SQL Server /
    LocalDB dùng một lần ở môi trường cục bộ).

Nguyên tắc an toàn và bảo mật:
  - Không bao giờ cấp quyền ghi cho tài khoản `hospital_app`; người dùng DB của HospitalApi
    chỉ giữ quyền đọc trên `dbo.ImagingPatients` và `dbo.ImagingCareAssignments`.
  - Chỉ cấp/thu hồi cho bác sĩ không phải quản trị viên đã được duyệt
    (`IsAdmin=0 AND ApprovalStatus='APPROVED' AND ApprovedRole='Doctor'`).
  - Giới hạn khoảng thời gian phân công hợp lệ (`StartsAtUtc < ExpiresAtUtc`, tối đa 7 ngày).
  - Ghi nhật ký vào `dbo.ImagingAudit` trong cùng giao dịch SQL mức cô lập SERIALIZABLE
    và tuyệt đối không lưu dữ liệu bệnh nhân thô trong nhật ký.

Ví dụ sử dụng trên máy chủ Ubuntu:
  sudo python3 database/imaging-operator.py seed-patient \\
    --patient-id DEMO-P001 --fhir-patient-id fhir-p1 --display-name "Bệnh nhân mẫu 01"

  sudo python3 database/imaging-operator.py grant \\
    --staff-id BV-D101 --patient-id DEMO-P001 --minutes 60

  sudo python3 database/imaging-operator.py revoke \\
    --staff-id BV-D101 --patient-id DEMO-P001

  sudo python3 database/imaging-operator.py status
"""

from __future__ import annotations

import argparse
from datetime import datetime, timedelta, timezone
import os
import re
import subprocess
import sys

# Biểu thức chính quy kiểm tra mã tài nguyên ASCII hợp lệ theo ràng buộc CHECK của migration 006.
RESOURCE_ID_RE = re.compile(r"^[A-Za-z0-9.-]{1,64}$")
# Biểu thức chính quy kiểm tra mã nhân viên theo định dạng chuẩn BV-XXXX (4-7 ký tự chữ hoa/số).
STAFF_ID_RE = re.compile(r"^BV-[A-Z0-9]{4,7}$")
# Giới hạn tên database và tên container chỉ gồm ký tự an toàn để tránh chèn mã SQL/lệnh shell.
DATABASE_NAME_RE = re.compile(r"^[A-Za-z0-9_]{1,128}$")
CONTAINER_NAME_RE = re.compile(r"^[A-Za-z0-9_.-]{1,128}$")
# Giới hạn thời lượng phân công demo tối đa 7 ngày (10080 phút) và mặc định 60 phút.
MAX_ASSIGNMENT_MINUTES = 7 * 24 * 60
DEFAULT_ASSIGNMENT_MINUTES = 60


def configure_utf8_streams() -> None:
    """Đảm bảo luồng stdout/stderr xuất UTF-8 ổn định trên cả Ubuntu và Windows."""
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")


def validate_resource_id(value: str, label: str) -> str:
    """
    Kiểm tra định dạng mã định danh tài nguyên (1-64 ký tự ASCII thuộc [A-Za-z0-9.-]).

    Tham số:
      value: Giá trị chuỗi đầu vào cần kiểm tra.
      label: Tên tham số CLI để hiển thị thông báo lỗi rõ ràng khi không hợp lệ.
    """
    if value in (".", "..") or not RESOURCE_ID_RE.fullmatch(value):
        raise SystemExit(
            f"Tham số {label} không hợp lệ: cần 1-64 ký tự ASCII khớp [A-Za-z0-9.-] "
            "(đối với FHIR Patient chỉ truyền logical ID, không truyền dạng 'Patient/<id>')."
        )
    return value


def validate_demo_patient_id(value: str) -> str:
    """Kiểm tra mã bệnh nhân dùng cho demo.

    Tham số:
      value: Mã bệnh nhân bệnh viện, phải có tiền tố DEMO- và phần định danh phía sau.
    """
    patient_id = validate_resource_id(value, "--patient-id")
    if not patient_id.startswith("DEMO-") or len(patient_id) == len("DEMO-"):
        raise SystemExit("Mã bệnh nhân giả lập (--patient-id) phải bắt đầu bằng DEMO-.")
    return patient_id


def validate_staff_id(value: str, label: str = "staff ID") -> str:
    """
    Kiểm tra định dạng mã nhân viên theo chuẩn BV-XXXX.

    Tham số:
      value: Mã nhân viên cần kiểm tra.
      label: Tên tham số CLI dùng trong thông báo lỗi.
    """
    if not STAFF_ID_RE.fullmatch(value):
        raise SystemExit(
            f"Tham số {label} không hợp lệ: cần đúng định dạng BV-XXXX (4-7 ký tự chữ hoa/số), ví dụ BV-D101."
        )
    return value


def validate_display_name(value: str) -> str:
    """
    Làm sạch và kiểm tra tên hiển thị giả lập (1-100 ký tự, không chứa ký tự điều khiển).

    Tham số:
      value: Tên hiển thị bệnh nhân giả lập cần lưu vào nvarchar(100).
    """
    cleaned = value.strip()
    if not cleaned or len(cleaned) > 100:
        raise SystemExit("Tên hiển thị (--display-name) không hợp lệ: cần từ 1 đến 100 ký tự khác khoảng trắng.")
    if any(ord(ch) < 32 or ord(ch) == 127 for ch in cleaned):
        raise SystemExit("Tên hiển thị (--display-name) không được chứa ký tự điều khiển.")
    return cleaned


def validate_database_name(value: str) -> str:
    """
    Kiểm tra tên cơ sở dữ liệu mục tiêu để sử dụng an toàn trong câu lệnh USE [...].

    Tham số:
      value: Tên database cần kiểm tra.
    """
    if not DATABASE_NAME_RE.fullmatch(value):
        raise SystemExit("Tên database (--database) không hợp lệ: chỉ cho phép [A-Za-z0-9_]{1,128}.")
    return value


def validate_container_name(value: str) -> str:
    """
    Kiểm tra tên container Docker SQL Server.

    Tham số:
      value: Tên container truyền qua --container.
    """
    if not CONTAINER_NAME_RE.fullmatch(value):
        raise SystemExit("Tên container (--container) không hợp lệ: chỉ cho phép [A-Za-z0-9_.-]{1,128}.")
    return value


def encode_nvarchar_hex(value: str) -> str:
    """
    Mã hóa chuỗi Unicode thành literal hex UTF-16LE (0x...) cho SQL Server.
    Cách này giữ nguyên dấu tiếng Việt qua mọi bảng mã terminal và loại bỏ hoàn toàn rủi ro chèn dấu nháy đơn.

    Tham số:
      value: Chuỗi đã qua kiểm tra hợp lệ cần chuyển sang biểu diễn hex UTF-16LE.
    """
    return "0x" + value.encode("utf-16-le").hex().upper()


def parse_utc_timestamp(value: str, label: str) -> datetime:
    """
    Phân tích chuỗi thời gian ISO-8601 có múi giờ rõ ràng và chuẩn hóa về UTC.

    Tham số:
      value: Chuỗi thời gian (ví dụ 2026-11-28T05:00:00Z hoặc có offset +00:00).
      label: Tên tham số CLI để báo lỗi khi sai định dạng hoặc thiếu múi giờ.
    """
    normalized = value.strip()
    if normalized.endswith("Z"):
        normalized = normalized[:-1] + "+00:00"
    try:
        parsed = datetime.fromisoformat(normalized)
    except ValueError as exc:
        raise SystemExit(
            f"Tham số {label} không hợp lệ: cần mốc thời gian ISO-8601 UTC, ví dụ 2026-11-28T05:00:00Z."
        ) from exc
    if parsed.tzinfo is None:
        raise SystemExit(f"Tham số {label} bắt buộc phải có múi giờ UTC rõ ràng ('Z' hoặc '+00:00').")
    return parsed.astimezone(timezone.utc)


def format_sql_utc(dt: datetime) -> str:
    """
    Định dạng datetime UTC thành chuỗi literal chuẩn datetime2(7) của SQL Server.

    Tham số:
      dt: Mốc thời gian đã có múi giờ cần đổi sang UTC 7 chữ số thập phân giây.
    """
    return dt.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f0")


def resolve_assignment_window(
    starts_at_arg: str | None,
    expires_at_arg: str | None,
    minutes_arg: int | None,
    now_utc: datetime | None = None,
) -> tuple[datetime, datetime]:
    """
    Tính và kiểm tra khoảng thời gian hiệu lực bị chặn trên/dưới cho một phân công chăm sóc.

    Tham số:
      starts_at_arg: Chuỗi UTC bắt đầu tùy chọn (mặc định là thời điểm UTC hiện tại).
      expires_at_arg: Chuỗi UTC hết hạn tùy chọn (loại trừ lẫn nhau với minutes_arg).
      minutes_arg: Thời lượng tính bằng phút (1..10080, mặc định 60 nếu không truyền expires_at_arg).
      now_utc: Mốc thời gian UTC tham chiếu hiện tại (chủ yếu dùng khi kiểm thử).
    """
    current_utc = now_utc or datetime.now(timezone.utc)
    starts_at = parse_utc_timestamp(starts_at_arg, "--starts-at") if starts_at_arg else current_utc

    if expires_at_arg is not None:
        if minutes_arg is not None:
            raise SystemExit("Chỉ được chỉ định một trong hai tham số --minutes hoặc --expires-at.")
        expires_at = parse_utc_timestamp(expires_at_arg, "--expires-at")
    else:
        minutes = DEFAULT_ASSIGNMENT_MINUTES if minutes_arg is None else minutes_arg
        if minutes < 1 or minutes > MAX_ASSIGNMENT_MINUTES:
            raise SystemExit(f"Tham số --minutes không hợp lệ: phải nằm trong khoảng 1..{MAX_ASSIGNMENT_MINUTES} (7 ngày).")
        expires_at = starts_at + timedelta(minutes=minutes)

    if starts_at >= expires_at:
        raise SystemExit("Khoảng phân công không hợp lệ: thời điểm bắt đầu phải nhỏ hơn hẳn thời điểm hết hạn.")
    if expires_at - starts_at > timedelta(minutes=MAX_ASSIGNMENT_MINUTES):
        raise SystemExit(f"Khoảng phân công vượt giới hạn: tối đa {MAX_ASSIGNMENT_MINUTES} phút (7 ngày).")
    if expires_at <= current_utc:
        raise SystemExit("Khoảng phân công không hợp lệ: thời điểm hết hạn phải ở tương lai (theo UTC).")
    return starts_at, expires_at


def transaction_prelude(database: str, actor_staff_id: str | None) -> str:
    """
    Sinh phần đầu giao dịch T-SQL chung: bật XACT_ABORT, kiểm tra bảng của migration 006
    và xác định @ActorUserId cho bản ghi audit.

    Tham số:
      database: Tên cơ sở dữ liệu đích đã được kiểm tra hợp lệ.
      actor_staff_id: Mã nhân viên quản trị tùy chọn để ghi nhận ActorUserId; nếu None dùng 0 (vận hành hệ thống).
    """
    actor_sql = "DECLARE @ActorUserId int = 0;"
    if actor_staff_id is not None:
        # Khớp đúng AdminPredicate của SqlImagingAccess: IsAdmin=1 và chưa bị đình chỉ/từ chối.
        actor_sql = f"""
DECLARE @ActorUserId int;
SELECT @ActorUserId = UserId
FROM dbo.Users WITH (HOLDLOCK)
WHERE TenDangNhap = N'{actor_staff_id}'
  AND IsAdmin = 1
  AND ApprovalStatus NOT IN ('SUSPENDED', 'REJECTED');
IF @ActorUserId IS NULL
    THROW 50000, 'Operator actor staff account was not found or is not an active administrator.', 1;
"""
    return f"""
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
USE [{database}];
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.Users', 'U') IS NULL
   OR OBJECT_ID('dbo.ImagingPatients', 'U') IS NULL
   OR OBJECT_ID('dbo.ImagingCareAssignments', 'U') IS NULL
   OR OBJECT_ID('dbo.ImagingAudit', 'U') IS NULL
    THROW 50000, 'Required imaging tables are missing; apply migration 006 first.', 1;

{actor_sql}
"""


def build_seed_patient_sql(
    database: str,
    patient_id: str,
    fhir_patient_id: str,
    display_name: str | None,
    actor_staff_id: str | None,
) -> str:
    """
    Sinh câu lệnh T-SQL thêm mới hoặc cập nhật ánh xạ mã bệnh nhân giả lập -> FHIR Patient logical ID
    và ghi nhận sự kiện vào dbo.ImagingAudit trong cùng giao dịch.

    Tham số:
      database: Tên cơ sở dữ liệu đích.
      patient_id: Mã bệnh nhân giả lập trong bệnh viện (ví dụ DEMO-P001).
      fhir_patient_id: Logical ID của tài nguyên FHIR Patient đã seed sẵn.
      display_name: Tên hiển thị giả lập (bắt buộc khi thêm mới, tùy chọn khi cập nhật).
      actor_staff_id: Mã nhân viên quản trị thực hiện thao tác (tùy chọn).
    """
    if display_name is not None:
        display_expr = f"CONVERT(nvarchar(100), {encode_nvarchar_hex(display_name)})"
        update_stmt = (
            f"UPDATE dbo.ImagingPatients SET FhirPatientId = '{fhir_patient_id}', "
            f"DisplayName = {display_expr} WHERE PatientId = '{patient_id}';"
        )
        insert_stmt = (
            "INSERT dbo.ImagingPatients(PatientId, FhirPatientId, DisplayName) "
            f"VALUES ('{patient_id}', '{fhir_patient_id}', {display_expr});"
        )
    else:
        update_stmt = (
            f"UPDATE dbo.ImagingPatients SET FhirPatientId = '{fhir_patient_id}' "
            f"WHERE PatientId = '{patient_id}';"
        )
        insert_stmt = (
            "THROW 50000, 'Display name (--display-name) is required when seeding a new synthetic patient.', 1;"
        )

    return transaction_prelude(database, actor_staff_id) + f"""
-- Chặn trường hợp một FHIR Patient logical ID bị ánh xạ sang hai PatientId khác nhau.
IF EXISTS (
    SELECT 1
    FROM dbo.ImagingPatients WITH (UPDLOCK, HOLDLOCK)
    WHERE FhirPatientId = '{fhir_patient_id}'
      AND PatientId <> '{patient_id}'
)
    THROW 50000, 'FHIR Patient logical ID is already mapped to a different hospital patient ID.', 1;

DECLARE @Action varchar(24);
DECLARE @Reason varchar(32);
IF EXISTS (
    SELECT 1
    FROM dbo.ImagingPatients WITH (UPDLOCK, HOLDLOCK)
    WHERE PatientId = '{patient_id}'
)
BEGIN
    {update_stmt}
    SET @Action = 'patient-update';
    SET @Reason = 'operator-patient-update';
END
ELSE
BEGIN
    {insert_stmt}
    SET @Action = 'patient-seed';
    SET @Reason = 'operator-patient-seed';
END;

-- Chỉ ghi nhận định danh thao tác vào audit, không lưu DisplayName hay dữ liệu bệnh nhân thô.
INSERT dbo.ImagingAudit(ActorUserId, Operation, PatientId, StudyId, ImageId, Outcome, Reason)
VALUES (@ActorUserId, @Action, '{patient_id}', NULL, NULL, 'allowed', @Reason);

COMMIT TRANSACTION;
SELECT @Action AS Action, '{patient_id}' AS PatientId, '{fhir_patient_id}' AS FhirPatientId;
GO
"""


def build_grant_sql(
    database: str,
    staff_id: str,
    patient_id: str,
    starts_at: datetime,
    expires_at: datetime,
    actor_staff_id: str | None,
) -> str:
    """
    Sinh câu lệnh T-SQL cấp mới hoặc gia hạn (thay thế cửa sổ thời gian và xóa RevokedAtUtc)
    cho một bác sĩ không phải quản trị viên đã được duyệt, đồng thời ghi audit cùng giao dịch.

    Tham số:
      database: Tên cơ sở dữ liệu đích.
      staff_id: Mã nhân viên bác sĩ đích (BV-XXXX).
      patient_id: Mã bệnh nhân giả lập đã có trong dbo.ImagingPatients.
      starts_at: Thời điểm UTC bắt đầu hiệu lực.
      expires_at: Thời điểm UTC hết hạn hiệu lực (StartsAtUtc < ExpiresAtUtc).
      actor_staff_id: Mã nhân viên quản trị thực hiện thao tác (tùy chọn).
    """
    starts_literal = format_sql_utc(starts_at)
    expires_literal = format_sql_utc(expires_at)
    return transaction_prelude(database, actor_staff_id) + f"""
-- Bắt buộc tài khoản đích phải tồn tại và là bác sĩ thường đã duyệt (không phải admin).
DECLARE @DoctorUserId int;
SELECT @DoctorUserId = UserId
FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
WHERE TenDangNhap = N'{staff_id}'
  AND IsAdmin = 0
  AND ApprovalStatus = 'APPROVED'
  AND ApprovedRole = 'Doctor';

IF @DoctorUserId IS NULL
    THROW 50000, 'Target staff account was not found or is not an approved non-admin Doctor.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.ImagingPatients WITH (HOLDLOCK) WHERE PatientId = '{patient_id}')
    THROW 50000, 'Synthetic hospital patient ID is not seeded in dbo.ImagingPatients.', 1;

-- Theo hợp đồng 08: mỗi cặp (DoctorUserId, PatientId) chỉ có một dòng; cấp lại sẽ thay cửa sổ mới.
IF EXISTS (
    SELECT 1
    FROM dbo.ImagingCareAssignments WITH (UPDLOCK, HOLDLOCK)
    WHERE DoctorUserId = @DoctorUserId AND PatientId = '{patient_id}'
)
BEGIN
    UPDATE dbo.ImagingCareAssignments
    SET StartsAtUtc = '{starts_literal}',
        ExpiresAtUtc = '{expires_literal}',
        RevokedAtUtc = NULL
    WHERE DoctorUserId = @DoctorUserId AND PatientId = '{patient_id}';
END
ELSE
BEGIN
    INSERT dbo.ImagingCareAssignments(DoctorUserId, PatientId, StartsAtUtc, ExpiresAtUtc, RevokedAtUtc)
    VALUES (@DoctorUserId, '{patient_id}', '{starts_literal}', '{expires_literal}', NULL);
END;

-- Ghi nhận lịch sử cấp quyền vào ImagingAudit trong cùng giao dịch, không chứa dữ liệu bệnh nhân thô.
INSERT dbo.ImagingAudit(ActorUserId, Operation, PatientId, StudyId, ImageId, Outcome, Reason)
VALUES (@ActorUserId, 'assignment-grant', '{patient_id}', NULL, NULL, 'allowed', 'grant:{staff_id}');

COMMIT TRANSACTION;
SELECT '{staff_id}' AS StaffId, '{patient_id}' AS PatientId,
       '{starts_literal}' AS StartsAtUtc, '{expires_literal}' AS ExpiresAtUtc;
GO
"""


def build_revoke_sql(
    database: str,
    staff_id: str,
    patient_id: str,
    actor_staff_id: str | None,
) -> str:
    """
    Sinh câu lệnh T-SQL thu hồi ngay phân công chăm sóc hiện hành của bác sĩ và ghi audit cùng giao dịch.

    Tham số:
      database: Tên cơ sở dữ liệu đích.
      staff_id: Mã nhân viên bác sĩ đích (BV-XXXX).
      patient_id: Mã bệnh nhân giả lập đã seed.
      actor_staff_id: Mã nhân viên quản trị thực hiện thao tác (tùy chọn).
    """
    return transaction_prelude(database, actor_staff_id) + f"""
DECLARE @DoctorUserId int;
SELECT @DoctorUserId = UserId
FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
WHERE TenDangNhap = N'{staff_id}'
  AND IsAdmin = 0
  AND ApprovalStatus = 'APPROVED'
  AND ApprovedRole = 'Doctor';

IF @DoctorUserId IS NULL
    THROW 50000, 'Target staff account was not found or is not an approved non-admin Doctor.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.ImagingPatients WITH (HOLDLOCK) WHERE PatientId = '{patient_id}')
    THROW 50000, 'Synthetic hospital patient ID is not seeded in dbo.ImagingPatients.', 1;

DECLARE @Found bit = 0;
DECLARE @ExistingRevokedAt datetime2(7);
SELECT @Found = 1, @ExistingRevokedAt = RevokedAtUtc
FROM dbo.ImagingCareAssignments WITH (UPDLOCK, HOLDLOCK)
WHERE DoctorUserId = @DoctorUserId AND PatientId = '{patient_id}';

IF @Found = 0
    THROW 50000, 'No care assignment exists for the specified doctor and patient.', 1;
IF @ExistingRevokedAt IS NOT NULL
    THROW 50000, 'Care assignment is already revoked.', 1;

DECLARE @NowUtc datetime2(7) = SYSUTCDATETIME();
UPDATE dbo.ImagingCareAssignments
SET RevokedAtUtc = @NowUtc
WHERE DoctorUserId = @DoctorUserId AND PatientId = '{patient_id}';

INSERT dbo.ImagingAudit(ActorUserId, Operation, PatientId, StudyId, ImageId, Outcome, Reason)
VALUES (@ActorUserId, 'assignment-revoke', '{patient_id}', NULL, NULL, 'allowed', 'revoke:{staff_id}');

COMMIT TRANSACTION;
SELECT '{staff_id}' AS StaffId, '{patient_id}' AS PatientId,
       CONVERT(varchar(27), @NowUtc, 126) AS RevokedAtUtc;
GO
"""


def build_status_sql(database: str, audit_limit: int) -> str:
    """
    Sinh câu lệnh T-SQL chỉ đọc để kiểm tra danh sách bệnh nhân giả lập, trạng thái phân công,
    quyền thực tế của tài khoản `hospital_app`, và các dòng audit gần nhất.

    Tham số:
      database: Tên cơ sở dữ liệu đích.
      audit_limit: Số dòng nhật ký ImagingAudit gần nhất cần hiển thị (1..200).
    """
    return f"""
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
USE [{database}];

IF OBJECT_ID('dbo.Users', 'U') IS NULL
   OR OBJECT_ID('dbo.ImagingPatients', 'U') IS NULL
   OR OBJECT_ID('dbo.ImagingCareAssignments', 'U') IS NULL
   OR OBJECT_ID('dbo.ImagingAudit', 'U') IS NULL
    THROW 50000, 'Required imaging tables are missing; apply migration 006 first.', 1;

PRINT '=== ImagingPatients ===';
SELECT PatientId, FhirPatientId, DisplayName
FROM dbo.ImagingPatients
ORDER BY PatientId;

PRINT '=== ImagingCareAssignments ===';
DECLARE @NowUtc datetime2(7) = SYSUTCDATETIME();
SELECT u.TenDangNhap AS StaffId,
       CASE WHEN u.IsAdmin = 0 AND u.ApprovalStatus = 'APPROVED' AND u.ApprovedRole = 'Doctor'
            THEN 'APPROVED_DOCTOR' ELSE 'INELIGIBLE' END AS DoctorEligibility,
       a.PatientId,
       CONVERT(varchar(27), a.StartsAtUtc, 126) AS StartsAtUtc,
       CONVERT(varchar(27), a.ExpiresAtUtc, 126) AS ExpiresAtUtc,
       COALESCE(CONVERT(varchar(27), a.RevokedAtUtc, 126), 'NULL') AS RevokedAtUtc,
       CASE
           WHEN a.RevokedAtUtc IS NOT NULL THEN 'REVOKED'
           WHEN @NowUtc < a.StartsAtUtc THEN 'PENDING_START'
           WHEN @NowUtc >= a.ExpiresAtUtc THEN 'EXPIRED'
           ELSE 'ACTIVE'
       END AS WindowState
FROM dbo.ImagingCareAssignments AS a
INNER JOIN dbo.Users AS u ON u.UserId = a.DoctorUserId
ORDER BY u.TenDangNhap, a.PatientId;

PRINT '=== hospital_app Permissions ===';
IF DATABASE_PRINCIPAL_ID('hospital_app') IS NULL
BEGIN
    SELECT 'MISSING_PRINCIPAL' AS PrincipalState;
END
ELSE
BEGIN
    -- Mạo danh tạm thời trong phiên đọc để kiểm tra chính xác quyền hữu hiệu của hospital_app.
    EXECUTE AS USER = 'hospital_app';
    SELECT 'dbo.ImagingPatients' AS TableName,
           HAS_PERMS_BY_NAME('dbo.ImagingPatients', 'OBJECT', 'SELECT') AS CanSelect,
           HAS_PERMS_BY_NAME('dbo.ImagingPatients', 'OBJECT', 'INSERT') AS CanInsert,
           HAS_PERMS_BY_NAME('dbo.ImagingPatients', 'OBJECT', 'UPDATE') AS CanUpdate,
           HAS_PERMS_BY_NAME('dbo.ImagingPatients', 'OBJECT', 'DELETE') AS CanDelete
    UNION ALL
    SELECT 'dbo.ImagingCareAssignments',
           HAS_PERMS_BY_NAME('dbo.ImagingCareAssignments', 'OBJECT', 'SELECT'),
           HAS_PERMS_BY_NAME('dbo.ImagingCareAssignments', 'OBJECT', 'INSERT'),
           HAS_PERMS_BY_NAME('dbo.ImagingCareAssignments', 'OBJECT', 'UPDATE'),
           HAS_PERMS_BY_NAME('dbo.ImagingCareAssignments', 'OBJECT', 'DELETE')
    UNION ALL
    SELECT 'dbo.ImagingAudit',
           HAS_PERMS_BY_NAME('dbo.ImagingAudit', 'OBJECT', 'SELECT'),
           HAS_PERMS_BY_NAME('dbo.ImagingAudit', 'OBJECT', 'INSERT'),
           HAS_PERMS_BY_NAME('dbo.ImagingAudit', 'OBJECT', 'UPDATE'),
           HAS_PERMS_BY_NAME('dbo.ImagingAudit', 'OBJECT', 'DELETE');
    REVERT;
END;

PRINT '=== Recent ImagingAudit ===';
SELECT TOP ({audit_limit}) Id, ActorUserId, Operation,
       COALESCE(PatientId, 'NULL') AS PatientId,
       Outcome, Reason,
       CONVERT(varchar(27), RecordedAtUtc, 126) AS RecordedAtUtc
FROM dbo.ImagingAudit
ORDER BY Id DESC;
GO
"""


def run_sql(
    sql: str,
    *,
    container: str,
    server: str | None,
    sql_user: str,
    trusted: bool,
) -> str:
    """
    Thực thi kịch bản T-SQL qua `docker exec ... sqlcmd` (mặc định trên Ubuntu)
    hoặc trực tiếp qua `sqlcmd` tới máy chủ kiểm thử cục bộ khi truyền `--server`.

    Tham số:
      sql: Nội dung T-SQL đưa vào stdin của sqlcmd.
      container: Tên container Docker SQL Server trên Ubuntu.
      server: Địa chỉ SQL Server / LocalDB dùng cho kiểm thử cô lập (None = dùng container Ubuntu).
      sql_user: Tài khoản SQL khi dùng `--server` không kèm `--trusted`.
      trusted: Dùng xác thực tích hợp `-E` (ví dụ LocalDB trên Windows) khi dùng `--server`.
    """
    if server is None:
        if hasattr(os, "geteuid") and os.geteuid() != 0:
            raise SystemExit(
                "Hãy chạy bằng `sudo python3` trên Ubuntu để thao tác với container SQL cục bộ "
                "(hoặc truyền `--server` khi chạy trên SQL Server / LocalDB kiểm thử dùng một lần)."
            )
        cmd = [
            "docker",
            "exec",
            "-i",
            container,
            "bash",
            "-c",
            'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"; exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b -W -s "|"',
        ]
        env = None
    else:
        cmd = ["sqlcmd", "-S", server, "-C", "-I", "-b", "-W", "-s", "|"]
        if trusted:
            cmd.append("-E")
        else:
            # Truyền mật khẩu qua biến môi trường SQLCMDPASSWORD để không lộ qua tham số dòng lệnh -P.
            if not os.environ.get("SQLCMDPASSWORD"):
                raise SystemExit("Cần đặt biến môi trường SQLCMDPASSWORD khi dùng đăng nhập SQL với --server.")
            cmd.extend(["-U", sql_user])
        env = os.environ.copy()

    result = subprocess.run(cmd, input=sql, text=True, encoding="utf-8", errors="replace", capture_output=True, env=env)
    if result.returncode != 0:
        detail = (result.stderr or result.stdout or "Thao tác SQL thất bại.").strip()
        raise SystemExit(f"Thao tác SQL thất bại:\n{detail}")
    return result.stdout


def build_parser() -> argparse.ArgumentParser:
    """Khởi tạo bộ phân tích tham số dòng lệnh với hướng dẫn chi tiết bằng tiếng Việt."""
    parser = argparse.ArgumentParser(
        description="Tiện ích vận hành SQL thiết lập bệnh nhân giả lập và phân công chăm sóc hình ảnh y tế.",
        epilog=(
            "Ví dụ sử dụng:\n"
            "  sudo python3 database/imaging-operator.py seed-patient --patient-id DEMO-P001 "
            "--fhir-patient-id fhir-p1 --display-name \"Bệnh nhân mẫu 01\"\n"
            "  sudo python3 database/imaging-operator.py grant --staff-id BV-D101 "
            "--patient-id DEMO-P001 --minutes 60\n"
            "  sudo python3 database/imaging-operator.py revoke --staff-id BV-D101 "
            "--patient-id DEMO-P001\n"
            "  sudo python3 database/imaging-operator.py status\n"
        ),
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    parser.add_argument(
        "--container",
        default="hospital-sql",
        help="Tên container Docker SQL Server trên Ubuntu (mặc định: hospital-sql).",
    )
    parser.add_argument(
        "--database",
        default="QuanLyNguoiDung",
        help="Tên cơ sở dữ liệu SQL Server mục tiêu (mặc định: QuanLyNguoiDung).",
    )
    parser.add_argument(
        "--server",
        default=None,
        help="Endpoint sqlcmd cục bộ dùng cho kiểm thử cô lập, ví dụ (localdb)\\ImagingOpTest hoặc 127.0.0.1,15433.",
    )
    parser.add_argument(
        "--sql-user",
        default="sa",
        help="Tên đăng nhập SQL khi dùng --server mà không bật --trusted (mặc định: sa; mật khẩu lấy từ SQLCMDPASSWORD).",
    )
    parser.add_argument(
        "--trusted",
        action="store_true",
        help="Dùng xác thực tích hợp (-E) khi kết nối với --server (phù hợp cho Windows LocalDB).",
    )

    sub = parser.add_subparsers(dest="command", required=True)

    p_seed = sub.add_parser(
        "seed-patient",
        help="Thêm mới hoặc cập nhật ánh xạ từ mã bệnh nhân giả lập sang FHIR Patient logical ID.",
    )
    p_seed.add_argument(
        "--patient-id",
        required=True,
        help="Mã bệnh nhân giả lập trong bệnh viện (1-64 ký tự [A-Za-z0-9.-], ví dụ DEMO-P001).",
    )
    p_seed.add_argument(
        "--fhir-patient-id",
        required=True,
        help="FHIR Patient logical ID đã seed sẵn (1-64 ký tự [A-Za-z0-9.-], không kèm tiền tố Patient/).",
    )
    p_seed.add_argument(
        "--display-name",
        default=None,
        help="Tên hiển thị giả lập của bệnh nhân (1-100 ký tự; bắt buộc khi thêm mới, tùy chọn khi cập nhật).",
    )
    p_seed.add_argument(
        "--actor-staff-id",
        default=None,
        help="Mã nhân viên quản trị đang hoạt động (BV-XXXX) để ghi ActorUserId vào audit; bỏ trống sẽ ghi 0.",
    )

    p_grant = sub.add_parser(
        "grant",
        help="Cấp mới hoặc gia hạn phân công chăm sóc có thời hạn cho bác sĩ thường đã được duyệt.",
    )
    p_grant.add_argument(
        "--staff-id",
        required=True,
        help="Mã nhân viên của bác sĩ đích (BV-XXXX; phải là IsAdmin=0, ApprovalStatus='APPROVED', ApprovedRole='Doctor').",
    )
    p_grant.add_argument(
        "--patient-id",
        required=True,
        help="Mã bệnh nhân giả lập đã được seed trong dbo.ImagingPatients.",
    )
    p_grant.add_argument(
        "--minutes",
        type=int,
        default=None,
        help=(
            f"Thời lượng hiệu lực tính theo phút (1..{MAX_ASSIGNMENT_MINUTES}, "
            f"mặc định {DEFAULT_ASSIGNMENT_MINUTES} phút nếu không truyền --expires-at)."
        ),
    )
    p_grant.add_argument(
        "--starts-at",
        default=None,
        help="Thời điểm bắt đầu hiệu lực theo chuẩn ISO-8601 UTC (ví dụ 2026-11-28T05:00:00Z; mặc định là UTC hiện tại).",
    )
    p_grant.add_argument(
        "--expires-at",
        default=None,
        help="Thời điểm hết hạn hiệu lực theo chuẩn ISO-8601 UTC (không dùng đồng thời với --minutes).",
    )
    p_grant.add_argument(
        "--actor-staff-id",
        default=None,
        help="Mã nhân viên quản trị đang hoạt động (BV-XXXX) để ghi ActorUserId vào audit; bỏ trống sẽ ghi 0.",
    )

    p_revoke = sub.add_parser(
        "revoke",
        help="Thu hồi ngay phân công chăm sóc chưa bị thu hồi của bác sĩ thường đã được duyệt.",
    )
    p_revoke.add_argument(
        "--staff-id",
        required=True,
        help="Mã nhân viên của bác sĩ đích (BV-XXXX; phải là bác sĩ không phải quản trị viên đã được duyệt).",
    )
    p_revoke.add_argument(
        "--patient-id",
        required=True,
        help="Mã bệnh nhân giả lập đã được seed trong dbo.ImagingPatients.",
    )
    p_revoke.add_argument(
        "--actor-staff-id",
        default=None,
        help="Mã nhân viên quản trị đang hoạt động (BV-XXXX) để ghi ActorUserId vào audit; bỏ trống sẽ ghi 0.",
    )

    p_status = sub.add_parser(
        "status",
        help="Kiểm tra chỉ đọc danh sách bệnh nhân giả lập, phân công, quyền của hospital_app và audit gần nhất.",
    )
    p_status.add_argument(
        "--audit-limit",
        type=int,
        default=20,
        help="Số lượng bản ghi dbo.ImagingAudit gần nhất cần hiển thị (1..200, mặc định: 20).",
    )

    return parser


def main(argv: list[str] | None = None) -> int:
    """
    Điểm vào chính: phân tích tham số, kiểm tra hợp lệ phía client, sinh T-SQL và thực thi.

    Tham số:
      argv: Danh sách đối số dòng lệnh tùy chọn (mặc định dùng sys.argv[1:]).
    """
    configure_utf8_streams()
    parser = build_parser()
    args = parser.parse_args(argv)

    database = validate_database_name(args.database)
    container = validate_container_name(args.container)

    if args.command == "seed-patient":
        patient_id = validate_demo_patient_id(args.patient_id)
        fhir_patient_id = validate_resource_id(args.fhir_patient_id, "--fhir-patient-id")
        display_name = validate_display_name(args.display_name) if args.display_name is not None else None
        actor = validate_staff_id(args.actor_staff_id, "--actor-staff-id") if args.actor_staff_id else None
        sql = build_seed_patient_sql(database, patient_id, fhir_patient_id, display_name, actor)
    elif args.command == "grant":
        staff_id = validate_staff_id(args.staff_id, "--staff-id")
        patient_id = validate_demo_patient_id(args.patient_id)
        actor = validate_staff_id(args.actor_staff_id, "--actor-staff-id") if args.actor_staff_id else None
        starts_at, expires_at = resolve_assignment_window(args.starts_at, args.expires_at, args.minutes)
        sql = build_grant_sql(database, staff_id, patient_id, starts_at, expires_at, actor)
    elif args.command == "revoke":
        staff_id = validate_staff_id(args.staff_id, "--staff-id")
        patient_id = validate_demo_patient_id(args.patient_id)
        actor = validate_staff_id(args.actor_staff_id, "--actor-staff-id") if args.actor_staff_id else None
        sql = build_revoke_sql(database, staff_id, patient_id, actor)
    elif args.command == "status":
        if args.audit_limit < 1 or args.audit_limit > 200:
            raise SystemExit("Tham số --audit-limit không hợp lệ: chỉ cho phép từ 1 đến 200.")
        sql = build_status_sql(database, args.audit_limit)
    else:
        parser.error(f"Lệnh không hợp lệ: {args.command}")
        return 2

    output = run_sql(
        sql,
        container=container,
        server=args.server,
        sql_user=args.sql_user,
        trusted=args.trusted,
    )
    if output.strip():
        print(output.strip())
    return 0


if __name__ == "__main__":
    sys.exit(main())

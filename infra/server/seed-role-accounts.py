"""Generate idempotent dev/staging SQL seed and ScopedAuthority config for all 22 roles.

DEV / STAGING TEST ACCOUNTS ONLY - never use these passwords or scripts in production.
Covers all 22 AuthorityRole values across 23 accounts (including two distinct
RecoveryAuthority accounts BV-REC01 & BV-REC02 for 2-person Owner recovery):
  - Governance & continuity (6): Owner, TransferVerifier, RecoveryAuthority (x2), Administrator, Officer
  - Clinical doctors (4, ApprovedRole=Doctor): ClinicalLeader, ClinicalApprover, AttendingDoctor, ResidentDoctor
  - Nursing & CSI (4, ApprovedRole=Nurse): DirectorOfNursing, WardNurseManager, ChargeNurse, StaffNurse
  - Oversight & reporting (5): PrivacyOfficer, PrivacyAlternate, AccessAuditor, QualityAnalyst, ExecutiveViewer
  - Technical & ESP32 (4, ApprovedRole=Edge_Engineer): ItManager, ServerAdministrator, DatabaseAdministrator, DeviceTechnician

Hashes use PBKDF2-SHA256 with 600,000 iterations and 16-byte deterministic salt matching
HospitalUsers.Security.PasswordHasher. See docs/ROLE-ACCOUNTS.md for the full credential
and capability matrix.
"""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
from dataclasses import dataclass
from pathlib import Path
import sys


@dataclass(frozen=True)
class SeedAccount:
    index: int
    staff_id: str
    password: str
    email: str
    full_name: str
    phone: str
    department: str
    db_approved_role: str | None
    authority_role: str
    scopes: tuple[str, ...]
    root_guid: str | None = None


ACCOUNTS: tuple[SeedAccount, ...] = (
    SeedAccount(1, "BV-OWN01", "Hsp!2026#K01mQ", "r01.owner@hospitalX.vn", "Nguyen Van Chu", "0901000001", "CNTT", None, "Owner", ("*",), "11111111111111111111111111111101"),
    SeedAccount(2, "BV-TVR01", "Hsp!2026#K02mQ", "r02.verifier@hospitalX.vn", "Tran Thi Xac Minh", "0901000002", "CNTT", None, "TransferVerifier", ("*",), "11111111111111111111111111111102"),
    SeedAccount(3, "BV-REC01", "Hsp!2026#K03mQ", "r03.recovery1@hospitalX.vn", "Le Van Khoi Phuc Mot", "0901000003", "CNTT", None, "RecoveryAuthority", ("*",), "11111111111111111111111111111103"),
    SeedAccount(4, "BV-REC02", "Hsp!2026#K04mQ", "r04.recovery2@hospitalX.vn", "Pham Thi Khoi Phuc Hai", "0901000004", "CNTT", None, "RecoveryAuthority", ("*",), "11111111111111111111111111111104"),
    SeedAccount(5, "BV-ADM01", "Hsp!2026#K05mQ", "r05.admin@hospitalX.vn", "Hoang Van Quan Tri", "0901000005", "CNTT", None, "Administrator", ("Imaging", "WardA")),
    SeedAccount(6, "BV-OFC01", "Hsp!2026#K06mQ", "r06.officer@hospitalX.vn", "Vo Thi Nhan Su", "0901000006", "CNTT", None, "Officer", ("Imaging", "WardA")),
    SeedAccount(7, "BV-CLD01", "Hsp!2026#K07mQ", "r07.clleader@hospitalX.vn", "Dang Van Truong Khoa", "0901000007", "Nội tổng hợp", "Doctor", "ClinicalLeader", ("Imaging",), "11111111111111111111111111111107"),
    SeedAccount(8, "BV-CAP01", "Hsp!2026#K08mQ", "r08.clapprover@hospitalX.vn", "Bui Thi Phe Duyet", "0901000008", "Nội tổng hợp", "Doctor", "ClinicalApprover", ("Imaging",)),
    SeedAccount(9, "BV-DOC01", "Hsp!2026#K09mQ", "r09.attending@hospitalX.vn", "Do Van Dieu Tri", "0901000009", "Nội tổng hợp", "Doctor", "AttendingDoctor", ("Imaging",)),
    SeedAccount(10, "BV-RES01", "Hsp!2026#K10mQ", "r10.resident@hospitalX.vn", "Ngo Thi Noi Tru", "0901000010", "Nội tổng hợp", "Doctor", "ResidentDoctor", ("Imaging",)),
    SeedAccount(11, "BV-DON01", "Hsp!2026#K11mQ", "r11.don@hospitalX.vn", "Duong Thi Dieu Duong Truong", "0901000011", "Hồi sức", "Nurse", "DirectorOfNursing", ("WardA",), "11111111111111111111111111111111"),
    SeedAccount(12, "BV-WNM01", "Hsp!2026#K12mQ", "r12.wardmgr@hospitalX.vn", "Ly Thi Quan Ly Khoa", "0901000012", "Hồi sức", "Nurse", "WardNurseManager", ("WardA",)),
    SeedAccount(13, "BV-CNU01", "Hsp!2026#K13mQ", "r13.charge@hospitalX.vn", "Truong Thi Truong Ca", "0901000013", "Hồi sức", "Nurse", "ChargeNurse", ("WardA",)),
    SeedAccount(14, "BV-SNU01", "Hsp!2026#K14mQ", "r14.staffnurse@hospitalX.vn", "Mai Thi Dieu Duong", "0901000014", "Hồi sức", "Nurse", "StaffNurse", ("WardA",)),
    SeedAccount(15, "BV-PRV01", "Hsp!2026#K15mQ", "r15.privacy@hospitalX.vn", "Phan Van Bao Mat", "0901000015", "CNTT", None, "PrivacyOfficer", ("*",)),
    SeedAccount(16, "BV-PAL01", "Hsp!2026#K16mQ", "r16.prvalternate@hospitalX.vn", "Vu Thi Bao Mat Du Phong", "0901000016", "CNTT", None, "PrivacyAlternate", ("*",)),
    SeedAccount(17, "BV-AUD01", "Hsp!2026#K17mQ", "r17.auditor@hospitalX.vn", "Dinh Van Kiem Toan", "0901000017", "CNTT", None, "AccessAuditor", ("*",)),
    SeedAccount(18, "BV-QAN01", "Hsp!2026#K18mQ", "r18.quality@hospitalX.vn", "Lam Thi Chat Luong", "0901000018", "Nội tổng hợp", None, "QualityAnalyst", ("*",)),
    SeedAccount(19, "BV-EXV01", "Hsp!2026#K19mQ", "r19.executive@hospitalX.vn", "Cao Van Ban Giam Doc", "0901000019", "Nội tổng hợp", None, "ExecutiveViewer", ("*",)),
    SeedAccount(20, "BV-ITM01", "Hsp!2026#K20mQ", "r20.itmanager@hospitalX.vn", "Ta Van Quan Ly Ha Tang", "0901000020", "CNTT", "Edge_Engineer", "ItManager", ("*",)),
    SeedAccount(21, "BV-SRV01", "Hsp!2026#K21mQ", "r21.serveradmin@hospitalX.vn", "Ha Van May Chu", "0901000021", "CNTT", "Edge_Engineer", "ServerAdministrator", ("*",)),
    SeedAccount(22, "BV-DBA01", "Hsp!2026#K22mQ", "r22.dbadmin@hospitalX.vn", "Chau Thi Co So Du Lieu", "0901000022", "CNTT", "Edge_Engineer", "DatabaseAdministrator", ("*",)),
    SeedAccount(23, "BV-DEV01", "Hsp!2026#K23mQ", "r23.devicetech@hospitalX.vn", "Ton Van Ky Thuat Thiet Bi", "0901000023", "CNTT", "Edge_Engineer", "DeviceTechnician", ("WardA",)),
)


def password_salt_and_hash(staff_id: str, password: str) -> tuple[str, str]:
    salt = hashlib.sha256(f"hospital-dev-seed-salt-v1:{staff_id}".encode("utf-8")).digest()[:16]
    digest = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, 600_000, dklen=32)
    return base64.b64encode(salt).decode("ascii"), base64.b64encode(digest).decode("ascii")


def sql_literal(value: str | None) -> str:
    if value is None:
        return "NULL"
    return "N'" + value.replace("'", "''") + "'"


def render_sql() -> str:
    lines = [
        "-- =============================================================================",
        "-- DEV / STAGING TEST ACCOUNTS ONLY - DO NOT RUN IN PRODUCTION.",
        "-- Idempotent seed for all 22 AuthorityRole values (23 accounts total).",
        "-- Passwords & hashes match HospitalUsers.Security.PasswordHasher (600,000 PBKDF2-SHA256).",
        "-- Run on the selected development or staging database after migrations 002-009.",
        "-- Generated by Server/seed-role-accounts.py.",
        "-- =============================================================================",
        "SET ANSI_NULLS ON;",
        "SET QUOTED_IDENTIFIER ON;",
        "SET XACT_ABORT ON;",
        "IF NOT EXISTS (",
        "    SELECT 1 FROM sys.extended_properties",
        "    WHERE class = 0 AND name = N'HospitalEnvironment'",
        "      AND CONVERT(nvarchar(128), value) IN (N'Development', N'Staging')",
        ")",
        "    THROW 51001, 'Role seed requires a database marked Development or Staging.', 1;",
        "BEGIN TRANSACTION;",
    ]
    for acc in ACCOUNTS:
        salt, pwd_hash = password_salt_and_hash(acc.staff_id, acc.password)
        role_sql = sql_literal(acc.db_approved_role)
        lines.extend([
            f"-- #{acc.index:02d} {acc.staff_id} -> AuthorityRole={acc.authority_role}, Scopes={list(acc.scopes)}",
            f"IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE TenDangNhap = {sql_literal(acc.staff_id)})",
            "BEGIN",
            "    INSERT INTO dbo.Users (",
            "        TenDangNhap, MatKhauBam, Salt, HoTen, Email, KhoaPhong, VaiTroDeNghi,",
            "        SoDienThoai, DongYBaoMat, IsAdmin, ApprovalStatus, ApprovedRole, ApprovedAt, ManagedRoom, TokenVersion",
            "    ) VALUES (",
            f"        {sql_literal(acc.staff_id)}, {sql_literal(pwd_hash)}, {sql_literal(salt)},",
            f"        {sql_literal(acc.full_name)}, {sql_literal(acc.email)}, {sql_literal(acc.department)}, {role_sql},",
            f"        {sql_literal(acc.phone)}, 1, 0, 'APPROVED', {role_sql}, SYSUTCDATETIME(), N'', 1",
            "    );",
            "END;",
        ])
    lines.extend([
        "COMMIT;",
        "SELECT UserId, TenDangNhap, HoTen, Email, ApprovedRole, ApprovalStatus",
        "FROM dbo.Users",
        "WHERE TenDangNhap LIKE N'BV-%'",
        "ORDER BY UserId;",
        "GO",
    ])
    return "\n".join(lines) + "\n"


def render_config(id_map: dict[str, int]) -> str:
    people: dict[str, object] = {}
    roots: dict[str, object] = {}
    for acc in ACCOUNTS:
        account_id = id_map.get(acc.staff_id, acc.index)
        people[acc.staff_id] = {
            "AccountId": account_id,
            "Scopes": list(acc.scopes),
        }
        if acc.root_guid is not None:
            roots[acc.root_guid] = {
                "AccountId": account_id,
                "StaffId": acc.staff_id,
                "Role": acc.authority_role,
                "Scope": acc.scopes[0],
                "ValidFrom": "2026-01-01T00:00:00Z",
                "ValidUntil": "2028-01-01T00:00:00Z",
            }
    payload = {
        "ScopedAuthority": {
            "Enabled": True,
            "MaxHandoverOverlapMinutes": 60,
            "Rooms": {
                "WardA-101": "WardA",
                "WardA-102": "WardA",
                "WardB-201": "WardB",
            },
            "People": people,
            "Roots": roots,
        }
    }
    return json.dumps(payload, indent=2, ensure_ascii=False) + "\n"


def parse_id_map(raw: str | None) -> dict[str, int]:
    result: dict[str, int] = {}
    if not raw:
        return result
    for pair in raw.split(","):
        pair = pair.strip()
        if not pair:
            continue
        staff_id, raw_id = pair.split("=", 1)
        result[staff_id.strip()] = int(raw_id.strip())
    return result


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Generate dev/staging SQL seed & ScopedAuthority config for all 22 roles.")
    parser.add_argument("--write-sql", type=Path, help="Output path for idempotent SQL seed script.")
    parser.add_argument("--write-config", type=Path, help="Output path for ScopedAuthority JSON configuration.")
    parser.add_argument("--id-map", default="", help="Optional comma-separated STAFF_ID=USER_ID overrides for JSON output.")
    args = parser.parse_args(argv)

    if args.write_sql is None and args.write_config is None:
        parser.error("Specify at least one of --write-sql or --write-config.")

    id_map = parse_id_map(args.id_map)
    if args.write_sql is not None:
        args.write_sql.parent.mkdir(parents=True, exist_ok=True)
        args.write_sql.write_text(render_sql(), encoding="utf-8")
    if args.write_config is not None:
        args.write_config.parent.mkdir(parents=True, exist_ok=True)
        args.write_config.write_text(render_config(id_map), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())

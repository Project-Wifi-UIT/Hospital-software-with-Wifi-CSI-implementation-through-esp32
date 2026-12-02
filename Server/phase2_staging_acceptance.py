"""Nghiệm thu HTTP Phase 2 trên staging biệt lập bằng fixture giả.

Chạy với Python 3.10+. Xem --help để chuẩn bị fixture, bổ nhiệm và phiên staging.
Lấy trước sáu bearer token qua luồng xác thực staging thông thường. Nhập ẩn
từng token khi chạy, hoặc truyền qua môi trường tiến trình từ bộ cấp bí mật
với các tên HOSPITAL_PHASE2_TOKEN_{SPONSOR,APPROVER,OFFICER,ADMIN,DOCTOR,OTHER_DOCTOR}.
Không đặt giá trị token trong lệnh shell, transcript, tệp hay đầu ra.
"""
import argparse
from datetime import datetime, timedelta, timezone
import getpass
import http.client
from ipaddress import ip_address, ip_network
import json
import os
import re
import sys
import time
from urllib.parse import urlsplit
from uuid import UUID, uuid4
import warnings


ACTORS = ("sponsor", "approver", "officer", "admin", "doctor", "other_doctor")
MAX_JSON_BYTES = 32 * 1024 * 1024


class AcceptanceError(Exception):
    pass


def require(condition, step):
    if not condition:
        raise AcceptanceError(step)


def utc_now():
    return datetime.now(timezone.utc)


def evidence(step, detail=""):
    print(f"{utc_now().isoformat(timespec='milliseconds')} {step} {detail}".rstrip(), flush=True)


class StageApi:
    def __init__(self, origin, tokens):
        self.origin = urlsplit(origin)
        self.tokens = tokens

    def check(self, step, actor, method, path, status, body=None):
        # Kết nối trực tiếp, xác minh TLS mặc định và giữ nguyên origin cho từng token.
        connection_type = (http.client.HTTPSConnection if self.origin.scheme == "https"
                           else http.client.HTTPConnection)
        connection = connection_type(self.origin.hostname, self.origin.port, timeout=25)
        headers = {"Authorization": "Bearer " + self.tokens[actor], "Accept": "application/json"}
        if body is not None:
            headers["Content-Type"] = "application/json"
        try:
            connection.request(method, path, None if body is None else json.dumps(body), headers)
            with connection.getresponse() as response:
                evidence(step, f"{actor} {method} HTTP {response.status} (expected {status})")
                require(response.status == status, f"{step}: unexpected HTTP status")
                if status != 200:
                    return None
                require(response.headers.get_content_type() == "application/json", f"{step}: expected JSON")
                payload = response.read(MAX_JSON_BYTES + 1)
                require(len(payload) <= MAX_JSON_BYTES, f"{step}: response exceeds JSON limit")
                result = json.loads(payload)
                require(isinstance(result, dict), f"{step}: expected JSON object")
                return result
        except (OSError, http.client.HTTPException, UnicodeError, ValueError) as exc:
            raise AcceptanceError(f"{step}: {type(exc).__name__}") from None
        finally:
            connection.close()


def identity(api, actor, step):
    profile = api.check(step, actor, "GET", "/api/me", 200)
    user = profile.get("user")
    require(profile.get("success") is True and isinstance(user, dict), f"{step}: missing identity")
    require(type(user.get("userId")) is int and user["userId"] > 0
            and isinstance(user.get("staffId"), str) and user["staffId"]
            and user.get("approvalStatus") == "APPROVED"
            and user.get("isAdmin") is (actor == "admin"), f"{step}: unexpected account")
    if actor in ("doctor", "other_doctor", "sponsor", "approver"):
        require(user.get("approvedRole") == "Doctor", f"{step}: expected approved Doctor")
    return user["userId"], user["staffId"]


def run(settings, api, confirm):
    confirm("preflight")
    people = {actor: identity(api, actor, "identity") for actor in ACTORS}
    require(len({u[0] for u in people.values()}) == len(ACTORS)
            and len({u[1].upper() for u in people.values()}) == len(ACTORS), "expected six distinct accounts")
    doctor_account, doctor_staff = people["doctor"]
    require(doctor_staff == settings.doctor_staff_id and people["other_doctor"][1] == settings.other_doctor_staff_id,
            "doctor accounts do not match the fixture")

    assignment_id = uuid4()
    scope = str(settings.patient_scope)
    grant_path = f"/api/admin/clinical/patients/{settings.clinical_patient_id}/grants/{doctor_staff}"
    assignment_path = f"/api/clinical/patients/{settings.clinical_patient_id}/imaging-assignments/{assignment_id}"
    studies_path = f"/api/imaging/patients/{settings.viewer_patient_id}/studies"
    image_path = f"{studies_path}/{settings.record_id}/images/{settings.instance_uid}"
    evidence("fixture", f"assignment={assignment_id} scope={scope} record={settings.record_id} instance={settings.instance_uid}")
    evidence("actor-ids", " ".join(f"{actor}={people[actor][0]}" for actor in ACTORS))

    def check_grant(step, method, path, allowed, body=None):
        result = api.check(step, "admin", method, path, 200, body)
        grant = result.get("grant")
        require(result.get("scope") == scope and isinstance(grant, dict) and grant.get("readImaging") is allowed,
                f"{step}: unexpected effective grant or scope")
        return result

    def check_patients(step, actor, expected):
        result = api.check(step, actor, "GET", "/api/imaging/patients", 200)
        patients = result.get("patients")
        require(isinstance(patients, list) and all(isinstance(row, dict) for row in patients), f"{step}: invalid patient list")
        found = any(row.get("patientId") == settings.viewer_patient_id for row in patients)
        require(found is expected and (found or result.get("truncated") is False), f"{step}: fixture visibility inconclusive or incorrect")
        evidence(step, f"{actor} fixture-visible={str(found).lower()}")

    def check_denied(step, actor):
        check_patients(f"{step}.patients", actor, False)
        api.check(f"{step}.studies", actor, "GET", studies_path, 404)
        api.check(f"{step}.image", actor, "GET", image_path, 404)

    for actor in ("doctor", "other_doctor"):
        check_denied("before", actor)
    baseline = check_grant("before.effective-grant", "GET", grant_path, False)
    require(type(baseline.get("revision")) is int, "before.effective-grant: missing revision")

    starts_at = utc_now() - timedelta(seconds=10)
    ends_at = starts_at + timedelta(minutes=settings.duration_minutes)
    terms = {"patientScope": scope, "accountId": doctor_account, "staffId": doctor_staff,
             "permission": "ReadImaging", "startsAt": starts_at.isoformat(), "endsAt": ends_at.isoformat()}
    evidence("assignment-window", f"starts={terms['startsAt']} ends={terms['endsAt']}")
    def advance(step, operation, actor, appointment, revision, status):
        body = {"terms": terms, "expectedRevision": revision, "actorAppointment": str(appointment),
                "recipientAppointment": str(settings.recipient_appointment)}
        if operation == "sponsor":
            body["careNeed"] = "Synthetic staging acceptance: imaging assignment."
        result = api.check(step, actor, "POST", f"{assignment_path}/{operation}", status, body)
        if status == 200:
            require(result.get("assignmentId") == str(assignment_id) and result.get("revision") == revision + 1,
                    f"{step}: wrong assignment or revision")
            evidence(step, f"appointment={appointment} revision={revision + 1}")

    def revoke_and_verify(verified_expiry):
        before_revoke = time.monotonic()
        evidence("revoke.request", f"before-expiry={str(utc_now() < (verified_expiry or ends_at)).lower()}")
        check_grant("revoke", "POST", grant_path + "/revoke", False, {"permission": "ReadImaging", "rotate": False})
        revoke_ack = time.monotonic()
        ack_utc = utc_now()
        try:
            if verified_expiry is not None:
                confirm("cleared")
                observed = time.monotonic()
                evidence("winforms.cleared.operator-confirmed", f"seconds-since-revoke-ack={observed - revoke_ack:.3f} "
                         f"seconds-since-revoke-request={observed - before_revoke:.3f}")
                require(ack_utc < verified_expiry and utc_now() < verified_expiry,
                        "revoke and preview clearance must be confirmed before effective expiry")
        finally:
            require(identity(api, "doctor", "after.same-session.me") == people["doctor"], "after: doctor identity changed")
            check_denied("after.same-session", "doctor")
            check_grant("after.effective-grant", "GET", grant_path, False)

    # Dọn cả khi PUT cũ hoặc bảo trợ timeout sau commit.
    preview_expiry = None
    try:
        api.check("before.legacy-admin-put", "admin", "PUT", grant_path, 403,
                  {"grant": {"readImaging": True, "expiresAt": terms["endsAt"]}, "expectedRevision": baseline["revision"]})
        advance("sponsor", "sponsor", "sponsor", settings.sponsor_appointment, 0, 200)
        advance("invalid.sponsor-self-approval", "approve", "sponsor", settings.sponsor_appointment, 1, 403)
        advance("invalid.recipient-self-approval", "approve", "doctor", settings.recipient_appointment, 1, 403)
        advance("invalid.approver-scope", "approve", "approver", settings.wrong_scope_appointment, 1, 403)
        advance("invalid.stale-revision", "approve", "approver", settings.approver_appointment, 0, 409)
        advance("invalid.activate-before-approval", "activate", "officer", settings.officer_appointment, 1, 403)
        advance("approve", "approve", "approver", settings.approver_appointment, 1, 200)
        advance("invalid.non-officer", "activate", "approver", settings.approver_appointment, 2, 403)
        check_denied("approved-not-active", "doctor")
        advance("activate", "activate", "officer", settings.officer_appointment, 2, 200)
        active_grant = check_grant("activated.effective-grant", "GET", grant_path, True)["grant"]
        try:
            expiry = datetime.fromisoformat(active_grant["expiresAt"].replace("Z", "+00:00"))
        except (KeyError, AttributeError, ValueError):
            raise AcceptanceError("activated.effective-grant: invalid expiry") from None
        require(expiry.utcoffset() == timedelta(0) and utc_now() < expiry <= ends_at,
                "activated.effective-grant: unexpected expiry")
        evidence("activated.effective-expiry", expiry.isoformat())
        check_patients("authorized.patients", "doctor", True)
        studies = api.check("authorized.studies", "doctor", "GET", studies_path, 200).get("studies")
        require(isinstance(studies, list) and any(isinstance(item, dict) and item.get("recordId") == str(settings.record_id)
                and item.get("imageId") == settings.instance_uid for item in studies), "authorized.studies: fixture missing")
        image = api.check("authorized.image", "doctor", "GET", image_path, 200)
        require(image.get("kind") == "Dicom" and image.get("scope") == scope and all(
            isinstance(image.get(key), str) and image[key] for key in ("ciphertext", "nonce", "tag", "wrappedKey")),
            "authorized.image: missing protected DICOM envelope")
        del image
        check_denied("other-doctor", "other_doctor")
        confirm("preview")
        evidence("winforms.preview.operator-confirmed")
        require(utc_now() < expiry, "assignment expired before the planned revoke")
        preview_expiry = expiry
    finally:
        # Nếu lượt bị ngắt ở WinForms, vẫn thử thu hồi bằng admin và xác minh bằng phiên cũ.
        revoke_and_verify(preview_expiry)

    advance("after.replay-activation", "activate", "officer", settings.officer_appointment, 2, 409)
    evidence("acceptance.passed")


class ArgumentParser(argparse.ArgumentParser):
    def error(self, message):
        # Không in giá trị đối số chưa xác thực nếu ai đó nhập nhầm bí mật.
        self.exit(2, "Đối số không hợp lệ. Xem --help.\n")


def parse_arguments():
    parser = ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--origin", required=True, help="Origin HTTPS riêng của staging (kèm cổng nếu có), truy cập được /api/admin.")
    parser.add_argument("--allow-tailnet-http", action="store_true", help="Cho phép HTTP trực tiếp qua IPv4 Tailscale khi staging dùng đường hầm mã hóa.")
    parser.add_argument("--clinical-patient-id", required=True, help="Mã FHIR của bệnh nhân giả cho route clinical/admin.")
    parser.add_argument("--viewer-patient-id", required=True, help="Mã bệnh viện của cùng bệnh nhân giả cho route WinForms.")
    parser.add_argument("--patient-scope", required=True, type=UUID, help="GUID phạm vi của bệnh nhân giả trên HospitalApi.")
    parser.add_argument("--record-id", required=True, type=UUID, help="GUID recordId của lần chụp giả trong danh sách studies.")
    parser.add_argument("--instance-uid", required=True, help="SOP Instance UID của ảnh giả (imageId đầu tiên trên lần chụp).")
    parser.add_argument("--sponsor-appointment", required=True, type=UUID, help="GUID bổ nhiệm sponsor trong phạm vi, có Sponsor và Approve để thử tự duyệt.")
    parser.add_argument("--approver-appointment", required=True, type=UUID, help="GUID bổ nhiệm có Approve của người duyệt độc lập trong phạm vi.")
    parser.add_argument("--wrong-scope-appointment", required=True, type=UUID, help="GUID bổ nhiệm Approve thứ hai của cùng approver, đang hiệu lực ở phạm vi khác.")
    parser.add_argument("--officer-appointment", required=True, type=UUID, help="GUID bổ nhiệm StaffAccessOfficer có Activate trong phạm vi.")
    parser.add_argument("--recipient-appointment", required=True, type=UUID, help="GUID bổ nhiệm lâm sàng của bác sĩ nhận, có Approve để thử tự duyệt.")
    parser.add_argument("--doctor-staff-id", default="BV-DM901", help="Mã nhân viên giả của bác sĩ nhận quyền. Mặc định BV-DM901.")
    parser.add_argument("--other-doctor-staff-id", default="BV-DM902", help="Mã nhân viên giả của bác sĩ đối chứng. Mặc định BV-DM902.")
    parser.add_argument("--duration-minutes", default=30, type=int, help="Số phút của phân công. Bổ nhiệm nhận phải phủ toàn bộ khoảng, tính từ 10 giây trước lúc gửi.")
    args = parser.parse_args()
    try:
        origin = urlsplit(args.origin)
        valid_port = origin.port is None or 1 <= origin.port <= 65535
        private_http = (origin.scheme == "http" and args.allow_tailnet_http and origin.hostname
                        and ip_address(origin.hostname) in ip_network("100.64.0.0/10"))
        valid_origin = ((origin.scheme == "https" or private_http) and origin.hostname and valid_port
                        and origin.username is None and origin.password is None and origin.path in ("", "/")
                        and not origin.query and not origin.fragment)
    except ValueError:
        valid_origin = False
    require(valid_origin, "origin must be HTTPS or explicit direct Tailscale HTTP")
    for identifier in (args.clinical_patient_id, args.viewer_patient_id, args.doctor_staff_id, args.other_doctor_staff_id):
        require(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]{0,127}", identifier), "invalid fixture identifier")
    require(len(args.instance_uid) <= 64 and re.fullmatch(r"[0-9]+(?:\.[0-9]+)+", args.instance_uid), "invalid SOP Instance UID")
    appointments = (args.sponsor_appointment, args.approver_appointment, args.wrong_scope_appointment,
                    args.officer_appointment, args.recipient_appointment)
    require(len(set(appointments)) == len(appointments) and all(value.int for value in (*appointments, args.patient_scope, args.record_id)),
            "expected distinct appointment GUIDs and nonempty fixture GUIDs")
    require(1 <= args.duration_minutes <= 120, "duration must be between 1 and 120 minutes")
    return args


PROMPTS = {
    "preflight": ("Xác nhận origin là staging biệt lập, đúng revision/gói và Phase 2 đang bật. "
                  "Đã seed grant ReadImaging chưa hết hạn từ cấu hình và từ store cũ cho hai bác sĩ demo theo kế hoạch, "
                  "đã lưu bằng chứng seed và chỉ có grant/đề nghị demo được phép thu hồi cho cặp bệnh nhân/bác sĩ nhận. "
                  "Lệnh revoke có phạm vi cả cặp và có thể sửa grant cũ."),
    "preview": ("Dùng WinForms với bác sĩ nhận, mở đúng ảnh giả và để nguyên cửa sổ preview. "
                "Nhập YES để gửi thu hồi ngay, rồi quan sát WinForms mà không bấm hay đăng nhập lại."),
    "cleared": ("Nhập YES ngay khi WinForms tự xóa ảnh và thông tin lần chụp, đồng thời khóa nút mở ảnh. "
                "Nếu không quan sát được đầy đủ, nhập NO."),
}


def confirm(step):
    require(input(PROMPTS[step] + " [YES/NO] ").strip() == "YES", f"{step}: operator did not confirm")


def read_tokens():
    tokens = {}
    # getpass có thể tự chuyển sang nhập hiện chữ khi không có console; dừng trong trường hợp đó.
    with warnings.catch_warnings():
        warnings.simplefilter("error", getpass.GetPassWarning)
        for actor in ACTORS:
            token = os.environ.pop(f"HOSPITAL_PHASE2_TOKEN_{actor.upper()}", None)
            if token is None:
                token = getpass.getpass(f"Bearer token staging ({actor}): ")
            require(re.fullmatch(r"[A-Za-z0-9._~+/=-]+", token), "missing or malformed bearer token")
            tokens[actor] = token
    require(len(set(tokens.values())) == len(ACTORS), "expected six distinct bearer tokens")
    return tokens


def main():
    try:
        settings = parse_arguments()
        run(settings, StageApi(settings.origin, read_tokens()), confirm)
        return 0
    except AcceptanceError as exc:
        evidence("acceptance.failed", str(exc))
    except (EOFError, KeyboardInterrupt, getpass.GetPassWarning):
        evidence("acceptance.aborted", "operator input stopped or secure entry unavailable")
    return 1


if __name__ == "__main__":
    sys.exit(main())

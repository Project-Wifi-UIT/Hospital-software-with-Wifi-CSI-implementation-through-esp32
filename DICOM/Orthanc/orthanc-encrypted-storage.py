"""Orthanc storage callback for CP-ABE protected attachments on a new archive."""

import base64
import hashlib
import hmac
import io
import json
import os
import subprocess
import tempfile
import threading
import uuid
from pathlib import Path

import orthanc
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
from pydicom import dcmread


TOOL = os.environ["HOSPITAL_ABE_TOOL"]
PUBLIC_KEY = os.environ["HOSPITAL_ABE_PUBLIC_KEY"]
ARCHIVE_KEY = Path(os.environ["HOSPITAL_ORTHANC_ARCHIVE_KEY"]).read_bytes()
PATIENTS = Path(os.environ["HOSPITAL_CLINICAL_ACCESS_FILE"])
STORAGE = Path(os.environ["HOSPITAL_ORTHANC_ENVELOPES"])
MAX_ATTACHMENT = 32 * 1024 * 1024
EMPTY_SCOPE = uuid.UUID(int=0).hex
ORTHANC_ID = r"[0-9a-f]{8}(?:-[0-9a-f]{8}){4}"
STORAGE_LOCK = threading.RLock()


def encode(value):
    return base64.b64encode(value).decode("ascii")


def decode(value):
    return base64.b64decode(value, validate=True)


def abe(command, data, **fields):
    args = [TOOL, command]
    if command == "wrap-archive":
        args.append(PUBLIC_KEY)
    result = subprocess.run(args, input=json.dumps({"data": encode(data), **fields}).encode("utf-8"),
                            stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=15, check=False)
    if result.returncode != 0:
        raise RuntimeError("CP-ABE operation failed")
    return decode(json.loads(result.stdout))


def resolve_patient(payload):
    patient_id = str(dcmread(io.BytesIO(payload), stop_before_pixels=True, specific_tags=["PatientID"]).PatientID)
    patients = json.loads(PATIENTS.read_text(encoding="utf-8-sig"))["Clinical"]["Patients"]
    matches = [patient for patient in patients if patient.get("DicomPatientId") == patient_id]
    if not patient_id or len(matches) != 1:
        raise ValueError("DICOM patient has no unique clinical mapping")
    scope = uuid.UUID(hex=matches[0]["Scope"]).hex
    if scope == EMPTY_SCOPE or sum(p.get("Scope", "").lower() == scope for p in patients) != 1:
        raise ValueError("DICOM patient scope is invalid")
    return scope


def associated_data(identifier, scope, kind, version):
    if version == 0:
        return f"hospital-clinical-v1\n{kind}\n{identifier}\n{scope}".encode("utf-8")
    return f"hospital-clinical-v2\n{kind}\n{identifier}\n{scope}\n{version}".encode("utf-8")


def path_for(identifier):
    return STORAGE / f"{uuid.UUID(identifier).hex}.json"


def seal(identifier, scope, kind, version, payload):
    key, nonce = AESGCM.generate_key(bit_length=256), os.urandom(12)
    sealed = AESGCM(key).encrypt(nonce, payload, associated_data(identifier, scope, kind, version))
    wrapped = abe("wrap-archive", key, scope=scope if kind == "Dicom" else "", kind=kind, policyVersion=version)
    return {"id": str(uuid.UUID(hex=identifier)), "scope": str(uuid.UUID(hex=scope)), "kind": kind,
            "nonce": encode(nonce), "ciphertext": encode(sealed[:-16]), "tag": encode(sealed[-16:]),
            "wrappedKey": encode(wrapped), "policyVersion": version}


def atomic_write(path, contents, replace):
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=STORAGE, delete=False) as stream:
        temporary = Path(stream.name)
        try:
            json.dump(contents, stream, separators=(",", ":"))
            stream.flush()
            os.fsync(stream.fileno())
            stream.close()
            if replace:
                os.replace(temporary, path)
            else:
                os.link(temporary, path)
        finally:
            stream.close()
            temporary.unlink(missing_ok=True)


def policy_path(scope):
    return STORAGE / f"policy-{scope}.version"


def current_policy(scope):
    path = policy_path(scope)
    return int(path.read_text()) if path.exists() else 0


def create(identifier, content_type, payload):
    if len(payload) > MAX_ATTACHMENT:
        raise ValueError("Orthanc attachment exceeds the configured demo limit")
    identifier = uuid.UUID(identifier).hex
    scope, kind = (resolve_patient(payload), "Dicom") if content_type == orthanc.ContentType.DICOM else (EMPTY_SCOPE, "OrthancAttachment")
    with STORAGE_LOCK:
        envelope = seal(identifier, scope, kind, current_policy(scope), payload)
        atomic_write(path_for(identifier), envelope, False)


def open_attachment(envelope):
    key = abe("unwrap", decode(envelope["wrappedKey"]), privateKey=encode(ARCHIVE_KEY))
    aad = associated_data(uuid.UUID(envelope["id"]).hex, uuid.UUID(envelope["scope"]).hex, envelope["kind"], envelope.get("policyVersion", 0))
    return AESGCM(key).decrypt(decode(envelope["nonce"]), decode(envelope["ciphertext"]) + decode(envelope["tag"]), aad)


def read(identifier, content_type):
    envelope = json.loads(path_for(identifier).read_bytes())
    identifier = uuid.UUID(identifier).hex
    kind = "Dicom" if content_type == orthanc.ContentType.DICOM else "OrthancAttachment"
    if uuid.UUID(envelope["id"]).hex != identifier or envelope["kind"] != kind:
        raise ValueError("Orthanc attachment binding mismatch")
    return open_attachment(envelope)


def remove(identifier, content_type):
    with STORAGE_LOCK:
        path_for(identifier).unlink(missing_ok=True)


def export_envelope(output, uri, **request):
    if request["method"] != "GET":
        output.SendMethodNotAllowed("GET")
        return
    instance_id = request["groups"][0]
    info = json.loads(orthanc.RestApiGet(f"/instances/{instance_id}/attachments/dicom/info"))
    output.AnswerBuffer(path_for(info["Uuid"]).read_bytes(), "application/json")


def verify_original(output, uri, **request):
    if request["method"] != "POST":
        output.SendMethodNotAllowed("POST")
        return
    try:
        body = json.loads(request["body"])
        scope = uuid.UUID(body["scope"]).hex
        digest = bytes.fromhex(body["sha256"])
        if scope == EMPTY_SCOPE or len(digest) != 32:
            raise ValueError()
    except (KeyError, TypeError, ValueError):
        output.SendHttpStatusCode(400)
        return

    instance_id = request["groups"][0]
    info = json.loads(orthanc.RestApiGet(f"/instances/{instance_id}/attachments/dicom/info"))
    identifier = uuid.UUID(info["Uuid"]).hex
    envelope = json.loads(path_for(identifier).read_bytes())
    if (uuid.UUID(envelope["id"]).hex != identifier or envelope["kind"] != "Dicom" or
            uuid.UUID(envelope["scope"]).hex != scope):
        output.SendHttpStatusCode(404)
        return
    if not hmac.compare_digest(hashlib.sha256(open_attachment(envelope)).digest(), digest):
        output.SendHttpStatusCode(409)
        return
    output.SendHttpStatusCode(204)


def rotate(output, uri, **request):
    if request["method"] != "POST":
        output.SendMethodNotAllowed("POST")
        return
    try:
        body = json.loads(request["body"])
        scope = uuid.UUID(body["scope"]).hex
        version = body["policyVersion"]
        if scope == EMPTY_SCOPE or type(version) is not int or not 0 < version <= 2147483647:
            raise ValueError()
    except (KeyError, TypeError, ValueError):
        output.SendHttpStatusCode(400)
        return

    with STORAGE_LOCK:
        actual_version = current_policy(scope)
        if version > actual_version:
            atomic_write(policy_path(scope), version, True)
        target = max(version, actual_version)
        changed = 0
        complete = True
        for path in STORAGE.glob("*.json"):
            envelope = json.loads(path.read_bytes())
            if envelope["kind"] != "Dicom" or uuid.UUID(envelope["scope"]).hex != scope or envelope.get("policyVersion", 0) >= target:
                continue
            if changed == 8:
                complete = False
                break
            identifier = uuid.UUID(envelope["id"]).hex
            if path != path_for(identifier):
                raise ValueError("Orthanc attachment binding mismatch")
            atomic_write(path, seal(identifier, scope, "Dicom", target, open_attachment(envelope)), True)
            changed += 1
    output.AnswerBuffer(json.dumps({"complete": complete}).encode(), "application/json")


configuration = json.loads(orthanc.GetConfiguration())
if configuration.get("StorageCompression", False):
    raise RuntimeError("Set StorageCompression to false for encrypted Orthanc storage")
if (not configuration.get("AuthenticationEnabled") or "hospital-api" not in configuration.get("RegisteredUsers", {}) or
        not any(Path(script).name == "orthanc-clinical-gateway.lua" for script in configuration.get("LuaScripts", []))):
    raise RuntimeError("Configure authenticated Orthanc access and a separate hospital-api user")
STORAGE.mkdir(mode=0o700, parents=True, exist_ok=True)
orthanc.RegisterStorageArea(create, read, remove)
orthanc.RegisterRestCallback(rf"/hospital-envelopes/instances/({ORTHANC_ID})", export_envelope)
orthanc.RegisterRestCallback(rf"/hospital-envelopes/instances/({ORTHANC_ID})/verify", verify_original)
orthanc.RegisterRestCallback("/hospital-envelopes/rotation", rotate)

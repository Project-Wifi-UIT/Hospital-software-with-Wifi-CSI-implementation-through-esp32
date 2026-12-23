"""Read-only reviewed windows under the dataset owner's existing exclusive lock."""
from hashlib import sha256
import json
from time import monotonic

from datasets import reviewed, selection_version, summaries
from journal import SECOND, completed, links, preflight, reader
from study_access import Study, Rejected, ReviewChanged, checked_file, decode, require


def approvals(study, split):
    """Recheck authorization of already evaluated bytes without running a predictor."""
    if split == "train" or len(study.sessions) != 3 or "result.json" not in study.digests:
        return {}
    hashes = [study.digests[s + ".json"] for s in study.api.SPLITS]
    approved = {}
    for version, name in (("v1", "result.json"), ("v2", "motion-v2.json")):
        if name not in study.digests or (split == "check-v2" and version == "v1"):
            continue
        study.check()
        try:
            review = study.reviewed(version, hashes)
        except ReviewChanged:
            raise  # A changed file invalidates the entire page, even on a transient replacement.
        except Rejected:
            if study.review_digest is None:
                return {}  # No review file for this request.
            continue  # No comparison grant. A cached track must then fail closed.
        model = decode(study.pin(name))["model"]
        fields = ("validation_correct", "k") if version == "v1" else (
            "motion_validation", "posture_validation", "posture_enabled")
        if all(review.get(field) == model[field] for field in fields) and (
                version == "v1" or review["posture_enabled"] is model["posture_enabled"]):
            approved[version] = study.digests[name]
    return approved


def evidence(study, scope, sessions):
    """Hash exactly the completed batch records used by journal.links.

    Only a digest survives the request. Re-read packet bytes even if a file's
    length and timestamps are unchanged. Never scan unrelated sessions.
    """
    digest = sha256()
    deadline = monotonic() + .25
    preflight(study)
    with reader(study) as db:
        for session in sessions:
            sid = session["session"]
            completed(db, sid)
            hashes = sorted({h for row in session["rows"] for h in row.get("hashes", ())})
            for index in range(0, len(hashes), 512):
                batch = hashes[index:index + 512]
                marks = ",".join("?" for _ in batch)
                records = db.execute(f"""SELECT receiver_id,boot_id,rx_seq_start,rx_seq_end,
                    file_relpath,payload_sha256,details FROM batches
                    WHERE session_id=? AND payload_sha256 IN ({marks}) ORDER BY payload_sha256""",
                                     (sid, *batch))
                for expected, record in zip(batch, records, strict=True):
                    scope.poll()
                    if monotonic() >= deadline:
                        study.check()
                        deadline = monotonic() + .25
                    path = record["file_relpath"]
                    require(record["payload_sha256"] == expected and path.startswith("lan/") and
                            path in scope.files and path.endswith("-" + expected + ".bin"))
                    require(sha256(checked_file(study.root / path)).hexdigest() == expected)
                    digest.update(json.dumps(tuple(record), allow_nan=False).encode())
    return digest.digest()


def windows(sources, scope, data, owner):
    from vision_csi import room_study
    require(not scope.withdrawn, "withdrawn")
    study = Study(scope.root, scope.key, room_study)
    scope.idle()
    sessions = reviewed(study, scope)
    require(selection_version(scope, study) == data["version"])
    split, offset = data["split"], data["offset"]
    if split == "check-v2":
        require("check-v2-reviewed.json" in scope.files, "unavailable")
    selected = next((s for s in sessions if s["split"] == split), None)
    require(selected is not None, "unavailable")
    rows = sorted(selected["rows"], key=lambda row: row["start_us"])
    origin = rows[0]["start_us"]
    require(offset < len(rows) and rows[-1]["start_us"] - origin < room_study.LIFE * SECOND,
            "invalid_request")

    # Tie full feature reconciliation to exact reviewed bytes on this pipe.
    # Subsequent pages still verify every payload and the entire journal input,
    # but only recompute features for the requested windows.
    proof = (data["id"], data["version"], evidence(study, scope, sessions))
    if owner.replay_proof and owner.replay_proof[:2] == proof[:2]:
        require(owner.replay_proof == proof)
    else:
        summaries(study, scope, sessions)
        require(evidence(study, scope, sessions) == proof[2])
    study.check()
    page = []
    with reader(study) as db:
        completed(db, selected["session"])
        for row in rows[offset:offset + data["limit"]]:
            scope.poll()
            study.check()
            start = row["start_us"]
            measured = "features" in row
            samples = links(db, study, start, row) if measured else []
            page.append(dict(elapsedUs=start - origin, measured=measured,
                             actual=row["label"], links=samples))

    models = approvals(study, split)
    sources.verify()
    scope.unchanged()
    require(selection_version(scope, study) == data["version"])
    study.check()
    scope.poll()
    owner.replay_proof = proof
    return dict(id=data["id"], version=data["version"], split=split, offset=offset,
                total=len(rows), models=models, windows=page)

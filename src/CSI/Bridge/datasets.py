"""Offline v1. Reviewed summaries and window pages. See Datasets/Protocol.md."""
from contextlib import nullcontext
from hashlib import sha256
import json
import math
import os
from pathlib import Path
import re
import time

from calibration_review import install
from dataset_storage import inventory, MAX_STUDIES, pinned, Scope, SUMMARY, TEMP
from journal import completed, links, preflight, reader
from study_access import checked_file, decode, finite, identity, optional, Rejected, require, Study

GRANTS = Path(__file__).with_name("dataset-export-grants.json")


def granted(token, version):
    try:
        entries = decode(checked_file(GRANTS, 65536))
        return (type(entries) is list and all(type(e) is dict and
                e.keys() == {"id", "version", "export"} and type(e["export"]) is bool
                for e in entries) and [e for e in entries if e["id"] == token] ==
                [dict(id=token, version=version, export=True)])
    except Exception:
        return False


def validate(mode, name, data):
    require(mode == "offline")
    fields = set()
    if name != "datasetList":
        fields.update(("id", "version"))
    if name in ("datasetList", "datasetDetails"):
        fields.update(("offset", "limit"))
    elif name == "replayWindows":
        fields.update(("split", "consent", "offset", "limit"))
    elif name == "modelEvaluate":
        fields.update(("model", "split", "consent"))
    else:
        fields.add("confirm")
    if name == "datasetDetails" and type(data) is dict and "models" in data:
        fields.update(("split", "models"))
        models = data["models"]
        split = data.get("split")
        require(split in ("validation", "test", "check-v2") and type(models) is dict and
                1 <= len(models) <= 2 and models.keys() <= {"v1", "v2"} and
                (split != "check-v2" or "v1" not in models) and
                all(type(h) is str and re.fullmatch("[0-9a-f]{64}", h) for h in models.values()),
                "invalid_request")
    require(type(data) is dict and data.keys() == fields, "invalid_request")
    if "id" in fields:
        for field in ("id", "version"):
            require(type(data[field]) is str and re.fullmatch("[0-9a-f]{64}", data[field]),
                    "invalid_request")
    if name == "replayWindows":
        require(data["consent"] is True)
        require(data["split"] in ("train", "validation", "test", "check-v2") and
                type(data["offset"]) is int and 0 <= data["offset"] < 4096 and
                type(data["limit"]) is int and 1 <= data["limit"] <= 128, "invalid_request")
    elif name == "modelEvaluate":
        require(data["consent"] is True)
        require(data["model"] in ("v1", "v2") and
                (data["split"] in ("validation", "test") or
                 data["model"] == "v2" and data["split"] == "check-v2"), "invalid_request")
    elif "offset" in fields:
        studies = name == "datasetList"
        require(type(data["offset"]) is int and 0 <= data["offset"] < (MAX_STUDIES if studies else 4)
                and type(data["limit"]) is int and 1 <= data["limit"] <= (8 if studies else 4),
                "invalid_request")
    else:
        require(data["confirm"] == ("EXPORT_SUMMARY" if name == "datasetExport" else "DELETE_STUDY"))


def validate_scored(check, source_hashes, session, api):
    """Validate the saved report's shape and alignment without running a detector."""
    from vision_csi import room_v2
    require(check.keys() == {"version", "sources", "report"} and
            check["version"] == room_v2.VERSION and check["sources"] == source_hashes)
    report = check["report"]
    require(report.keys() == {"counts", "predictions"} and
            report["counts"].keys() == set(api.ACTIONS))
    rows = sorted((r for r in session["rows"] if r["label"] is not None),
                  key=lambda r: r["start_us"])
    totals = api.decisions(rows)
    for action, counts in report["counts"].items():
        fields = {"n", "single", "correct", "unsure", "false_motion"}
        if action in room_v2.STATIC:
            fields.update(("posture_named", "posture_correct"))
        require(counts.keys() == fields and counts["n"] == totals[action] and
                all(type(n) is int and 0 <= n <= totals[action] for n in counts.values()))
    require(type(report["predictions"]) is list and len(report["predictions"]) == len(rows))
    for row, point in zip(rows, report["predictions"], strict=True):
        require(point.keys() == {"end", "state", "raw", "links", "margin", "actual"} and
                type(point["end"]) is int and point["end"] == row["start_us"] // 1000000 + 1 and
                point["actual"] == row["label"] and point["raw"] in ("stationary", "moving") and
                point["state"] in ("uncertain", "stationary", "moving", *room_v2.STATIC) and
                finite(point["margin"]) and point["margin"] >= 0 and
                point["links"] == [row["features"][16], row["features"][33]] and
                all(map(finite, point["links"])))


def reviewed(study, scope):
    sessions = list(study.sessions)
    ordered = [study.digests[s + ".json"] for s in study.api.SPLITS[:len(sessions)]]
    for name in ("result.json", "motion-v2.json", "check-v2.json", "check-v2-reviewed.json"):
        if name not in scope.files:
            continue
        study.check()
        require(len(ordered) == 3)
        data = decode(study.pin(name))
        scored = name == "check-v2.json"
        if not scored:
            require(data["sources"] == ordered)
        if scored or name == "check-v2-reviewed.json":
            require(not {"check-v2.json", "check-v2-reviewed.json"} <= scope.files.keys())
            require(data["approval"] == "REVIEWED" and
                    data["permissions"] == ["CSI", "CAMERA", "EVALUATE"] and
                    data["session"].keys() == {"session", "rows"})
            sessions.append(dict(**data["session"], split="check-v2", reviewed=data["reviewed"],
                                 version=1, clock="host monotonic receipt, uncalibrated"))
            study.validate_sessions(sessions)
            if scored:
                require(data.keys() == {"approval", "permissions", "reviewed", "session", "check"})
                validate_scored(data["check"], ordered, sessions[-1], study.api)
            else:
                require(type(data["version"]) is int and data["version"] == 1)
    return sessions


def summaries(study, scope, sessions=None):
    if sessions is None:
        sessions = reviewed(study, scope)
    result = []
    if sessions:
        preflight(study)
        with reader(study) as db:
            for session in sessions:
                sid = session["session"]
                completed(db, sid)
                rows = session["rows"]
                counts = study.api.decisions(rows)
                measured = 0
                for row in rows:
                    scope.poll()
                    study.check()
                    if "features" in row:
                        links(db, study, row["start_us"], row)
                        measured += 1
                if session["split"] == "check-v2" and "check-v2.json" in scope.files:
                    continue  # Verified provenance only. Never expose scored rows as a reviewed split.
                result.append(dict(split=session["split"], permission="evaluate"
                                   if session["split"] == "check-v2" else "train",
                                   windows=len(rows), measured=measured,
                                   standing=counts["standing"], sitting=counts["sitting"],
                                   walking=counts["walking"]))
    return result


def selection_version(scope, study):
    return sha256((scope.version + json.dumps(study.digests, sort_keys=True)).encode()).hexdigest()


def check_models(study, request):
    from replay import approvals
    current = approvals(study, request["split"])
    require(all(current.get(key) == digest for key, digest in request["models"].items()))
    study.check()


def inspect(token, scope, request=None):
    from vision_csi import room_study
    item = dict(id=token, version=scope.version, state="denied", daysLeft=None, export=False, sessions=[])
    if scope.withdrawn:
        item.update(state="withdrawn")
        return item
    created = float(checked_file(scope.root / "created", 128))
    require(finite(created) and 0 < created <= time.time())
    expires = created + room_study.LIFE
    if time.time() >= expires:
        item.update(state="expired", daysLeft=0)
        return item
    try:
        scope.idle()
        study = Study(scope.root, scope.key, room_study)
        sessions = summaries(study, scope)
        if request and "models" in request:
            require(any(row["split"] == request["split"] for row in sessions))
            check_models(study, request)
        scope.unchanged()
        study.check()
        version = selection_version(scope, study)
        item.update(state="verified" if sessions else "unreviewed", version=version,
                    daysLeft=math.ceil((expires - time.time()) / 86400),
                    export=bool(sessions) and granted(token, version), sessions=sessions)
    except Rejected as exc:
        if exc.args[0] in ("study_busy", "cancelled", "expired", "withdrawn"):
            raise
    except Exception:
        # Damaged/revoked evidence is never partially returned.
        pass
    return item


def export(scope, item, sources, gate):
    require(item["state"] == "verified" and item["export"])
    require(SUMMARY not in scope.files and TEMP not in scope.files, "already_done")
    raw = json.dumps(dict(v=1, sessions=item["sessions"]), sort_keys=True).encode()
    temp = scope.root / TEMP
    scope.check()
    with temp.open("xb") as handle:
        key = os.fstat(handle.fileno())
        handle.write(raw)
        handle.flush()
        os.fsync(handle.fileno())
    try:
        refreshed = Scope(scope.root, scope.key, scope.poll)
        require(inspect(item["id"], refreshed) == item)
        sources.verify()
        refreshed.unchanged()
        require(checked_file(temp) == raw)
        from vision_csi import room_study
        room_study.check(scope.root)
        require(granted(item["id"], item["version"]))
        scope.check()
        with gate:
            # Serialize the final commit with cancel, drain and session close.
            scope.poll()
            install(temp, scope.root / SUMMARY)
    except Exception:
        if identity(scope.root) == scope.key and os.path.samestat(key, temp.lstat()):
            temp.unlink()
        raise


def execute(sources, name, data, poll, gate, session=None):
    sources.verify()
    parent = sources.root / "recordings"
    if name in ("modelEvaluate", "replayWindows"):
        # An existing selection has already acquired the parent lock during inventory.
        from research_sources import canonical
        require(optional(canonical(parent) / ".s3-pilot.lock"))
    with inventory(parent, poll) as roots:
        listing = name == "datasetList"
        offset = data.get("offset", 0)
        if listing:
            tokens = list(roots)[offset:offset + data["limit"]]
        else:
            require(data["id"] in roots)
            tokens = [data["id"]]
        items = []
        snapshots = []
        for token in tokens:
            root, key = roots[token]
            with pinned(root) as current:
                require(current == key)
                scope = Scope(root, key, poll)
                with pinned(root / "lan") if scope.lan else nullcontext():
                    if name == "modelEvaluate":
                        from evaluation import evaluate
                        return evaluate(sources, scope, data)
                    if name == "replayWindows":
                        from replay import windows
                        return windows(sources, scope, data, session)
                    item = inspect(token, scope, data) if "models" in data else inspect(token, scope)
                    if listing:
                        items.append(item)
                        snapshots.append(scope)
                        continue
                    require(item["version"] == data["version"])
                    if name == "datasetDetails":
                        sessions = item["sessions"]
                        return dict(item, total=len(sessions), sessions=sessions[offset:offset + data["limit"]])
                    if name == "datasetExport":
                        export(scope, item, sources, gate)
                        return None
                scope.erase()
            scope.finish()
            return None
        # An earlier page member can expire or be revoked while a later
        # member's journal is being checked.
        from vision_csi import room_study
        for scope, item in zip(snapshots, items, strict=True):
            with pinned(scope.root):
                scope.unchanged()
                if item["state"] in ("verified", "unreviewed"):
                    room_study.check(scope.root)
                    item["export"] &= granted(item["id"], item["version"])
        poll()
        return dict(total=len(roots), items=items)


def dispatch(session, msg, cancelled):
    def poll():
        require(not cancelled.is_set() and not session.closed, "cancelled")

    try:
        name, data = msg["name"], msg["data"]
        validate(session.mode, name, data)
        poll()
        if session.stream:
            require(not session.stream.cleanup_error, "unavailable")
            require(not session.stream.is_alive(), "busy")
        return session.reply(msg, data=execute(session.sources, name, data, poll, session.cv, session))
    except Rejected as exc:
        return session.reply(msg, exc.args[0])
    except Exception:
        return session.reply(msg, "denied")

"""Blind review, provenance checks and write-once publication under the pilot lock."""
import ctypes
import json
import os
import time

from study_access import checked_file, optional, require


def check_split(owner):
    study = owner.study
    splits = study.api.SPLITS
    require(owner.split == (*splits, "check-v2")[len(study.sessions)], "denied")
    for name in (*splits[len(study.sessions):], "check-v2", "check-v2-reviewed"):
        require(not optional(study.root / (name + ".json")), "already_done")
    if owner.split == "check-v2":
        # Validate the independent frozen baseline without scoring this round.
        study.frozen("v2")


def candidate(owner, rows):
    from vision_csi import room_v2
    study = owner.study
    used = {h for session in study.sessions for r in session["rows"] for h in r.get("hashes", ())}
    for row in rows:
        action = row["cue"]
        expected = "moving" if action == "walking" else action
        if "features" in row:
            require(not used.intersection(row["hashes"]))
            if row["visual"]["candidate"] == expected:
                row["label"] = action
    # eligible checks distinct session IDs, six usable seconds per action,
    # non-overlapping provenance and valid CSI-only features. No model calls.
    session = dict(session=owner.sid, rows=rows)
    list(room_v2.eligible([*study.sessions, session]))
    owner.verify([*study.sessions, session])
    reviewed = time.time()
    require(reviewed >= (study.sessions[-1]["reviewed"] if study.sessions else study.created))
    if owner.split == "check-v2":
        # check-v2.json is reserved by room_v2.verify for a *scored* result.
        return "check-v2-reviewed", dict(version=1, session=session, reviewed=reviewed,
            sources=[study.digests[s + ".json"] for s in study.api.SPLITS],
            approval="REVIEWED", permissions=["CSI", "CAMERA", "EVALUATE"])
    return owner.split, dict(**session, split=owner.split, approval="REVIEWED",
        permissions=["CSI", "CAMERA", "TRAIN"], clock="host monotonic receipt, uncalibrated",
        version=1, reviewed=reviewed)


def install(temp, path):
    # Same directory. MOVEFILE_WRITE_THROUGH only, never REPLACE_EXISTING.
    if not ctypes.windll.kernel32.MoveFileExW(str(temp), str(path), 8):
        raise OSError()


def publish(owner, rows):
    owner.check()
    owner.sources.verify()
    check_split(owner)
    name, data = candidate(owner, rows)
    raw = json.dumps(data, allow_nan=False, sort_keys=True).encode()
    require(len(raw) <= 1 << 20)
    root = owner.study.root
    path = root / (name + ".json")
    # Interrupted writes have no recognized split name. Never resume or
    # promote a leftover, even when it contains an entire reviewed document.
    temp = root / (".calibration-" + owner.key + ".pending")
    owner.check()
    with temp.open("xb") as handle:
        handle.write(raw)
        handle.flush()
        os.fsync(handle.fileno())
    owner.check()
    check_split(owner)
    require(checked_file(temp) == raw)
    owner.check()
    with owner.session.cv:
        owner.authorize()
        install(temp, path)
        owner.published = True

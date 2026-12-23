"""Disposable, deterministic CSI and frozen test doubles. No review files."""
from hashlib import sha256
import json
from pathlib import Path
import sys
import time
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Collector"))
from fixture import prepare, journal, ResearchSources
import study_access


def create(source, base):
    root = prepare(source, base)
    sources = ResearchSources(base)
    sources.verify()
    from vision_csi import room_study as api, room_v2
    for split in api.SPLITS:
        journal(root, split=split, replay_cases=split == "test")
    hashes = [sha256((root / (s + ".json")).read_bytes()).hexdigest() for s in api.SPLITS]
    train = [row for row in api.load(root)[0]["rows"] if row["label"]]
    model = dict(k=3, scale=[1.] * 34, center=[0.] * 34, radius=1.,
                 samples=[row["features"] for row in train], targets=[row["label"] for row in train],
                 validation_correct={"3": 18, "5": 18, "9": 18})
    api.save(root / "result.json", dict(model=model, sources=hashes))
    # All static vectors have zero spread and every walking vector is identical.
    spread = next(r["features"][16] for r in train if r["label"] == "walking")
    gated = dict(scale=[1., 1.], centers=[[0., 0.], [0., 0.]], threshold=spread/2, half_gap=spread/2,
                 motion_validation={a: [6, 6] for a in api.ACTIONS}, posture_enabled=False,
                 posture_validation={a: [0, 6] for a in room_v2.STATIC})
    api.save(root / "motion-v2.json", dict(model=gated, sources=hashes, version=room_v2.VERSION))

    def fresh(root, split, sid, rows):
        api.save(root / "check-v2-reviewed.json",
                 dict(version=1, session=dict(session=sid, rows=rows), reviewed=time.time(),
                      sources=hashes, approval="REVIEWED", permissions=["CSI", "CAMERA", "EVALUATE"]))

    with patch.object(api, "SPLITS", (*api.SPLITS, "check-v2")), patch.object(api, "approve", fresh):
        journal(root, split="check-v2", replay_cases=True)
    return root, sources


def mock_review(root):
    original = (root / "result.json").read_bytes()
    motion = (root / "motion-v2.json").read_bytes()
    result = json.loads(original)
    v2 = json.loads(motion)["model"]
    common = dict(approved=True, sources=result["sources"], result=sha256(original).hexdigest())
    return json.dumps([
        dict(**common, version="v1", k=3, validation_correct=result["model"]["validation_correct"]),
        dict(**common, version="v2", motion=sha256(motion).hexdigest(),
             motion_validation=v2["motion_validation"], posture_enabled=v2["posture_enabled"],
             posture_validation=v2["posture_validation"])
    ]).encode()


def install(review):
    read, exists = study_access.checked_file, study_access.optional

    def checked(path, *args):
        return review() if path == study_access.REVIEWS else read(path, *args)

    def optional(path, *args):
        return path == study_access.REVIEWS or exists(path, *args)

    return patch.multiple(study_access, checked_file=checked, optional=optional)


if __name__ == "__main__":
    create(Path(sys.argv[1]), Path(sys.argv[2]))

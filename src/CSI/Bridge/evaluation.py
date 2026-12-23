"""Explicit, read-only evaluation inside the dataset owner's exclusive lock."""
from time import monotonic

from datasets import reviewed, selection_version, summaries
from journal import SECOND
from study_access import Study, require


def evaluate(sources, scope, data):
    from vision_csi import room_study
    require(not scope.withdrawn, "withdrawn")
    study = Study(scope.root, scope.key, room_study)
    scope.idle()
    sessions = reviewed(study, scope)
    require(selection_version(scope, study) == data["version"])
    split = data["split"]
    if split == "check-v2":
        require("check-v2-reviewed.json" in scope.files, "unavailable")
    selected = next((s for s in sessions if s["split"] == split), None)
    require(selected and len(study.sessions) == 3, "unavailable")
    version = data["model"]
    artifact = "result.json" if version == "v1" else "motion-v2.json"
    require("result.json" in scope.files and artifact in scope.files, "unavailable")

    def check():
        scope.poll()
        study.check()

    def verify():
        check()
        summaries(study, scope, sessions)
        sources.verify()
        scope.unchanged()
        require(selection_version(scope, study) == data["version"])
        check()

    # Validation can take longer than the drain watchdog. Poll before every
    # prediction, but rehash the pinned study and review on a monotonic schedule.
    next_check = 0

    def validation_poll():
        nonlocal next_check
        scope.poll()
        if monotonic() >= next_check:
            study.check()
            scope.poll()
            next_check = monotonic() + 0.25

    verify()
    model = study.frozen(version, validation_poll=validation_poll)
    # frozen() re-reads artifacts. Bind even those reads to the selected bytes.
    require(selection_version(scope, study) == data["version"])
    check()
    result = score(data, model, selected["rows"], check)
    result.update(id=data["id"], modelHash=study.digests[artifact], v=1)
    verify()
    return result


def score(data, model, rows, check):
    from vision_csi import room_model, room_v2

    version = data["model"]
    detector = room_v2.Detector(model) if version == "v2" else None
    enabled = model["posture_enabled"] if detector else None
    provenance = dict(model=version, split=data["split"], datasetVersion=data["version"])

    def task(name, labels):
        return dict(**provenance, task=name, labels=labels, matrix=[[0]*len(labels) for _ in labels],
                    abstained=[0]*len(labels), excluded=0, history=[])

    primary = task("motion", ("stationary", "moving")) if detector else task("activity", room_model.ACTIONS)
    tasks = [primary]
    if enabled:
        tasks.append(task("posture", room_v2.STATIC))

    def record(target, state, actual, elapsed):
        target["history"].append(dict(elapsedUs=elapsed, task=target["task"], model=version,
                                      state=state, actual=actual))
        if actual is None:
            target["excluded"] += 1
            return
        index = target["labels"].index(actual)
        if state in ("uncertain", "unavailable"):
            target["abstained"][index] += 1
        else:
            target["matrix"][index][target["labels"].index(state)] += 1

    ordered = sorted(rows, key=lambda r: r["start_us"])
    for row in ordered:
        check()
        start = row["start_us"]
        elapsed = start - ordered[0]["start_us"]
        # Keep the inference boundary independent of review, cue and visual fields.
        sample = {k: row[k] for k in ("features", "session", "boots")} if "features" in row else None
        if detector:
            state = detector.step(start // SECOND + 1, sample)["state"]
            action = row["label"]
            motion = "stationary" if state in room_v2.STATIC else state
            actual = None if action is None else "moving" if action == "walking" else "stationary"
            record(primary, motion, actual, elapsed)
            if enabled:
                pose = "uncertain" if state in ("stationary", "moving") else state
                record(tasks[1], pose, action if action in room_v2.STATIC else None, elapsed)
        else:
            state = room_model.predict(model, sample["features"]) if sample else "unavailable"
            record(primary, state, row["label"], elapsed)

    return dict(**provenance, modelVersion=room_v2.VERSION if detector else "knn-34-v1",
                windows=len(rows), postureEnabled=enabled, evaluations=tasks)

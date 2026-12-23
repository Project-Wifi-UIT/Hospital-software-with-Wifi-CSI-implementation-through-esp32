"""Study ownership, review evidence and retention checks shared by stream consumers."""
from contextlib import contextmanager, ExitStack
from hashlib import sha256
import json
import math
import os
from pathlib import Path
import re
import time

from research_sources import canonical, safe

# Independently provisioned alongside the trusted bridge. Never search a study,
# accept caller-supplied approvals or generate an approval from a candidate.
REVIEWS = Path(__file__).with_name("reviewed-models.json")


class Rejected(Exception):
    pass


class ReviewChanged(Rejected):
    """An existing review pin failed. No earlier grant can be released."""


def require(condition, code="denied"):
    if not condition:
        raise Rejected(code)


def unique(fields):
    result = dict(fields)
    require(len(result) == len(fields))
    return result


def decode(raw):
    return json.loads(raw, object_pairs_hook=unique, parse_constant=lambda _: require(False))


def finite(value):
    return type(value) in (float, int) and math.isfinite(value)


def checked_file(path, limit=1 << 20):
    require(safe(path).st_size <= limit)
    with path.open("rb") as handle:
        raw = handle.read(limit + 1)
    require(len(raw) <= limit)
    return raw


def optional(path, directory=False):
    try:
        safe(path, directory)
        return True
    except FileNotFoundError:
        return False


def identity(root):
    info = safe(root, True)
    return info.st_dev, info.st_ino


@contextmanager
def ownership(parent, selected, *, create=False, authorize=None):
    from vision_csi import room_study
    root = Path(selected)
    require(root.is_absolute() and root.parent == parent and not root.is_reserved()
            and not root.name.endswith((" ", ".")) and ":" not in root.name)
    if os.name == "nt":
        import ctypes
        require(ctypes.windll.kernel32.GetDriveTypeW(root.anchor) in (2, 3, 6))
    if create:
        canonical(parent.parent)
        authorize()
        parent.mkdir(exist_ok=True)
        require(not optional(canonical(parent) / root.name, True))
    else:
        canonical(root)
    parent_key = identity(canonical(parent))
    key = None if create else identity(root)
    optional(parent / ".s3-pilot.lock")
    with ExitStack() as stack:
        try:
            stack.enter_context(room_study.exclusive(root))
        except PermissionError:
            raise Rejected("study_busy") from None
        require(identity(canonical(parent)) == parent_key)
        if create:
            authorize()
            root.mkdir()
            key = identity(canonical(root))
            with (root / "created").open("x") as marker:
                marker.write(str(time.time()))
                marker.flush()
                os.fsync(marker.fileno())
        canonical(root)
        require(identity(root) == key)
        yield Study(root, key, room_study)


def verify_boundary(model, training, validation_poll):
    """Verify the frozen V2 boundary using only eligible training rows, without fitting."""
    import numpy as np
    from vision_csi import room_v2

    still, walking = [], []
    for row in training:
        if validation_poll is not None:
            validation_poll()
        group = still if row["label"] in room_v2.STATIC else walking
        group.append(room_v2.pair(row["features"]).mean())
    low = float(np.percentile(still, 95))
    high = float(np.percentile(walking, 5))
    require(low < high and model["threshold"] == (low + high) / 2 and
            model["half_gap"] == (high - low) / 2, "unavailable")


class Study:
    def __init__(self, root, key, api):
        self.root, self.key, self.api = root, key, api
        self.digests = {}
        self.review_digest = None
        self.check()
        self.created = float(self.pin("created", 128))
        self.check()
        found = []
        for split in api.SPLITS:
            name = split + ".json"
            if optional(root / name):
                require(split == api.SPLITS[len(found)])
                found.append(decode(self.pin(name)))
        self.check()
        try:
            self.sessions = api.load(root)
        except ValueError:
            raise Rejected("denied") from None
        require(self.sessions == found)
        self.validate_sessions(self.sessions)
        self.check()

    def validate_sessions(self, sessions):
        api = self.api
        seen, hashes = set(), set()
        reviewed = self.created
        for session in sessions:
            sid = session["session"]
            require(type(sid) is str and 0 < len(sid) <= 128 and sid not in seen)
            seen.add(sid)
            require(type(session["version"]) is int and session["version"] == 1 and
                    session["clock"] == "host monotonic receipt, uncalibrated" and
                    finite(session["reviewed"]) and reviewed <= session["reviewed"] <= time.time())
            reviewed = session["reviewed"]
            rows = session["rows"]
            require(type(rows) is list and 0 < len(rows) <= 4096)
            times, current = set(), set()
            for row in rows:
                t = row["start_us"]
                require(type(t) is int and 0 <= t < 2**63 and t % 1000000 == 0 and t not in times)
                times.add(t)
                require(row["label"] is None or row["label"] in api.ACTIONS)
                if row["label"] is not None:
                    require(row["cue"] == row["label"])
                if row["label"] is None and not row.keys() & {"features", "session", "boots", "hashes"}:
                    continue
                require(row["session"] == sid and re.fullmatch(r"[1-9][0-9]*:[1-9][0-9]*", row["boots"]))
                require(type(row["features"]) is list and len(row["features"]) == 34 and
                        all(finite(x) and x >= 0 for x in row["features"]))
                batch = row["hashes"]
                require(type(batch) is list and 0 < len(batch) <= 512 and batch == sorted(set(batch))
                        and all(re.fullmatch("[0-9a-f]{64}", h) for h in batch))
                current.update(batch)
            counts = api.decisions(rows)
            require(all(counts[action] >= 6 for action in api.ACTIONS))
            require(current and not current.intersection(hashes))
            hashes.update(current)

    def pin(self, name, limit=1 << 20):
        raw = checked_file(self.root / name, limit)
        self.digests[name] = sha256(raw).hexdigest()
        return raw

    def check(self):
        canonical(self.root)
        require(identity(self.root) == self.key)
        require(not optional(self.root / "withdrawn"), "withdrawn")
        require(optional(self.root / "created"))
        require(safe(self.root / "created").st_size <= 128)
        try:
            self.api.check(self.root)
        except ValueError:
            raise Rejected("expired") from None
        for name, digest in self.digests.items():
            require(sha256(checked_file(self.root / name)).hexdigest() == digest)
        if self.review_digest:
            require(sha256(checked_file(REVIEWS)).hexdigest() == self.review_digest, "unavailable")
        optional(self.root / "lan", True)
        for suffix in ("", "-wal", "-shm", "-journal"):
            optional(self.root / ("lan.sqlite3" + suffix))

    def reviewed(self, version, hashes):
        """Bind the exact model bytes and ordered split hashes to a separate review.

        Review entries contain version, sources, result (SHA256), and approved
        validation evidence. V2 additionally pins the motion artifact SHA256.
        No private model or review data ships with the bridge.
        """
        try:
            require(optional(REVIEWS), "unavailable")
            raw = checked_file(REVIEWS)
        except Rejected as exc:
            if self.review_digest is not None:
                raise ReviewChanged("unavailable") from exc
            raise
        digest = sha256(raw).hexdigest()
        # Pin before decoding, even if this model has no matching grant.
        # All lookups and the final check must agree on these exact bytes.
        if self.review_digest is None:
            self.review_digest = digest
        elif digest != self.review_digest:
            raise ReviewChanged("unavailable")
        reviews = decode(raw)
        require(type(reviews) is list, "unavailable")
        entries = [r for r in reviews if r["version"] == version and r["sources"] == hashes]
        require(len(entries) == 1, "unavailable")
        review = entries[0]
        require(review["approved"] is True and review["result"] == self.digests["result.json"],
                "unavailable")
        if version == "v2":
            require(review["motion"] == self.digests["motion-v2.json"], "unavailable")
        return review

    def frozen(self, version, *, validation_poll=None):
        from vision_csi import room_model, room_v2
        if version == "none":
            return None
        require(len(self.sessions) == 3, "unavailable")
        train, validation, _ = room_v2.eligible(self.sessions)
        hashes = [self.digests[s + ".json"] for s in self.api.SPLITS]
        original = decode(self.pin("result.json"))
        require(original["sources"] == hashes, "unavailable")
        if version == "v1":
            review = self.reviewed(version, hashes)
            model = original["model"]
            require(type(model["k"]) is int and model["k"] in (3, 5, 9))
            scores = model["validation_correct"]
            require(scores == review["validation_correct"] and set(scores) == {"3", "5", "9"}
                    and all(type(n) is int and 0 <= n <= len(validation) for n in scores.values())
                    and model["k"] == review["k"])
            require(finite(model["radius"]) and model["radius"] > 0)
            require(vector(model["center"], 34) and vector(model["scale"], 34) and min(model["scale"]) > 0)
            targets = [r["label"] for r in train]
            require(model["targets"] == targets and len(model["samples"]) == len(targets) and
                    all(vector(row, 34) for row in model["samples"]))
            for row, sample in zip(train, model["samples"], strict=True):
                require(all(math.isclose((x - center) / scale, z, rel_tol=1e-12, abs_tol=1e-12)
                            for x, center, scale, z in zip(row["features"], model["center"],
                                                          model["scale"], sample, strict=True)))
            # Verify every recorded count using the frozen parameters and the
            # pinned predictor. Preserve the original 3, 5, 9 tie order.
            verified = {}
            for k in (3, 5, 9):
                candidate = dict(model, k=k)
                correct = 0
                for row in validation:
                    if validation_poll is not None:
                        validation_poll()
                    correct += room_model.predict(candidate, row["features"]) == row["label"]
                verified[str(k)] = correct
            require(verified == scores and model["k"] == int(max(verified, key=verified.get)), "unavailable")
            return model
        saved = decode(self.pin("motion-v2.json"))
        review = self.reviewed("v2", hashes)
        require(saved["version"] == room_v2.VERSION and saved["sources"] == hashes, "unavailable")
        model = saved["model"]
        require(all(finite(model[k]) and model[k] > 0 for k in ("threshold", "half_gap")))
        require(vector(model["scale"], 2) and min(model["scale"]) > 0 and len(model["centers"]) == 2
                and all(vector(row, 2) for row in model["centers"]))
        verify_boundary(model, train, validation_poll)
        counts = self.api.decisions(validation)

        def passed(field, actions):
            scores = model[field]
            require(set(scores) == set(actions) and scores == review[field])
            valid = True
            for action in actions:
                hits, n = scores[action]
                require(type(hits) is int and type(n) is int and 0 <= hits <= n == counts[action])
                valid &= hits / n >= .75
            return valid

        require(passed("motion_validation", self.api.ACTIONS), "unavailable")
        require(model["posture_enabled"] is review["posture_enabled"]
                is passed("posture_validation", room_v2.STATIC))
        # Check the recorded validation gate against its own threshold. No fit,
        # held-out predictions, model selection or evaluation report on open.
        for action in self.api.ACTIONS:
            stationary = [x for row in validation if row["label"] == action
                          if (x := room_v2.pair(row["features"])).mean() <= model["threshold"]]
            hits = counts[action] - len(stationary) if action == "walking" else len(stationary)
            require(hits == model["motion_validation"][action][0], "unavailable")
            if action in room_v2.STATIC:
                poses = sum(room_v2.posture(model, x) == action for x in stationary)
                require(model["posture_validation"][action][0] == poses, "unavailable")
        return model


def vector(values, size):
    return type(values) is list and len(values) == size and all(map(finite, values))

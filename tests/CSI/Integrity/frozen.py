"""Cross-command regression cases on completed synthetic journals."""
from contextlib import contextmanager
from copy import deepcopy
from itertools import combinations
import json
import os
from pathlib import Path
from unittest.mock import patch

import evaluation
import replay
from study_access import ownership, Rejected
from synthetic import mock_review
from vision_csi import room_model, room_study, room_v2


class Frozen:
    def test_cached_replay_requires_completed_session_on_every_read(self):
        selected = self.select()
        self.page(selected, limit=1)
        before = self.inventory()
        reader = replay.reader
        observed = []

        @contextmanager
        def interrupted(study):
            # Return an interrupted state at the read boundary. The journal
            # remains immutable and the real completed() check still runs.
            with reader(study) as db:
                factory = db.row_factory

                def replace_state(cursor, values):
                    if [col[0] for col in cursor.description] == ["capture_state"]:
                        observed.append(values)
                        return ("interrupted",)
                    return factory(cursor, values)

                db.row_factory = replace_state
                yield db

        with patch.object(replay, "reader", interrupted):
            self.page(selected, "unavailable", offset=1, limit=1)
        self.assertEqual(observed, [("stopped",)])
        self.assertEqual(self.inventory(), before)

    def test_missing_split_and_unsafe_cleanup_fail_closed(self):
        selected = self.select()
        path = self.root / "validation.json"
        raw = path.read_bytes()
        path.unlink()
        self.item("denied")
        self.evaluate(selected, "denied")
        self.page(selected, "denied")
        path.write_bytes(raw)
        selected = self.select()
        target = self.root.parent.parent / "protected"
        target.write_bytes(raw)
        path.unlink()
        path.hardlink_to(target)
        before = self.inventory()
        self.call("datasetList", dict(offset=0, limit=1), "denied")
        self.call("datasetWithdraw", dict(**selected, confirm="DELETE_STUDY"), "denied")
        self.assertEqual(target.read_bytes(), raw)
        self.assertEqual(before, self.inventory())

    def test_invalid_fresh_evidence_blocks_all_access(self):
        selected = self.select()
        name = "check-v2-reviewed.json"
        original = self.read(name)
        held_out = next(r for r in self.read("test.json")["rows"] if "hashes" in r)
        for fault in ("order", "permission", "approval", "overlap", "feature", "wrong_session"):
            with self.subTest(fault=fault):
                doc = deepcopy(original)
                row = next(r for r in doc["session"]["rows"] if "features" in r)
                if fault == "order":
                    doc["sources"].reverse()
                elif fault == "permission":
                    doc["permissions"][-1] = "TRAIN"
                elif fault == "approval":
                    doc["approval"] = "PENDING"
                elif fault == "overlap":
                    row["hashes"] = held_out["hashes"]
                elif fault == "feature":
                    row["features"][16] += 1
                else:
                    row["session"] = held_out["session"]
                (self.root / name).write_text(json.dumps(doc))
                denied = self.select("denied")
                self.assertNotEqual(selected, denied)
                self.page(denied, "denied", split="check-v2")
                self.evaluate(denied, "denied", split="check-v2")

    def test_session_and_payload_independence(self):
        with ownership(self.root.parent, self.root) as study:
            sessions = list(study.sessions)
            fresh = self.read("check-v2-reviewed.json")
            sessions.append(dict(**fresh["session"], split="check-v2", version=1,
                                 reviewed=fresh["reviewed"], clock=sessions[0]["clock"]))
            study.validate_sessions(sessions)
            for i, j in combinations(range(4), 2):
                with self.subTest(first=i, second=j):
                    overlap = deepcopy(sessions)
                    source, target = overlap[i], overlap[j]
                    # Preserve valid row provenance while reusing the collector ID.
                    target["session"] = source["session"]
                    for row in target["rows"]:
                        if "session" in row:
                            row["session"] = source["session"]
                    with self.assertRaises(Rejected):
                        study.validate_sessions(overlap)
                    overlap = deepcopy(sessions)
                    batch = next(r["hashes"] for r in source["rows"] if r["label"])
                    dest = next(r for r in overlap[j]["rows"] if "features" in r)
                    dest["hashes"] = batch
                    with self.assertRaises(Rejected):
                        study.validate_sessions(overlap)

    def test_completed_replay_and_evaluation_leave_identical_inventory(self):
        with room_study.exclusive(self.root):
            pass  # The shared parent lock is persistent infrastructure.
        before = self.inventory()
        with patch.object(evaluation, "score", side_effect=AssertionError) as score, \
                patch.object(room_model, "predict", side_effect=AssertionError) as predict, \
                patch.object(room_v2.Detector, "step", side_effect=AssertionError) as step:
            selected = self.select()
            details = self.call("datasetDetails", dict(**selected, offset=0, limit=4))
            self.assertEqual([(s["split"], s["permission"]) for s in details["sessions"]],
                             [(s, "train") for s in room_study.SPLITS] + [("check-v2", "evaluate")])
            self.assertFalse(details["export"])
            self.call("datasetExport", dict(**selected, confirm="EXPORT_SUMMARY"), "denied")
            self.page(selected, "denied", consent=False)
            self.evaluate(selected, "denied", consent=1)
            self.evaluate(selected, "invalid_request", split="train")
            self.evaluate(selected, "invalid_request", model="v1", split="check-v2")
            grants = {"v1": before[Path("pilot/result.json")], "v2": before[Path("pilot/motion-v2.json")]}
            for split, expected in (("train", {}), ("validation", grants), ("test", grants),
                                    ("check-v2", {"v2": grants["v2"]})):
                page = self.page(selected, split=split, limit=2)
                rest = self.page(selected, split=split, offset=2)
                rows = self.read("check-v2-reviewed.json")["session"]["rows"] if split == "check-v2" \
                    else self.read(split + ".json")["rows"]
                rows.sort(key=lambda r: r["start_us"])
                for part, offset in ((page, 0), (rest, 2)):
                    self.assertEqual(part, dict(**selected, split=split, models=expected,
                                                total=len(rows), offset=offset, windows=part["windows"]))
                for point, row in zip(page["windows"] + rest["windows"], rows, strict=True):
                    self.assertEqual(set(point), {"elapsedUs", "actual", "measured", "links"})
                    self.assertEqual(point["elapsedUs"], row["start_us"] - rows[0]["start_us"])
                    self.assertEqual(point["actual"], row["label"])
                    self.assertIs(point["measured"], "features" in row)
                    expected_spreads = row.get("features", [])[16::17]
                    self.assertEqual([link["spread"] for link in point["links"]], expected_spreads)
                    for link in point["links"]:
                        self.assertEqual(set(link), {"from", "to", "amplitude", "phaseRad",
                                                    "packets", "spread", "rssiDbm"})
                        self.assertEqual({link["from"], link["to"]}, {"a", "b"})
            for guard in (score, predict, step):
                guard.assert_not_called()
        self.assertEqual(before, self.inventory())

        observed = []
        original = room_v2.Detector.step

        def observe(detector, end, sample):
            observed.append(sample)
            return original(detector, end, sample)

        for model, split in (("v1", "validation"), ("v1", "test"), ("v2", "validation"),
                             ("v2", "test"), ("v2", "check-v2")):
            observed.clear()
            fixture = self.read("check-v2-reviewed.json")["session"] if split == "check-v2" \
                else self.read(split + ".json")
            rows = fixture["rows"]
            with patch.object(room_v2.Detector, "step", observe), \
                    patch.object(evaluation, "score", wraps=evaluation.score) as score:
                result = self.evaluate(selected, model=model, split=split)
            score.assert_called_once()
            scored = score.call_args.args[2]
            self.assertEqual({r["session"] for r in scored if "features" in r}, {fixture["session"]})
            self.assertEqual(scored, rows)
            self.assertEqual(result["modelHash"], grants[model])
            self.assertEqual(result["datasetVersion"], selected["version"])
            task, = result["evaluations"]
            self.assertEqual((task["model"], task["split"]), (model, split))
            self.assertEqual(sum(map(sum, task["matrix"])) + sum(task["abstained"]), 18)
            self.assertEqual(result["windows"], len(rows))
            self.assertEqual(task["excluded"], sum(r["label"] is None for r in rows))
            self.assert_history(task["history"], rows, model, split)
            if model == "v2":
                self.assertIs(result["postureEnabled"], False)
                self.assertEqual(task["task"], "motion")
                self.assertEqual(task["abstained"], [6, 6])
                self.assertEqual(len(observed), len(rows))
                self.assertIsNone(observed[2])
                for sample in observed:
                    if sample is not None:
                        self.assertEqual(set(sample), {"features", "session", "boots"})
                        self.assertEqual(sample["session"], split)
            else:
                self.assertFalse(observed)
                self.assertEqual(task["task"], "activity")
                self.assertEqual(task["matrix"], [[6, 0, 0], [0, 6, 0], [0, 0, 6]])
            self.assertEqual(before, self.inventory())

    def assert_history(self, history, rows, model, split):
        # Collector/fixture.py writes rows in reverse. The missing second
        # follows two measurements, even in the short validation fixture.
        ordered = sorted(rows, key=lambda row: row["start_us"])
        if model == "v1":
            task = "activity"
            states = ["standing", "sitting", "walking"] * 6
            if split == "test":
                states[:0] = ["walking"] * 6
            states.insert(2, "unavailable")
        else:
            task = "motion"
            states = ["uncertain", "stationary", "uncertain"] * 6
            if split == "validation":
                states.insert(2, "unavailable")
            else:
                # A gap and a boot change each break confirmation.
                states[:0] = ["uncertain", "moving", "unavailable", "uncertain",
                              "moving", "uncertain", "moving"]
        expected = []
        for row, state in zip(ordered, states, strict=True):
            actual = row["label"]
            if model == "v2" and actual is not None:
                actual = "moving" if actual == "walking" else "stationary"
            expected.append(dict(elapsedUs=row["start_us"] - ordered[0]["start_us"],
                                 task=task, model=model, actual=actual, state=state))
        self.assertEqual(history, expected, (model, split))

    def test_payload_rehashed_outside_cached_page(self):
        selected = self.select()
        self.page(selected, limit=1)
        digest = next(r["hashes"][0] for r in self.read("validation.json")["rows"] if "hashes" in r)
        path, = (self.root / "lan").glob("*-" + digest + ".bin")
        stamp, raw = path.stat(), path.read_bytes()
        path.write_bytes(bytes([raw[0] ^ 1]) + raw[1:])
        os.utime(path, ns=(stamp.st_atime_ns, stamp.st_mtime_ns))
        before = self.inventory()
        self.page(selected, "denied", limit=1)
        self.evaluate(selected, "denied")
        self.item("denied")
        self.assertEqual(before, self.inventory())

    def test_changed_artifact_and_missing_review_disable_comparison(self):
        selected = self.select()
        path = self.root / "motion-v2.json"
        path.write_bytes(path.read_bytes() + b" ")
        self.page(selected, "denied")
        self.evaluate(selected, "denied")
        current = self.select()
        self.assertNotEqual(current, selected)
        self.assertEqual(set(self.page(current)["models"]), {"v1"})
        self.evaluate(current, "unavailable")
        self.review = b"[]"
        self.assertEqual(self.page(current)["models"], {})
        self.evaluate(current, "unavailable", model="v1")
        path.unlink()
        current = self.select()
        before = self.inventory()
        self.evaluate(current, "unavailable")
        self.assertEqual(self.page(current)["models"], {})
        self.assertEqual(before, self.inventory())

    def test_even_matching_review_cannot_override_training_or_validation(self):
        for name, field, value, version, code in (
            ("result.json", "k", 9, "v1", "unavailable"),
            ("motion-v2.json", "posture_enabled", True, "v2", "denied"),
            ("motion-v2.json", "half_gap", 100., "v2", "unavailable"),
        ):
            with self.subTest(field=field):
                path = self.root / name
                raw = path.read_bytes()
                artifact = json.loads(raw)
                artifact["model"][field] = value
                path.write_text(json.dumps(artifact))
                review = json.loads(mock_review(self.root))
                # The shared fixture normally fixes the approved k at 3.
                review[0]["k"] = self.read("result.json")["model"]["k"]
                self.review = json.dumps(review).encode()
                with patch.object(evaluation, "score", side_effect=AssertionError) as score:
                    self.evaluate(self.select(), code, model=version)
                    score.assert_not_called()
                path.write_bytes(raw)

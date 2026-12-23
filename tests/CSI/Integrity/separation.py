"""Counterfactuals on pure, in-memory fitting and scoring APIs."""
from copy import deepcopy
from hashlib import sha256
import unittest
from unittest.mock import patch

from vision_csi import room_model as v1, room_v2 as v2
import evaluation


def session(split):
    rows = []
    for action, spread in zip(v1.ACTIONS, (1., 2., 10.), strict=True):
        for _ in range(8):
            i = len(rows)
            digest = sha256(f"{split}/{i}".encode()).hexdigest()
            rows.append(dict(session=split, start_us=i * 1_000_000, boots="1:2", hashes=[digest],
                             features=[spread] * 34, label=action, cue=action,
                             visual=dict(candidate="standing", change=.002,
                                         distances=dict(empty=.12, standing=.01, sitting=.08))))
    return dict(split=split, session=split, rows=rows)


class Separation(unittest.TestCase):
    def setUp(self):
        self.sessions = [session(s) for s in v1.SPLITS]
        self.train, self.validation, self.test = v2.eligible(self.sessions)

    def test_holdout_changes_report_only(self):
        with patch.object(v1, "fit", wraps=v1.fit) as fit:
            model, report = v1.evaluate(self.sessions)
            fit.assert_called_once_with(self.train, self.validation)
        self.assertEqual(report["correct"], 24)
        for row in self.test:
            row["features"] = [500.] * 34
        again, changed = v1.evaluate(self.sessions)
        self.assertEqual(again, model)
        self.assertEqual(changed["abstained"], changed["held_out"])
        with self.assertRaises(ValueError):
            v1.evaluate([self.sessions[i] for i in (0, 2, 1)])

    def test_validation_scores_do_not_set_training_statistics(self):
        before, _ = v1.evaluate(self.sessions)
        for row in self.validation:
            row["features"] = [500.] * 34
        after, _ = v1.evaluate(self.sessions)
        self.assertEqual(before.pop("validation_correct"), {3: 24, 5: 24, 9: 24})
        self.assertEqual(after.pop("validation_correct"), {3: 0, 5: 0, 9: 0})
        self.assertEqual(before, after)
        self.assertEqual(before["k"], 3)
        self.assertEqual(before["targets"], [r["label"] for r in self.train])
        self.assertEqual(before["center"], [13 / 3] * 34)
        self.train[0]["features"][0] += 24
        shifted = v1.fit(self.train, self.validation)
        self.assertAlmostEqual(shifted["center"][0], before["center"][0] + 1)
        self.assertEqual(shifted["center"][1:], before["center"][1:])

    def test_validation_can_select_a_unique_larger_neighborhood(self):
        # At 1.0 the two nearest votes are sitting. Standing gets 1/3,
        # 3/5 or 7/9 votes. Only the last clears the confidence threshold.
        for row in self.train[:8]:
            row["features"] = [1.1] * 34
        for row in self.train[8:10]:
            row["features"] = [1.] * 34
        winner, _ = v1.evaluate(self.sessions)
        self.assertEqual(winner["validation_correct"], {3: 16, 5: 16, 9: 24})
        self.assertEqual(winner["k"], 9)
        for row in self.validation[:8]:
            row["features"] = [1.1] * 34
        tied, _ = v1.evaluate(self.sessions)
        self.assertEqual(tied["validation_correct"], {3: 24, 5: 24, 9: 24})
        self.assertEqual(tied["k"], 3)
        self.assertEqual({**winner, "k": 3, "validation_correct": tied["validation_correct"]}, tied)

    def test_motion_and_posture_have_independent_per_class_gates(self):
        def fit():
            return v2.fit(self.train, self.validation)

        baseline = fit()
        self.assertEqual(baseline["threshold"], 6.)
        # One static class crosses the 75% boundary without changing motion.
        for row in self.validation[:2]:
            row["features"] = [2.] * 34
        self.assertTrue(fit()["posture_enabled"])
        self.validation[2]["features"] = [2.] * 34
        vetoed = fit()
        self.assertFalse(vetoed["posture_enabled"])
        for field in ("threshold", "half_gap", "centers", "scale", "motion_validation"):
            self.assertEqual(vetoed[field], baseline[field])
        for row in self.validation[-2:]:
            row["features"] = [1.] * 34
        self.assertEqual(fit()["motion_validation"]["walking"], [6, 8])
        self.validation[-3]["features"] = [1.] * 34
        with self.assertRaisesRegex(ValueError, "motion"):
            fit()
        for row in self.train[-8:]:
            row["features"] = [1.] * 34
        with self.assertRaisesRegex(ValueError, "overlap"):
            fit()

    def test_only_csi_drives_predictions(self):
        models = {"v1": v1.fit(self.train, self.validation), "v2": v2.fit(self.train, self.validation)}
        frozen = deepcopy(models)

        def score(version, inputs):
            request = dict(model=version, split="test", version="a" * 64)
            return evaluation.score(request, models[version], inputs, lambda: None)["evaluations"]

        fitted = v1.evaluate(self.sessions)
        baseline = {version: score(version, self.test) for version in models}
        for field, value in (("candidate", "moving"), ("change", .05),
                             ("distances", dict(empty=.11, standing=.09, sitting=.01)),
                             ("cue", "walking")):
            with self.subTest(field=field):
                noisy = deepcopy(self.sessions)
                for s in noisy:
                    for row in s["rows"]:
                        target = row if field == "cue" else row["visual"]
                        target[field] = deepcopy(value)
                self.assertEqual(v1.evaluate(noisy), fitted)
                a, b, rows = v2.eligible(noisy)
                self.assertEqual(v2.fit(a, b), models["v2"])
                for version in models:
                    self.assertEqual(score(version, rows), baseline[version], version)

        rows = deepcopy(self.test)
        for row in rows:
            row["label"] = None
        for version, original in baseline.items():
            altered = score(version, rows)
            for first, second in zip(original, altered, strict=True):
                self.assertEqual(second["excluded"], 24)
                self.assertEqual([p["state"] for p in first["history"]],
                                 [p["state"] for p in second["history"]])
            if version == "v2":
                motion, pose = original
                self.assertEqual([motion["task"], pose["task"]], ["motion", "posture"])
                self.assertEqual(pose["matrix"], [[7, 0], [0, 7]])
                self.assertEqual(pose["abstained"], [1, 1])
                self.assertEqual(pose["excluded"], 8)
        self.assertEqual(models, frozen)

    def test_skipped_second_boot_and_session_reset_confirmation(self):
        detector = v2.Detector(v2.fit(self.train, self.validation))
        row = self.test[0]
        for start, change in ((1, {}), (4, {}), (6, dict(boots="3:4")), (8, dict(session="fresh"))):
            row.update(change)
            self.assertEqual(detector.step(start, row)["state"], "uncertain")
            self.assertEqual(detector.step(start + 1, row)["state"], "standing")

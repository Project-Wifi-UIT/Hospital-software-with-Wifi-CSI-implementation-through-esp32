import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from threading import Event, Thread
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
from synthetic import create, install, mock_review
from protocol import Session, LIMIT
from dataset_storage import Scope
from study_access import Rejected
import evaluation

source = Path(sys.argv.pop(1))


class Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        base = Path(temp.name)
        cls.root, cls.sources = create(source, base)
        cls.review = mock_review(cls.root)
        from vision_csi import room_model, room_study, room_v2
        cls.v2 = room_v2
        for module, names in [(room_model, ("fit", "evaluate")), (room_study, ("train", "radio", "save")),
                              (room_v2, ("fit", "locked", "verify", "score", "monitor"))]:
            for name in names:
                guard = patch.object(module, name, side_effect=AssertionError)
                guard.start()
                cls.addClassCleanup(guard.stop)
        cls.session = Session(None, cls.sources)
        cls.session.mode = "offline"

    def setUp(self):
        self.cancel = Event()
        self.enterContext(install(lambda: self.review))

    def selection(self):
        listing = self.session.execute(dict(name="datasetList", data=dict(offset=0, limit=1)), self.cancel)
        item = listing["data"]["items"][0]
        self.assertEqual(item["state"], "verified")
        return dict(id=item["id"], version=item["version"], split="check-v2", model="v2", consent=True)

    def call(self, data):
        return self.session.execute(dict(name="modelEvaluate", data=data), self.cancel)

    def test_request(self):
        data = dict(id="0"*64, version="1"*64, model="v2", split="check-v2", consent=True)
        for wrong in (dict(model="v1"), dict(split="train"), dict(id="../"), dict(version=""),
                      dict(path="private"), dict(consent=1), dict(consent=False)):
            self.assertIn(self.call(dict(data, **wrong))["code"], ("denied", "invalid_request"))
        for mode in ("live", "synthetic"):
            with patch.object(self.session, "mode", mode):
                self.assertEqual(self.call(data)["code"], "denied")

    def interrupt_validation(self, k, interrupt, expected):
        from vision_csi import room_model
        data = dict(self.selection(), model="v1", split="test")
        predict = room_model.predict
        calls = []
        clock = self.enterContext(patch.object(evaluation, "monotonic", create=True, return_value=0))
        check = evaluation.Study.check
        intermediate_checks = []

        def track_check(study):
            if calls and clock.return_value == 0:
                intermediate_checks.append(len(calls))
            check(study)

        def observe(model, features):
            prediction = predict(model, features)
            calls.append(model["k"])
            if model["k"] == k and calls.count(k) == 1:
                interrupt()
                if expected != "cancelled":
                    clock.return_value = 1
            return prediction

        with (patch.object(room_model, "predict", observe), patch.object(evaluation, "score") as score,
              patch.object(evaluation.Study, "check", track_check)):
            reply = self.call(data)
        self.assertEqual((reply["code"], reply["data"]), (expected, None))
        score.assert_not_called()
        self.assertEqual(calls, [n for n in (3, 5, 9) if n < k for _ in range(18)] + [k])
        self.assertEqual(intermediate_checks, [], "no per-prediction hashing while the clock is fixed")

    def test_validation_cancel(self):
        self.interrupt_validation(3, self.cancel.set, "cancelled")

    def test_validation_expiry(self):
        path = self.root / "created"
        self.addCleanup(path.write_bytes, path.read_bytes())
        self.interrupt_validation(9, lambda: path.write_text("1"), "expired")

    def test_validation_review_revoked(self):
        self.interrupt_validation(5, lambda: setattr(self, "review", b"[]"), "unavailable")

    def test_validation_drain(self):
        from vision_csi import room_model
        data = dict(self.selection(), model="v1", split="test")
        owner = Session(None, self.sources)
        owner.session, owner.mode = "00000000-0000-4000-8000-000000000001", "offline"
        entered, release = Event(), Event()
        predict = room_model.predict
        calls, retirement = [], []

        def observe(model, features):
            prediction = predict(model, features)
            calls.append(model["k"])
            if len(calls) == 19:
                entered.set()
                if not release.wait(5):
                    raise TimeoutError()
            return prediction

        def submit(ident, name, payload):
            owner.accept(dict(v=1, session=owner.session, kind="request", id=ident, name=name, data=payload))

        def before_delete():
            with owner.cv:
                retirement.append(([r["code"] for r in owner.replies], list(owner.active)))
            raise Rejected("denied")  # Never delete even the disposable fixture.

        worker = Thread(target=owner.worker, daemon=True)
        with patch.object(room_model, "predict", observe), patch.object(evaluation, "score") as score, \
                patch.object(Scope, "erase", side_effect=before_delete) as erase:
            worker.start()
            try:
                with owner.cv:
                    submit(1, "modelEvaluate", data)
                self.assertTrue(entered.wait(30))
                with owner.cv:
                    submit(2, "datasetDrain", None)
                    submit(3, "datasetWithdraw", dict(id=data["id"], version=data["version"],
                                                      confirm="DELETE_STUDY"))
                    self.assertTrue(owner.active[1][1].is_set())
                    self.assertFalse(owner.replies)
                    erase.assert_not_called()
                    release.set()
                    self.assertTrue(owner.cv.wait_for(lambda: len(owner.replies) >= 2, 5))
                    self.assertTrue(owner.cv.wait_for(lambda: not owner.active, 30))
            finally:
                release.set()
                with owner.cv:
                    owner.close()
                worker.join(5)
            self.assertFalse(worker.is_alive())
            self.assertEqual([(r["id"], r["code"]) for r in owner.replies],
                             [(1, "cancelled"), (2, "ok"), (3, "denied")])
            self.assertEqual(retirement, [(["cancelled", "ok"], [3])])
            score.assert_not_called()
            self.assertEqual(calls, [3]*18 + [5])

    def test_independent_check_and_inference_boundary(self):
        step = self.v2.Detector.step
        calls = []

        def observe(detector, end, sample):
            calls.append(sample)
            return step(detector, end, sample)

        with patch.object(self.v2.Detector, "step", observe):
            data = self.selection()
            self.assertFalse(calls)
            reply = self.call(data)
        self.assertEqual(reply["code"], "ok")
        row, = reply["data"]["evaluations"]
        self.assertEqual([p["state"] for p in row["history"][:7]],
                         ["uncertain", "moving", "unavailable", "uncertain", "moving", "uncertain", "moving"])
        self.assertEqual(row["excluded"], 7)
        self.assertEqual(len(calls), 25)
        self.assertTrue(all(c is None or set(c) == {"features", "session", "boots"}
                            and c["session"] == "check-v2" for c in calls))
        self.assertEqual(row["matrix"], [[6, 0], [0, 0]])
        self.assertEqual(row["abstained"], [6, 6])
        self.assertNotIn("features", str(reply))

    def change(self, name, mutate):
        path = self.root / name
        original = path.read_bytes()
        self.addCleanup(path.write_bytes, original)
        obj = json.loads(original)
        mutate(obj)
        path.write_text(json.dumps(obj))

    def test_split_overlap_even_with_distinct_session(self):
        test = json.loads((self.root / "test.json").read_bytes())
        self.change("check-v2-reviewed.json", lambda x: x["session"]["rows"][1].update(
            hashes=test["rows"][1]["hashes"]))
        with patch.object(evaluation, "score") as score:
            item = self.session.execute(dict(name="datasetList", data=dict(offset=0, limit=1)),
                                        self.cancel)["data"]["items"][0]
            self.assertEqual(item["state"], "denied")
            self.assertFalse(self.call(dict(id=item["id"], version=item["version"], model="v2",
                                            split="check-v2", consent=True))["ok"])
            score.assert_not_called()

    def test_stale_and_untrusted(self):
        data = self.selection()
        with patch.object(evaluation, "score") as score:
            self.assertFalse(self.call(dict(data, version="0"*64))["ok"])
            self.review = b"[]"
            self.assertEqual(self.call(data)["code"], "unavailable")
            score.assert_not_called()

    def test_revoke_after_score(self):
        score = evaluation.score

        def revoke(*args):
            result = score(*args)
            self.change("check-v2-reviewed.json", lambda x: x.update(permissions=["CSI", "CAMERA"]))
            return result

        with patch.object(evaluation, "score", revoke):
            reply = self.call(self.selection())
        self.assertEqual((reply["code"], reply["data"]), ("denied", None))

    def test_expire_during_score(self):
        step = self.v2.Detector.step
        path = self.root / "created"
        self.addCleanup(path.write_bytes, path.read_bytes())

        def expire(*args):
            path.write_text("1")
            return step(*args)

        with patch.object(self.v2.Detector, "step", expire):
            self.assertEqual(self.call(self.selection())["code"], "expired")

    def test_review_revoked_during_score(self):
        step = self.v2.Detector.step

        def revoke(*args):
            self.review = b"[]"
            return step(*args)

        with patch.object(self.v2.Detector, "step", revoke):
            self.assertEqual(self.call(self.selection())["code"], "unavailable")

    def test_wrong_training_boundary(self):
        self.change("motion-v2.json", lambda x: x["model"].update(half_gap=999))
        self.review = mock_review(self.root)
        with patch.object(evaluation, "score") as score:
            self.assertEqual(self.call(self.selection())["code"], "unavailable")
            score.assert_not_called()

    def test_enabled_posture_gaps_abstentions_and_maximum_size(self):
        model = dict(centers=[[0, 0], [1, 1]], scale=[1, 1], threshold=2, half_gap=1, posture_enabled=True)
        data = dict(split="validation", model="v2", version="0"*64)

        def sample(i, value, actual):
            return dict(start_us=i*1000000, label=actual, features=[value]*34, boots="1:2", session="a")

        rows = [sample(0, 0, None), sample(1, 0, "standing"), sample(2, 1, "sitting"),
                sample(3, 1, "sitting"), sample(5, 1, "sitting"), sample(6, 3, "walking")]
        for _ in range(2):
            motion, posture = evaluation.score(data, model, rows, lambda: None)["evaluations"]
            self.assertEqual(motion["history"][0]["state"], "uncertain")
            self.assertEqual(motion["matrix"], [[3, 0], [0, 0]])
            self.assertEqual(posture["matrix"], [[1, 0], [0, 1]])
            self.assertEqual(posture["abstained"], [0, 2])
            self.assertEqual(posture["excluded"], 2)
        rows = [sample(i*2000000000, 0, "standing") for i in range(4096)]
        full = evaluation.score(data, model, rows, lambda: None)
        self.assertLess(len(json.dumps(full, separators=(",", ":"))) + 1024, LIMIT)


if __name__ == "__main__":
    unittest.main()

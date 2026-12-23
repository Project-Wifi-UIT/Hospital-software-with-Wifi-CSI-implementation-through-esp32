"""Synthetic streams only. Replace radio before entering any live code."""
from contextlib import contextmanager, closing
from hashlib import sha256
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import threading
import sqlite3
from types import SimpleNamespace
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).parent.resolve()))
from fixture import prepare, journal
from calibration_review import check_split
from journal import Inference, completed, reader
from research_sources import ResearchSources
from streams import Stream, validate
from protocol import Session
import study_access
from study_access import ownership, Rejected

source = Path(sys.argv.pop(1))


class Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        cls.root = prepare(source, Path(cls.temp.name))
        cls.sources = ResearchSources(Path(cls.temp.name))
        cls.sources.verify()
        from vision_csi import room_study
        cls.api = room_study
        journal(cls.root)

    def setUp(self):
        self.actions = []
        self.frames = []
        self.arrived = threading.Event()
        self.failed = threading.Event()
        self.data = dict(study=str(self.root), model="none", consent=True, record=True)
        fake = patch.object(self.api, "radio", self.fake_radio)
        fake.start()
        self.addCleanup(fake.stop)

    @contextmanager
    def fake_radio(self, root):
        self.actions.append("open")
        try:
            yield self, "new", lambda: self.api.check(root)
        finally:
            self.actions.append("close")

    def window(self, end):
        return {"session": "stale"}

    def publish(self, frame, step):
        self.frames.append(frame)
        self.arrived.set()

    def start(self):
        stream = Stream(self.sources, self.data, threading.Event(), self.publish, self.failed.set)
        stream.start()
        self.addCleanup(self.stop, stream)
        self.assertTrue(stream.ready.wait(4))
        stream.commit.set()
        return stream

    def stop(self, stream):
        stream.cancelled.set()
        stream.join(2)
        self.assertFalse(stream.is_alive())

    def test_mode_and_exact_types(self):
        for mode, data in [("synthetic", self.data), ("offline", self.data),
                           ("live", dict(self.data, record=1)), ("live", dict(self.data, consent=1)),
                           ("live", dict(self.data, split="train")), ("live", dict(self.data, study="relative"))]:
            with self.assertRaises(Rejected):
                validate(mode, "recordingStart", data)
        validate("live", "recordingStart", self.data)
        self.assertFalse(self.actions)

    def test_fake_collector_lock_and_cleanup(self):
        from capture.lan_collector import Collector
        self.assertTrue(callable(Collector))
        stream = self.start()
        self.assertEqual(stream.code, "ok")
        self.assertTrue(self.arrived.wait(2))
        self.assertEqual(self.frames, [dict(state="unavailable", model=None, links=[], threshold=None)])
        competing = self.start()
        self.assertEqual(competing.code, "study_busy")
        self.stop(stream)
        self.assertEqual(self.actions, ["open", "close"])
        self.assertFalse(self.failed.is_set())
        with ownership(self.root.parent, self.root):
            pass

    def test_revocation_under_lock(self):
        stream = self.start()
        self.assertTrue(self.arrived.wait(2))
        marker = self.root / "withdrawn"
        marker.touch()
        self.addCleanup(marker.unlink)
        self.assertTrue(self.failed.wait(2))
        self.stop(stream)
        self.assertEqual(self.actions, ["open", "close"])
        self.assertEqual(len(self.frames), 1)

    def test_expiry_before_bind(self):
        marker = self.root / "created"
        self.addCleanup(marker.write_bytes, marker.read_bytes())
        marker.write_text("0")
        self.assertEqual(self.start().code, "expired")
        self.assertFalse(self.actions)

    def test_rejected_permissions_before_bind(self):
        approval = self.root / "train.json"
        self.addCleanup(approval.write_bytes, approval.read_bytes())
        approval.write_text(approval.read_text().replace("CSI", "other"))
        self.assertNotEqual(self.start().code, "ok")
        self.assertFalse(self.actions)

    def test_never_create_or_escape_parent(self):
        for root in (self.root.parent / "missing", self.root.parent.parent):
            self.data["study"] = str(root)
            self.assertNotEqual(self.start().code, "ok")
        self.assertFalse((self.root.parent / "missing").exists())
        self.assertFalse(self.actions)

    def test_completed_session_only(self):
        with ownership(self.root.parent, self.root) as study, reader(study) as db:
            completed(db, "demo")
            with self.assertRaises(Rejected):
                completed(db, "other")
            with self.assertRaises(sqlite3.OperationalError):
                db.execute("UPDATE sessions SET capture_state='capturing'")

    def session(self):
        self.sent = []
        interface = type("Replies", (), {"write": self.sent.append})
        session = Session(interface, self.sources)
        session.mode = "live"
        session.session = "00000000-0000-0000-0000-000000000001"
        worker = threading.Thread(target=session.worker, daemon=True)
        worker.start()

        def finish():
            with session.cv:
                session.close()
            worker.join(3)
            if session.stream:
                self.stop(session.stream)
            self.assertFalse(worker.is_alive())

        self.addCleanup(finish)
        return session

    def send(self, session, ident, name, data=None):
        with session.cv:
            session.accept(dict(v=1, kind="request", session=session.session,
                                id=ident, name=name, data=data))

    def receive(self, session, count):
        with session.cv:
            self.assertTrue(session.cv.wait_for(lambda: len(session.replies) == count, 4))
            return {r["id"]: r["code"] for r in session.replies}

    def test_stop_preempts_running_start_before_radio_entry(self):
        session = self.session()
        blocked, release = threading.Event(), threading.Event()

        def delayed_radio(root):
            blocked.set()
            release.wait(3)
            return self.fake_radio(root)

        with patch.object(self.api, "radio", delayed_radio):
            self.send(session, 1, "recordingStart", self.data)
            self.assertTrue(blocked.wait(3))
            try:
                self.send(session, 2, "streamStop", {})
                self.assertFalse(session.stream.cancelled.is_set())
                self.send(session, 3, "streamStop")
                self.assertTrue(session.stream.cancelled.is_set())
                self.send(session, 4, "recordingStart", self.data)
            finally:
                release.set()
            self.assertEqual(self.receive(session, 4),
                             {1: "cancelled", 2: "invalid_request", 3: "ok", 4: "busy"})
            self.assertEqual(self.actions, [])
            self.assertFalse(session.events)

    def test_stop_cancels_queued_start(self):
        session = self.session()
        with session.cv:
            self.send(session, 1, "recordingStart", self.data)
            self.send(session, 2, "streamStop")
        self.assertEqual(self.receive(session, 2), {1: "cancelled", 2: "ok"})
        self.assertFalse(self.actions)

    def test_stop_blocks_delayed_listener(self):
        session = self.session()
        blocked, release = threading.Event(), threading.Event()

        @contextmanager
        def delayed_listener(root):
            blocked.set()
            release.wait(3)
            session.before_bind("socket.bind", (None, ("synthetic", 55101)))
            with self.fake_radio(root) as radio:
                yield radio

        with patch.object(self.api, "radio", delayed_listener):
            self.send(session, 1, "recordingStart", self.data)
            self.assertTrue(blocked.wait(3))
            self.send(session, 2, "streamStop")
            release.set()
            self.assertEqual(self.receive(session, 2), {1: "cancelled", 2: "ok"})
            self.assertFalse(self.actions)

    def test_wrapped_prebind_cancellation_allows_retry(self):
        session = self.session()
        blocked, release = threading.Event(), threading.Event()

        @contextmanager
        def wrapped_listener(root):
            failures = []

            def listen():
                blocked.set()
                release.wait(3)
                try:
                    session.before_bind("socket.bind", (None, ("synthetic", 55101)))
                except Exception as error:
                    failures.append(error)

            listener = threading.Thread(target=listen)
            listener.start()
            listener.join()
            # room_study.radio reports listener errors via health(), without
            # propagating the original exception type or cause to the caller.
            if failures:
                raise RuntimeError("synthetic listener failure")
            with self.fake_radio(root) as radio:
                yield radio

        with patch.object(self.api, "radio", wrapped_listener):
            self.send(session, 1, "recordingStart", self.data)
            self.assertTrue(blocked.wait(3))
            self.send(session, 2, "streamStop")
            release.set()
            self.assertEqual(self.receive(session, 2), {1: "cancelled", 2: "ok"})
            self.assertFalse(self.actions)
        self.send(session, 3, "health")
        self.assertEqual(self.receive(session, 3)[3], "ok")
        self.assertEqual(session.replies[-1]["data"]["collector"], "idle")
        self.send(session, 4, "recordingStart", self.data)
        self.assertEqual(self.receive(session, 4)[4], "ok")
        self.send(session, 5, "streamStop")
        self.assertEqual(self.receive(session, 5)[5], "ok")
        self.assertEqual(self.actions, ["open", "close"])

    @contextmanager
    def broken_radio(self, root):
        with self.fake_radio(root) as radio:
            try:
                yield radio
            finally:
                raise OSError("synthetic flush failure")

    def test_stream_stop_surfaces_cleanup_failure(self):
        session = self.session()
        with patch.object(self.api, "radio", self.broken_radio):
            self.send(session, 1, "recordingStart", self.data)
            self.assertEqual(self.receive(session, 1), {1: "ok"})
            self.send(session, 2, "streamStop")
            self.assertEqual(self.receive(session, 2)[2], "unavailable")
            self.send(session, 3, "recordingStart", self.data)
            self.assertEqual(self.receive(session, 3)[3], "unavailable")
            self.assertEqual(self.actions, ["open", "close"])
            self.assertFalse(session.events)
            self.assertNotIn("flush", str(session.replies))
            with ownership(self.root.parent, self.root):
                pass

    def test_full_shutdown_waits_for_cleanup(self):
        session = self.session()
        with patch.object(self.api, "radio", self.broken_radio):
            self.send(session, 1, "recordingStart", self.data)
            self.assertEqual(self.receive(session, 1), {1: "ok"})
            self.send(session, 2, "stop")
            session.writer()
            self.assertEqual(self.actions, ["open", "close"])
            self.assertEqual(self.sent[0]["code"], "unavailable")
            self.assertFalse(session.stream.is_alive())

    def test_refuse_pending_recovery_and_schema_substitution(self):
        for n, receiver in enumerate(("../outside", "esp32s3-01", None)):
            with self.subTest(receiver=receiver):
                root = self.root.parent / ("pending" + str(n))
                root.mkdir()
                self.data["study"] = str(root)
                (root / "created").write_bytes((self.root / "created").read_bytes())
                path = root / "lan.sqlite3"
                path.write_bytes((self.root / "lan.sqlite3").read_bytes())
                with closing(sqlite3.connect(path)) as db, db:
                    if receiver is None:
                        db.execute("CREATE TRIGGER inject AFTER INSERT ON sessions BEGIN SELECT 1; END")
                    else:
                        db.execute("INSERT INTO pending VALUES ('demo',?,1,2,3,4,5,X'AA','{}')", (receiver,))
                before = {p.name: p.read_bytes() for p in root.iterdir()}
                self.assertEqual(self.start().code, "unavailable")
                self.assertFalse(self.actions)
                self.assertEqual(before, {p.name: p.read_bytes() for p in root.iterdir()})

    def test_reviewed_v2_requires_both_training_parameters(self):
        from vision_csi import room_v2
        root = self.root.parent / "boundary"
        root.mkdir()
        (root / "created").write_bytes((self.root / "created").read_bytes())
        for split in self.api.SPLITS:
            rows = [dict(start_us=i * 1000000, cue=a, label=a, session=split, boots="1:2",
                         hashes=[sha256(f"{split}-{i}".encode()).hexdigest()],
                         features=[1. if a == "walking" else 0.] * 34)
                    for i, a in enumerate(self.api.ACTIONS * 6)]
            self.api.approve(root, split, split, rows)
        hashes = [sha256((root / (s + ".json")).read_bytes()).hexdigest() for s in self.api.SPLITS]
        result = self.api.save(root / "result.json", dict(sources=hashes))
        counts = dict(motion_validation={a: [6, 6] for a in self.api.ACTIONS},
                      posture_validation={a: [0, 6] for a in room_v2.STATIC}, posture_enabled=False)
        review = root.parent.parent / "boundary-review.json"
        self.enterContext(patch.object(study_access, "REVIEWS", review))
        self.enterContext(patch.object(room_v2, "fit", side_effect=AssertionError))
        # All three artifacts are hash-matched and have identical validation decisions.
        for field in (None, "threshold", "half_gap"):
            model = dict(scale=[1., 1.], centers=[[0., 0.], [0., 0.]], threshold=.5, half_gap=.5, **counts)
            if field:
                model[field] = .25
            motion = self.api.save(root / "motion-v2.json",
                                   dict(model=model, sources=hashes, version=room_v2.VERSION))
            self.api.save(review, [dict(version="v2", approved=True, sources=hashes,
                                        result=result, motion=motion, **counts)])
            with self.subTest(field=field, consumer="calibration"), ownership(root.parent, root) as study:
                owner = SimpleNamespace(study=study, split="check-v2")
                if field:
                    with self.assertRaisesRegex(Rejected, "^unavailable$"):
                        check_split(owner)
                else:
                    check_split(owner)
            with self.subTest(field=field, consumer="stream"), patch.object(Stream, "replay") as replay:
                data = dict(study=str(root), split="train", consent=True, model="v2")
                stream = Stream(self.sources, data, threading.Event(), self.publish, self.failed.set)
                stream.run()
                self.assertEqual(replay.call_count, int(field is None))
                if field:
                    self.assertEqual(stream.code, "unavailable")

    def test_reviewed_models_and_independent_gates(self):
        from vision_csi import room_model, room_v2
        root = self.root.parent / "models"
        root.mkdir()
        (root / "created").write_bytes((self.root / "created").read_bytes())
        for split in self.api.SPLITS:
            journal(root, split=split, replay_cases=split == "train")
        rows = [row for row in self.api.load(root)[0]["rows"] if row["label"]]
        sample = next(row for row in rows if row["label"] == "walking")
        hashes = [sha256((root / (s + ".json")).read_bytes()).hexdigest() for s in self.api.SPLITS]
        scores = {"3": 18, "5": 18, "9": 18}
        model = dict(k=3, scale=[1.] * 34, center=[0.] * 34, radius=1.,
                     samples=[row["features"] for row in rows],
                     targets=[row["label"] for row in rows], validation_correct=scores)
        v1, v2 = root / "result.json", root / "motion-v2.json"
        result = self.api.save(v1, dict(model=model, sources=hashes))
        # Static spreads are zero. All walking windows have the same spread on both links.
        boundary = sample["features"][16] / 2
        gated = dict(scale=[1., 1.], centers=[[0., 0.], [0., 0.]], threshold=boundary, half_gap=boundary,
                     motion_validation={a: [6, 6] for a in self.api.ACTIONS},
                     posture_validation={a: [0, 6] for a in room_v2.STATIC}, posture_enabled=False)

        def save_motion():
            return self.api.save(v2, dict(model=gated, sources=hashes, version=room_v2.VERSION))

        reviews = [dict(version="v1", approved=True, sources=hashes, result=result, k=3,
                        validation_correct=scores),
                   dict(version="v2", approved=True, sources=hashes, result=result, motion=save_motion(),
                        motion_validation=gated["motion_validation"], posture_enabled=False,
                        posture_validation=gated["posture_validation"])]
        path = root.parent.parent / "reviewed-models.json"
        trusted = patch.object(study_access, "REVIEWS", path)
        trusted.start()
        self.addCleanup(trusted.stop)
        for module, name in ((room_model, "fit"), (room_model, "evaluate"), (room_v2, "fit"),
                             (room_v2, "locked"), (room_v2, "score"), (room_v2, "verify")):
            guard = patch.object(module, name, side_effect=AssertionError("forbidden"))
            guard.start()
            self.addCleanup(guard.stop)

        def reject(version):
            with ownership(root.parent, root) as study, self.assertRaises(Rejected):
                study.frozen(version)

        self.api.save(root / path.name, reviews)
        reject("v1")
        reject("v2")
        # Matching reviews and artifacts can agree on the wrong winner.
        for claimed, k in (({"3": 0, "5": 0, "9": 18}, 9), ({"3": 18, "5": 18, "9": 0}, 3)):
            with self.subTest(claimed=claimed):
                false_model = dict(model, validation_correct=claimed, k=k)
                digest = self.api.save(v1, dict(model=false_model, sources=hashes))
                self.api.save(path, [dict(reviews[0], result=digest, validation_correct=claimed, k=k)])
                reject("v1")
        self.api.save(v1, dict(model=model, sources=hashes))
        self.api.save(path, reviews)
        with ownership(root.parent, root) as study:
            for version, expected in (("v1", "walking"), ("v2", "moving")):
                with patch.object(room_model, "predict", wraps=room_model.predict) as predict:
                    detector = Inference(version, study.frozen(version))
                    validation = [r for r in study.sessions[1]["rows"] if r["label"]]
                    if version == "v1":
                        self.assertEqual(predict.call_count, 3 * len(validation))
                        for call in predict.call_args_list:
                            self.assertTrue(any(call.args[1] is r["features"] for r in validation))
                states = [detector.frame(t, row, [])["state"] for t, row in
                          [(1, sample), (2, sample), (3, None), (4, sample), (6, sample),
                           (7, dict(sample, boots="99:12"))]]
                self.assertEqual(states, ["uncertain", expected, "unavailable", "uncertain",
                                          "uncertain", "uncertain"])
        for version, expected in (("v1", "walking"), ("v2", "moving")):
            with self.subTest(version=version), patch.object(Stream, "wait", autospec=True):
                self.frames.clear()
                self.data = dict(study=str(root), split="train", consent=True, model=version)
                stream = self.start()
                stream.join(5)
                self.assertFalse(stream.is_alive())
                self.assertEqual(stream.code, "ok")
                self.assertFalse(self.failed.is_set())
                # Visual mismatch leaves CSI intact. Only the gap and reboot reset continuity.
                frames = self.frames[:7]
                self.assertEqual([f["state"] for f in frames],
                                 ["uncertain", expected, "unavailable", "uncertain", expected,
                                  "uncertain", expected])
                self.assertEqual([f["links"] for f in frames],
                                 [frames[0]["links"]] * 2 + [[]] + [frames[0]["links"]] * 4)
                self.assertEqual([(link["packets"], link["rssiDbm"]) for link in frames[0]["links"]],
                                 [(50, -50), (50, -51)])
                self.assertTrue(all(f["model"] == version for f in frames))
        gated["threshold"] = 99.
        save_motion()
        reject("v2")  # Unreviewed bytes.
        reviews[1]["motion"] = save_motion()
        self.api.save(path, reviews)
        reject("v2")  # Matching receipt, but the threshold contradicts training.
        # Keep a valid boundary and passing accuracy so only the false count fails.
        gated["threshold"] = boundary
        gated["motion_validation"]["walking"] = [5, 6]
        reviews[1]["motion"] = save_motion()
        self.api.save(path, reviews)
        reject("v2")
        gated["motion_validation"]["walking"] = [6, 6]
        gated["posture_enabled"] = reviews[1]["posture_enabled"] = True
        for action in room_v2.STATIC:
            gated["posture_validation"][action] = [6, 6]
        reviews[1]["motion"] = save_motion()
        self.api.save(path, reviews)
        reject("v2")
        model["radius"] = 5.
        self.api.save(v1, dict(model=model, sources=hashes))
        reject("v1")
        model["samples"][0] = [0.] * 34
        reviews[0]["result"] = self.api.save(v1, dict(model=model, sources=hashes))
        self.api.save(path, reviews)
        reject("v1")


if __name__ == "__main__":
    unittest.main()

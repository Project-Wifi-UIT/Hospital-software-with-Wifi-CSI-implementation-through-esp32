"""Adversarial owner and persistence checks on disposable synthetic studies."""
from contextlib import contextmanager
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import threading
import time
from types import SimpleNamespace
import unittest
from unittest.mock import patch
import uuid

sys.path.insert(0, str(Path(__file__).resolve().parent))
from synthetic_child import configure, Session
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Collector"))
from fixture import prepare
from calibration import Round, validate
from calibration_capture import camera as real_camera
import calibration_capture
import camera_preview
from camera_preview import launch as real_launch
import calibration_review
import study_access
from study_access import Rejected, ownership

source = Path(sys.argv.pop(1))


@contextmanager
def preview(owner):
    from vision_csi import room_camera
    cam = room_camera.Camera()
    import numpy as np
    cam.gray = np.zeros(14400)
    cam.last = 1000
    capture = SimpleNamespace(camera=cam, lock=threading.Lock(), api=room_camera)
    yield SimpleNamespace(_capture=capture, health=lambda: "running")


class Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.parent = prepare(source, Path(tmp.name)).parent
        cls.sources = configure(cls.parent.parent)
        cls.fake = patch("calibration_capture.camera", preview)
        cls.fake.start()
        cls.addClassCleanup(cls.fake.stop)

    def setUp(self):
        self.session = Session(None, self.sources)
        self.session.mode = "live"
        self.session.session = str(uuid.uuid4())
        self.root = self.parent / self._testMethodName
        self.key = str(uuid.uuid4())
        self.data = dict(round=self.key, split="train", create=True, pipe="csi-preview-" + uuid.uuid4().hex,
                         study=str(self.root), camera=True, record=True)
        self.approval = dict(round=self.key, standingAlone=True, sittingAlone=True,
                             walkingAlone=True, train=True, evaluate=True)
        self.addCleanup(self.close)

    def close(self):
        with self.session.cv:
            self.session.close()
        if self.session.calibration:
            self.session.calibration.join(4)
            self.assertFalse(self.session.calibration.is_alive())

    def call(self, name, data=None):
        return self.session.execute(dict(name="calibration" + name, data=data or dict(round=self.key)),
                                    threading.Event())

    def start(self, **fields):
        reply = self.call("Start", dict(self.data, **fields))
        self.assertTrue(reply["ok"], reply)
        return self.session.calibration

    def finish(self, owner, expected):
        owner.join(8)
        self.assertFalse(owner.is_alive())
        self.assertEqual(self.call("Status")["code"], expected)

    def review(self, timeout=10):
        owner = self.start()
        deadline = time.monotonic() + timeout
        while owner.snapshot.get("phase") != "review":
            self.assertTrue(owner.is_alive(), owner.code)
            self.assertLess(time.monotonic(), deadline, 'Timed out waiting for review')
            time.sleep(.01)
        return owner

    def test_exact_permissions(self):
        for mode, fields in [("synthetic", {}), ("offline", {}), ("live", dict(camera=1)),
                             ("live", dict(record=False)), ("live", dict(create=1)),
                             ("live", dict(extra=0)), ("live", dict(round="x")),
                             ("live", dict(pipe="remote")), ("live", dict(study="../study"))]:
            with self.assertRaises(Rejected):
                validate(mode, "calibrationStart", dict(self.data, **fields))
        for field in ("standingAlone", "sittingAlone", "walkingAlone", "evaluate"):
            self.assertEqual(self.call("Approve", dict(self.approval, **{field: False}))["code"], "denied")
        self.assertFalse(self.root.exists())

    def test_generic_cancel_after_install_preserves_success(self):
        owner = self.review()
        session = self.session
        dispatch = session.execute

        def late_cancel(msg, token):
            result = dispatch(msg, token)
            if owner.published:
                with session.cv:
                    session.accept(dict(v=1, session=session.session, kind="request",
                                        id=2, name="cancel", data=dict(id=1)))
            return result

        with patch.object(session, "execute", late_cancel), session.cv:
            session.accept(dict(v=1, session=session.session, kind="request",
                                id=1, name="calibrationApprove", data=self.approval))
            threading.Thread(target=session.worker, daemon=True).start()
            self.assertTrue(session.cv.wait_for(lambda: session.replies, 8))
            self.assertTrue((self.root / "train.json").exists())
            self.assertEqual(session.cancel["code"], "ok")
            self.assertEqual(session.replies[0]["code"], "ok")
        self.assertEqual(self.call("Cancel")["code"], "already_done")

    def test_pending_cancel(self):
        def request(i, name, data):
            return dict(v=1, session=self.session.session, kind="request", id=i, name=name, data=data)
        with self.session.cv:
            self.session.accept(request(1, "calibrationStart", self.data))
            self.session.accept(request(2, "calibrationCancel", dict(round=self.key)))
            _, token = self.session.active[1]
            self.assertTrue(token.is_set())
            worker = threading.Thread(target=self.session.worker, daemon=True)
            worker.start()
            self.assertTrue(self.session.cv.wait_for(lambda: len(self.session.replies) == 2, 2))
            replies = {r["id"]: r["code"] for r in self.session.replies}
            self.assertEqual(replies, {1: "cancelled", 2: "ok"})
        self.assertFalse(self.root.exists())
        self.assertEqual(self.call("Start", self.data)["code"], "already_done")
        self.assertEqual(self.call("Cancel", dict(round=str(uuid.uuid4())))["code"], "already_done")

    def test_recheck_each_launch_after_preparation(self):
        from vision_csi import room_camera
        self.root.mkdir()
        (self.root / "created").write_text(str(time.time()))
        for cuda in (True, False):
            with self.subTest(cuda=cuda), ownership(self.parent, self.root) as study:
                marker = self.root / "withdrawn"
                self.addCleanup(marker.unlink, missing_ok=True)
                device = camera_preview.Preview(None, None, None, threading.Event(), 0, self.session.cv)
                device.authorize = study.check
                with (patch.object(camera_preview, "launch", real_launch),
                      patch.object(camera_preview, "safe", side_effect=lambda _: marker.touch()),
                      patch.object(camera_preview.subprocess, "Popen", side_effect=OSError) as spawn):
                    with self.assertRaisesRegex(Rejected, "^withdrawn$"):
                        device.attempt(room_camera, cuda, None)
                    marker.unlink()
                    spawn.assert_not_called()

    def race_health(self, at, fault=None):
        from synthetic_child import radio
        from vision_csi import room_study
        entered = threading.Event()
        joined = threading.Event()

        @contextmanager
        def collector(root):
            with radio(root) as active:
                yield active
            if fault == "radio":
                raise OSError("synthetic teardown failure")

        class Device:
            def __init__(self, sources, pipe, name, token, origin, gate):
                self.cancelled = token
                self.cleanup_error = False
                self.ready = threading.Event()
                self._capture = SimpleNamespace(camera=SimpleNamespace(last=1000))
                self.calls = 0

            def start(self):
                self.ready.set()

            def health(self):
                self.calls += 1
                if self.calls == at:
                    entered.set()
                    if not self.cancelled.owner.cancelled.wait(3):
                        raise TimeoutError()
                return "unavailable" if self.cancelled.is_set() else "running"

            def join(self):
                joined.set()
                if fault == "join":
                    raise OSError("synthetic join failure")
                self.cleanup_error = fault == "camera"

        with (patch.object(calibration_capture, "camera", real_camera),
              patch.object(calibration_capture, "Preview", Device),
              patch.object(room_study, "radio", collector)):
            owner = self.start()
            self.assertTrue(entered.wait(4))
            reply = self.call("Cancel")
            self.assertTrue(joined.is_set())
            self.assertFalse(owner.is_alive())
            self.assertEqual(reply["code"], "unavailable" if fault else "ok")
            self.assertEqual(owner.cleanup_error, bool(fault))
            with ownership(self.parent, self.root) as study:
                self.assertFalse(study.sessions)
            self.key = str(uuid.uuid4())
            self.data.update(round=self.key, create=False, pipe="csi-preview-" + uuid.uuid4().hex)
            if fault:
                self.assertEqual(self.call("Start", self.data)["code"], "unavailable")
            else:
                self.assertEqual(owner.code, "cancelled")
        if not fault:
            self.review()
            self.assertTrue(self.call("Cancel")["ok"])

    def test_cancel_at_camera_start(self):
        self.race_health(1)

    def test_cancel_at_camera_poll(self):
        self.race_health(2)

    def test_camera_teardown_fault(self):
        self.race_health(1, "camera")

    def test_camera_join_fault(self):
        self.race_health(2, "join")

    def test_radio_teardown_fault(self):
        self.race_health(2, "radio")

    def test_contention(self):
        from vision_csi import room_study
        with room_study.exclusive(self.root):
            self.finish(self.start(), "study_busy")
        self.assertFalse(self.root.exists())

    def test_expiry(self):
        self.root.mkdir()
        (self.root / "created").write_text("0")
        self.finish(self.start(create=False), "expired")
        self.assertFalse((self.root / "lan.sqlite3").exists())

    def test_missing_existing(self):
        self.finish(self.start(create=False), "unavailable")
        self.assertFalse(self.root.exists())

    def test_wrong_split(self):
        self.root.mkdir()
        (self.root / "created").write_text(str(time.time()))
        self.finish(self.start(split="test", create=False), "denied")
        self.assertFalse((self.root / "lan.sqlite3").exists())

    def test_no_devices(self):
        self.finish(self.start(study=str(self.parent / "missing")), "unavailable")

    def test_reference_failure(self):
        self.finish(self.start(study=str(self.parent / "unstable")), "unavailable")

    def test_cancel_during_startup(self):
        entered = threading.Event()
        def pause(owner, _):
            entered.set()
            owner.cancelled.wait(4)
        with patch.object(Round, "pause", pause):
            owner = self.start()
            self.assertTrue(entered.wait(4))
            self.assertEqual(self.call("Cancel")["code"], "ok")
            self.finish(owner, "cancelled")
        with ownership(self.parent, self.root) as study:
            self.assertFalse(study.sessions)

    def test_revoked_during_acquisition(self):
        def revoke(owner, _):
            (self.root / "withdrawn").touch()
            owner.seconds = 101
        with patch.object(Round, "pause", revoke):
            self.finish(self.start(), "withdrawn")
        self.assertFalse((self.root / "train.json").exists())

    def test_review_withdrawal(self):
        owner = self.review()
        (self.root / "withdrawn").touch()
        self.finish(owner, "withdrawn")
        self.assertFalse(self.call("Approve", self.approval)["ok"])
        self.assertFalse((self.root / "train.json").exists())

    def test_payload_tamper(self):
        self.review()
        next((self.root / "lan").glob("*.bin")).write_bytes(b"synthetic")
        self.assertFalse(self.call("Approve", self.approval)["ok"])
        self.assertFalse((self.root / "train.json").exists())

    def test_no_leak_cancel_retry(self):
        owner = self.review()
        status = self.call("Status")["data"]
        self.assertEqual(set(status), set("round phase cue remainingMs step cameraReady radioReady difference quality standing sitting walking trainRequired".split()))
        self.assertNotIn(str(self.root), json.dumps(status))
        self.assertEqual(self.call("Cancel")["code"], "ok")
        self.finish(owner, "cancelled")
        self.assertEqual(self.call("Start", self.data)["code"], "already_done")
        self.key = str(uuid.uuid4())
        self.data.update(round=self.key, create=False, pipe="csi-preview-" + uuid.uuid4().hex)
        self.review()
        self.assertTrue(self.call("Approve", dict(self.approval, round=self.key))["ok"])
        with ownership(self.parent, self.root) as study:
            self.assertEqual(study.sessions[0]["session"], self.key)

    def test_interruption_never_promotes(self):
        self.review()
        with patch.object(calibration_review, "install", side_effect=OSError("private")):
            reply = self.call("Approve", self.approval)
        self.assertEqual(reply["code"], "unavailable")
        self.assertIsNone(reply["data"])
        with ownership(self.parent, self.root) as study:
            self.assertFalse(study.sessions)
            self.assertTrue(list(self.root.glob("*.pending")))
        self.assertFalse(self.call("Approve", self.approval)["ok"])

    def test_independent_fresh_check(self):
        from hashlib import sha256
        from vision_csi import room_study, room_v2
        from fixture import journal
        self.root.mkdir()
        (self.root / "created").write_text(str(time.time()))
        for split in room_study.SPLITS:
            journal(self.root, split=split)
        hashes = [sha256((self.root / (s + ".json")).read_bytes()).hexdigest() for s in room_study.SPLITS]
        result = room_study.save(self.root / "result.json", dict(sources=hashes))
        train = room_study.load(self.root)[0]["rows"]
        boundary = next(row["features"][16] for row in train if row["label"] == "walking") / 2
        model = dict(scale=[1., 1.], centers=[[0., 0.], [0., 0.]], threshold=boundary, half_gap=boundary,
                     motion_validation={a: [6, 6] for a in room_study.ACTIONS},
                     posture_validation={a: [0, 6] for a in room_v2.STATIC}, posture_enabled=False)
        motion = room_study.save(self.root / "motion-v2.json",
                                 dict(model=model, sources=hashes, version=room_v2.VERSION))
        path = self.parent.parent / "reviewed-models.json"
        room_study.save(path, [dict(version="v2", approved=True, sources=hashes, result=result,
                                    motion=motion, motion_validation=model["motion_validation"],
                                    posture_enabled=False, posture_validation=model["posture_validation"])])
        self.data.update(split="check-v2", create=False)
        with patch.object(study_access, "REVIEWS", path), patch.object(room_v2, "score", side_effect=AssertionError):
            # Verifying three synthetic journals can take longer than 10 s on a busy host.
            owner = self.review(timeout=45)
            self.assertFalse(owner.snapshot["trainRequired"])
            self.assertEqual(self.call("Approve", self.approval)["code"], "denied")
            self.assertTrue(self.call("Approve", dict(self.approval, train=False))["ok"])
        saved = json.loads((self.root / "check-v2-reviewed.json").read_bytes())
        self.assertEqual(saved["permissions"], ["CSI", "CAMERA", "EVALUATE"])
        self.assertEqual(saved["sources"], hashes)
        self.assertNotIn("check", saved)
        self.assertFalse((self.root / "check-v2.json").exists())

    def test_label_threshold_and_hash_overlap(self):
        from vision_csi import room_study
        def rows(count):
            return [dict(cue=action, visual=dict(candidate="moving" if action == "walking" else action),
                         start_us=(i * 3 + index) * 1000000, features=[1.] * 34, session="new",
                         boots="1:2", hashes=["batch"], label=None)
                    for index, action in enumerate(room_study.ACTIONS) for i in range(count)]
        study = SimpleNamespace(sessions=[], created=time.time())
        owner = SimpleNamespace(study=study, sid="new", verify=lambda _: None, split="train")
        with self.assertRaises(ValueError):
            calibration_review.candidate(owner, rows(5))
        _, saved = calibration_review.candidate(owner, rows(6))
        self.assertEqual(room_study.decisions(saved["rows"])["walking"], 6)
        study.sessions.append(saved)
        owner.sid = "other"
        with self.assertRaises(Rejected):
            calibration_review.candidate(owner, rows(6))

    def test_shutdown_drains_owner(self):
        entered = threading.Event()
        def pause(owner, _):
            entered.set()
            owner.cancelled.wait(3)
        messages = []
        self.session.pipe = SimpleNamespace(write=messages.append)
        with patch.object(Round, "pause", pause):
            owner = self.start()
            self.assertTrue(entered.wait(4))
            with self.session.cv:
                self.session.stop = self.session.reply(dict(name="stop"))
                self.session.close()
            self.session.writer()
            self.assertFalse(owner.is_alive())
            self.assertEqual(messages[0]["code"], "ok")
        with ownership(self.parent, self.root) as study:
            self.assertFalse(study.sessions)

    def test_atomic_no_replace(self):
        self.root.mkdir()
        temp, target = self.root / "partial", self.root / "reviewed"
        target.write_bytes(b"original")
        temp.write_bytes(b"new")
        with self.assertRaises(OSError):
            calibration_review.install(temp, target)
        self.assertEqual(target.read_bytes(), b"original")


if __name__ == "__main__":
    unittest.main()

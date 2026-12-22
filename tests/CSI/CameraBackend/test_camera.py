"""Offline only. Load the pinned camera math, never open a device."""
from io import BytesIO
from pathlib import Path
import sys
import threading
import unittest
from unittest.mock import patch
import uuid

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "src/CSI/Bridge"))
from research_sources import ResearchSources
from protocol import Session
import camera_preview as preview


class Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        sources = ResearchSources(Path(root))
        sources.verify()
        from vision_csi import room_camera
        cls.api = room_camera

    def setUp(self):
        self.data = dict(camera="hp", consent=True, pipe="csi-preview-" + "a"*32)

    def test_exact_contract(self):
        for mode in ("offline", "synthetic"):
            self.assertEqual(preview.validate(mode, "previewStart", self.data), "denied")
            self.assertEqual(preview.validate(mode, "previewStop", None), "denied")
        self.assertIsNone(preview.validate("live", "previewStart", self.data))
        self.assertIsNone(preview.validate("live", "previewStop", None))
        self.assertEqual(preview.validate("live", "previewStop", {}), "invalid_request")
        for edit in (dict(consent=False), dict(consent=1), dict(consent="true"),
                     dict(camera="other"), dict(file="ignored"), dict(pipe=None),
                     dict(pipe=self.data["pipe"].upper()), dict(pipe=self.data["pipe"] + "\n"),
                     dict(pipe=self.data["pipe"][:-1]), dict(pipe=r"\\host\pipe\test")):
            self.assertIsNotNone(preview.validate("live", "previewStart", self.data | edit))

    def test_hp_command(self):
        for cuda in (True, False):
            with patch.object(preview, "safe"), patch.object(preview.subprocess, "Popen") as popen:
                preview.launch(self.api, cuda, threading.Event(), threading.Condition())
                command = popen.call_args.args[0]
                self.assertIn("video=HP True Vision FHD Camera", command)
                self.assertIn("dshow", command)
                self.assertIn("-an", command)
                self.assertEqual(command[-1], "pipe:1")
                self.assertNotIn("-t", command)
                self.assertEqual(popen.call_args.kwargs["stderr"], preview.subprocess.DEVNULL)
                filters = command[command.index("-vf") + 1]
                self.assertEqual("scale_cuda=640:360" in filters, cuda)
                self.assertIn("scale=160:90:flags=area,format=gray", filters)

    def test_warmup_cancelled_before_launch(self):
        cancelled = threading.Event()
        cancelled.set()
        owner = preview.Preview(None, None, None, cancelled, 0, threading.Condition())
        with patch.dict(preview.os.environ, CSI_CUDA_CACHE="synthetic"), patch.object(Path, "mkdir"), \
             patch.object(preview, "safe"), patch.object(preview.subprocess, "Popen") as spawn:
            self.assertFalse(owner.warm_cuda(self.api))
            spawn.assert_not_called()

    def test_compiler_timeout_reaps_before_fallback(self):
        owner = preview.Preview(None, None, None, threading.Event(), 0, threading.Condition())
        with patch.dict(preview.os.environ, CSI_CUDA_CACHE="synthetic"), patch.object(Path, "mkdir"), \
             patch.object(preview, "launch") as launch, patch.object(preview.time, "monotonic", side_effect=[0, 29.99, 30]):
            process = launch.return_value
            process.poll.return_value = None
            self.assertFalse(owner.warm_cuda(self.api))
            process.kill.assert_called_once()
            process.wait.assert_called_once()
            self.assertFalse(owner.cleanup_error)

    def test_withdrawal_during_launch_preparation(self):
        from unittest.mock import Mock
        for attempt in (1, 2):
            with self.subTest(attempt=attempt):
                session = Session(Mock(), Mock())
                session.session, session.mode = str(uuid.uuid4()), "live"
                start = dict(v=1, session=session.session, kind="request",
                             id=1, name="previewStart", data=self.data)
                with session.cv:
                    session.accept(start)
                    session.work.popleft()
                cancelled = session.active[1][1]
                preparing, resume, timed_out = threading.Event(), threading.Event(), threading.Event()

                def prepare(_):
                    if safe.call_count == attempt:
                        preparing.set()
                        if not resume.wait(4):
                            timed_out.set()
                            raise TimeoutError()

                # The first CUDA attempt fails before reaching the CPU path.
                # Count launches only after the real session accepts withdrawal.
                with (patch.object(preview.win, "CreateFile", return_value=42),
                      patch.object(preview.win, "CloseHandle"),
                      patch.object(preview, "server", return_value=7),
                      patch.object(preview, "safe", side_effect=prepare) as safe,
                      patch.object(preview.subprocess, "Popen", side_effect=OSError) as popen):
                    worker = threading.Thread(target=session.execute, args=(start, cancelled), daemon=True)
                    worker.start()
                    try:
                        self.assertTrue(preparing.wait(3))
                        self.assertEqual(popen.call_count, attempt - 1)
                        popen.reset_mock()
                        with session.cv:
                            session.accept(dict(start, id=2, name="previewStop", data=None))
                        self.assertTrue(cancelled.is_set())
                    finally:
                        resume.set()
                        worker.join(3)
                        session.preview.join(3)
                    self.assertFalse(session.preview.is_alive())
                    self.assertEqual([reply["code"] for reply in session.replies], ["cancelled"])
                    self.assertFalse(timed_out.is_set())
                    self.assertFalse(worker.is_alive())
                    popen.assert_not_called()

    def test_score_is_from_strip_alone(self):
        size = self.api.RGB_SIZE
        strip = bytes(self.api.PACKET_SIZE - size)
        alternate = (b"\xff"*120 + bytes(640*3 - 120))*90
        capture = preview.Capture(self.api, True)
        frames = BytesIO(bytes(size) + strip + b"\xff"*size + strip + b"\xff"*size + alternate)
        with patch.object(preview.time, "monotonic", side_effect=[1.01, 1.11, 1.21]):
            capture.read(frames, threading.Event())
        self.assertEqual(capture.sequence, 3)
        self.assertEqual(capture.camera.gray.size, 160 * 90)
        self.assertEqual(len(capture.camera.preview), 640 * 360 * 3)
        a, b, c = [image for _, image in capture.camera.frames[1]]
        self.assertEqual(self.api.difference(a, b), 0)
        self.assertEqual(self.api.difference(b, c), .25)
        owner = preview.Preview(None, None, None, threading.Event(), 0, threading.Condition())
        owner._capture = capture
        with patch.object(owner, "health", return_value="running"), patch.object(
                preview.time, "monotonic", side_effect=[1.25, 2]):
            self.assertEqual(owner.score(), (1.21, .25))
            self.assertIsNone(owner.score())
        capture.clear()
        self.assertIsNone(capture.camera.preview)
        self.assertIsNone(capture.camera.gray)
        self.assertFalse(capture.camera.frames)

    def test_slow_consumer_and_short_read(self):
        capture = preview.Capture(self.api, False)
        packet = bytes(self.api.PACKET_SIZE)
        with patch.object(preview.time, "monotonic", side_effect=[2.02, 2.04, 2.08]):
            capture.read(BytesIO(packet * 3 + b"short"), threading.Event())
        self.assertEqual(capture.latest()[0], 3)
        self.assertEqual(len(capture.scores), 1)
        self.assertTrue(capture.ended)

    def test_stop_preempts_queued_preview_only(self):
        session = Session(None)
        session.session, session.mode = str(uuid.uuid4()), "live"
        with session.cv:
            for i, (name, data) in enumerate((("recordingStart", {}), ("previewStart", self.data),
                                              ("previewStop", {}), ("previewStop", None)), 1):
                session.accept(dict(v=1, session=session.session, kind="request", id=i, name=name, data=data))
                if i == 3:
                    self.assertFalse(session.active[2][1].is_set())
            self.assertFalse(session.active[1][1].is_set())
            self.assertTrue(session.active[2][1].is_set())
            self.assertEqual(session.work[0]["id"], 4)
            session.close()
            self.assertTrue(session.active[1][1].is_set())

    def test_shutdown_racing_preview_stop(self):
        from unittest.mock import Mock
        session = Session(Mock())
        owner = session.preview = Mock()
        owner.cleanup_error = False
        owner.is_alive.return_value = False
        # Simulate the command worker retiring the preview during writer.join.
        owner.join.side_effect = lambda _: setattr(session, "preview", None)
        session.stop = dict(ok=True, name="stop")
        session.writer()
        owner.is_alive.assert_called_once()
        session.pipe.write.assert_called_once_with(dict(ok=True, name="stop"))


if __name__ == "__main__":
    root = sys.argv.pop(1)
    unittest.main()

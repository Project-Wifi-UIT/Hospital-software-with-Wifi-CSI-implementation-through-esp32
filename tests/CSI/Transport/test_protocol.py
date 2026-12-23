"""Offline checks for the Python reader, worker and priority writer."""
from pathlib import Path
import struct
import sys
import threading
import unittest
import uuid

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "src/CSI/Bridge"))
from protocol import Pipe, Session


class Fixture:
    def __init__(self):
        self.messages = []

    def write(self, msg):
        self.messages.append(msg)


class ProtocolTests(unittest.TestCase):
    def setUp(self):
        self.pipe = Fixture()
        self.session = Session(self.pipe)
        self.guid = str(uuid.uuid4())
        self.accept(1, "hello", {"mode": "synthetic"})
        self.session.work.clear()
        self.session.active.clear()

    def accept(self, ident, name="health", data=None, **changes):
        msg = dict(v=1, kind="request", id=ident, session=self.guid, name=name, data=data)
        msg.update(changes)
        with self.session.cv:
            self.session.accept(msg)

    def test_bad_frames(self):
        pipe = object.__new__(Pipe)
        for body in (b"", b"\xef\xbb\xbf{}", b'"\xff"', b'{"v":1,"v":1}',
                     b"NaN", b"Infinity", b"1e500", b"{" ):
            chunks = iter((struct.pack("<I", len(body)), body))
            pipe.exact = lambda n: next(chunks)
            with self.assertRaises(ValueError):
                pipe.read()
        pipe.exact = lambda n: struct.pack("<I", 1048577)
        with self.assertRaises(ValueError):
            pipe.read()

    def test_bad_requests(self):
        for changes in (dict(v=True), dict(v=2), dict(kind="event"), dict(session=str(uuid.uuid4())),
                        dict(extra=False), dict(data=[]), dict(name="hello"), dict(name="")):
            with self.assertRaises(ValueError):
                self.accept(2, **changes)
        self.accept(3)
        for ident in (True, 0, -1, 2, 3):
            with self.assertRaises(ValueError):
                self.accept(ident)

    def test_pressure(self):
        for ident in range(2, 16):
            self.accept(ident)
        self.accept(16, "cancel", {"id": 2})
        self.assertEqual(self.session.replies[0]["code"], "cancelled")
        self.assertEqual(self.session.cancel["id"], 16)
        self.assertEqual(len(self.session.active), 13)
        self.accept(17, "stop")
        self.session.writer()
        self.assertEqual([m["name"] for m in self.pipe.messages], ["stop"])

    def test_overtake(self):
        self.accept(2)
        self.accept(5, "cancel", {"id": 2})
        self.accept(3)
        self.accept(4)
        with self.assertRaises(ValueError):
            self.accept(5)
        self.assertEqual(self.session.cancel["code"], "ok")
        self.assertEqual(self.session.replies[0]["id"], 2)

    def test_running_cancel_waits_for_worker_before_terminal(self):
        entered = threading.Event()
        interrupted = threading.Event()
        execute = self.session.execute

        def stalled(msg, cancelled):
            if msg["id"] == 2:
                entered.set()
                if cancelled.wait(2):
                    interrupted.set()
            return execute(msg, cancelled)

        self.session.execute = stalled
        self.accept(2)
        worker = threading.Thread(target=self.session.worker, daemon=True)
        worker.start()
        try:
            self.assertTrue(entered.wait(1))
            with self.session.cv:
                self.accept(3, "cancel", {"id": 2})
                self.assertTrue(interrupted.wait(1))
                self.assertEqual(self.session.cancel["id"], 3)
                self.assertEqual(self.session.cancel["code"], "ok")
                self.assertIn(2, self.session.active)
                self.assertFalse(self.session.replies)
                self.accept(4)
                self.assertTrue(self.session.cv.wait_for(lambda: len(self.session.replies) == 2, 1))
                self.assertEqual([(r["id"], r["code"]) for r in self.session.replies],
                                 [(2, "cancelled"), (4, "ok")])
                self.assertFalse(self.session.active)
        finally:
            with self.session.cv:
                self.session.close()
            worker.join(1)
        self.assertFalse(worker.is_alive())

    def test_permission(self):
        cancelled = threading.Event()
        for hz in (0, -1, True, 121, 1.2):
            reply = self.session.execute(dict(name="syntheticStart", data=dict(hz=hz)), cancelled)
            self.assertEqual(reply["code"], "invalid_request")
        self.session.mode = "offline"
        reply = self.session.execute(dict(name="syntheticStart", data=dict(hz=1)), cancelled)
        self.assertEqual(reply["code"], "denied")
        self.assertEqual(self.session.execute(dict(name="run", data=None), cancelled)["code"], "unsupported")


if __name__ == "__main__":
    unittest.main()

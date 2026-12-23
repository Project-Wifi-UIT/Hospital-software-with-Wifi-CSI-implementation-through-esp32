"""Only disposable, synthetic sessions and pinned Python sources."""
from contextlib import closing
import json
import os
from pathlib import Path
import sqlite3
import sys
from tempfile import TemporaryDirectory
from threading import Event
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Collector"))
from fixture import prepare, journal, ResearchSources
from protocol import Session
import replay

source = Path(sys.argv.pop(1))


class ReplayTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        base = Path(temp.name)
        cls.root = prepare(source, base)
        sources = ResearchSources(base)
        sources.verify()
        journal(cls.root, split="train", replay_cases=True)
        journal(cls.root, split="validation")
        from vision_csi import room_model, room_study, room_v2
        import evaluation
        cls.api = room_study
        cls.guards = []
        for module, name in ((room_model, "predict"), (room_v2, "Detector"), (room_study, "radio"),
                             (room_study, "save"), (evaluation, "evaluate")):
            guard = patch.object(module, name, side_effect=AssertionError)
            cls.guards.append(guard.start())
            cls.addClassCleanup(guard.stop)
        cls.owner = Session(None, sources)
        cls.owner.mode = "offline"
        cls.owner.session = "00000000-0000-4000-8000-000000000001"
        cls.item = cls.listing()
        assert cls.item["state"] == "verified"

    @classmethod
    def listing(cls):
        request = dict(name="datasetList", data=dict(offset=0, limit=1))
        return cls.owner.execute(request, Event())["data"]["items"][0]

    def setUp(self):
        self.cancel = Event()
        self.data = dict(id=self.item["id"], version=self.item["version"], split="train",
                         consent=True, offset=0, limit=1)

    def tearDown(self):
        for guard in self.guards:
            guard.assert_not_called()

    def call(self, **updates):
        msg = dict(name="replayWindows", data=dict(self.data, **updates))
        reply = self.owner.execute(msg, self.cancel)
        if not reply["ok"]:
            self.assertIsNone(reply["data"])
        return reply

    def test_requests(self):
        for change in (dict(id="../"), dict(version=""), dict(split="all"), dict(model="v1"),
                       dict(consent=1), dict(consent=False), dict(offset=True), dict(offset=4096),
                       dict(limit=0), dict(limit=129), dict(limit=1.5), dict(path="private")):
            self.assertIn(self.call(**change)["code"], ("invalid_request", "denied"))
        for mode in ("synthetic", "live"):
            with patch.object(self.owner, "mode", mode):
                self.assertEqual(self.call()["code"], "denied")

    def test_lock_version_and_expiry(self):
        with self.api.exclusive(self.root):
            self.assertEqual(self.call()["code"], "study_busy")
        self.assertEqual(self.call(version="f"*64)["code"], "denied")
        self.assertEqual(self.call(split="test")["code"], "unavailable")
        with patch.object(self.api.time, "time", return_value=float(
                (self.root / "created").read_text()) + self.api.LIFE):
            self.assertEqual(self.call()["code"], "expired")
        marker = self.root / "withdrawn"
        marker.touch()
        self.addCleanup(marker.unlink)
        self.assertEqual(self.call()["code"], "withdrawn")

    def test_drain(self):
        owner = Session(None)
        owner.mode, owner.session = "offline", self.owner.session

        def send(i, name, data):
            owner.accept(dict(v=1, session=owner.session, kind="request", id=i, name=name, data=data))

        with owner.cv:
            send(1, "replayWindows", self.data)
            send(2, "datasetDrain", None)
            send(3, "replayWindows", self.data)
            self.assertEqual([(r["id"], r["code"]) for r in owner.replies],
                             [(1, "cancelled"), (3, "busy")])
            self.assertEqual(list(owner.active), [2])

    def test_pages_and_same_stamp_corruption(self):
        page = self.call(limit=2)["data"]
        self.assertEqual(page["models"], {})
        self.assertEqual([row["elapsedUs"] for row in page["windows"]], [0, 1000000])
        self.assertEqual(self.call(offset=2)["data"]["windows"], [
            dict(elapsedUs=2000000, actual=None, measured=False, links=[])])
        for text in ("esp32", "session", "boot", "hashes", "features", "cue", "visual", "start_us"):
            self.assertNotIn(text, json.dumps(page))
        # Corrupt a different split, outside the probe's requested window.
        rows = json.loads((self.root / "validation.json").read_bytes())["rows"]
        sample = next(row for row in rows if "hashes" in row)
        path = next((self.root / "lan").glob("*" + sample["hashes"][0] + ".bin"))
        raw, stat = path.read_bytes(), path.stat()

        def replace(content):
            path.write_bytes(content)
            os.utime(path, ns=(stat.st_atime_ns, stat.st_mtime_ns))

        self.addCleanup(replace, raw)
        replace(bytes([raw[0] ^ 1]) + raw[1:])
        self.assertFalse(self.call()["ok"])

    def test_cancel_before_release(self):
        with patch.object(replay, "approvals", side_effect=lambda *_: self.cancel.set()):
            self.assertEqual(self.call()["code"], "cancelled")

    def test_split_leakage(self):
        path = self.root / "validation.json"
        self.restore_after_test(path)
        original = path.read_bytes()
        doc = json.loads(original)
        train = json.loads((self.root / "train.json").read_bytes())
        target = next(row for row in doc["rows"] if "hashes" in row)
        target["hashes"] = next(row["hashes"] for row in train["rows"] if "hashes" in row)
        path.write_text(json.dumps(doc))
        item = self.listing()
        self.assertEqual(item["state"], "denied")
        self.assertEqual(self.call(version=item["version"])["code"], "denied")

    def restore_after_test(self, path):
        stat = path.stat()
        self.addCleanup(os.utime, path, ns=(stat.st_atime_ns, stat.st_mtime_ns))
        self.addCleanup(path.write_bytes, path.read_bytes())

    def test_unfinished_journal(self):
        self.restore_after_test(self.root / "lan.sqlite3")
        with closing(sqlite3.connect(self.root / "lan.sqlite3")) as db, db:
            db.execute("UPDATE sessions SET capture_state='interrupted' WHERE session_id='train'")
        item = self.listing()
        self.assertEqual(item["state"], "denied")
        self.assertFalse(self.call(version=item["version"])["ok"])


if __name__ == "__main__":
    unittest.main()

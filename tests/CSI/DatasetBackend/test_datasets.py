"""Only disposable synthetic journals. No collector, camera or live services."""
from contextlib import closing
from hashlib import sha256
import json
from pathlib import Path
import shutil
import sqlite3
import sys
from tempfile import TemporaryDirectory
from threading import Event
import time
import unittest
from unittest.mock import patch
import uuid

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Collector"))
from fixture import journal, prepare, ResearchSources
from protocol import Session
from dataset_storage import SUMMARY, TEMP
import datasets

source = Path(sys.argv.pop(1))


class Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        base = Path(temp.name)
        root = prepare(source, base)
        cls.sources = ResearchSources(base)
        cls.sources.verify()
        from vision_csi import room_study
        cls.api = room_study
        journal(root, split="train")
        cls.template = root.rename(base / "template")
        cls.parent = root.parent

    def setUp(self):
        self.root = self.parent / "private-name"
        shutil.copytree(self.template, self.root)
        self.addCleanup(shutil.rmtree, self.root, True)
        self.train = self.root / "train.json"
        self.session = Session(None, self.sources)
        self.session.mode = "offline"
        self.grant = self.sources.root / uuid.uuid4().hex
        grants = patch.object(datasets, "GRANTS", self.grant)
        grants.start()
        self.addCleanup(grants.stop)
        self.cancel = Event()

    def call(self, name, **data):
        reply = self.session.execute(dict(name="dataset" + name, data=data), self.cancel)
        self.assertNotIn("private-name", str(reply))
        return reply

    def item(self):
        return self.call("List", offset=0, limit=1)["data"]["items"][0]

    def selection(self):
        item = self.item()
        return dict(id=item["id"], version=item["version"])

    def withdraw(self, selected):
        return self.call("Withdraw", **selected, confirm="DELETE_STUDY")

    def test_modes_bounds_and_shape(self):
        for mode in ("synthetic", "live"):
            self.session.mode = mode
            self.assertEqual(self.call("List", offset=0, limit=1)["code"], "denied")
            self.assertEqual(self.session.execute(dict(name="datasetDrain", data=None),
                                                  self.cancel)["code"], "denied")
        self.session.mode = "offline"
        self.assertEqual(self.call("Drain", extra=True)["code"], "invalid_request")
        for payload in (dict(offset=False, limit=1), dict(offset=-1, limit=1),
                        dict(offset=0, limit=9), dict(offset=0, limit=1, path="..")):
            self.assertEqual(self.call("List", **payload)["code"], "invalid_request")
        self.assertEqual(self.call("Withdraw", id="../", version="0"*64,
                                   confirm="DELETE_STUDY")["code"], "invalid_request")
        self.assertEqual(self.call("Withdraw", **self.selection(), confirm=True)["code"], "denied")
        self.cancel.set()
        self.assertEqual(self.call("List", offset=0, limit=1)["code"], "cancelled")

    def test_zero_reviewed_and_pagination(self):
        self.train.unlink()
        self.assertEqual(self.item()["state"], "unreviewed")
        other = self.parent / "other"
        other.mkdir()
        self.addCleanup(shutil.rmtree, other)
        (other / "created").write_text(str(time.time()))
        first = self.item()
        page = self.call("List", offset=1, limit=1)["data"]
        self.assertEqual(page["total"], 2)
        self.assertNotEqual(first["id"], page["items"][0]["id"])
        self.assertFalse(self.withdraw(dict(id=first["id"], version=page["items"][0]["version"]))["ok"])

    def test_expired_cleanup_no_data(self):
        (self.root / "created").write_text(str(time.time() - 90*86400))
        with patch.object(datasets, "Study", side_effect=AssertionError) as study:
            item = self.item()
            self.assertEqual((item["state"], item["sessions"], item["daysLeft"]), ("expired", [], 0))
            self.assertTrue(self.withdraw(self.selection())["ok"])
            study.assert_not_called()

    def test_revoked_and_split_gap(self):
        train = json.loads(self.train.read_bytes())
        train["permissions"] = ["CSI", "CAMERA"]
        self.train.write_text(json.dumps(train))
        self.assertEqual(self.item()["state"], "denied")
        self.train.rename(self.root / "test.json")
        self.assertEqual(self.item()["state"], "denied")

    def test_reused_session_and_provenance(self):
        data = json.loads(self.train.read_bytes())
        data["split"] = "validation"
        path = self.root / "validation.json"
        path.write_text(json.dumps(data))
        self.assertEqual(self.item()["state"], "denied")
        data["session"] = "distinct"
        for row in data["rows"]:
            if "features" in row:
                row["session"] = "distinct"
        path.write_text(json.dumps(data))
        self.assertEqual(self.item()["state"], "denied")

    def test_packet_hash_and_feature_corruption(self):
        packet = next((self.root / "lan").iterdir())
        raw = packet.read_bytes()
        packet.write_bytes(raw[:-1] + bytes([raw[-1] ^ 1]))
        self.assertEqual(self.item()["state"], "denied")
        packet.write_bytes(raw)
        data = json.loads(self.train.read_bytes())
        data["rows"][-1]["features"][0] += 1
        self.train.write_text(json.dumps(data))
        self.assertEqual(self.item()["state"], "denied")

    def fresh(self):
        journal(self.root, split="validation")
        journal(self.root, split="test")
        with patch.object(self.api, "SPLITS", (*self.api.SPLITS, "fresh")):
            journal(self.root, split="fresh")
        temp = self.root / "fresh.json"
        original = json.loads(temp.read_bytes())
        temp.unlink()
        return dict(version=1, approval="REVIEWED", permissions=["CSI", "CAMERA", "EVALUATE"],
                    reviewed=original["reviewed"], session=dict(rows=original["rows"], session="fresh"),
                    sources=[sha256((self.root / (s + ".json")).read_bytes()).hexdigest()
                             for s in self.api.SPLITS])

    def test_fresh_check_and_source_binding(self):
        data = self.fresh()
        path = self.root / "check-v2-reviewed.json"
        path.write_text(json.dumps(data))
        item = self.item()
        self.assertEqual([s["split"] for s in item["sessions"]], [*self.api.SPLITS, "check-v2"])
        self.assertEqual(item["sessions"][-1]["permission"], "evaluate")
        data["sources"].reverse()
        path.write_text(json.dumps(data))
        self.assertEqual(self.item()["state"], "denied")
        self.assertTrue(self.withdraw(self.selection())["ok"])

    def test_scored_nested_check_is_evidence_only(self):
        from vision_csi import room_v2
        data = self.fresh()
        del data["version"]
        rows = sorted((r for r in data["session"]["rows"] if r["label"]),
                      key=lambda r: r["start_us"])
        points = [dict(end=r["start_us"] // 1000000 + 1, actual=r["label"],
                       state="uncertain", raw="moving" if r["label"] == "walking" else "stationary",
                       links=[r["features"][16], r["features"][33]], margin=1.0) for r in rows]
        counts = {a: dict(n=6, single=6, correct=0, unsure=6, false_motion=0)
                  for a in self.api.ACTIONS}
        for action in room_v2.STATIC:
            counts[action].update(posture_named=0, posture_correct=0)
        data["check"] = dict(version=room_v2.VERSION, sources=data.pop("sources"),
                             report=dict(counts=counts, predictions=points))
        path = self.root / "check-v2.json"
        path.write_text(json.dumps(data))
        item = self.item()
        self.assertEqual(item["state"], "verified")
        self.assertEqual([s["split"] for s in item["sessions"]], list(self.api.SPLITS))
        for change in (dict(approval="PENDING"), dict(permissions=["CSI", "CAMERA", "TRAIN"]),
                       dict(check=dict(data["check"], version="unknown")),
                       dict(check=dict(data["check"], report={})),
                       dict(sources=data["check"]["sources"], check=dict(data["check"], sources=[])),
                       dict(session=dict(data["session"], session="train"))):
            with self.subTest(keys=list(change)):
                path.write_text(json.dumps(dict(data, **change)))
                self.assertEqual(self.item()["state"], "denied")
        points[0]["actual"] = "invalid"
        path.write_text(json.dumps(data))
        self.assertEqual(self.item()["state"], "denied")

    def test_final_marker_interruption_and_scoped_recovery(self):
        selected = self.selection()
        other = self.parent / "untouched"
        shutil.copytree(self.template, other)
        self.addCleanup(shutil.rmtree, other)
        original = Path.unlink

        def power_loss(path):
            original(path)
            if path.name == "withdrawn":
                raise SystemExit()

        with patch.object(Path, "unlink", power_loss), self.assertRaises(SystemExit):
            self.withdraw(selected)
        page = self.call("List", offset=0, limit=2)
        self.assertEqual(page["code"], "ok")
        self.assertEqual(sorted(i["state"] for i in page["data"]["items"]), ["verified", "withdrawn"])
        item = next(i for i in page["data"]["items"] if i["state"] == "withdrawn")
        self.assertFalse(self.withdraw(selected)["ok"])
        self.assertTrue(self.withdraw(dict(id=item["id"], version=item["version"]))["ok"])
        self.assertEqual(self.call("List", offset=0, limit=2)["data"]["total"], 1)
        self.assertTrue((other / "train.json").exists())

    def test_final_rename_interruption_and_marker_guard(self):
        selected = self.selection()
        original = Path.unlink

        def interrupt(path):
            if path.name == "withdrawn":
                raise SystemExit()
            original(path)

        with patch.object(Path, "unlink", interrupt), self.assertRaises(SystemExit):
            self.withdraw(selected)
        current = self.selection()
        self.assertNotEqual(current["id"], selected["id"])
        self.assertEqual(self.item()["state"], "withdrawn")
        self.assertTrue(self.withdraw(current)["ok"])
        unknown = self.parent / (".withdrawn-" + "0" * 64)
        unknown.mkdir()
        self.addCleanup(unknown.rmdir)
        self.assertFalse(self.withdraw(current)["ok"])
        self.assertEqual(self.call("List", offset=0, limit=1)["code"], "denied")
        self.assertTrue(unknown.is_dir())

    def test_active_and_paused_capture(self):
        selected = self.selection()
        for state in ("capturing", "paused"):
            with closing(sqlite3.connect(self.root / "lan.sqlite3")) as db, db:
                db.execute("UPDATE sessions SET capture_state=?", (state,))
            self.assertEqual(self.withdraw(selected)["code"], "study_busy")
            self.assertFalse((self.root / "withdrawn").exists())

    def test_unsafe_unknown_and_linked_paths(self):
        selected = self.selection()
        for name in ("unknown", ".calibration-not-a-uuid.pending", "lan/esp32s3-01-fake.bin"):
            path = self.root / name
            path.touch()
            self.assertFalse(self.withdraw(selected)["ok"])
            self.assertTrue(path.exists() and self.train.exists())
            path.unlink()
        path = self.root / "result.json"
        path.hardlink_to(self.template / "train.json")
        self.assertFalse(self.withdraw(selected)["ok"])
        path.unlink()
        self.assertFalse((self.root / "withdrawn").exists())

    def test_interrupted_requires_fresh_confirmation(self):
        pending = self.root / (".calibration-" + str(uuid.uuid4()) + ".pending")
        pending.write_text("unreviewed")
        selected = self.selection()
        original = Path.unlink
        removed = []

        def interrupt(path):
            if removed:
                raise OSError()
            original(path)
            removed.append(path)

        with patch.object(Path, "unlink", interrupt):
            self.assertFalse(self.withdraw(selected)["ok"])
        self.assertTrue(removed and (self.root / "withdrawn").exists())
        self.assertRaises(ValueError, self.api.check, self.root)
        self.assertEqual(self.item()["state"], "withdrawn")
        self.assertFalse(self.withdraw(selected)["ok"])
        self.assertTrue(self.withdraw(self.selection())["ok"])
        self.assertFalse(self.root.exists())

    def test_revocation_at_publication(self):
        selected = self.selection()
        self.grant.write_text(json.dumps([dict(**selected, export=True)]))
        verify = self.sources.verify

        def revoke():
            verify()
            if (self.root / TEMP).exists():
                self.grant.unlink()

        with patch.object(self.sources, "verify", revoke):
            self.assertFalse(self.call("Export", **selected, confirm="EXPORT_SUMMARY")["ok"])
        self.assertFalse((self.root / SUMMARY).exists())
        self.assertTrue(self.withdraw(self.selection())["ok"])


if __name__ == "__main__":
    unittest.main()

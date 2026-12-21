"""Lock, retention, revalidation and destructive cleanup in a temporary study."""
import json
from pathlib import Path
import subprocess
import sys
from threading import Event, Thread
import time
from unittest.mock import patch

import datasets
import evaluation
import replay
from streams import Stream
from study_access import ownership, Rejected
from vision_csi import room_study


# The contender imports only the verified temporary module copy. EOF from a
# terminated parent also releases its OS lock. No pipe backend or listener.
LOCK_HOLDER = """
import sys
from pathlib import Path
sys.path.insert(0, sys.argv[1])
from research_sources import ResearchSources
base = Path(sys.argv[2])
ResearchSources(base).verify()
from vision_csi import room_study
with room_study.exclusive(base / "recordings" / "pilot"):
    (base / "ready").touch()
    sys.stdin.buffer.read(1)
"""


class Lifetime:
    def test_external_lock_blocks_observer_scoring_and_deletion(self):
        selected = self.select()
        before = self.inventory()
        base = self.owner.sources.root
        ready = base / "ready"
        command = [sys.executable, "-I", "-B", "-c", LOCK_HOLDER,
                   str(Path(datasets.__file__).parent), str(base)]
        with subprocess.Popen(command, stdin=subprocess.PIPE) as child:
            try:
                deadline = time.monotonic() + 20
                while not ready.exists():
                    self.assertIsNone(child.poll())
                    self.assertLess(time.monotonic(), deadline)
                    time.sleep(.02)
                self.call("datasetList", dict(offset=0, limit=1), "study_busy")
                self.page(selected, "study_busy")
                self.evaluate(selected, "study_busy")
                self.call("datasetWithdraw", dict(**selected, confirm="DELETE_STUDY"), "study_busy")
                with self.assertRaisesRegex(Rejected, "study_busy"):
                    with ownership(self.root.parent, self.root):
                        self.fail("observer entered locked study")
            finally:
                try:
                    child.communicate(timeout=10)
                except subprocess.TimeoutExpired:
                    child.kill()
                    raise
        self.assertEqual(child.returncode, 0)
        self.assertEqual(self.page(selected)["total"], 25)
        self.assertEqual(before, self.inventory())

    def test_expiry_at_ninety_days_before_bind_and_read(self):
        selected = self.select()
        expires = float((self.root / "created").read_text()) + 90 * 86400
        before = self.inventory()
        stream = Stream(self.owner.sources, dict(study=str(self.root), model="none",
                                                consent=True, record=True), Event(), None, None)
        with patch.object(time, "time", return_value=expires - 1) as clock:
            self.assertEqual(self.item()["daysLeft"], 1)
            with ownership(self.root.parent, self.root) as study:
                self.owner.stream, self.owner.mode = stream, "live"
                stream.study, stream.binding = study, True
                clock.return_value = expires
                # Exercise the audit callback directly, without creating a socket.
                with self.assertRaisesRegex(Rejected, "expired"):
                    self.owner.before_bind("socket.bind", (None, ("", 55101)))
                self.owner.stream, self.owner.mode = None, "offline"
            stream.run()
            self.assertEqual(stream.code, "expired")
            self.page(selected, "expired")
            self.evaluate(selected, "expired")
            expired = self.select("expired")
            self.call("datasetWithdraw", dict(**expired, confirm=""), "denied")
            self.assertEqual(before, self.inventory())
            self.call("datasetWithdraw", dict(**expired, confirm="DELETE_STUDY"))
            self.assertFalse(self.root.exists())

    def test_revoke_approval_before_releasing_replay(self):
        selected = self.select()
        self.page(selected, limit=1)
        approvals = replay.approvals

        def revoke(*args):
            models = approvals(*args)
            name = "validation.json"
            changed = self.read(name)
            changed["permissions"].remove("TRAIN")
            (self.root / name).write_text(json.dumps(changed))
            return models

        with patch.object(replay, "approvals", side_effect=revoke) as hook:
            self.page(selected, "denied", offset=1, limit=1)
            hook.assert_called_once()
        self.item("denied")
        self.evaluate(selected, "denied")

    def test_review_revoked_after_last_prediction(self):
        selected = self.select()
        score = evaluation.score
        before = self.inventory()

        def revoke(*args):
            result = score(*args)
            self.review = b"[]"
            return result

        with patch.object(evaluation, "score", side_effect=revoke) as hook:
            self.evaluate(selected, "unavailable", split="check-v2")
            hook.assert_called_once()
        self.assertEqual(self.page(selected, split="check-v2")["models"], {})
        self.assertEqual(before, self.inventory())

    def test_export_revocation_before_publication(self):
        selected = self.select()
        grants = self.owner.sources.root / "synthetic-grants.json"
        grants.write_text(json.dumps([dict(**selected, export=True)]))
        before = self.inventory()
        verify = self.owner.sources.verify

        def revoke():
            verify()
            if (self.root / datasets.TEMP).exists():
                grants.unlink()

        with patch.object(datasets, "GRANTS", grants), patch.object(self.owner.sources, "verify", revoke):
            self.call("datasetExport", dict(**selected, confirm="EXPORT_SUMMARY"), "denied")
        self.assertFalse(grants.exists())
        self.assertEqual(before, self.inventory())

    def test_drain_closes_reader_before_scoped_delete(self):
        selected = self.select()
        owner = self.owner
        owner.session = "00000000-0000-4000-8000-000000000027"
        entered, release = Event(), Event()
        links = replay.links

        def pause(*args):
            entered.set()
            if not release.wait(15):
                raise TimeoutError()
            return links(*args)

        def request(i, name, data):
            owner.accept(dict(v=1, session=owner.session, kind="request", id=i, name=name, data=data))

        worker = Thread(target=owner.worker, daemon=True)
        with patch.object(replay, "links", pause):
            worker.start()
            try:
                with owner.cv:
                    request(1, "replayWindows", dict(**selected, consent=True, split="test", offset=0, limit=1))
                self.assertTrue(entered.wait(60))
                with owner.cv:
                    request(2, "datasetDrain", None)
                    request(3, "datasetWithdraw", dict(**selected, confirm="DELETE_STUDY"))
                    request(4, "modelEvaluate", dict(**selected, consent=True, split="test", model="v2"))
                    self.assertTrue(owner.active[1][1].is_set())
                    self.assertEqual([(r["id"], r["code"]) for r in owner.replies], [(4, "busy")])
                    self.assertFalse((self.root / "withdrawn").exists())
                    with self.assertRaises(PermissionError):
                        with room_study.exclusive(self.root):
                            self.fail("reader released its lock early")
                    release.set()
                    self.assertTrue(owner.cv.wait_for(lambda: not owner.active, 60))
            finally:
                release.set()
                with owner.cv:
                    owner.close()
                worker.join(10)
            self.assertFalse(worker.is_alive())
        self.assertEqual([(r["id"], r["code"], r["data"]) for r in owner.replies],
                         [(4, "busy", None), (1, "cancelled", None), (2, "ok", None), (3, "ok", None)])
        self.assertFalse(self.root.exists())
        with room_study.exclusive(self.root):
            self.assertFalse(self.root.exists())

    def test_interrupted_withdrawal_requires_new_selection(self):
        selected = self.select()
        delete = dict(**selected, confirm="DELETE_STUDY")
        self.call("datasetWithdraw", dict(**selected, confirm="EXPORT_SUMMARY"), "denied")
        self.call("datasetWithdraw", dict(delete, id="f"*64), "denied")
        marker = self.root / "withdrawn"
        removed = []
        unlink = Path.unlink

        def interrupt(path):
            if removed or not marker.exists() or path.parent != self.root / "lan":
                raise OSError("simulated interruption")
            unlink(path)
            removed.append(path)

        with patch.object(Path, "unlink", interrupt):
            self.call("datasetWithdraw", delete, "denied")
        self.assertEqual(len(removed), 1)
        self.assertFalse(removed[0].exists())
        self.assertTrue(marker.is_file())
        current = self.select("withdrawn")
        self.assertNotEqual(current, selected)
        before = self.inventory()
        self.page(selected, "withdrawn")
        self.evaluate(selected, "withdrawn")
        self.call("datasetWithdraw", delete, "denied")
        self.assertEqual(before, self.inventory())
        sibling = self.root.parent / "sibling"
        sibling.mkdir()
        (sibling / "created").write_text("1")
        self.call("datasetWithdraw", dict(**current, confirm="DELETE_STUDY"))
        self.assertEqual((sibling / "created").read_text(), "1")
        self.assertFalse(self.root.exists())
        self.assertEqual(set(self.root.parent.iterdir()), {sibling, sibling.parent / ".s3-pilot.lock"})

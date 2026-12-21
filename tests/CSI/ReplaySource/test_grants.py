"""Synthetic review replacements during one replayWindows request."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from threading import Event
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Models"))
from synthetic import create, install, mock_review
from protocol import Session
from study_access import Rejected

source = Path(sys.argv.pop(1))


class GrantTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        root, sources = create(source, Path(temp.name))
        cls.owner = Session(None, sources)
        cls.owner.mode = "offline"
        item, = cls.owner.execute(dict(name="datasetList", data=dict(offset=0, limit=1)),
                                  Event())["data"]["items"]
        cls.request = dict(name="replayWindows", data=dict(id=item["id"], version=item["version"],
                           split="test", consent=True, offset=0, limit=1))
        cls.both = mock_review(root)
        cls.v2_only = json.dumps(json.loads(cls.both)[1:]).encode()

    def release(self, replacement, at=3, transient=False):
        # Reads are V1, intermediate check, V2, final check. Keep the
        # changed bytes through release unless testing a transient change.
        reads = 0

        def grant():
            nonlocal reads
            reads += 1
            if reads == at or (reads > at and not transient):
                if replacement is None:
                    raise Rejected("denied")  # checked_file refused an oversized replacement
                return replacement
            return self.both

        with install(grant):
            reply = self.owner.execute(self.request, Event())
        self.assertGreaterEqual(reads, at)
        return reply

    def test_stable(self):
        self.assertEqual(set(self.release(self.both, 1)["data"]["models"]), {"v1", "v2"})
        self.assertEqual(set(self.release(self.v2_only, 1)["data"]["models"]), {"v2"})
        self.assertEqual(self.release(b"[]", 1)["data"]["models"], {})

    def test_drift(self):
        for name, replacement, at, transient in (
                ("V2 only", self.v2_only, 3, False),
                ("second lookup rejected", b"[]", 3, False),
                ("restored after rejected lookup", b"[]", 3, True),
                ("temporary read rejection", None, 3, True),
                ("final check", self.v2_only, 4, False)):
            with self.subTest(change=name):
                reply = self.release(replacement, at, transient)
                self.assertEqual((reply["code"], reply["data"] is None), ("unavailable", True))


if __name__ == "__main__":
    unittest.main()

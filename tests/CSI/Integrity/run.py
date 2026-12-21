"""Run as an isolated process. The only input is a pinned source tree."""
from hashlib import sha256
import json
from pathlib import Path
import shutil
import sys
from tempfile import TemporaryDirectory
from threading import Event
import unittest
from unittest.mock import patch

if (__name__ != "__main__" or not sys.flags.isolated or not sys.dont_write_bytecode
        or not __debug__ or len(sys.argv) < 2 or not Path(sys.argv[1]).is_absolute()):
    raise SystemExit("Run python -I -B tests/CSI/Integrity/run.py SOURCE [-v]")

here = Path(__file__).resolve().parent
sys.path[:0] = [str(here), str(here.parent / "Models")]
from synthetic import create, install, mock_review
from protocol import Session
import datasets


class Offline(unittest.TestCase):
    def setUp(self):
        self.root = shutil.copytree(template, template.parent / "recordings" / "pilot")
        self.addCleanup(self.remove_fixture)
        self.owner = Session(None, sources)
        self.owner.mode = "offline"
        self.review = mock_review(self.root)
        self.enterContext(install(lambda: self.review))
        self.enterContext(patch.object(datasets, "GRANTS", template.parent / "absent"))
        for module, names in (
            (room_study, ("radio", "webcam", "train", "save", "monitor", "evaluate")),
            (room_model, ("fit", "evaluate")),
            (room_v2, ("fit", "locked", "verify", "score", "monitor")),
            (room_signal.Signal, ("window",)),
        ):
            for name in names:
                guard = self.enterContext(patch.object(module, name, side_effect=AssertionError))
                # Dispatch can translate an exception to a denial. Count attempts too.
                self.addCleanup(guard.assert_not_called)

    def remove_fixture(self):
        # Includes any sibling or tombstone created by this case.
        for child in self.root.parent.iterdir():
            if child.is_dir():
                shutil.rmtree(child)

    def call(self, name, data, code="ok"):
        reply = self.owner.execute(dict(name=name, data=data), Event())
        self.assertEqual(reply["code"], code, name)
        self.assertIs(reply["ok"], code == "ok")
        if code != "ok":
            self.assertIsNone(reply["data"])
        return reply["data"]

    def item(self, state="verified"):
        item, = self.call("datasetList", dict(offset=0, limit=8))["items"]
        self.assertEqual(item["state"], state)
        if state != "verified":
            self.assertEqual(item["sessions"], [])
        return item

    def select(self, state="verified"):
        item = self.item(state)
        return dict(id=item["id"], version=item["version"])

    def page(self, selected, code="ok", **changes):
        data = dict(**selected, consent=True, split="test", offset=0, limit=128)
        return self.call("replayWindows", dict(data, **changes), code)

    def evaluate(self, selected, code="ok", **changes):
        data = dict(**selected, consent=True, model="v2", split="test")
        return self.call("modelEvaluate", dict(data, **changes), code)

    def read(self, name):
        return json.loads((self.root / name).read_bytes())

    def inventory(self):
        parent = self.root.parent
        return {p.relative_to(parent): None if p.is_dir() else sha256(p.read_bytes()).hexdigest()
                for p in parent.rglob("*")}


with TemporaryDirectory(prefix="csi-integrity-") as tmp:
    root, sources = create(Path(sys.argv.pop(1)), Path(tmp).resolve())
    template = root.rename(root.parent.parent / "template")
    from vision_csi import room_model, room_signal, room_study, room_v2
    from separation import Separation
    from frozen import Frozen
    from lifetime import Lifetime

    class Evidence(Frozen, Lifetime, Offline):
        pass

    unittest.main()

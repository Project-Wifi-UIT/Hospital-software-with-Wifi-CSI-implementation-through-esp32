"""Offline selection revocation on synthetic journals. No model or review files shipped."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from threading import Event
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Models"))
from synthetic import create, install, mock_review
from protocol import Session

source = Path(sys.argv.pop(1))


class TestDisplayedGrants(unittest.TestCase):
    def test_displayed_grants(self):
        with TemporaryDirectory() as directory:
            root, sources = create(source, Path(directory))
            owner = Session(None, sources)
            owner.mode = "offline"

            def ask(name, **data):
                return owner.execute(dict(name=name, data=data), Event())

            item, = ask("datasetList", offset=0, limit=1)["data"]["items"]
            keys = dict(id=item["id"], version=item["version"], offset=0, limit=4)
            both = mock_review(root)
            latest = both
            with install(lambda: latest):
                models = {entry["version"]: entry.get("motion", entry["result"]) for entry in json.loads(both)}
                result = ask("datasetDetails", **keys, split="test", models=models)
                self.assertEqual(result["data"]["state"], "verified")
                latest = json.dumps(json.loads(both)[1:]).encode()
                denied = ask("datasetDetails", **keys, split="test", models=models)
                self.assertFalse(denied["ok"])
                self.assertIsNone(denied.get("data"))
                self.assertEqual(ask("datasetDetails", **keys)["data"]["state"], "verified")
                allowed = ask("datasetDetails", **keys, split="test", models={"v2": models["v2"]})
                self.assertEqual(allowed["data"]["state"], "verified")


if __name__ == "__main__":
    unittest.main()

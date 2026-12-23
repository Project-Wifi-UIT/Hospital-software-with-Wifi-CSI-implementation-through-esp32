"""Isolated test peer. Only synthetic data and an in-memory model grant."""
import json
import os
from pathlib import Path
import sys
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Models"))
from synthetic import create, install, mock_review, ResearchSources
from protocol import Pipe, Session
from dataset_storage import Scope
from study_access import Rejected


class Peer(Session):
    def execute(self, message, token):
        if message["name"] != "replayWindows":
            return super().execute(message, token)
        if (base / "delay").exists() and message["data"]["offset"] == 128:
            (base / "started").touch()
            assert token.wait(4)
            return self.reply(message, "cancelled")
        # Switch the in-memory grant on V2 lookup after the intermediate
        # Study.check. Do not change any study or model bytes.
        marker = base / "change-grant"
        if marker.exists():
            replacement = json.dumps(json.loads(review)[1:]).encode() if marker.read_bytes() else b"[]"
            reads = 0

            def changed():
                nonlocal reads
                reads += 1
                return review if reads < 3 else replacement

            with install(changed):
                return super().execute(message, token)
        result = super().execute(message, token)
        if result["ok"] and (base / "bad").exists():
            result["data"]["windows"][0]["links"][0]["from"] = "private"
        return result


base = Path(sys.argv[2])
if sys.argv[1] == "fixture":
    root, _ = create(Path(sys.argv[3]), base)
    path = root / "check-v2-reviewed.json"
    data = json.loads(path.read_bytes())
    data["session"]["rows"].extend(dict(start_us=i*1000000, label=None, cue="walking")
                                  for i in range(40, 150))
    path.write_text(json.dumps(data))
else:
    review = mock_review(base / "recordings/pilot")
    with (install(lambda: b"[]" if (base / "revoke").exists() else review),
          patch.object(Scope, "erase", side_effect=Rejected("denied"))):
        Peer(Pipe(sys.argv[1]), ResearchSources(base)).run()
    os._exit(0)

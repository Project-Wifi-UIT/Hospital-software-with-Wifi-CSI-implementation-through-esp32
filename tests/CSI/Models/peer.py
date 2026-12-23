"""Local test peer with in-memory review, cancellation stalls and invalid replies."""
import os
from pathlib import Path
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parent))
from synthetic import install, mock_review, ResearchSources
from protocol import Pipe, Session


class Peer(Session):
    def execute(self, message, token):
        if message["name"] != "modelEvaluate" or root.name == "study":
            return super().execute(message, token)
        if root.name == "delay":
            (root / "started").touch()
            assert token.wait(4)
            time.sleep(.2)
            return self.reply(message, "cancelled")

        request = message["data"]
        labels = ["standing", "sitting", "walking"]
        history = [dict(elapsedUs=i*1000000, model="v1", task="activity",
                        actual=labels[i % 3], state=labels[i % 3]) for i in range(18)]
        common = dict(model="v1", split="test", datasetVersion=request["version"])
        row = dict(**common, task="activity", labels=labels, matrix=[[6, 0, 0], [0, 6, 0], [0, 0, 6]],
                   abstained=[0, 0, 0], excluded=0, history=history)
        reply = dict(**common, id=request["id"], v=1, modelHash="1"*64, modelVersion="knn-34-v1",
                     postureEnabled=None, windows=18, evaluations=[row])
        if root.name == "id":
            reply["id"] = "0"*64
        elif root.name == "version":
            row["datasetVersion"] = "0"*64
        elif root.name == "counts":
            row["matrix"][0][0] = 7
        elif root.name == "dimension":
            row["abstained"].pop()
        elif root.name == "label":
            labels[1] = "stationary"
        elif root.name == "split":
            row["split"] = "validation"
        elif root.name == "history":
            history[1]["elapsedUs"] = 0
        return self.reply(message, data=reply)


root = Path(sys.argv[2])
review = mock_review(root / "recordings/pilot") if root.name == "study" else b"[]"
with install(lambda: review):
    Peer(Pipe(sys.argv[1]), ResearchSources(root)).run()
os._exit(0)

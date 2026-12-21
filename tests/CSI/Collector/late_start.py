"""Deterministic pipe peer. No research imports, collector or network."""
from pathlib import Path
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "src/CSI/Bridge"))
from protocol import Pipe, Session

name, directory = sys.argv[1:]
root = Path(directory)
pipe = Pipe(name)
session = Session(pipe)
hello = pipe.read()
pipe.write(session.reply(hello, data=hello["data"]))
start = pipe.read()
assert start["name"] == "recordingStart"
(root / "received").touch()
cancel = pipe.read()
assert cancel["name"] == "cancel" and cancel["data"]["id"] == start["id"]
(root / "cancelled").touch()
stop = pipe.read() if root.name == "dispose" else None
# The worker committed before cancel arrived. The caller already abandoned it.
pipe.write(session.reply(start))
pipe.write(session.reply(cancel, "already_done"))
frame = dict(session=start["session"], sequence=0, elapsedUs=1, state="unavailable",
             model=None, threshold=None, links=[])
pipe.write(dict(v=1, kind="event", name="signal", id=0, session=start["session"], data=frame))
if stop is None:
    stop = pipe.read()
assert stop["name"] == "stop"
(root / "stopping").touch()
if root.name == "timeout":
    time.sleep(20)
(root / "flushed").touch()
pipe.write(session.reply(stop, "unavailable" if root.name == "failed" else "ok"))

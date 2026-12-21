"""Fault injection in a disposable test directory. Never used by the bridge."""
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parent))
from protocol import Pipe, Session

name, root = sys.argv[1:]
root = Path(root)
case = root.name
(root / "pid").write_text(str(os.getpid()))
if case == "unexpected":
    (root / "pipe").write_text(name)
    (root / "ready").touch()
    time.sleep(30)
pipe = Pipe(name)
if case == "stalled":
    class SlowSession(Session):
        def execute(self, msg, cancelled):
            if msg["id"] == 2:
                (root / "executing").touch()
                if not cancelled.wait(5):
                    raise TimeoutError()
            return super().execute(msg, cancelled)

    SlowSession(pipe).run()
    os._exit(0)
session = Session(pipe)
hello = pipe.read()


def respond(request, data=None):
    pipe.write(session.reply(request, data=data))


health = dict(mode="synthetic", collector="idle", camera="off", dropped=0)
if case == "silent":
    time.sleep(30)
if case.startswith("wrongmode"):
    respond(hello, {"mode": "live"})
    time.sleep(30)
if case in ("blocked", "orphan"):
    descendant = subprocess.Popen([sys.executable, "-I", "-B", "-c", "import time; time.sleep(30)"])
    (root / "descendant").write_text(str(descendant.pid))
respond(hello, hello["data"])
if case in ("blocked", "orphan"):
    time.sleep(30)

request = pipe.read()
if case == "unsent":
    # Neither the unsent target nor a cancel for it may cross the pipe.
    assert request["name"] == "health" and request["id"] > 2
    respond(request, health)
    stop = pipe.read()
    assert stop["name"] == "stop"
    respond(stop)
    os._exit(0)
if case == "exit":
    os._exit(4)
elif case in ("pressure", "timeout"):
    group = [request] + [pipe.read() for _ in range(13)]
    (root / "full").touch()
    cancel = pipe.read()
    assert cancel["name"] == "cancel" and cancel["data"]["id"] == group[0]["id"]
    (root / "cancel").touch()
    if case == "timeout":
        respond(cancel)
        for msg in group[1:]:
            respond(msg, health)
        time.sleep(30)
    stop = pipe.read()
    assert stop["name"] == "stop"
    respond(stop)
    os._exit(0)
elif case in ("late", "cancelled", "duplicate"):
    (root / "sent").touch()
    cancel = pipe.read()
    assert cancel["name"] == "cancel"
    if case == "cancelled":
        respond(cancel)
        pipe.write(session.reply(request, "cancelled"))
    else:
        respond(request, health)
        pipe.write(session.reply(cancel, "already_done"))
    if case == "duplicate":
        respond(request, health)
    while True:
        msg = pipe.read()
        if msg["name"] == "stop":
            respond(msg)
            break
        respond(msg, health)
elif case in ("gap", "backward", "badphase", "links", "repeat", "staleevent"):
    respond(request, request["data"])
    link = {"from": "A", "to": "B", "amplitude": None, "phaseRad": None,
            "rssiDbm": None, "spread": None, "packets": 0}
    frame = dict(session=request["session"], sequence=1, elapsedUs=1, links=[link],
                 state="synthetic", threshold=None, model=None)
    event = dict(v=1, kind="event", name="signal", id=0, session=request["session"], data=frame)
    pipe.write(event)
    frame["sequence"] = 1 if case == "repeat" else 4
    frame["elapsedUs"] = 0 if case == "backward" else 4
    if case == "badphase":
        link["phaseRad"] = "0"
    if case == "links":
        frame["links"] *= 3
    if case == "staleevent":
        frame["session"] = "00000000-0000-0000-0000-000000000000"
    pipe.write(event)
    respond(pipe.read())
else:
    import _winapi as win
    msg = session.reply(request, data=health)
    if case == "stale":
        msg["session"] = "00000000-0000-0000-0000-000000000000"
    if case == "wrongname":
        msg["name"] = "cancel"
    if case == "unknown":
        msg["id"] += 9
    body = json.dumps(msg).encode()
    body = {"utf8": b'"\xff"', "bom": b"\xef\xbb\xbf" + body, "empty": b"",
            "json": b"{", "duplicatekey": b'{"v":1,' + body[1:],
            "nan": body.replace(b'"dropped": 0', b'"dropped": NaN')}.get(case, body)
    size = 1048577 if case == "huge" else len(body)
    raw = struct.pack("<I", size) + body
    for part in (raw[:1], raw[1:3], raw[3:]):
        op, _ = win.WriteFile(pipe.handle, part, True)
        op.GetOverlappedResult(True)
    if case == "fragment":
        respond(pipe.read())
    else:
        time.sleep(30)

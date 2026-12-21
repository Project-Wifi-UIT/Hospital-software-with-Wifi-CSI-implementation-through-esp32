"""Synthetic peer. Keep the first cancel ACK in flight until the barrier arrives."""
import os
from pathlib import Path
import sys
from threading import Event
import time

root = Path(sys.argv[2])
sys.path.insert(0, str(root.parent / "bridge"))
from protocol import Pipe, Session

release = Event()
barrier = Event()
queued = Event()


def wait_for(name):
    deadline = time.monotonic() + 4
    while not (root / name).exists():
        assert time.monotonic() < deadline
        time.sleep(.005)


class DelayedPipe(Pipe):
    def write(self, message):
        if message["name"] == "cancel":
            (root / "ack-held").touch()
            assert release.wait(4)
            wait_for("release")
        if message["name"] == "datasetDrain":
            (root / "drain-held").touch()
            wait_for("finish")
            if root.name == "disconnect":
                os._exit(0)
            if root.name == "error":
                message.update(ok=False, code="unavailable")
        super().write(message)


class Peer(Session):
    def accept(self, message):
        super().accept(message)
        if message["name"] == "datasetWithdraw":
            (root / "delete-request").touch()
        if message["name"] == "datasetExport":
            queued.set()
        if message["name"] in ("streamStop", "datasetDrain"):
            # The current list cannot unwind until the barrier is accepted.
            # A queued export must already be cancelled, even with no ACK.
            if any(req["name"] == "datasetExport" and not token.is_set()
                   for req, token in self.active.values()):
                (root / "runnable").touch()
            barrier.set()
            release.set()
            (root / "draining").touch()

    def execute(self, message, token):
        if message["name"] == "datasetList":
            if barrier.is_set():
                return self.reply(message, data=dict(total=0, items=[]))
            assert queued.wait(3)
            (root / "sent").touch()
            assert barrier.wait(4)
            return self.reply(message, "cancelled")
        if message["name"] == "datasetExport":
            if not token.is_set():
                (root / "ran").touch()
            return self.reply(message, "cancelled" if token.is_set() else "ok")
        if message["name"] == "datasetWithdraw":
            return self.reply(message)
        return super().execute(message, token)


Peer(DelayedPipe(sys.argv[1])).run()
os._exit(0)

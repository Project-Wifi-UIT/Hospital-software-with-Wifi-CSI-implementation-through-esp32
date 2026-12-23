"""Disposable synthetic studies only. Replace both devices before accepting any command."""
from contextlib import contextmanager
from pathlib import Path
import os
import sys
import threading
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "src/CSI/Bridge"))
from protocol import Session, Pipe
from research_sources import ResearchSources
import calibration
import camera_preview


def guard(event, args):
    if event in ("socket.bind", "socket.connect", "subprocess.Popen", "os.system"):
        raise RuntimeError()


sys.addaudithook(guard)


class Clock:
    def clock(self):
        return getattr(self, "seconds", 100.0)

    def pause(self, seconds):
        self.seconds = Clock.clock(self) + max(.4, seconds)
        if self.study.root.name == "pending":
            self.cancelled.wait(.1)


class FakeProcess:
    def __init__(self, api):
        self.stopped = threading.Event()
        self.stdout = self
        self.packet = bytes((10, 20, 30)) * (api.RGB_SIZE // 3) + bytes(api.PACKET_SIZE - api.RGB_SIZE)

    def read(self, size):
        return b"" if self.stopped.wait(.03) else self.packet

    def poll(self):
        return None

    def kill(self):
        self.stopped.set()

    def wait(self, timeout):
        assert self.stopped.wait(timeout)

    def close(self):
        pass


def take(camera, sec):
    # Inject stable synthetic views into the pinned reference/observe logic.
    import numpy as np
    owner = threading.current_thread()
    action = owner.snapshot["cue"]
    if owner.study.root.name == "unstable":
        return None
    frames = []
    for index in range(10):
        view = np.zeros(14400, dtype=np.float32)
        begin = {"empty": 0, "standing": 2000, "sitting": 4000, "walking": 6000 + index % 2 * 2000}[action]
        if begin:
            view[begin:begin + 1200] = 100
        frames.append(view)
    return frames


@contextmanager
def radio(root):
    from capture.lan_storage import Journal, MACS, PEERS
    from vision_csi.room_signal import Signal
    owner = threading.current_thread()
    store = Journal(root)
    signal = Signal(root)
    sid = owner.key
    base = 11 + 2 * store.db.execute("select count(*) from sessions").fetchone()[0]
    with store.db:
        store.db.execute("INSERT INTO sessions VALUES (?,'{}','capturing')", (sid,))

    def window(end):
        if root.name == "missing":
            return None
        if owner.snapshot["phase"] != "finishing" or owner.snapshot["remainingMs"]:
            return dict(session=sid, boots=f"{base}:{base+1}")
        start = end - 1000000
        for side, rx in enumerate(("esp32s3-01", "esp32s3-02")):
            with store.db:
                for i in range(50):
                    t = start + i * 20000
                    seq = start // 20000 + i
                    fields = dict(rx_seq=seq, rx_boot_id=base + side, tx_boot_id=base + 1 - side,
                                  rx_uptime_us=t, tx_seq=seq, validity_flags=6, rssi=-50-side,
                                  rx_mac=MACS[rx], tx_mac=MACS[PEERS[rx]],
                                  iq_raw=[v for a in range(1, 33) for v in (-a, 0)], iq_len=64)
                    h = SimpleNamespace(device_id=rx, boot_id=base+side, key_id=1, frame_seq=seq)
                    store.observe(sid, h, fields, 100000000 + t, t)
        store.flush(110000000 + start, start + 2000000, force=True)
        return signal.window(end)

    try:
        yield SimpleNamespace(window=window), sid, lambda: owner.study.api.check(root)
    finally:
        signal.close()
        with store.db:
            store.db.execute("UPDATE sessions SET capture_state='stopped' WHERE session_id=?", (sid,))
        store.db.close()


def configure(root):
    sources = ResearchSources(root)
    sources.verify()
    from vision_csi import room_study, room_camera
    room_study.radio = radio
    room_camera.Camera.take = take
    camera_preview.launch = lambda api, *_: FakeProcess(api)
    calibration.Round.clock = Clock.clock
    calibration.Round.pause = Clock.pause
    return sources


if __name__ == "__main__":
    pipe = Pipe(sys.argv[1])
    session = Session(pipe, configure(Path(sys.argv[2])))
    dispatch = calibration.dispatch

    def delayed_reply(owner, msg, token):
        result = dispatch(owner, msg, token)
        if msg["name"] == "calibrationApprove" and result["ok"]:
            barrier = owner.sources.root / "hold-reply"
            if barrier.exists():
                (barrier / "installed").touch()
                with owner.cv:
                    owner.cv.wait_for(lambda: owner.closed, 4)
        return result

    calibration.dispatch = delayed_reply
    session.run()
    os._exit(0)

"""Owned pipe fixture. Never invoke an external executable or bind a socket."""
from pathlib import Path
import os
import sys
import threading
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "src/CSI/Bridge"))
from protocol import Session, Pipe
import camera_preview as preview
from research_sources import ResearchSources


def guard(event, _):
    if event in ("socket.bind", "socket.connect", "subprocess.Popen", "os.system"):
        raise RuntimeError()


sys.addaudithook(guard)
root = Path(sys.argv[2])
scenario = root.name
if "CSI_CUDA_CACHE" in os.environ:
    os.environ["CSI_CUDA_CACHE"] = str(root / "mock-cache")


class Compiler:
    def __init__(self):
        self.end = time.monotonic() + (27 if scenario == "cold_cuda" else 30)
        self.returncode = 1 if scenario == "no_cuda" else None

    def poll(self):
        if time.monotonic() >= self.end:
            self.returncode = 0
        return self.returncode

    def kill(self):
        self.returncode = -1

    def wait(self, timeout):
        assert self.returncode is not None
        return self.returncode


class Fake:
    def __init__(self, api, cuda):
        self.stopped = threading.Event()
        self.stdout = self
        self.cuda = cuda
        self.frame = bytes((17, 28, 39)) * (api.RGB_SIZE // 3) + bytes(api.PACKET_SIZE - api.RGB_SIZE)
        self.count = 0
        self.start = time.monotonic()

    def read(self, size):
        if scenario == "failed" or (scenario == "fallback" and self.cuda):
            return b""
        if (scenario == "pending" or (scenario == "stall" and self.count >= 3)
                or (scenario == "cuda_timeout" and self.cuda)):
            self.stopped.wait(6)
            return b""
        if scenario == "cold_cuda" and not self.count:
            self.stopped.wait(1.8)
            self.start = time.monotonic()
        self.count += 1
        if self.stopped.wait(max(0, self.start + self.count / 30 - time.monotonic())):
            return b""
        assert len(self.frame) == size
        return self.frame

    def poll(self):
        return 0 if self.stopped.is_set() else None

    def kill(self):
        self.stopped.set()

    def wait(self, timeout):
        assert self.stopped.wait(timeout)
        if scenario.startswith("cleanup"):
            raise OSError()

    def close(self):
        self.frame = None


# Keep production preparation and the launch gate. Replace file access
# and the process itself to avoid touching any executable.
def fake_popen(args, **kwargs):
    if "lavfi" in args:
        assert "dshow" not in args and kwargs["stdout"] == preview.subprocess.DEVNULL
        assert kwargs["env"]["CUDA_CACHE_PATH"] == str(root / "mock-cache")
        (root / "warming").touch()
        return Compiler()
    if scenario == "warm_cancel":
        (root / "unexpected_camera").touch()
    if scenario == "no_cuda":
        assert "scale_cuda" not in args[args.index("-vf") + 1]
    from vision_csi import room_camera
    return Fake(room_camera, "scale_cuda" in args[args.index("-vf") + 1])


preview.safe = lambda _: None
preview.subprocess.Popen = fake_popen
original = preview.Preview.write


def write(self, handle, packet):
    if scenario == "slow":
        time.sleep(.13)
    if self.ready.is_set():
        if scenario == "disconnect":
            os._exit(2)
        if scenario == "silent":
            self.cancelled.wait(5)
            return False
        if scenario == "duplicate":
            packet = packet[:4] + bytes(8) + packet[12:]
    if scenario == "malformed":
        packet = b"CPV0" + packet[4:]
    return original(self, handle, packet)


preview.Preview.write = write
session = Session(Pipe(sys.argv[1]), ResearchSources(root))
session.run()
os._exit(0)

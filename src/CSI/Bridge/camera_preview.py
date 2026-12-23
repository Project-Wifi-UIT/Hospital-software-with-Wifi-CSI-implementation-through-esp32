"""Live HP preview. All image data stays inside the two owned processes."""
import _winapi as win
from collections import deque
import ctypes
import os
from pathlib import Path
import re
import struct
import subprocess
import threading
import time

from research_sources import safe


def validate(mode, name, data):
    if mode != "live":
        return "denied"
    if name == "previewStop":
        return None if data is None else "invalid_request"
    if (type(data) is not dict or data.keys() != {"consent", "camera", "pipe"}
            or data["camera"] != "hp" or type(data["pipe"]) is not str
            or not re.fullmatch(r"csi-preview-[0-9a-f]{32}", data["pipe"])):
        return "invalid_request"
    if data["consent"] is not True:
        return "denied"


def server(handle):
    pid = ctypes.c_ulong()
    if not ctypes.windll.kernel32.GetNamedPipeServerProcessId(ctypes.c_void_p(handle), ctypes.byref(pid)):
        raise OSError()
    return pid.value


def launch(api, cuda, cancelled, gate, authorize=None, *, probe=False):
    # The isolated child has no PATH. Only accept a locally provisioned
    # executable beside the trusted bridge, never one in the study directory.
    executable = Path(__file__).with_name("ffmpeg.exe")
    safe(executable)
    source = (["-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=15:duration=0.2"]
              if probe else ["-threads", "1", "-f", "dshow", "-i", "video=" + api.HP])
    args = api.command(source, cuda)
    args[0] = str(executable)
    # Studio has an explicit session lifetime instead of the CLI's 150 s trial.
    limit = args.index("-t")
    del args[limit:limit + 2]
    env = {"SystemRoot": os.environ["SystemRoot"]}
    if cuda and os.environ.get("CSI_CUDA_CACHE"):
        env["CUDA_CACHE_PATH"] = os.environ["CSI_CUDA_CACHE"]
    # Session.accept and Session.close revoke under the same condition.
    # Keep preparation outside it, then authorize and create as a single step.
    with gate:
        if cancelled.is_set():
            return None
        if authorize:
            authorize()
        return subprocess.Popen(args, creationflags=subprocess.CREATE_NO_WINDOW, env=env,
                                stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL if probe else subprocess.PIPE,
                                stderr=subprocess.DEVNULL)


class Capture:
    """One reader per FFmpeg attempt. Replace unsent frames without blocking scoring."""
    def __init__(self, api, cuda):
        self.api = api
        self.camera = api.Camera(cuda)
        self.lock = threading.Lock()
        self.updated = threading.Event()
        self.ended = False
        self.sequence = 0
        self.scores = deque(maxlen=11)
        self.change = None

    def read(self, pipe, cancelled):
        try:
            while not cancelled.is_set():
                packet = pipe.read(self.api.PACKET_SIZE)
                if len(packet) != self.api.PACKET_SIZE or cancelled.is_set():
                    break
                now = time.monotonic()
                with self.lock:
                    previous = self.camera.gray
                    self.camera.accept(packet, now)
                    if self.camera.gray is not previous:
                        self.scores.append(now)
                        if previous is not None:
                            self.change = self.api.difference(previous, self.camera.gray)
                    self.sequence += 1
                    self.updated.set()
        except Exception:
            pass  # The owner handles EOF, bad packets and read failures identically.
        finally:
            self.ended = True
            self.updated.set()

    def latest(self):
        with self.lock:
            self.updated.clear()
            hz = 0.0
            if len(self.scores) == 11:
                hz = (len(self.scores) - 1) / (self.scores[-1] - self.scores[0])
            return self.sequence, self.camera.last, self.camera.preview, hz

    def clear(self):
        with self.lock:
            self.camera.preview = self.camera.gray = self.change = None
            self.camera.frames.clear()
            self.camera.templates.clear()
            self.scores.clear()


class Preview(threading.Thread):
    def __init__(self, sources, control, name, cancelled, origin, gate):
        super().__init__(daemon=True)
        self.sources, self.control, self.name = sources, control, name
        self.cancelled, self.origin, self.gate = cancelled, origin, gate
        self.ready = threading.Event()
        self.on_ready = None
        self.code = "unavailable"
        self.cleanup_error = False
        self.received = False
        self._capture = None
        self.authorize = None

    def signal_ready(self):
        # Only the preview thread publishes readiness. Calibration waits on
        # the event directly, while previewStart owes exactly one reply.
        if self.ready.is_set():
            return
        self.ready.set()
        callback, self.on_ready = self.on_ready, None
        if callback:
            callback(self.code)

    def health(self):
        return "running" if self.is_alive() and self.code == "ok" and not self.cancelled.is_set() else "unavailable"

    def score(self):
        """Latest monotonic sample time and grayscale change fraction for calibration only."""
        capture = self._capture
        if capture:
            with capture.lock:
                if (self.health() == "running" and capture.change is not None
                        and time.monotonic() - capture.scores[-1] <= .32):
                    return capture.scores[-1], capture.change

    def warm_cuda(self, api):
        # Prime the same resize filter on generated pixels before opening DirectShow.
        # The isolated interpreter has no inherited NVIDIA profile/cache settings.
        cache = os.environ.get("CSI_CUDA_CACHE")
        if not cache:
            return True
        try:
            Path(cache).mkdir(parents=True, exist_ok=True)
            process = launch(api, True, self.cancelled, self.gate, self.authorize, probe=True)
        except OSError:
            return False
        if process is None:
            return False
        try:
            end = time.monotonic() + 30
            while process.poll() is None:
                if self.cancelled.wait(.04) or time.monotonic() >= end:
                    return False
            return process.returncode == 0
        finally:
            try:
                if process.poll() is None:
                    process.kill()
                process.wait(timeout=1)
            except (OSError, subprocess.TimeoutExpired):
                self.cleanup_error = True

    def run(self):
        handle = None
        try:
            handle = win.CreateFile("\\\\.\\pipe\\" + self.name, win.GENERIC_WRITE, 0, 0,
                                    win.OPEN_EXISTING, win.FILE_FLAG_OVERLAPPED | 0x100000, 0)
            if server(handle) != server(self.control.handle):
                return
            self.sources.verify()
            from vision_csi import room_camera
            # Try the real CUDA filter once. Only retry before publishing
            # anything, and only after the first process has been reaped.
            for cuda in ((True, False) if self.warm_cuda(room_camera) else (False,)):
                if self.cleanup_error or self.cancelled.is_set():
                    break
                try:
                    self.attempt(room_camera, cuda, handle)
                except OSError:
                    pass
                if self.received or self.cleanup_error:
                    break
        except Exception:
            pass
        finally:
            if handle is not None:
                win.CloseHandle(handle)
            self.signal_ready()

    def attempt(self, api, cuda, handle):
        capture = Capture(api, cuda)
        if self.cancelled.is_set():
            return
        if self.authorize:
            self.authorize()
        process = launch(api, cuda, self.cancelled, self.gate, self.authorize)
        if process is None:
            return
        reader = threading.Thread(target=capture.read, args=(process.stdout, self.cancelled), daemon=True)
        try:
            reader.start()
            last = time.monotonic()
            sent = 0
            previous_us = -1
            while not self.cancelled.is_set():
                # DirectShow device negotiation can itself take over 1.5 s.
                first = not sent and os.environ.get("CSI_CUDA_CACHE")
                if time.monotonic() - last > (3.0 if first else 1.5):
                    return
                if not capture.updated.wait(.04):
                    continue
                seq, last_frame, rgb, hz = capture.latest()
                if capture.ended or self.cancelled.is_set():
                    return
                if rgb is None:
                    continue
                self.received = True
                last = last_frame
                elapsed = int(last * 1_000_000) - self.origin // 1000
                # A burst can share a Windows clock tick. Keep CPV1 strictly
                # increasing throughout long trials and count the omitted frame.
                if elapsed <= previous_us:
                    continue
                previous_us = elapsed
                # Little endian CPV1, sequence, elapsed us, drops, backend, score Hz, RGB24.
                header = struct.pack("<4sqqqId", b"CPV1", seq, elapsed, seq - sent - 1, int(cuda), hz)
                if not self.write(handle, header + rgb):
                    return
                sent += 1
                self._capture = capture
                self.code = "ok"
                self.signal_ready()
        finally:
            self._capture = None
            try:
                if process.poll() is None:
                    process.kill()
                process.wait(timeout=.5)
                if reader.ident:
                    reader.join(.4)
                if reader.is_alive():
                    raise OSError()
                process.stdout.close()
                capture.clear()
            except Exception:
                self.cleanup_error = True

    def write(self, handle, packet):
        op, _ = win.WriteFile(handle, packet, True)
        deadline = time.monotonic() + .75
        while win.WaitForSingleObject(op.event, 25) == win.WAIT_TIMEOUT:
            if self.cancelled.is_set() or time.monotonic() > deadline:
                op.cancel()
                op.GetOverlappedResult(True)
                return False
        count, error = op.GetOverlappedResult(True)
        return not error and count == len(packet)

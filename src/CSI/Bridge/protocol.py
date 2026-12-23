"""Local pipe v1. Only this session owns the pipe and its selected stream."""
import _winapi as win
from collections import deque
import json
import math
import os
import struct
import threading
import time
import uuid

LIMIT = 1 << 20
STARTS = ("journalStart", "recordingStart")
STOPS = ("streamStop", "datasetDrain", "previewStop", "calibrationCancel")


def require(condition):
    if not condition:
        raise ValueError()


def unique(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result)
        result[key] = value
    return result


def invalid_number(_):
    raise ValueError()


def finite(value):
    number = float(value)
    require(math.isfinite(number))
    return number


class Pipe:
    def __init__(self, name):
        require(name.startswith("csi-") and len(name) == 36 and
                all(c in "0123456789abcdef" for c in name[4:]))
        self.handle = win.CreateFile(
            "\\\\.\\pipe\\" + name, win.GENERIC_READ | win.GENERIC_WRITE,
            0, 0, win.OPEN_EXISTING, win.FILE_FLAG_OVERLAPPED | 0x100000, 0)

    def exact(self, size):
        data = bytearray()
        while len(data) < size:
            op, _ = win.ReadFile(self.handle, size - len(data), True)
            count, error = op.GetOverlappedResult(True)
            require(not error and count)
            data.extend(op.getbuffer())
        return data

    def read(self):
        size, = struct.unpack("<I", self.exact(4))
        require(0 < size <= LIMIT)
        return json.loads(self.exact(size).decode("utf-8"), object_pairs_hook=unique,
                          parse_constant=invalid_number, parse_float=finite)

    def write(self, message):
        data = json.dumps(message, allow_nan=False, separators=(",", ":")).encode("utf-8")
        require(0 < len(data) <= LIMIT)
        frame = struct.pack("<I", len(data)) + data
        op, _ = win.WriteFile(self.handle, frame, True)
        count, error = op.GetOverlappedResult(True)
        require(not error and count == len(frame))


def number(data, key, limit):
    return (type(data) is dict and data.keys() == {key} and
            type(data[key]) is int and 0 < data[key] <= limit)


class Session:
    def __init__(self, pipe, sources=None):
        self.pipe = pipe
        self.sources = sources
        self.stream = None
        self.replay_proof = None
        self.preview = None
        self.calibration = None
        self.rounds = set()
        self.sequence = -1
        self.session = self.mode = None
        self.start = time.monotonic_ns()
        self.cv = threading.Condition()
        self.work = deque()
        self.active = {}
        self.replies = deque()
        self.events = deque(maxlen=128)
        self.last_ordinary = 0
        self.last_control = 0
        self.overtaken = set()
        self.cancel = self.stop = None
        self.hz = self.dropped = 0
        self.closed = False

    def reply(self, request, code="ok", data=None):
        return dict(request, kind="reply", ok=code == "ok", code=code, data=data)

    def before_bind(self, event, args):
        # room_study.radio starts a separate listener thread after __enter__.
        # Check again in that thread immediately before the actual socket call.
        if event == "socket.bind":
            stream = self.binding_owner()
            require(self.mode == "live" and stream and stream.binding and args[1][1] == 55101)
            from journal import preflight
            from study_access import Rejected
            try:
                stream.check()
                if stream is self.calibration:
                    stream.preflight()
                else:
                    preflight(stream.study)
                stream.check()
                with self.cv:
                    if stream.cancelled.is_set():
                        raise Rejected("cancelled")
                    require(stream is self.binding_owner() and stream.binding and not self.closed)
                    stream.binding = False
            except Rejected as error:
                if error.args == ("cancelled",) and stream.cancelled.is_set():
                    # The listener wraps this exception before the owner sees
                    # it. Record proof that bind itself was never authorized.
                    stream.bind_cancelled = True
                raise

    def binding_owner(self):
        if self.calibration and self.calibration.binding:
            return self.calibration
        return self.stream

    def accept(self, msg):
        require(type(msg) is dict and msg.keys() == {"v", "session", "kind", "id", "name", "data"})
        require(type(msg["v"]) is int and msg["v"] == 1 and msg["kind"] == "request")
        ident, name, data = msg["id"], msg["name"], msg["data"]
        require(type(ident) is int and 0 < ident < 2**63 and type(name) is str and 0 < len(name) <= 64)
        name.encode("utf-8")
        require(data is None or type(data) is dict)
        if self.session is None:
            require(name == "hello" and str(uuid.UUID(msg["session"])) == msg["session"].lower())
            require(type(data) is dict and data.keys() == {"mode"} and
                    data["mode"] in ("synthetic", "offline", "live"))
            self.session, self.mode = msg["session"], data["mode"]
        else:
            require(name != "hello" and msg["session"] == self.session)

        # Only controls can pass an older ordinary request. Cancelled unsent
        # calls can leave arbitrarily large gaps in the numeric ID sequence.
        require(ident > self.last_ordinary and ident not in self.overtaken)
        if name in ("stop", "cancel"):
            require(ident > self.last_control)
            self.last_control = ident
            if name == "cancel":
                if len(self.overtaken) == 16:
                    # Retire IDs behind the bounded in-flight window.
                    self.last_ordinary = min(self.overtaken)
                    self.overtaken.remove(self.last_ordinary)
                self.overtaken.add(ident)
        else:
            self.last_ordinary = ident
            self.overtaken = {i for i in self.overtaken if i > ident}
        if name == "stop":
            require(data is None)
            self.stop = self.reply(msg)
            self.close()
        elif name == "cancel":
            require(self.cancel is None and number(data, "id", 2**63 - 1))
            target = self.active.get(data["id"])
            if target is not None:
                request, cancelled = target
                cancelled.set()
                if request in self.work and request["name"] not in STOPS:
                    self.work.remove(request)
                    del self.active[request["id"]]
                    self.replies.append(self.reply(request, "cancelled"))
                # A running request keeps its slot until execute has unwound.
            self.cancel = self.reply(msg, "ok" if target is not None else "already_done")
        else:
            require(len(self.active) + len(self.replies) < 14)
            if name in ("modelEvaluate", "replayWindows") and any(
                    req["name"] in ("datasetDrain", "datasetWithdraw") for req, _ in self.active.values()):
                self.replies.append(self.reply(msg, "busy"))
                self.cv.notify_all()
                return
            if name in STARTS and any(
                    req["name"] in (*STARTS, "streamStop", "datasetDrain") for req, _ in self.active.values()):
                self.replies.append(self.reply(msg, "busy"))
                self.cv.notify_all()
                return
            if name == "previewStart" and any(
                    req["name"] in ("previewStart", "previewStop") for req, _ in self.active.values()):
                self.replies.append(self.reply(msg, "busy"))
                self.cv.notify_all()
                return
            self.active[ident] = (msg, threading.Event())
            if name == "calibrationCancel" and self.mode == "live":
                from calibration import interrupt
                if interrupt(self, data):
                    # Admission needs cv and checks its token under that lock.
                    # The original start still owes its own cancelled reply.
                    del self.active[ident]
                    self.replies.append(self.reply(msg))
                else:
                    self.work.appendleft(msg)
            elif name == "previewStop" and data is None and self.mode == "live":
                for request, cancelled in self.active.values():
                    if request["name"] == "previewStart":
                        cancelled.set()
                if self.preview:
                    self.preview.cancelled.set()
                self.work.appendleft(msg)
            elif data is None and ((name == "streamStop" and self.mode in ("live", "offline"))
                                   or (name == "datasetDrain" and self.mode == "offline")):
                # Linearize cancellation on receipt, even while execute() is
                # waiting for a source check, lock or radio startup.
                for request, cancelled in list(self.active.values()):
                    if request["name"] in STARTS:
                        cancelled.set()
                    if name == "datasetDrain" and request["name"] in ("modelEvaluate", "replayWindows", "datasetList", "datasetDetails", "datasetExport"):
                        cancelled.set()
                        # Retire queued work now. The sole worker must unwind
                        # any running request before it can reply to the drain.
                        if request in self.work:
                            self.work.remove(request)
                            del self.active[request["id"]]
                            self.replies.append(self.reply(request, "cancelled"))
                if self.stream:
                    self.stream.cancelled.set()
                self.events.clear()
                self.work.appendleft(msg)
            else:
                self.work.append(msg)
        self.cv.notify_all()

    def close(self):
        # Called under cv on stop and on transport loss.
        self.closed = True
        if self.calibration:
            self.calibration.cancelled.set()
        if self.preview:
            self.preview.cancelled.set()
        if self.stream:
            self.stream.cancelled.set()
        for _, cancelled in self.active.values():
            cancelled.set()
        self.cv.notify_all()

    def execute(self, msg, cancelled):
        # Blocking handlers must use this event to interrupt waits.
        if cancelled.is_set() and msg["name"] not in STOPS:
            return self.reply(msg, "cancelled")
        name, data = msg["name"], msg["data"]
        if name == "hello":
            return self.reply(msg, data=data)
        if name in ("modelEvaluate", "replayWindows", "datasetList", "datasetDetails", "datasetExport", "datasetWithdraw"):
            from datasets import dispatch
            return dispatch(self, msg, cancelled)
        if name == "health":
            if data is not None:
                return self.reply(msg, "invalid_request")
            if self.calibration and (self.calibration.is_alive() or self.calibration.cleanup_error):
                collector, camera = self.calibration.devices()
                return self.reply(msg, data=dict(mode=self.mode, collector=collector,
                                                 camera=camera, dropped=self.dropped))
            active = self.mode == "live" and self.stream and self.stream.is_alive()
            status = "unavailable" if self.stream and self.stream.cleanup_error else "active" if active else "idle"
            return self.reply(msg, data=dict(mode=self.mode, collector=status,
                                             camera=self.preview.health() if self.preview else "off",
                                             dropped=self.dropped))
        if name in ("calibrationStart", "calibrationStatus", "calibrationCancel", "calibrationApprove"):
            from calibration import dispatch
            return dispatch(self, msg, cancelled)
        if name in (*STARTS, "previewStart") and self.calibration:
            if self.calibration.cleanup_error:
                return self.reply(msg, "unavailable")
            if self.calibration.is_alive():
                return self.reply(msg, "busy")
        if name in ("previewStart", "previewStop"):
            from camera_preview import Preview, validate
            error = validate(self.mode, name, data)
            if error:
                return self.reply(msg, error)
            if name == "previewStop":
                if self.preview:
                    self.preview.cancelled.set()
                    self.preview.join(1.5)
                    if self.preview.is_alive() or self.preview.cleanup_error:
                        return self.reply(msg, "unavailable")
                    self.preview = None
                return self.reply(msg)
            with self.cv:
                if self.closed or cancelled.is_set():
                    return self.reply(msg, "cancelled")
                if self.preview and self.preview.cleanup_error:
                    return self.reply(msg, "unavailable")
                if self.preview and self.preview.is_alive():
                    return self.reply(msg, "busy")
                self.preview = Preview(self.sources, self.pipe, data["pipe"], cancelled, self.start, self.cv)
                # Keep the request active until the first frame or failure. The
                # command worker must still service health and stop during JIT.
                def complete(code):
                    with self.cv:
                        del self.active[msg["id"]]
                        if not self.closed:
                            self.replies.append(self.reply(msg, "cancelled" if cancelled.is_set() else code))
                            self.cv.notify_all()

                self.preview.on_ready = complete
                self.preview.start()
            return None
        if name == "syntheticStart":
            if self.mode != "synthetic":
                return self.reply(msg, "denied")
            if not number(data, "hz", 120):
                return self.reply(msg, "invalid_request")
            return self.reply(msg, data=data)
        if name == "datasetDrain":
            if self.mode != "offline":
                return self.reply(msg, "denied")
            name = "streamStop"  # Same null payload and reader shutdown barrier.
        if name in ("journalStart", "recordingStart", "streamStop"):
            from streams import Stream, validate, Rejected
            try:
                validate(self.mode, name, data)
            except Rejected as error:
                return self.reply(msg, error.args[0])
            if name == "streamStop":
                if self.stream:
                    self.stream.cancelled.set()
                    self.stream.join()
                with self.cv:
                    self.events.clear()
                    if self.stream and self.stream.cleanup_error:
                        return self.reply(msg, "unavailable")
                    self.stream = None
                return self.reply(msg)
            with self.cv:
                if self.stream and self.stream.cleanup_error:
                    return self.reply(msg, "unavailable")
                if self.stream and self.stream.is_alive():
                    return self.reply(msg, "busy")
                if self.closed or cancelled.is_set():
                    return self.reply(msg, "cancelled")
                # On revocation or collector failure unwind under lock, then
                # invalidate the complete feed, including buffered .NET frames.
                self.stream = Stream(self.sources, data, cancelled, self.publish, lambda: os._exit(2))
                self.stream.start()
            self.stream.ready.wait()
            return self.reply(msg, self.stream.code)
        return self.reply(msg, "unsupported")

    def publish(self, frame, step):
        with self.cv:
            if self.closed or self.stream.cancelled.is_set():
                return
            self.sequence += step
            frame.update(session=self.session, sequence=self.sequence,
                         elapsedUs=(time.monotonic_ns() - self.start) // 1000)
            if len(self.events) == self.events.maxlen:
                self.dropped += 1
            self.events.append(dict(v=1, session=self.session, kind="event",
                                    id=0, name="signal", data=frame))
            self.cv.notify_all()

    def worker(self):
        while True:
            with self.cv:
                self.cv.wait_for(lambda: self.closed or self.work)
                if self.closed:
                    return
                msg = self.work.popleft()
                _, cancelled = self.active[msg["id"]]
            result = self.execute(msg, cancelled)
            if result is None and msg["name"] == "previewStart":
                continue  # The preview thread publishes the reply under cv.
            # A cancelled start has no commit. Its owner must unwind (including
            # radio teardown) before subsequent work can claim the same study.
            if (msg["name"] in ("journalStart", "recordingStart") and self.stream
                    and self.stream.cancelled is cancelled and cancelled.is_set()):
                self.stream.join()
            with self.cv:
                del self.active[msg["id"]]
                if self.closed:
                    return
                if (msg["name"] in STARTS and self.stream and self.stream.cancelled is cancelled
                        and self.stream.cleanup_error):
                    result = self.reply(msg, "unavailable")
                elif (cancelled.is_set() and msg["name"] not in STOPS
                      and not (msg["name"] == "calibrationApprove" and result["ok"])):
                    # Publication won the gate. A late control message must
                    # never rewrite its successful decision as cancellation.
                    result = self.reply(msg, "cancelled")
                self.replies.append(result)
                if result["ok"] and msg["name"] in ("journalStart", "recordingStart"):
                    # The writer always drains replies before events.
                    self.events.clear()
                    self.stream.commit.set()
                self.cv.notify_all()

    def simulate(self):
        seq = 0
        while True:
            with self.cv:
                self.cv.wait_for(lambda: self.closed or self.hz)
                if self.closed:
                    return
                elapsed = (time.monotonic_ns() - self.start) // 1000
                amplitude = 0.5 + 0.2 * math.sin(elapsed / 500000)
                links = [{"from": src, "to": dst, "amplitude": value, "phaseRad": None,
                          "rssiDbm": -55, "spread": 0.02, "packets": 1}
                         for src, dst, value in (("sim-a", "sim-b", amplitude),
                                                 ("sim-b", "sim-a", 1 - amplitude))]
                frame = dict(session=self.session, sequence=seq, elapsedUs=elapsed,
                             links=links, threshold=None, state="synthetic", model=None)
                if len(self.events) == self.events.maxlen:
                    self.dropped += 1
                self.events.append(dict(v=1, session=self.session, kind="event",
                                        id=0, name="signal", data=frame))
                seq += 1
                self.cv.notify_all()
                self.cv.wait_for(lambda: self.closed, 1 / self.hz)

    def writer(self):
        while True:
            with self.cv:
                self.cv.wait_for(lambda: self.stop or self.cancel or self.replies or self.events)
                if self.stop:
                    message = self.stop
                elif self.cancel:
                    message, self.cancel = self.cancel, None
                elif self.replies:
                    message = self.replies.popleft()
                else:
                    message = self.events.popleft()
            stream = self.stream
            # A concurrent previewStop may clear the session reference while
            # shutdown waits for the same preview owner to finish.
            preview = self.preview
            deadline = time.monotonic() + 1.5
            if message is self.stop and stream:
                # Do not acknowledge shutdown before the owner's final journal flush.
                stream.join(1.5)
                if stream.is_alive() or stream.cleanup_error:
                    message.update(ok=False, code="unavailable")
            if message is self.stop and self.calibration:
                self.calibration.join(max(0, deadline - time.monotonic()))
                if self.calibration.is_alive() or self.calibration.cleanup_error:
                    message.update(ok=False, code="unavailable")
            if message is self.stop and preview:
                preview.join(max(0, deadline - time.monotonic()))
                if preview.is_alive() or preview.cleanup_error:
                    message.update(ok=False, code="unavailable")
            self.pipe.write(message)
            if message is self.stop:
                return
            if message["name"] == "syntheticStart" and message["ok"]:
                with self.cv:
                    self.hz = message["data"]["hz"]
                    self.cv.notify_all()

    def run(self):
        # EOF must end the owner even if a daemon is stuck in WriteFile.
        threading.excepthook = lambda _: os._exit(2)
        for run in (self.worker, self.simulate):
            threading.Thread(target=run, daemon=True).start()
        output = threading.Thread(target=self.writer, daemon=True)
        output.start()
        try:
            while True:
                msg = self.pipe.read()
                with self.cv:
                    self.accept(msg)
                    if self.closed:
                        break
            # Give the sole writer time to flush stop, even under backpressure.
            output.join(2)
        finally:
            with self.cv:
                self.close()
                stream = self.stream
                preview = self.preview
            if stream:
                stream.join(1.5)
            if preview:
                preview.join(1.5)
            if self.calibration:
                self.calibration.join(1.5)

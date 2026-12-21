"""Calibration v1. One owner holds the pilot lock through review and publication."""
import threading
import time
import uuid

from camera_preview import validate as preview_validate
from streams import Stream, validate as stream_validate
from journal import Inference, reader
from study_access import ownership, optional, Rejected, require
from calibration_capture import collect
from calibration_review import check_split, publish


def validate(mode, name, data):
    require(mode == "live")
    require(type(data) is dict and type(data.get("round")) is str, "invalid_request")
    try:
        key = uuid.UUID(data["round"])
        require(str(key) == data["round"] and key.version == 4, "invalid_request")
    except ValueError:
        raise Rejected("invalid_request") from None
    if name == "calibrationStart":
        require(data.keys() == {"round", "study", "split", "create", "record", "camera", "pipe"}
                and type(data["create"]) is bool
                and data["split"] in ("train", "validation", "test", "check-v2"), "invalid_request")
        error = preview_validate(mode, "previewStart", dict(camera="hp", consent=data["camera"], pipe=data["pipe"]))
        require(not error, error)
        stream_validate(mode, "recordingStart", recording(data))
        require(not data["create"] or data["split"] == "train")
    elif name == "calibrationApprove":
        keys = {"round", "standingAlone", "sittingAlone", "walkingAlone", "train", "evaluate"}
        require(data.keys() == keys and all(type(data[k]) is bool for k in keys - {"round"}),
                "invalid_request")
        require(all(data[k] for k in ("standingAlone", "sittingAlone", "walkingAlone", "evaluate")))
    else:
        require(data.keys() == {"round"}, "invalid_request")


def recording(data):
    return dict(study=data["study"], model="none", consent=True, record=data["record"])


def interrupt(session, data):
    """Under cv return True only when we preempted admission, with no owner to join."""
    try:
        validate(session.mode, "calibrationCancel", data)
    except Rejected:
        return False
    key = data["round"]
    owner = session.calibration
    if owner and owner.key == key:
        owner.cancelled.set()
        return False  # dispatch must wait for teardown
    if key in session.rounds or len(session.rounds) >= 2048:
        return False
    matched = False
    for msg, token in session.active.values():
        if (msg["name"] == "calibrationStart" and isinstance(msg["data"], dict)
                and msg["data"].get("round") == key and not token.is_set()):
            try:
                validate(session.mode, msg["name"], msg["data"])
            except Rejected:
                continue
            token.set()
            matched = True
    if matched:
        session.rounds.add(key)  # never replay a preempted round
    return matched


def dispatch(session, msg, token):
    name, data = msg["name"], msg["data"]
    try:
        validate(session.mode, name, data)
        key = data["round"]
        with session.cv:
            owner = session.calibration
            if name == "calibrationStart":
                require(not session.closed and not token.is_set(), "cancelled")
                for device in (session.stream, session.preview, owner):
                    if device:
                        require(not device.cleanup_error, "unavailable")
                        require(not device.is_alive(), "busy")
                require(key not in session.rounds and data["pipe"] not in session.rounds, "already_done")
                require(len(session.rounds) < 2048, "busy")
                session.rounds.update((key, data["pipe"]))
                session.calibration = Round(session, data, token)
                session.calibration.start()
                return session.reply(msg, data=dict(round=key))
            require(owner and owner.key == key, "already_done")
            if name == "calibrationStatus":
                require(owner.code == "ok", owner.code)
                return session.reply(msg, data=owner.snapshot)
            if name == "calibrationApprove":
                require(owner.is_alive() and owner.snapshot.get("phase") == "review"
                        and not owner.cancelled.is_set() and not owner.approve.is_set(), "already_done")
                require(data["train"] == (owner.split != "check-v2"))
                owner.approval_token = token
                owner.approve.set()
            else:
                owner.cancelled.set()
        owner.join()
        require(not owner.cleanup_error, "unavailable")
        if name == "calibrationApprove":
            require(owner.published, owner.code if owner.code != "ok" else "unavailable")
        else:
            require(not owner.published, "already_done")
        return session.reply(msg)
    except Rejected as error:
        return session.reply(msg, error.args[0])


class Round(Stream):
    clock = staticmethod(time.monotonic)

    def __init__(self, session, data, token):
        super().__init__(session.sources, recording(data), token, None, None)
        self.session = session
        self.key, self.split = data["round"], data["split"]
        self.pipe_name, self.create = data["pipe"], data["create"]
        self.approve = threading.Event()
        self.approval_token = None
        self.preview = self.health = None
        self.published = False
        self.code = "ok"
        self.snapshot = dict(round=self.key, phase="starting", cue=None, remainingMs=0, step=0,
                             cameraReady=False, radioReady=False, difference=None, quality=None,
                             standing=0, sitting=0, walking=0, trainRequired=self.split != "check-v2")

    def update(self, **kwargs):
        with self.session.cv:
            self.snapshot = dict(self.snapshot, **kwargs)

    def devices(self):
        if self.cleanup_error:
            return "unavailable", "unavailable"
        preview = self.preview
        return ("active" if self.health or self.binding else "idle",
                preview.health() if preview else "off")

    def authorize(self):
        require(not self.cancelled.is_set() and not self.session.closed
                and not (self.approval_token and self.approval_token.is_set()), "cancelled")

    def check(self):
        self.authorize()
        super().check()
        self.authorize()

    def preflight(self):
        if optional(self.study.root / "lan.sqlite3"):
            super().preflight()
        else:
            # Only a pristine, explicitly marked study may let Collector create a journal.
            require(not self.study.sessions and all(p.name == "created" for p in self.study.root.iterdir()))

    def verify(self, sessions):
        if sessions:
            with reader(self.study) as db:
                self.verify_sessions(db, sessions)

    def pause(self, seconds):
        self.cancelled.wait(seconds)

    def acquire(self):
        # A failed observation and a failed radio exit have different retry
        # semantics. Defer the observation error until the radio has closed.
        failure = None
        entered = False
        try:
            with self.active_window() as window:
                entered = True
                try:
                    rows = collect(self, window)
                except Exception as error:
                    failure = error
        except Exception:
            if entered:
                self.cleanup_error = True
            raise
        finally:
            self.health = None
            self.binding = False
        if failure is not None:
            raise failure
        return rows

    def run(self):
        try:
            self.sources.verify()
            self.authorize()
            self.inference = Inference("none", None)
            with ownership(self.sources.root / "recordings", self.data["study"],
                           create=self.create, authorize=self.authorize) as study:
                self.study = study
                self.check()
                check_split(self)
                self.verify(study.sessions)
                rows = self.acquire()
                self.check()
                counts = {action: sum(r["cue"] == action and r["visual"]["candidate"] ==
                                      ("moving" if action == "walking" else action) for r in rows)
                          for action in study.api.ACTIONS}
                self.update(phase="review", cameraReady=False, radioReady=False, difference=None,
                            cue=None, remainingMs=0, **counts)
                deadline = self.clock() + 300
                while not self.approve.wait(.1):
                    self.check()
                    require(self.clock() < deadline, "timeout")
                publish(self, rows)
                self.update(phase="approved", standing=0, sitting=0, walking=0, quality=None)
        except Exception as error:
            code = error.args[0] if isinstance(error, Rejected) else "unavailable"
            if self.bind_cancelled and isinstance(error, RuntimeError):
                code = "cancelled"
            with self.session.cv:
                self.code = code
                self.snapshot = {}
        finally:
            # Only the redacted outcome and cancellation barrier survive a round.
            self.study = self.data = self.approval_token = None

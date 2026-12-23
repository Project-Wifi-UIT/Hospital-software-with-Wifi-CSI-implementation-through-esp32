"""Single owner thread keeps all study and radio contexts until shutdown."""
import threading
import time
from contextlib import contextmanager
from pathlib import Path

from journal import completed, Inference, links, preflight, reader, SECOND
from research_sources import safe
from study_access import ownership, Rejected, require


def validate(mode, name, data):
    require(mode in ("offline", "live"))
    if name == "streamStop":
        require(data is None, "invalid_request")
        return
    journal = name == "journalStart"
    require(journal == (mode == "offline"))
    require(type(data) is dict and
            data.keys() == {"study", "model", "consent", "split" if journal else "record"}
            and data["model"] in ("none", "v1", "v2")
            and type(data["study"]) is str and 0 < len(data["study"]) <= 32767
            and (not journal or data["split"] in ("train", "validation", "test")), "invalid_request")
    require(data["consent"] is True and (journal or data["record"] is True))
    path = Path(data["study"])
    require(path.is_absolute() and len(path.drive) == 2 and path.drive[1] == ":"
            and ".." not in path.parts and "\x00" not in data["study"], "invalid_request")


class Stream(threading.Thread):
    def __init__(self, sources, data, cancelled, publish, failed):
        super().__init__(daemon=True)
        self.sources, self.data = sources, data
        self.cancelled, self.publish, self.failed = cancelled, publish, failed
        self.ready = threading.Event()
        self.commit = threading.Event()
        self.code = "unavailable"
        self.cleanup_error = False
        self.binding = False
        self.bind_cancelled = False

    def check(self):
        require(not self.cancelled.is_set(), "cancelled")
        self.study.check()
        require(not self.cancelled.is_set(), "cancelled")

    def begin(self):
        self.check()
        self.code = "ok"
        self.ready.set()
        while not self.commit.wait(.1):
            self.check()
        self.check()

    def wait(self, deadline):
        while True:
            self.check()
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                return
            self.cancelled.wait(min(.2, remaining))

    def run(self):
        try:
            if "split" in self.data:
                validate("offline", "journalStart", self.data)
            else:
                validate("live", "recordingStart", self.data)
            self.sources.verify()
            require(not self.cancelled.is_set(), "cancelled")
            parent = self.sources.root / "recordings"
            with ownership(parent, self.data["study"]) as study:
                self.study = study
                version = self.data["model"]
                self.inference = Inference(version, study.frozen(version))
                self.check()
                if "split" in self.data:
                    self.replay()
                else:
                    self.capture()
        except Exception as error:
            code = error.args[0] if isinstance(error, Rejected) else "unavailable"
            # radio.health wraps a listener rejection in RuntimeError. Only
            # the bind hook can confirm cancellation before collector creation.
            if self.binding and self.bind_cancelled and isinstance(error, RuntimeError):
                code = "cancelled"
            # A later radio.__exit__ failure still supersedes cancellation.
            if self.cancelled.is_set() and code != "cancelled":
                self.cleanup_error = True
            if self.ready.is_set():
                if not self.cancelled.is_set():
                    self.failed()
            else:
                self.code = code
        finally:
            self.binding = False
            self.ready.set()

    def verify_sessions(self, db, sessions):
        for source in sessions:
            completed(db, source["session"])
            for row in source["rows"]:
                self.check()
                if "features" in row:
                    links(db, self.study, row["start_us"], row)

    def replay(self):
        study = self.study
        index = study.api.SPLITS.index(self.data["split"])
        require(index < len(study.sessions), "unavailable")
        session = study.sessions[index]
        rows = sorted(session["rows"], key=lambda row: row["start_us"])
        with reader(study) as db:
            # Reject damaged sources before acknowledging the request. Recheck at use.
            self.verify_sessions(db, study.sessions if self.inference.model else [session])
            self.begin()
            origin = time.monotonic()
            previous = None
            for row in rows:
                start = row["start_us"]
                end = start // SECOND + 1
                self.wait(origin + (start - rows[0]["start_us"]) / SECOND)
                completed(db, session["session"])
                # Visual agreement controls label eligibility only. Replay verified CSI alone.
                sample, measures = None, []
                if "features" in row:
                    measures = links(db, study, start, row)
                    sample = {key: row[key] for key in ("session", "boots", "features")}
                frame = self.inference.frame(end, sample, measures)
                self.check()
                self.publish(frame, 1 if previous is None else end - previous)
                previous = end

    def preflight(self):
        preflight(self.study)

    @contextmanager
    def active_window(self):
        """Share a guarded Signal.window with future calibration in this owner only."""
        validate("live", "recordingStart", self.data)
        study = self.study
        api = study.api
        if self.inference.model:
            with reader(study) as db:
                self.verify_sessions(db, study.sessions)
        # The original CLI uses a cwd-relative registry. The bridge cwd is not
        # the research root. Resolve it only for the explicitly authorized owner.
        api.REGISTRY = self.sources.root / "secrets" / "wssec1.json"
        if (study.root / "lan").exists():
            for i, path in enumerate((study.root / "lan").iterdir()):
                if i % 128 == 0:
                    self.check()
                safe(path)
        self.preflight()
        self.check()
        radio = api.radio(study.root)
        self.check()
        self.binding = True
        with radio as (signal, session, health):
            self.binding = False
            self.health, self.sid = health, session
            health()
            def window(end_us):
                self.check()
                health()
                sample = signal.window(end_us)
                return sample if sample and sample.get("session") == session else None
            yield window

    def capture(self):
        with self.active_window() as window:
            self.begin()
            previous = None
            while True:
                end = int(time.monotonic()) - 3
                sample = window(end * SECOND)
                measures = []
                if sample:
                    with reader(self.study, live=True) as db:
                        measures = links(db, self.study, (end - 1) * SECOND, sample)
                frame = self.inference.frame(end, sample, measures)
                self.check()
                self.publish(frame, 1 if previous is None else end - previous)
                previous = end
                self.wait(end + 4.05)

"""Bounded, lock-scoped inventory and deletion of recognized pilot artifacts only."""
from contextlib import contextmanager, ExitStack
from hashlib import sha256
import ctypes
import os
import re
import uuid

from journal import reader
from research_sources import canonical, safe
from study_access import identity, optional, require

MAX_STUDIES = 256
SUMMARY = "summary-v1.json"
TEMP = ".summary-v1.pending"
FIXED = {"created", "withdrawn", SUMMARY, TEMP, "lan.sqlite3", "lan.sqlite3-wal",
         "lan.sqlite3-shm", "lan.sqlite3-journal", "check-v2-reviewed.json"}
FIXED.update(name + ext for name in ("train", "validation", "test", "result", "motion-v2",
                                      "check-v2") for ext in (".json", ".tmp"))
PENDING = re.compile(r"\.calibration-[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}\.pending")
PACKET = re.compile(r"esp32s3-0[12]-[1-9][0-9]{0,19}-[0-9]{1,20}-[0-9]{1,20}-[a-f0-9]{64}\.bin")


@contextmanager
def pinned(directory):
    """Deny rename/delete of directory components while operating on children."""
    key = identity(canonical(directory))
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    create = kernel.CreateFileW
    create.restype = ctypes.c_void_p
    handle = create(str(directory), 0, 3, None, 3, 0x02200000, None)
    require(handle != ctypes.c_void_p(-1).value)
    try:
        require(identity(canonical(directory)) == key)
        yield key
    finally:
        kernel.CloseHandle(ctypes.c_void_p(handle))


@contextmanager
def inventory(parent, poll):
    from vision_csi import room_study
    require(len(parent.drive) == 2 and ctypes.windll.kernel32.GetDriveTypeW(parent.anchor) in (2, 3, 6))
    if not optional(parent, True):
        yield {}
        return
    with pinned(parent), ExitStack() as stack:
        optional(parent / ".s3-pilot.lock")
        # exclusive locks the parent. Use an absent child so its preliminary
        # path checks never inspect a study before acquisition.
        anchor = parent / uuid.uuid4().hex
        require(not os.path.lexists(anchor))
        try:
            stack.enter_context(room_study.exclusive(anchor))
        except PermissionError:
            require(False, "study_busy")
        roots = {}
        with os.scandir(parent) as entries:
            for index, entry in enumerate(entries):
                poll()
                require(index <= MAX_STUDIES, "unavailable")
                if entry.name == ".s3-pilot.lock":
                    continue
                if not entry.is_dir(follow_symlinks=False):
                    continue
                root = parent / entry.name
                require(not root.is_reserved() and not entry.name.endswith((" ", ".")))
                key = identity(canonical(root))
                token = sha256(repr((entry.name, key)).encode()).hexdigest()
                roots[token] = root, key
        yield dict(sorted(roots.items()))


def stamp(path):
    info = safe(path)
    return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns


def tombstone(key):
    # A rename keeps this directory identity. An unrelated empty directory,
    # even one with the same prefix, is never evidence of a withdrawal.
    return ".withdrawn-" + sha256(repr(key).encode()).hexdigest()


class Scope:
    def __init__(self, root, key, poll):
        self.root, self.key, self.poll = root, key, poll
        self.check()
        self.files = {}
        self.lan = None
        with os.scandir(root) as entries:
            for index, entry in enumerate(entries):
                poll()
                require(index < 128)
                if entry.name == "lan":
                    self.lan = identity(root / "lan")
                    continue
                require(entry.name in FIXED or PENDING.fullmatch(entry.name))
                self.files[entry.name] = stamp(root / entry.name)
        if self.lan:
            with pinned(root / "lan"), os.scandir(root / "lan") as entries:
                for index, entry in enumerate(entries):
                    poll()
                    require(index < 65536 and PACKET.fullmatch(entry.name))
                    self.files["lan/" + entry.name] = stamp(root / "lan" / entry.name)
        self.finalizing = root.name == tombstone(key)
        if self.finalizing:
            require(not self.lan and self.files.keys() <= {"withdrawn"})
        self.withdrawn = self.finalizing or "withdrawn" in self.files
        require(self.withdrawn or "created" in self.files)
        if "withdrawn" in self.files:
            require(self.files["withdrawn"][2] == 0)
        # Selection also covers unreviewed files and partial cleanup. Exclude
        # our own redacted output so writing it does not change the dataset.
        digest = sha256(repr((key, self.lan)).encode())
        for name in sorted(self.files):
            if name not in (SUMMARY, TEMP):
                digest.update(repr((name, self.files[name])).encode())
        self.version = digest.hexdigest()

    def check(self):
        self.poll()
        require(identity(canonical(self.root)) == self.key)

    def unchanged(self):
        current = Scope(self.root, self.key, self.poll)
        require(current.files == self.files and current.lan == self.lan)

    def idle(self):
        if "lan.sqlite3" in self.files:
            # Only read state for cleanup. Never load expired/withdrawn rows.
            with reader(self) as db:
                require(db.execute("SELECT type FROM sqlite_schema WHERE name='sessions'").fetchone()[0]
                        == "table")
                require(not db.execute("SELECT 1 FROM sessions WHERE capture_state IS NULL OR "
                                       "capture_state NOT IN ('stopped','interrupted') LIMIT 1").fetchone(),
                        "study_busy")
        else:
            require(not any(n.startswith("lan.sqlite3-") for n in self.files))

    def erase(self):
        self.idle()
        self.unchanged()
        if self.finalizing:
            return
        marker = self.root / "withdrawn"
        if not self.withdrawn:
            with marker.open("xb") as handle:
                os.fsync(handle.fileno())
            self.files["withdrawn"] = stamp(marker)
        self.unchanged()
        self.idle()

        def remove(name):
            self.check()
            require(stamp(marker) == self.files["withdrawn"])
            path = self.root / name
            require(stamp(path) == self.files[name])
            path.unlink()

        if self.lan:
            with pinned(self.root / "lan") as key:
                require(key == self.lan)
                for name in self.files:
                    if name.startswith("lan/"):
                        remove(name)
            require(identity(self.root / "lan") == self.lan)
            (self.root / "lan").rmdir()
        for name in self.files:
            if not name.startswith("lan/") and name not in ("withdrawn", "created", "lan.sqlite3"):
                remove(name)
        for name in ("lan.sqlite3", "created"):
            if name in self.files:
                remove(name)
        with os.scandir(self.root) as entries:
            require(next(entries).name == "withdrawn" and next(entries, None) is None)

    def finish(self):
        """Called after releasing the study handle, still under parent lock."""
        self.check()
        # Move only the marker-only directory, never replace a destination.
        # The name survives power loss between marker removal and rmdir.
        if not self.finalizing:
            target = self.root.with_name(tombstone(self.key))
            self.root.rename(target)  # Windows rename fails if target exists.
            self.root = target
        with pinned(self.root) as current:
            require(current == self.key)
            with os.scandir(self.root) as entries:
                first = next(entries, None)
                require(first is None or (first.name == "withdrawn" and next(entries, None) is None))
            if first is not None:
                marker = self.root / "withdrawn"
                require(stamp(marker) == self.files["withdrawn"])
                marker.unlink()
        self.check()
        self.root.rmdir()

"""Read the explicit completed session, never Signal.window's active-session selector."""
from contextlib import closing, contextmanager
import math
import sqlite3
from statistics import median

from research_sources import safe
from study_access import decode, optional, require

SECOND = 1_000_000


@contextmanager
def reader(study, live=False):
    study.check()
    path = study.root / "lan.sqlite3"
    safe(path)
    if not live:
        # immutable suppresses SQLite WAL/shm creation. Never ignore a pending transaction.
        for suffix in ("-wal", "-journal"):
            sidecar = path.with_name(path.name + suffix)
            require(not optional(sidecar) or sidecar.stat().st_size == 0, "unavailable")
    uri = path.as_uri() + ("?mode=ro" if live else "?mode=ro&immutable=1")
    with closing(sqlite3.connect(uri, uri=True, timeout=.2)) as db:
        db.row_factory = sqlite3.Row
        db.execute("PRAGMA trusted_schema=OFF")
        db.execute("PRAGMA query_only=ON")
        db.setlimit(sqlite3.SQLITE_LIMIT_LENGTH, 1 << 20)
        yield db


def preflight(study):
    """Never let Collector.__init__ recover unauthenticated pending observations.

    Pending rows have no published payload hash. Even plausible receiver IDs
    cannot establish provenance. Leave recovery to the existing journal owner.
    """
    from capture.lan_storage import _SCHEMA
    schema = "SELECT type,name,tbl_name,sql FROM sqlite_schema ORDER BY type,name"
    with reader(study) as db, closing(sqlite3.connect(":memory:")) as reference:
        reference.executescript(_SCHEMA)
        # Reject substituted tables, views and triggers before querying pending.
        expected = reference.execute(schema).fetchall()
        actual = db.execute(schema).fetchmany(len(expected) + 1)
        require([tuple(row) for row in actual] == expected, "unavailable")
        require(db.execute("SELECT 1 FROM pending NOT INDEXED LIMIT 1").fetchone() is None,
                "unavailable")


def completed(db, session):
    rows = db.execute("SELECT capture_state FROM sessions WHERE session_id=? LIMIT 2",
                      (session,)).fetchall()
    require(len(rows) == 1 and rows[0][0] == "stopped", "unavailable")


def links(db, study, start, sample):
    """Reconcile both feature vectors with their exact journal packets and boot IDs."""
    from vision_csi import room_signal as signal
    ids = signal._IDS
    boots = dict(zip(ids, map(int, sample["boots"].split(":")), strict=True))
    groups = {rx: [] for rx in ids}
    hashes = sample["hashes"]
    require(0 < len(hashes) <= 512)
    placeholders = ",".join("?" for _ in hashes)
    rows = db.execute(f"""SELECT receiver_id,boot_id,rx_seq_start,rx_seq_end,
                          file_relpath,payload_sha256,details FROM batches
                          WHERE session_id=? AND payload_sha256 IN ({placeholders})""",
                      (sample["session"], *hashes))
    found = set()
    for row in rows:
        digest = row["payload_sha256"]
        require(digest not in found)
        found.add(digest)
        rx = row["receiver_id"]
        meta = decode(row["details"])
        tx = meta["transmitter_id"]
        require(rx in ids and tx in ids and rx != tx and meta["receiver_id"] == rx)
        require(boots[rx] == row["boot_id"])
        low, high = row["rx_seq_start"], row["rx_seq_end"]
        obs = meta["observations"]
        require(1 <= len(obs) == high - low + 1 <= 50 and meta["observation_count"] == len(obs))
        relative = f"lan/{rx}-{boots[rx]}-{low}-{high}-{digest}.bin"
        require(row["file_relpath"] == relative)
        safe(study.root / "lan", True)
        require(safe(study.root / relative).st_size <= 1 << 20)
        values = signal._payload(study.root, row, obs)
        previous = len(groups[rx])
        for i, item in enumerate(obs):
            t = item["host_monotonic_us"]
            require(type(t) is int)
            if start <= t < start + SECOND:
                require(item["rx_seq"] == low + i and item["rx_boot_id"] == boots[rx]
                        and item["tx_boot_id"] == boots[tx] and item["iq_len"] == len(values[i])
                        and item["validity_flags"] & signal._REQUIRED == signal._REQUIRED)
                groups[rx].append((t - start, item, values[i]))
        require(len(groups[rx]) > previous)
    require(sorted(found) == hashes)
    result = []
    for i, packets in enumerate(groups.values()):
        require(packets)
        measured = signal._features(packets)
        expected = sample["features"][17*i:17*i+17]
        require(measured and all(math.isclose(a, b, abs_tol=1e-12)
                                 for a, b in zip(measured, expected, strict=True)))
        rssis = [p.get("rssi") for _, p, _ in packets]
        rssi = median(rssis) if all(type(x) is int and -128 <= x <= 127 for x in rssis) else None
        # Features are a vector of 16 normalized bands, not a scalar amplitude.
        result.append({"from": "ba"[i], "to": "ab"[i], "packets": len(packets),
                       "spread": measured[16], "rssiDbm": rssi, "amplitude": None, "phaseRad": None})
    return result


class Inference:
    """Temporal state belongs to one authorized stream only."""
    def __init__(self, version, model):
        from vision_csi import room_v2
        self.version = None if version == "none" else version
        self.model = model
        self.detector = room_v2.Detector(model) if version == "v2" else None
        self.previous = None

    def frame(self, end, sample, measures):
        from vision_csi import room_model
        state, threshold = "unavailable", None
        if self.detector:
            state = self.detector.step(end, sample)["state"]
            threshold = self.model["threshold"]
        elif self.model and sample:
            state = room_model.predict(self.model, sample["features"])
            key = (sample["session"], sample["boots"], state)
            if state == "walking" and self.previous != (end - 1, key):
                state = "uncertain"
            self.previous = end, key
        else:
            self.previous = None
        return dict(state=state, threshold=threshold, model=self.version, links=measures)

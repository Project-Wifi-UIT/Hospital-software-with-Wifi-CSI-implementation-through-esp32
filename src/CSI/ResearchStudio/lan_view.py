"""Read-only radio view. Loaded after the embedded ResearchSources loader."""
import json
import math
import os
import socket
import sqlite3
import threading
import time
from contextlib import closing


PAIR = ("esp32s3-01", "esp32s3-02")
SOURCES = {"192.168.1.11": PAIR[0], "192.168.1.12": PAIR[1]}


def measure(fields):
    # ESP-IDF reports signed imaginary/real pairs. Omit invalid first word
    # and null bins. Absolute RF phase and motion labels are not inferred.
    iq = fields["iq_raw"][4 if fields["first_word_invalid"] else 0:]
    magnitudes = [math.hypot(a, b) for a, b in zip(iq[::2], iq[1::2]) if a or b]
    if not magnitudes:
        return None
    mean = sum(magnitudes) / len(magnitudes)
    spread = math.sqrt(sum((v - mean) ** 2 for v in magnitudes) / len(magnitudes))
    return mean, fields["rssi"], spread


def admit(reader, packet, source):
    from capture import wssec1
    from capture.lan_storage import advance
    from cryptography.exceptions import InvalidTag

    if source not in SOURCES:
        return None
    try:
        header = wssec1.peek_header(packet)
        if header.device_id != SOURCES[source]:
            return None
        with reader.db:
            reader.db.execute("BEGIN IMMEDIATE")
            fields = reader._authenticate(packet, header)
            advance(reader.db, header)
    except (ValueError, InvalidTag):
        return None
    if header.msg_type == wssec1.CSI_OBS:
        sample = measure(fields)
        if sample:
            return header.device_id, sample
    return None


def stream(reader, sock):
    # Each output line is one 100 ms interval. Never reuse a previous sample.
    samples = {node: [] for node in PAIR}
    start = time.monotonic()
    last = dict.fromkeys(PAIR, start)
    due = start + .1
    started = False
    while True:
        try:
            packet, address = sock.recvfrom(65535)
            item = admit(reader, packet, address[0])
        except socket.timeout:
            item = None
        now = time.monotonic()
        if item:
            node, sample = item
            samples[node].append(sample)
            last[node] = now
        if now - min(last.values()) > 3:
            return
        if now < due:
            continue
        due = now + .1
        frame = []
        for node in PAIR:
            rows = samples[node]
            frame.append([len(rows), *(sum(col) / len(rows) for col in zip(*rows))] if rows else None)
            rows.clear()
        # A zero-link frame breaks chart traces across a brief radio outage.
        if started or (any(frame) and min(last.values()) > start):
            started = True
            print(json.dumps(frame, allow_nan=False), flush=True)


def run_view(root, ledger, manifest):
    ResearchSources(Path(root)).verify(manifest)
    from capture.lan_collector import Collector

    # Reuse the pinned collector's exact key, MAC, probe and payload checks.
    # Do not open a study, recover pending recordings, or start a capture journal.
    class Viewer(Collector):
        def __init__(self, db):
            self.db = db
            self.pg = None
            self.registry = Path(root) / "secrets" / "wssec1.json"

    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        sock.bind(("192.168.1.100", 55101))
        sock.settimeout(.05)
        with closing(sqlite3.connect(ledger, timeout=1)) as db:
            db.row_factory = sqlite3.Row
            db.executescript("""
                CREATE TABLE IF NOT EXISTS replay(
                    device_id TEXT PRIMARY KEY, boot_id INTEGER, high INTEGER, bitmap BLOB);
                CREATE TEMP TABLE key_status(device_id, key_id, status, key_sha256);
            """)
            stream(Viewer(db), sock)


def watch_parent():
    # A broken control pipe means the owning UI has exited.
    os.read(0, 1)
    os._exit(0)

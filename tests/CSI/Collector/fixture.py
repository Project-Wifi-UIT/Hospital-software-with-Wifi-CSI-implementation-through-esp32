"""Build only disposable synthetic journals using the pinned storage and Signal APIs."""
from pathlib import Path
import sys
import time
from types import SimpleNamespace

bridge = Path(__file__).resolve().parents[3] / "src/CSI/Bridge"
sys.path.insert(0, str(bridge))
from research_sources import ResearchSources


def prepare(source, destination):
    trusted = ResearchSources(source)
    trusted.verify()
    # Test the unmodified child with its own configured recordings parent.
    for name, content in trusted.modules.items():
        target = destination / (name.replace(".", "/") + ".py")
        target.parent.mkdir(exist_ok=True)
        with target.open("xb") as handle:
            handle.write(content)
    root = destination / "recordings" / "pilot"
    root.mkdir(parents=True)
    (root / "created").write_text(str(time.time() - 10))
    return root


def journal(root, count=18, split=None, *, replay_cases=False):
    from capture.lan_storage import Journal, MACS, PEERS
    from vision_csi import room_study, room_signal
    store = Journal(root)
    signal = room_signal.Signal(root)
    sid = split or "demo"
    base = 11 + (room_study.SPLITS.index(split) * 2 if split else 0)
    try:
        with store.db:
            store.db.execute("INSERT INTO sessions VALUES (?,'{}','capturing')", (sid,))
        rows = []
        # Three adjacent pairs around a missing second and a receiver restart.
        extra = 6 if replay_cases else 0
        for second in range(count + extra):
            if replay_cases and second == 4:
                base += 100
            start = (5 + second + (second >= 2)) * 1000000
            action = "walking" if second < extra else room_study.ACTIONS[second % 3]
            for side, rx in enumerate(("esp32s3-01", "esp32s3-02")):
                tx = PEERS[rx]
                with store.db:
                    for i in range(50):
                        t = start + i * 20000
                        seq = second * 50 + i
                        amps = list(range(1, 33))
                        moving = side == 1 if not split else action == "walking"
                        if moving and i % 20 >= 10 or split and action == "sitting":
                            amps.reverse()
                        fields = dict(rx_seq=seq, rx_boot_id=base + side, tx_boot_id=base + 1 - side,
                                      rx_uptime_us=t, tx_seq=seq, validity_flags=6, rssi=-50-side,
                                      rx_mac=MACS[rx], tx_mac=MACS[tx],
                                      iq_raw=[v for a in amps for v in (-a, 0)], iq_len=64)
                        h = SimpleNamespace(device_id=rx, boot_id=base+side, key_id=1, frame_seq=seq)
                        store.observe(sid, h, fields, 100000000 + t, t)
            store.flush(110000000 + start, start + 2000000, force=True)
            sample = signal.window(start + 1000000)
            assert sample and (split or sample["features"][16] == 0 and sample["features"][33] > 0)
            if second < extra:
                # Neither the cue nor the visual candidate describes the synthetic motion.
                rows.append(dict(start_us=start, label=None, cue="standing",
                                 visual={"candidate": "sitting"}, **sample))
            else:
                rows.append(dict(start_us=start, label=action, cue=action, **sample))
        rows.append(dict(start_us=7000000, label=None, cue="walking"))
        with store.db:
            store.db.execute("UPDATE sessions SET capture_state='stopped'")
        room_study.approve(root, split or "train", sid, rows[::-1])
    finally:
        signal.close()
        store.db.close()


if __name__ == "__main__":
    journal(prepare(Path(sys.argv[1]), Path(sys.argv[2])), replay_cases=sys.argv[3:] == ["--replay-cases"])

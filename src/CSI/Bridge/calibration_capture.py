"""room_study.acquire/collect schedule with cancellable waits and UI-owned audio."""
from contextlib import contextmanager
import threading

from camera_preview import Preview
from study_access import require

SECOND = 1_000_000


class CameraStop(threading.Event):
    def __init__(self, owner):
        super().__init__()
        self.owner = owner

    def is_set(self):
        return super().is_set() or self.owner.cancelled.is_set()


def check_camera(owner, preview):
    # A cancellation makes Preview.health() return unavailable even when
    # release succeeds. Check the token after sampling both device states.
    running = preview.health() == "running"
    owner.authorize()
    require(running, "unavailable")


@contextmanager
def camera(owner):
    session = owner.session
    preview = Preview(owner.sources, session.pipe, owner.pipe_name, CameraStop(owner),
                      session.start, session.cv)
    preview.authorize = owner.check
    owner.check()
    owner.preview = preview
    preview.start()
    try:
        while not preview.ready.wait(.04):
            owner.check()
            owner.health()
        owner.check()
        check_camera(owner, preview)
        yield preview
    finally:
        try:
            preview.cancelled.set()
            preview.join()
            require(not preview.cleanup_error, "unavailable")
        except Exception:
            owner.cleanup_error = True
            raise
        finally:
            owner.preview = None


def collect(owner, window):
    api = owner.study.api
    now = owner.clock
    owner.update(phase="readiness")
    for attempt in range(20):
        end = now() + 1
        while now() < end:
            owner.check()
            owner.health()
            owner.pause(.04)
        sample = window((int(now()) - 3) * SECOND)
        if sample:
            break
    else:
        require(False, "unavailable")
    boots = sample["boots"]
    owner.update(radioReady=True, quality=1)
    with camera(owner) as preview:
        owner.update(cameraReady=True)
        return trials(owner, window, preview, api, boots)


def trials(owner, window, preview, api, boots):
    now = owner.clock
    rows = []
    last_probe = None
    capture = preview._capture
    owner.authorize()
    require(capture, "unavailable")

    cam = capture.camera

    def wait(end, display=None):
        nonlocal last_probe
        while True:
            owner.check()
            owner.health()
            check_camera(owner, preview)
            probe = int(now()) - 3
            if probe != last_probe:
                sample = window(probe * SECOND)
                require(not sample or sample["boots"] == boots, "unavailable")
                owner.update(quality=int(bool(sample)), radioReady=bool(sample))
                last_probe = probe
            with capture.lock:
                require(now() - cam.last <= 1.5, "unavailable")
                gap = min((capture.api.difference(cam.gray, ref)
                           for ref in cam.templates.values()), default=None)
            left = end - now()
            owner.update(remainingMs=max(0, int(((display or end) - now()) * 1000)), difference=gap)
            if left <= 0:
                return
            owner.pause(min(left, .04))

    offset = 0 if owner.split == "check-v2" else api.SPLITS.index(owner.split)
    order = api.ACTIONS[offset:] + api.ACTIONS[:offset]
    for step, action in enumerate(("empty", "standing", "sitting") + order, 1):
        owner.update(step=step, phase="countdown", cue=action)
        first = int(now() + .35) + 7
        wait(first)
        if step <= 3:
            owner.update(phase="reference")
            wait(first + 1.1)
            with capture.lock:
                cam.reference(action, first)
            continue
        owner.update(phase="trial")
        for sec in range(first, first + 12):
            wait(sec + 1.1, first + 12)
            with capture.lock:
                visual = cam.observe(sec)
            rows.append(dict(cue=action, start_us=sec * SECOND, visual=visual, label=None))
        owner.update(phase="finishing")
        wait(first + 15)
        for row in rows[-12:]:
            sample = window(row["start_us"] + SECOND)
            if sample:
                require(sample["boots"] == boots, "unavailable")
                row.update(sample)
    require(any("features" in row for row in rows), "unavailable")
    return rows

"""Python mirror of Runtime/Director/SwitchController.cs (+ the learned brain's force-cut rule).
Used to simulate what the viewer would actually see when a model drives the stream."""
import math

import numpy as np


class SwitchController:
    def __init__(self, start=0, now=0.0, min_shot=2.5, forced_min=0.8, margin=0.15, broken=0.1, smoothing=0.6):
        self.current, self.shot_start, self.last_now = start, now, now
        self.min_shot, self.forced_min, self.margin, self.broken, self.smoothing = min_shot, forced_min, margin, broken, smoothing
        self.smoothed = np.zeros(4, dtype=np.float64)
        self.has = False

    def update(self, now, scores, force):
        dt = max(0.0, now - self.last_now)
        self.last_now = now
        alpha = 1.0 if (self.smoothing <= 0 or not self.has) else 1.0 - math.exp(-dt / self.smoothing)
        for i in range(4):
            self.smoothed[i] = scores[i] if not self.has else self.smoothed[i] + alpha * (scores[i] - self.smoothed[i])
        self.has = True
        basis = scores if force else self.smoothed
        best = int(np.argmax(basis))
        if best == self.current:
            return False
        cur = self.smoothed[self.current]
        urgent = force or cur < self.broken
        if now - self.shot_start < (self.forced_min if urgent else self.min_shot):
            return False
        if not urgent and basis[best] < cur + self.margin:
            return False
        self.current, self.shot_start = best, now
        return True


def learned_force(ev_strength, since_event, probs, current, strength_min=0.7, window=0.4, p_min=0.6):
    """Force a cut only when a strong event just happened AND the model is confident about another camera."""
    best = int(np.argmax(probs))
    return bool(ev_strength >= strength_min and 0 <= since_event <= window and best != current and probs[best] >= p_min)


def simulate(times, probs, ev_strength, since_event, start=0, **kw):
    """Run model probabilities through the switcher. Returns the camera index shown at each tick."""
    sc = SwitchController(start=start, now=float(times[0]), **kw)
    shown = np.empty(len(times), dtype=np.int64)
    for i, t in enumerate(times):
        force = learned_force(ev_strength[i], since_event[i], probs[i], sc.current)
        sc.update(float(t), probs[i], force)
        shown[i] = sc.current
    return shown


def stream_stats(times, cams):
    """cuts per minute and mean shot length for a sequence of camera indices."""
    cuts = int((np.diff(cams) != 0).sum())
    dur = float(times[-1] - times[0]) if len(times) > 1 else 0.0
    return {"cuts_per_min": cuts / (dur / 60.0) if dur > 0 else 0.0,
            "mean_shot_s": dur / (cuts + 1) if dur > 0 else 0.0}

"""Python mirror of RuleBasedDirector.Score (default DirectorProfile). Used only to produce a rule-based baseline
for synthetic data; real sessions already contain the C# director's own scores in the log."""
import numpy as np

from .schema import EVENT_TYPES

W = dict(visible=1.0, framing=0.6, subjects=0.5, event=1.2, motion=0.5, distance=0.4, novelty=0.3, cam_speed=0.2)
EVENT_MEMORY = 4.0
IDEAL = [10.0, 3.5, 3.0, 1.6]
#            Wide Follow Orbit Close
AFFINITY = {
    "SpeakerChanged": [0.1, 0.2, 0.4, 1.0],
    "Hit": [0.6, 0.2, 0.8, 0.4],
    "Teleport": [1.0, 0.3, 0.2, 0.0],
    "Interaction": [0.1, 0.3, 0.6, 0.9],
    "Lap": [0.8, 0.6, 0.7, 0.1],
    "Overtake": [0.8, 0.6, 0.7, 0.1],
    "Custom": [0.4, 0.4, 0.4, 0.4],
}


def _c01(v):
    return min(1.0, max(0.0, v))


def motion_affinity(kind, speed):
    if kind == 1:
        return _c01(speed / 3.0)
    if kind == 0:
        return 0.5 * _c01(speed / 6.0)
    if kind == 2:
        return 0.6 * (1.0 - _c01(speed / 2.0))
    return 0.6 * (1.0 - _c01(speed / 1.0))


def rule_scores(cams, ev, since_event, player_speed):
    """cams: list of 4 dicts with raw (unnormalised) logged features incl. sinceLive."""
    total = W["visible"] + W["framing"] + W["subjects"] + W["event"] + W["motion"] + W["novelty"]
    has_event = ev in EVENT_TYPES
    decay = _c01(1.0 - since_event / EVENT_MEMORY) if has_event and since_event >= 0 else 0.0
    out = []
    for i, f in enumerate(cams):
        s = W["visible"] * f["inFrustum"] + W["framing"] * f["framing"] + W["subjects"] * f["subjectsInView"]
        s += W["event"] * decay * (AFFINITY[ev][i] if has_event else 0.0)
        s += W["motion"] * motion_affinity(i, player_speed)
        s += W["novelty"] * _c01(f["sinceLive"] / 20.0)
        s /= total
        too_far = _c01((f["dist"] - IDEAL[i]) / IDEAL[i])
        s -= W["distance"] * 0.25 * too_far
        s -= W["cam_speed"] * 0.25 * _c01(f["speed"] / 6.0)
        s *= 1.0 - 0.85 * f["occluded"]
        out.append(_c01(s))
    return out

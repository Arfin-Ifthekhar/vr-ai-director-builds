"""Feature spec shared with the Unity side (Runtime/Director/FeatureEncoder.cs). Change both together.

The model scores each camera independently from [that camera's features + camera kind + shared context],
then a softmax over the 4 cameras gives the probability that a human director would pick it.

Deliberately NOT inputs (they depend on the director's own history and would make the model learn to "hold the
current shot" instead of "what is the best view right now"): current shot, time on shot, time since the camera was
last live. Temporal consistency is handled afterwards by SwitchController.
"""
import numpy as np

KINDS = ["Wide", "Follow", "Orbit", "CloseUp"]
EVENT_TYPES = ["SpeakerChanged", "Hit", "Teleport", "Interaction", "Lap", "Overtake", "Custom"]
EVENT_MEMORY = 4.0          # seconds an event influences the choice
MAX_DIST = 30.0
MAX_CAM_SPEED = 10.0
MAX_PLAYER_SPEED = 6.0

CAM_FEATURES = ["inFrustum", "framing", "occluded", "dist", "subjectsInView", "speed"]
FEATURE_NAMES = (
    CAM_FEATURES
    + [f"kind_{k}" for k in KINDS]
    + [f"ev_{e}" for e in EVENT_TYPES]
    + ["evStrength", "playerSpeed"]
)
D = len(FEATURE_NAMES)  # 19


def _clamp01(v):
    return min(1.0, max(0.0, v))


def encode_tick(cams, ctx):
    """cams: list of 4 dicts (logged per-camera features). ctx: dict (logged context). Returns float32 array (4, D)."""
    ev = ctx.get("ev", "None")
    since = float(ctx.get("sinceEvent", -1.0))
    decay = 0.0
    if ev in EVENT_TYPES and since >= 0.0:
        decay = _clamp01(1.0 - since / EVENT_MEMORY)
    ev_onehot = np.zeros(len(EVENT_TYPES), dtype=np.float32)
    if ev in EVENT_TYPES:
        ev_onehot[EVENT_TYPES.index(ev)] = decay
    ev_strength = float(ctx.get("evStrength", 0.0)) * decay
    player_speed = _clamp01(float(ctx.get("playerSpeed", 0.0)) / MAX_PLAYER_SPEED)

    out = np.zeros((4, D), dtype=np.float32)
    for i in range(4):
        c = cams[i]
        row = [
            float(c["inFrustum"]),
            float(c["framing"]),
            float(c["occluded"]),
            min(float(c["dist"]), MAX_DIST) / MAX_DIST,
            float(c["subjectsInView"]),
            min(float(c["speed"]), MAX_CAM_SPEED) / MAX_CAM_SPEED,
        ]
        kind = [1.0 if k == i else 0.0 for k in range(4)]
        out[i] = np.array(row + kind + list(ev_onehot) + [ev_strength, player_speed], dtype=np.float32)
    return out

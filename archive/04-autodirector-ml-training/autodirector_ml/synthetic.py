"""Synthetic sessions in the exact JSONL format the Unity TelemetryLogger writes.

!!! PIPELINE CHECK ONLY !!!  The "human director" here is a made-up preference function. Results on this data
prove the code runs end to end and CAN learn a preference; they say nothing about real viewers. Use real sessions
labelled by a person (see docs/03_training_and_data_collection.md) for any claim in your report.
"""
import argparse
import json
import os

import numpy as np

from .rule_port import rule_scores
from .schema import EVENT_TYPES, KINDS

HZ = 10.0
# A made-up human taste that deliberately differs from the rule-based director's affinities.
HUMAN_AFFINITY = {
    "SpeakerChanged": [0.0, 0.1, 0.5, 1.2],
    "Hit": [0.3, 0.0, 1.1, 0.5],
    "Teleport": [0.9, 0.5, 0.0, 0.0],
    "Interaction": [0.0, 0.2, 0.7, 1.1],
    "Lap": [0.9, 0.4, 0.6, 0.0],
    "Overtake": [1.0, 0.3, 0.8, 0.0],
    "Custom": [0.4, 0.4, 0.4, 0.4],
}
BASE_DIST = [14.0, 3.5, 3.0, 1.6]
BASE_SUBJ = [0.9, 0.6, 0.5, 0.25]
OCC_P = [0.04, 0.10, 0.18, 0.22]


def ar1(prev, mean, rho, std, rng):
    return mean + rho * (prev - mean) + rng.normal(0, std)


def make_session(minutes, rng, game="synthetic"):
    n = int(minutes * 60 * HZ)
    # events
    events = []  # (tick, type, strength)
    t = rng.integers(20, 100)
    while t < n:
        events.append((t, rng.choice(EVENT_TYPES, p=[0.3, 0.15, 0.1, 0.2, 0.05, 0.05, 0.15]), float(rng.uniform(0.3, 1.0))))
        t += int(rng.integers(60, 260))
    ev_idx = 0
    cur_ev, cur_ev_tick, cur_strength = "None", None, 0.0

    player_speed, speed_target = 0.0, 0.0
    framing = np.array([0.6, 0.6, 0.6, 0.6])
    subj = np.array(BASE_SUBJ)
    occl = np.zeros(4)
    dist = np.array(BASE_DIST)
    cam_speed = np.array([0.5, 1.5, 1.0, 0.5])
    noise_u = np.zeros(4)
    human_smooth, human_cur, human_start = np.zeros(4), 3, 0
    last_live = np.array([-100.0] * 4)

    rows = []
    for i in range(n):
        tt = i / HZ
        while ev_idx < len(events) and events[ev_idx][0] <= i:
            _, cur_ev, cur_strength = events[ev_idx]
            cur_ev_tick = events[ev_idx][0]
            ev_idx += 1
        since = (i - cur_ev_tick) / HZ if cur_ev_tick is not None else -1.0
        decay = max(0.0, 1.0 - since / 4.0) if cur_ev_tick is not None and cur_ev != "None" else 0.0

        if i % 80 == 0:
            speed_target = float(rng.choice([0.0, 0.6, 2.0, 4.0], p=[0.35, 0.3, 0.25, 0.1]))
        player_speed = ar1(player_speed, speed_target, 0.9, 0.05, rng)
        player_speed = max(0.0, player_speed)

        for k in range(4):
            framing[k] = np.clip(ar1(framing[k], 0.65, 0.97, 0.05, rng), 0.0, 1.0)
            subj[k] = np.clip(ar1(subj[k], BASE_SUBJ[k], 0.97, 0.03, rng), 0.0, 1.0)
            dist[k] = max(0.8, ar1(dist[k], BASE_DIST[k], 0.98, 0.2, rng))
            cam_speed[k] = max(0.0, ar1(cam_speed[k], [0.5, 1.5 + 0.3 * player_speed, 1.0, 0.5][k], 0.9, 0.2, rng))
            if rng.random() < 0.01:
                occl[k] = 1.0 if rng.random() < OCC_P[k] * 3 else 0.0
        # events make the matching camera frame the action better
        if cur_ev == "SpeakerChanged" and decay > 0:
            framing[3] = min(1.0, framing[3] + 0.02)
        in_frustum = (framing > 0.35).astype(float)

        noise_u = 0.97 * noise_u + rng.normal(0, 0.06, 4)
        aff = np.array(HUMAN_AFFINITY[cur_ev]) if cur_ev in HUMAN_AFFINITY else np.zeros(4)
        util = 1.4 * decay * aff + 1.1 * in_frustum * framing - 1.6 * occl + noise_u
        util += np.array([0.0, 0.5 * min(player_speed, 3) / 3, 0.25 * (1 - min(player_speed, 2) / 2), 0.3 * (1 - min(player_speed, 1))])
        util -= 0.35 * np.clip((dist - np.array([10, 3.5, 3, 1.6])) / np.array([10, 3.5, 3, 1.6]), 0, 1)
        human_smooth = util if i == 0 else human_smooth + 0.2 * (util - human_smooth)
        best = int(np.argmax(human_smooth))
        if best != human_cur and (i - human_start) / HZ >= 2.0 and human_smooth[best] > human_smooth[human_cur] + 0.25:
            human_cur, human_start = best, i
        last_live[human_cur] = tt

        cams = []
        for k in range(4):
            cams.append({"kind": KINDS[k], "inFrustum": float(in_frustum[k]), "framing": round(float(framing[k]), 3),
                         "occluded": float(occl[k]), "dist": round(float(dist[k]), 3),
                         "subjectsInView": round(float(subj[k]), 3), "speed": round(float(cam_speed[k]), 3),
                         "sinceLive": round(float(0.0 if k == human_cur else tt - last_live[k]), 3)})
        scores = rule_scores(cams, cur_ev, since, player_speed)
        for k in range(4):
            cams[k]["score"] = round(float(scores[k]), 4)
        rows.append({
            "t": round(tt, 3), "head": {"p": [0, 1.7, 0], "r": [0, 0, 0, 1]}, "subjects": [], "events": [],
            "cams": cams,
            "ctx": {"ev": cur_ev if cur_ev_tick is not None else "None", "evStrength": round(cur_strength if cur_ev_tick is not None else 0.0, 3),
                    "sinceEvent": round(since, 3), "playerSpeed": round(float(player_speed), 3),
                    "current": KINDS[human_cur], "timeOnShot": round((i - human_start) / HZ, 3)},
            "chosen": KINDS[human_cur], "source": "manual",
        })
    return {"schema": "autodirector-v1", "game": game, "unity": "synthetic", "logHz": HZ}, rows


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default="data_synthetic")
    ap.add_argument("--sessions", type=int, default=6)
    ap.add_argument("--minutes", type=float, default=15)
    ap.add_argument("--seed", type=int, default=1)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    rng = np.random.default_rng(a.seed)
    for s in range(a.sessions):
        meta, rows = make_session(a.minutes, rng)
        path = os.path.join(a.out, f"session_synth_{s:02d}.jsonl")
        with open(path, "w", encoding="utf-8") as f:
            f.write(json.dumps({"meta": meta}) + "\n")
            for r in rows:
                f.write(json.dumps(r, separators=(",", ":")) + "\n")
        print("wrote", path, len(rows), "ticks")


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""
angle_scorer.py  -  W4 prototype: score spectator camera angles on logged NorthStar telemetry.

Owner: Arfin (ML Ranking)   |   Capstone: Automatic Spectator Cameras for VR Gameplay

What it does
------------
1. Reads a NorthStar telemetry CSV (the 14-column logger: Time, Heading, Steering, Event,
   Camera, BoatX/Y/Z, HeadX/Y/Z, HeadRotX/Y/Z).
2. Rebuilds the world pose of every candidate camera in rig_config.json at every log row
   (PLAYER, LEFT_DIRECTOR, RIGHT_DIRECTOR + the proposed TRAILING and WIDE angles).
3. Computes the W3 angle-quality features (visibility, framing, motion) for each camera.
4. Combines them into one score per camera per timestep (weighted sum, weights in config).
5. Picks a shot sequence with a Viterbi "director" (score - cut cost - line-crossing cost,
   with a minimum shot length) and compares it with the camera the current rule logged.

Usage
-----
    python angle_scorer.py --csv NorthStarTelemetry.csv --config rig_config.json --out ../results
    python angle_scorer.py ... --ratings ratings.csv      # also fit weights from human ratings
    python angle_scorer.py ... --probe camera_quality_X.csv  # use features measured in Unity
    python angle_scorer.py ... --cameras PLAYER,LEFT_DIRECTOR,RIGHT_DIRECTOR --sensitivity 300

ratings.csv format (from Sherzod's checklist sessions):
    t_start,t_end,camera,rating          # rating 1-5, one row per rated clip

Limitations (be honest in the team review)
------------------------------------------
* Camera rig offsets and subject keypoints are ESTIMATED (see rig_config.json) until the real
  Transform values are copied from the scene.
* Occlusion cannot be computed from the CSV (no scene geometry). It comes from the
  `known_occlusion` value in the config (measured from the recording with video_features.py)
  or, later, from CameraQualityProbe.cs. Cameras never recorded get `unknown_occlusion_prior`.
* The current log is 1 Hz, so rates (deg/s) are coarse. Sardor B's 10 Hz logging fixes this.
* Boat pitch/roll are not logged; HeadRotX/HeadRotZ are used as a proxy (head is parented to
  the boat and does not move in Play Mode without an HMD).
"""
import argparse
import json
import math
import os

import numpy as np
import pandas as pd

FEATURES = ["visibility", "occlusion_free", "action_salience", "size_fit", "composition", "lead_room",
            "horizon_level", "comfort_rotation", "subject_stability"]
ASPECT = 16 / 9


# ----------------------------------------------------------------------------- geometry
def wrap180(a):
    return (np.asarray(a, dtype=float) + 180.0) % 360.0 - 180.0


def rot_y(deg):
    h = math.radians(deg)
    c, s = math.cos(h), math.sin(h)
    # Unity (left-handed, y-up): local +z (forward) -> (sin h, 0, cos h)
    return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])


def rot_x(deg):
    p = math.radians(deg)
    c, s = math.cos(p), math.sin(p)
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]])


def rot_z(deg):
    r = math.radians(deg)
    c, s = math.cos(r), math.sin(r)
    return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]])


def unity_rot(yaw, pitch, roll):
    """Unity applies Z, then X, then Y."""
    return rot_y(yaw) @ rot_x(pitch) @ rot_z(roll)


def cam_basis(forward, up_ref):
    f = forward / np.linalg.norm(forward)
    r = np.cross(up_ref, f)
    r /= np.linalg.norm(r)
    u = np.cross(f, r)
    return f, r, u


def project(p, c, f, r, u, vfov_deg):
    """Return normalised screen coords (sx, sy in [-1, 1] when on screen) and depth."""
    d = p - c
    z = float(d @ f)
    if z <= 0.05:
        return None, None, z
    tv = math.tan(math.radians(vfov_deg) / 2)
    th = tv * ASPECT
    return float(d @ r) / (z * th), float(d @ u) / (z * tv), z


def exp_smooth_angle(series_deg, t, tau):
    out = np.empty(len(series_deg))
    out[0] = series_deg[0]
    for i in range(1, len(series_deg)):
        a = 1 - math.exp(-(t[i] - t[i - 1]) / tau)
        out[i] = out[i - 1] + a * wrap180(series_deg[i] - out[i - 1])
    return out


def lin_score(v, ok, bad):
    """1 at or below ok, 0 at or above bad, linear between."""
    return float(np.clip((bad - v) / (bad - ok), 0.0, 1.0))


# ----------------------------------------------------------------------------- features
def compute_features(df, cfg):
    t = df["Time"].to_numpy()
    yaw = df["Heading"].to_numpy()
    pitch = wrap180(df["HeadRotX"].to_numpy())  # proxy for boat pitch
    roll = wrap180(df["HeadRotZ"].to_numpy())   # proxy for boat roll
    boat = df[["BoatX", "BoatY", "BoatZ"]].to_numpy()
    head_local = df[["HeadX", "HeadY", "HeadZ"]].to_numpy()

    kps = cfg["subject_keypoints"]
    kp_names = [k for k in kps if not k.startswith("_")]
    kp_local = np.array([kps[k]["p"] for k in kp_names], dtype=float)
    kp_w = np.array([kps[k]["weight"] for k in kp_names], dtype=float)
    helm_idx = kp_names.index("helm")
    wheel_idx = kp_names.index("wheel")
    occ_prior = cfg.get("unknown_occlusion_prior", 0.8)
    sizes = cfg["shot_size_targets"]
    comf = cfg["comfort"]

    rows = []
    for name, cam in cfg["cameras"].items():
        if name.startswith("_"):
            continue
        mode = cam["mode"]
        if mode == "yaw_smoothed":
            yaw_cam = exp_smooth_angle(yaw, t, cam.get("smooth_tau_s", 1.5))
        else:
            yaw_cam = yaw

        prev = None
        for i in range(len(df)):
            R_boat = unity_rot(yaw[i], pitch[i], roll[i])
            R_cam = R_boat if mode == "rigid" else rot_y(yaw_cam[i])
            off = head_local[i] if cam["offset"] == "HEAD" else np.array(cam["offset"], float)
            c = boat[i] + R_cam @ off
            look = boat[i] + R_cam @ np.array(cam["look_at"], float)
            up_ref = R_cam @ np.array([0, 1, 0.0])
            f, r, u = cam_basis(look - c, up_ref)

            # subject keypoints are rigid with the boat
            kp_world = boat[i] + (R_boat @ kp_local.T).T
            proj = [project(p, c, f, r, u, cam["fov"]) for p in kp_world]
            margin = 0.95
            inside = np.array([(sx is not None and abs(sx) <= margin and abs(sy) <= margin)
                               for sx, sy, _ in proj])

            # ---------- VISIBILITY
            visibility = float((kp_w * inside).sum() / kp_w.sum())
            occ = cam.get("known_occlusion")
            occlusion_measured = occ is not None
            occlusion_free = (1.0 - float(occ)) if occlusion_measured else float(occ_prior)

            # action salience: can the spectator see the player's action (hands on the wheel)
            # and is it big enough on screen? 1.8 m reference height at the wheel.
            wz = proj[wheel_idx][2]
            if inside[wheel_idx] and wz > 0:
                h_frac = 1.8 / (wz * 2 * math.tan(math.radians(cam["fov"]) / 2))
                action_salience = float(np.clip(h_frac / 0.25, 0, 1))
            else:
                action_salience = 0.0

            # ---------- FRAMING
            front = [(sx, sy) for sx, sy, _ in proj if sx is not None]
            if front:
                ys = np.clip([p[1] for p in front], -1, 1)
                size_frac = (ys.max() - ys.min()) / 2.0
            else:
                size_frac = 0.0
            tgt = sizes[cam["shot"]]
            size_fit = float(math.exp(-0.5 * ((size_frac - tgt["target"]) / tgt["tol"]) ** 2))

            hx, hy, _ = proj[helm_idx]
            helm_vis = bool(inside[helm_idx])
            if helm_vis:
                d_thirds = min(math.hypot(hx - ax, hy - ay) for ax in (-1 / 3, 1 / 3) for ay in (-1 / 3, 1 / 3))
                d_center = math.hypot(hx, hy)
                composition = float(math.exp(-0.5 * (min(d_thirds, d_center) / 0.35) ** 2))
            else:
                composition = 0.0

            # lead room: leave screen space in the boat's direction of travel
            fwd_w = R_boat @ np.array([0, 0, 1.0])
            p0 = project(kp_world[helm_idx], c, f, r, u, cam["fov"])
            p1 = project(kp_world[helm_idx] + 2.0 * fwd_w, c, f, r, u, cam["fov"])
            if helm_vis and p0[0] is not None and p1[0] is not None:
                v = np.array([p1[0] - p0[0], p1[1] - p0[1]])
                if np.linalg.norm(v) < 0.02:          # travelling along the view axis
                    lead_room = 0.8
                else:
                    vhat = v / np.linalg.norm(v)
                    lead_room = float(np.clip(0.5 - np.array([hx, hy]) @ vhat, 0, 1))
            else:
                lead_room = 0.0

            cam_roll = math.degrees(math.atan2(float(r[1]), float(u[1])))  # 0 when horizon level
            horizon_level = float(np.clip(1 - abs(cam_roll) / 10.0, 0, 1))

            # ---------- MOTION (needs the previous sample)
            if prev is None:
                yaw_rate = rp_rate = 0.0
                subj_speed = 0.0
            else:
                dt = t[i] - prev["t"]
                ang = math.degrees(math.acos(float(np.clip(f @ prev["f"], -1, 1))))
                yaw_rate = ang / dt
                rp_rate = abs(wrap180(cam_roll - prev["roll"])) / dt
                if helm_vis and prev["helm"] is not None:
                    subj_speed = math.hypot(hx - prev["helm"][0], hy - prev["helm"][1]) / dt
                else:
                    subj_speed = 0.0 if helm_vis else 1.0
            comfort_rotation = min(lin_score(yaw_rate, comf["yaw_rate_ok"], comf["yaw_rate_bad"]),
                                   lin_score(rp_rate, comf["roll_pitch_rate_ok"], comf["roll_pitch_rate_bad"]))
            subject_stability = float(math.exp(-subj_speed / 0.3)) if helm_vis else 0.0

            # line-of-action side (180-degree rule): +1 starboard, -1 port, 0 = on the line
            right_w = R_boat @ np.array([1.0, 0, 0])
            rel = c - boat[i]
            rel[1] = 0
            side_cos = float(rel @ right_w / (np.linalg.norm(rel) + 1e-9))
            side = 0 if abs(side_cos) < math.sin(math.radians(15)) else int(np.sign(side_cos))

            rows.append(dict(
                Time=t[i], camera=name, logged_camera=df["Camera"].iloc[i], event=df["Event"].iloc[i],
                visibility=visibility, occlusion_free=occlusion_free, occlusion_measured=occlusion_measured,
                action_salience=action_salience, size_fit=size_fit,
                composition=composition, lead_room=lead_room, horizon_level=horizon_level,
                comfort_rotation=comfort_rotation, subject_stability=subject_stability,
                # raw measurements, useful for debugging and for Sherzod's checklist
                raw_size_frac=size_frac, raw_helm_sx=hx if helm_vis else np.nan,
                raw_helm_sy=hy if helm_vis else np.nan, raw_cam_rot_dps=yaw_rate,
                raw_cam_roll_deg=cam_roll, raw_roll_rate_dps=rp_rate, raw_subject_speed=subj_speed,
                side=side, cam_x=c[0], cam_y=c[1], cam_z=c[2]))
            prev = dict(t=t[i], f=f, roll=cam_roll, helm=(hx, hy) if helm_vis else None)
    return pd.DataFrame(rows)


def features_from_probe(probe, telem, cfg):
    """Build the same feature table from CameraQualityProbe.cs output (measured in Unity,
    including real occlusion). Event labels are joined from the telemetry CSV by nearest Time."""
    comf = cfg["comfort"]
    sizes = cfg["shot_size_targets"]
    cams_cfg = cfg["cameras"]
    probe = probe.sort_values("Time")
    ev = telem[["Time", "Event", "Camera"]].sort_values("Time").rename(columns={"Camera": "logged_camera"})
    p = pd.merge_asof(probe, ev, on="Time", direction="nearest")
    rows = []
    for _, r in p.iterrows():
        shot = cams_cfg.get(r.Camera, {}).get("shot", "medium")
        tgt = sizes[shot]
        helm_vis = bool(r.HelmVisible)
        occ_free = float(r.OcclusionFree)
        if "DarkFrac" in r and pd.notna(r.DarkFrac) and r.DarkFrac >= 0:
            occ_free = min(occ_free, 1 - float(r.DarkFrac))
        if helm_vis:
            hx, hy = float(r.HelmVX), float(r.HelmVY)
            d = min(min(math.hypot(hx - ax, hy - ay) for ax in (-1 / 3, 1 / 3) for ay in (-1 / 3, 1 / 3)),
                    math.hypot(hx, hy))
            composition = math.exp(-0.5 * (d / 0.35) ** 2)
            # lead room: boat forward direction expressed in camera space (perspective ignored)
            Rc = unity_rot(r.CamRotY, r.CamRotX, r.CamRotZ)
            Rb = unity_rot(r.BoatHeading, r.BoatPitch, r.BoatRoll)
            fwd = Rb @ np.array([0, 0, 1.0])
            v = np.array([fwd @ (Rc @ np.array([1.0, 0, 0])), fwd @ (Rc @ np.array([0, 1.0, 0]))])
            lead_room = 0.8 if np.linalg.norm(v) < 0.2 else float(np.clip(0.5 - np.array([hx, hy]) @ (v / np.linalg.norm(v)), 0, 1))
        else:
            composition, lead_room = 0.0, 0.0
        rows.append(dict(
            Time=r.Time, camera=r.Camera, logged_camera=r.logged_camera, event=r.Event,
            visibility=float(r.Visibility), occlusion_free=occ_free, occlusion_measured=True,
            action_salience=float(np.clip(r.ActionHeightFrac / 0.25, 0, 1)),
            size_fit=math.exp(-0.5 * ((r.SubjectHeightFrac - tgt["target"]) / tgt["tol"]) ** 2),
            composition=composition, lead_room=lead_room,
            horizon_level=float(np.clip(1 - abs(r.CamRoll) / 10.0, 0, 1)),
            comfort_rotation=min(lin_score(r.CamAngSpeed, comf["yaw_rate_ok"], comf["yaw_rate_bad"]),
                                 lin_score(r.RollRate, comf["roll_pitch_rate_ok"], comf["roll_pitch_rate_bad"])),
            subject_stability=math.exp(-r.SubjectScreenSpeed / 0.3) if helm_vis else 0.0,
            side=int(r.LineSide)))
    return pd.DataFrame(rows)


def event_context(event):
    return "TURN" if str(event).startswith("TURN") else "STRAIGHT"


def add_scores(feat, weights, context_weights=None):
    """Weighted sum of features. context_weights[ctx][feature] overrides the base weight while
    that context is active (e.g. action_salience matters more during turns)."""
    feat = feat.copy()
    scores = np.empty(len(feat))
    ctx = feat["event"].map(event_context)
    for c in ctx.unique():
        w = {k: float(weights.get(k, 0.0)) for k in FEATURES}
        if context_weights and c in context_weights:
            w.update({k: float(v) for k, v in context_weights[c].items() if k in FEATURES})
        w = pd.Series(w)
        m = (ctx == c).to_numpy()
        F = feat.loc[m, FEATURES]
        num = (F.fillna(0) * w).sum(axis=1)
        den = (F.notna() * w).sum(axis=1)            # renormalise when a feature is unknown
        scores[m] = (num / den).to_numpy()
    feat["score"] = scores
    return feat


# ----------------------------------------------------------------------------- shot selection
def viterbi_director(feat, cfg):
    ed = cfg["editing"]
    cams = list(feat["camera"].unique())
    times = np.sort(feat["Time"].unique())
    S = feat.pivot(index="Time", columns="camera", values="score").loc[times, cams].to_numpy()
    side = feat.pivot(index="Time", columns="camera", values="side").loc[times, cams].to_numpy()
    dt = float(np.median(np.diff(times)))
    k_min = max(1, int(math.ceil(ed["min_shot_s"] / dt)))      # steps before a cut is allowed
    k_max = max(k_min + 1, int(math.ceil(ed.get("max_shot_s", 1e6) / dt))) if "max_shot_s" in ed else None
    stale = ed.get("stale_cost_per_s", 0.0) * dt
    K = (k_max + 1) if k_max else k_min                         # duration states (k = steps held - 1, capped)
    T, C = S.shape
    NEG = -1e9
    V = np.full((T, C, K), NEG)
    back = np.zeros((T, C, K, 2), dtype=int)
    V[0, :, 0] = S[0]
    for i in range(1, T):
        for c in range(C):
            # stay on the same camera (shots held past max_shot_s pay a growing "stale" cost)
            for k in range(K):
                if V[i - 1, c, k] <= NEG / 2:
                    continue
                kk = min(k + 1, K - 1)
                pen = stale * (kk - k_max + 1) if (k_max and kk >= k_max) else 0.0
                val = V[i - 1, c, k] + S[i, c] - pen
                if val > V[i, c, kk]:
                    V[i, c, kk] = val
                    back[i, c, kk] = (c, k)
            # cut from another camera (only once it has been held for k_min steps)
            for p in range(C):
                if p == c:
                    continue
                cost = ed["cut_cost"]
                if side[i, p] * side[i, c] == -1:
                    cost += ed["line_cross_cost"]
                for k in range(k_min - 1, K):
                    val = V[i - 1, p, k] + S[i, c] - cost
                    if val > V[i, c, 0]:
                        V[i, c, 0] = val
                        back[i, c, 0] = (p, k)
    c, k = np.unravel_index(np.argmax(V[-1]), V[-1].shape)
    path = [cams[c]]
    for i in range(T - 1, 0, -1):
        c, k = back[i, c, k]
        path.append(cams[c])
    return times, path[::-1]


def count_cuts(seq):
    return int(sum(a != b for a, b in zip(seq[:-1], seq[1:])))


def count_line_crossings(seq, feat):
    side = feat.set_index(["Time", "camera"])["side"]
    times = np.sort(feat["Time"].unique())
    n = 0
    for i in range(1, len(seq)):
        if seq[i] != seq[i - 1]:
            if side.get((times[i], seq[i]), 0) * side.get((times[i], seq[i - 1]), 0) == -1:
                n += 1
    return n


# ----------------------------------------------------------------------------- learning weights
def fit_weights(feat, ratings_csv):
    """Fit non-negative feature weights from 1-5 human ratings (least squares, then clip + normalise).
    Each rating row covers [t_start, t_end] for one camera; features are averaged over the window."""
    rt = pd.read_csv(ratings_csv)
    X, y = [], []
    for _, r in rt.iterrows():
        m = (feat.camera == r.camera) & (feat.Time >= r.t_start) & (feat.Time <= r.t_end)
        if m.sum() == 0:
            continue
        X.append(feat.loc[m, FEATURES].fillna(feat[FEATURES].mean()).mean().to_numpy())
        y.append((r.rating - 1) / 4.0)
    X, y = np.array(X), np.array(y)
    if len(y) < len(FEATURES) + 2:
        print(f"[fit_weights] only {len(y)} rated clips; need > {len(FEATURES) + 1}. Keeping config weights.")
        return None
    A = np.c_[X, np.ones(len(X))]
    lam = 0.1
    coef = np.linalg.solve(A.T @ A + lam * np.eye(A.shape[1]), A.T @ y)[:-1]
    coef = np.clip(coef, 0, None)
    if coef.sum() == 0:
        return None
    return {k: float(v) for k, v in zip(FEATURES, (coef / coef.sum()).round(4))}


def sensitivity(feat, weights, ctx_w, n, seed=0):
    """Re-score with n random weight sets (each base weight scaled by U(0.5, 1.5)) and report how
    often each camera has the best mean score in each context. Tells us whether the ranking is a
    property of the angles or an artefact of the hand-picked weights."""
    rng = np.random.default_rng(seed)
    ctx = feat["event"].map(event_context)
    wins = {}
    for _ in range(n):
        w = {k: weights.get(k, 0) * rng.uniform(0.5, 1.5) for k in FEATURES}
        cw = {c: {k: v * rng.uniform(0.5, 1.5) for k, v in d.items()} for c, d in (ctx_w or {}).items()}
        sc = add_scores(feat, w, cw)
        for c in ctx.unique():
            best = sc[ctx == c].groupby("camera")["score"].mean().idxmax()
            wins.setdefault(c, {}).setdefault(best, 0)
            wins[c][best] += 1
    return {c: {k: round(v / n, 3) for k, v in sorted(d.items(), key=lambda x: -x[1])} for c, d in wins.items()}


# ----------------------------------------------------------------------------- main
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--csv", required=True)
    ap.add_argument("--config", default=os.path.join(os.path.dirname(__file__), "rig_config.json"))
    ap.add_argument("--out", default="results")
    ap.add_argument("--ratings", default=None)
    ap.add_argument("--probe", default=None, help="CameraQualityProbe.cs CSV; replaces the geometric reconstruction")
    ap.add_argument("--no-plots", action="store_true")
    ap.add_argument("--cameras", default=None, help="comma list to restrict the candidate set, e.g. PLAYER,LEFT_DIRECTOR,RIGHT_DIRECTOR")
    ap.add_argument("--sensitivity", type=int, default=0, help="N random weight perturbations for a robustness check")
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)

    cfg = json.load(open(a.config))
    if a.cameras:
        keep = set(a.cameras.split(","))
        cfg["cameras"] = {k: v for k, v in cfg["cameras"].items() if k in keep or k.startswith("_")}
    df = pd.read_csv(a.csv)
    feat = features_from_probe(pd.read_csv(a.probe), df, cfg) if a.probe else compute_features(df, cfg)
    weights = {k: v for k, v in cfg["weights"].items() if not k.startswith("_")}

    if a.ratings:
        fw = fit_weights(feat, a.ratings)
        if fw:
            print("[fit_weights] learned weights:", fw)
            weights = fw
            json.dump(fw, open(os.path.join(a.out, "learned_weights.json"), "w"), indent=2)

    ctx_w = {k: v for k, v in cfg.get("context_weights", {}).items() if not k.startswith("_")}
    feat = add_scores(feat, weights, ctx_w)
    feat.to_csv(os.path.join(a.out, "angle_features_long.csv"), index=False)

    wide = feat.pivot(index="Time", columns="camera", values="score")
    times, director = viterbi_director(feat, cfg)
    ev_at = pd.merge_asof(pd.DataFrame({"Time": times}), df[["Time", "Event", "Camera"]].sort_values("Time"),
                          on="Time", direction="nearest")
    logged = ev_at["Camera"].tolist()
    greedy = wide.loc[times].idxmax(axis=1).tolist()

    sel = pd.DataFrame({"Time": times, "event": ev_at["Event"].values,
                        "logged_camera": logged, "greedy_best": greedy, "director_choice": director})
    sel["logged_score"] = [wide.loc[t, c] if c in wide.columns else np.nan for t, c in zip(times, logged)]
    sel["director_score"] = [wide.loc[t, c] for t, c in zip(times, director)]
    for c in wide.columns:
        sel[f"score_{c}"] = wide.loc[times, c].values
    sel.to_csv(os.path.join(a.out, "shot_selection.csv"), index=False)

    per_cam = feat.groupby("camera")[FEATURES + ["score"]].mean().round(3)
    per_cam.to_csv(os.path.join(a.out, "per_camera_feature_means.csv"))
    per_event = feat.pivot_table(index="camera", columns="event", values="score", aggfunc="mean").round(3)

    summary = dict(
        rows=len(df), duration_s=round(float(times[-1] - times[0]), 2),
        log_rate_hz=round(float(1 / np.median(np.diff(times))), 2),
        weights=weights, context_weights=ctx_w,
        mean_score=dict(logged_rule=round(float(sel.logged_score.mean()), 3),
                        director=round(float(sel.director_score.mean()), 3),
                        greedy_upper_bound=round(float(wide.max(axis=1).mean()), 3)),
        cuts=dict(logged_rule=count_cuts(logged), director=count_cuts(director), greedy=count_cuts(greedy)),
        line_crossings=dict(logged_rule=count_line_crossings(logged, feat),
                            director=count_line_crossings(director, feat),
                            greedy=count_line_crossings(greedy, feat)),
        agreement_director_vs_logged=round(float(np.mean(np.array(director) == np.array(logged))), 3),
        director_share={k: round(v, 3) for k, v in pd.Series(director).value_counts(normalize=True).items()},
        per_camera_mean_score=per_cam["score"].to_dict(),
        per_camera_score_by_event=json.loads(per_event.to_json()),
    )
    if a.sensitivity:
        summary["sensitivity"] = sensitivity(feat, weights, ctx_w, a.sensitivity)
    json.dump(summary, open(os.path.join(a.out, "summary.json"), "w"), indent=2)
    print(json.dumps(summary, indent=2))

    if not a.no_plots:
        make_plots(feat, sel, per_cam, a.out)


def make_plots(feat, sel, per_cam, out):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt

    colors = {"PLAYER": "#c0392b", "LEFT_DIRECTOR": "#2e86c1", "RIGHT_DIRECTOR": "#17a589",
              "TRAILING": "#8e44ad", "WIDE": "#d68910"}
    fig, ax = plt.subplots(figsize=(11, 4.2))
    for cam, g in feat.groupby("camera"):
        ax.plot(g.Time, g.score, label=cam, color=colors.get(cam), lw=2)
    ev_col = {"TURN_LEFT": "#d6eaf8", "TURN_RIGHT": "#d1f2eb", "STRAIGHT": "#f2f3f4"}
    prev_t = sel.Time.iloc[0]
    for i in range(1, len(sel) + 1):
        if i == len(sel) or sel.event.iloc[i] != sel.event.iloc[i - 1]:
            t_end = sel.Time.iloc[i - 1] + 0.5
            ax.axvspan(prev_t - 0.5, t_end, color=ev_col[sel.event.iloc[i - 1]], zorder=0)
            ax.text((prev_t + t_end) / 2, 1.02, sel.event.iloc[i - 1], ha="center", fontsize=8, color="#555")
            if i < len(sel):
                prev_t = sel.Time.iloc[i]
    ax.set_ylim(0, 1.08)
    ax.set_xlabel("time (s)")
    ax.set_ylabel("angle score (0-1)")
    ax.legend(ncol=5, fontsize=8, loc="lower center")
    ax.set_title("Angle score per candidate camera (background = logged event)")
    fig.tight_layout()
    fig.savefig(os.path.join(out, "scores_over_time.png"), dpi=150)
    plt.close(fig)

    cams = list(colors)
    fig, ax = plt.subplots(figsize=(11, 2.4))
    for row, (label, col) in enumerate([("current rule (logged)", "logged_camera"),
                                        ("scorer + Viterbi director", "director_choice")]):
        tt = sel.Time.to_numpy()
        edges = np.r_[tt[0] - 0.5, (tt[1:] + tt[:-1]) / 2, tt[-1] + 0.5]
        for j, c in enumerate(sel[col]):
            ax.barh(row, edges[j + 1] - edges[j], left=edges[j], color=colors.get(c), edgecolor="none")
    ax.set_yticks([0, 1])
    ax.set_yticklabels(["current rule (logged)", "scorer + director"])
    ax.invert_yaxis()
    ax.set_xlabel("time (s)")
    handles = [plt.Rectangle((0, 0), 1, 1, color=colors[c]) for c in cams]
    ax.legend(handles, cams, ncol=5, fontsize=8, loc="upper center", bbox_to_anchor=(0.5, 1.45))
    fig.tight_layout()
    fig.savefig(os.path.join(out, "shot_sequence.png"), dpi=150)
    plt.close(fig)

    fig, ax = plt.subplots(figsize=(11, 4))
    pc = per_cam.loc[[c for c in cams if c in per_cam.index], FEATURES]
    x = np.arange(len(FEATURES))
    wbar = 0.16
    for j, cam in enumerate(pc.index):
        ax.bar(x + (j - 2) * wbar, pc.loc[cam].fillna(0), wbar, label=cam, color=colors.get(cam))
    ax.set_xticks(x)
    ax.set_xticklabels(FEATURES, rotation=20, fontsize=8)
    ax.set_ylim(0, 1.05)
    ax.set_ylabel("mean feature value")
    ax.legend(ncol=5, fontsize=8)
    ax.set_title("Mean feature value per camera (TRAILING/WIDE occlusion = prior, not measured)")
    fig.tight_layout()
    fig.savefig(os.path.join(out, "feature_breakdown.png"), dpi=150)
    plt.close(fig)


if __name__ == "__main__":
    main()

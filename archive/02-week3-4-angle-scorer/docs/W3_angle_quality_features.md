# W3 — Angle-quality features v0 (visibility, framing, motion)

**Owner:** Arfin (ML Ranking) · **Project:** Automatic Spectator Cameras for VR Gameplay · **Status:** v0 for team review
**Inputs used:** `NorthStarTelemetry.csv` (50 rows, 1 Hz, 49 s), screen recording `2026-10-02_12-30-22.mp4` (64 s, FreeSailing Play Mode)

Every candidate camera gets nine features per timestep, each scaled to 0–1 (1 = good). The score is a weighted sum; a director then picks a shot sequence. The same features feed Sherzod's checklist (human side) and the W4 scorer (machine side), so the two can be compared and the weights learned.

---

## 0. What the current telemetry can and cannot tell us

| # | Finding (from the CSV / recording) | Consequence for features | Owner |
|---|---|---|---|
| T1 | Log rate is **1.0 Hz** (median Δt = 1.00 s). | Rotation and screen-speed rates are coarse; a 1 s snap cannot be seen. | Sardor B (target 10 Hz) |
| T2 | `HeadX/Y/Z` are **constant** (−0.063, 4.506, −4.084) for the whole run while the boat travels ~150 m. | Head position is boat-local and no HMD moved it (XR Simulator). Fine for PLAYER pose, useless as player behaviour. | Sardor B |
| T3 | `HeadRotY ≈ −2 × Heading` in **every** row (ratio −1.90 … −2.02). | Looks like a frame-of-reference bug in the logger (yaw counted twice / wrong sign). Scorer uses `Heading` for yaw and ignores `HeadRotY`. | Sardor B |
| T4 | `Camera` is a pure function of `Steering`: −1 → LEFT_DIRECTOR, 0 → PLAYER, +1 → RIGHT_DIRECTOR (50/50 rows). In the recording, steering −0.5 … +0.34 is still `STRAIGHT`. | The logged camera label carries no extra information — it cannot be a training label. We need human ratings. | Sherzod |
| T5 | **No camera pose** (position, rotation, FOV) and no boat pitch/roll columns. | Visibility and framing must be reconstructed from an estimated rig (`rig_config.json`). `HeadRotX/Z` are used as a pitch/roll proxy. | Sardor B, Jahongir |
| T6 | Recording 22.0–31.4 s: **PLAYER view is ~68 % black** (dark-pixel fraction 0.677 vs 0.010–0.014 for the directors). | First-person is not a usable spectator view in Play Mode without an HMD. Visibility must include an occlusion/blackout term. | Jahongir |
| T7 | Director cameras are children of `Boat` in the hierarchy and the horizon sways in their footage. | They inherit boat roll (up to ~16° in the log) → `horizon_level` and `comfort_rotation` matter. | Jahongir |
| T8 | Every LEFT↔RIGHT switch of the current rule puts the camera on the other side of the boat. | 2 of the 3 logged cuts cross the line of action (180° rule) → screen direction flips. | Tuguldur (rig) |
| T9 | Console shows a repeating `NullReferenceException` during Play Mode. | Not a camera issue, but it floods the log and can hide telemetry warnings. | Jahongir (already on W3 plan) |

---

## 1. Feature definitions

Notation: screen coordinates `(sx, sy)` are normalised to [−1, 1] (centre = 0). *Subject* = the boat plus the player at the helm, represented by weighted keypoints (helm ×3, wheel, bow, stern, mast top, port rail, starboard rail). *Action point* = the steering wheel.

### Visibility — *can the spectator see what matters?*

| Feature | Definition | Formula / scaling | Source now | Source after probe |
|---|---|---|---|---|
| `visibility` | Weighted share of subject keypoints inside the frame (5 % margin). | Σ wᵢ·inside(i) / Σ wᵢ | Projected from estimated rig | `Visibility` column |
| `occlusion_free` | Share of in-frame keypoints with a clear line of sight; also catches black/blocked frames. | 1 − occlusion; with probe: min(raycast clear share, 1 − dark fraction) | Measured from recording for PLAYER/LEFT/RIGHT; prior 0.8 for new angles | `OcclusionFree`, `DarkFrac` |
| `action_salience` | Is the player's action (hands on the wheel) visible and big enough? | clip((1.8 m projected height ÷ frame height) / 0.25, 0, 1); 0 if wheel not visible | Projected | `ActionHeightFrac` |

### Framing — *is it composed well?* (Lino & Christie toric-space view of composition)

| Feature | Definition | Formula / scaling |
|---|---|---|
| `size_fit` | Subject's projected height vs the target for the shot type (close 0.85, medium 0.60, wide 0.30 of frame height). | exp(−½((h − target)/tol)²) |
| `composition` | Helm placed on a rule-of-thirds point or centre. | exp(−½(d/0.35)²), d = distance to nearest of the 4 thirds points or centre |
| `lead_room` | Space left on screen in the boat's direction of travel. | clip(0.5 − p·v̂, 0, 1); 0.8 when travel is along the view axis |
| `horizon_level` | Camera roll relative to the world horizon. | clip(1 − |roll| / 10°, 0, 1) |

### Motion — *is it comfortable and stable to watch?*

| Feature | Definition | Formula / scaling |
|---|---|---|
| `comfort_rotation` | Worst of camera rotation speed and roll/pitch speed. | min(lin(ω, 10, 40 °/s), lin(roll rate, 3, 15 °/s)) — lin = 1 below *ok*, 0 above *bad* |
| `subject_stability` | How fast the helm moves on screen (a good tracking shot keeps it still). | exp(−v / 0.3) with v in screen-units/s; 0 if helm not visible |

Comfort thresholds are **starting values**, not literature values — Sherzod's viewer mini-test (W4) should move them.

### Context (He et al. idioms: show the action when something happens)

Base weights apply while sailing straight. During `TURN_LEFT` / `TURN_RIGHT`, `action_salience` goes from 0.05 to 0.30 and `size_fit` from 0.10 to 0.05, so closer shots that show the player steering are preferred. All weights live in `rig_config.json`.

| Base weight | vis | occl | action | size | comp | lead | horizon | comfort | stability |
|---|---|---|---|---|---|---|---|---|---|
| v0 | 0.25 | 0.15 | 0.05 | 0.10 | 0.10 | 0.05 | 0.05 | 0.15 | 0.10 |

### Editing (sequence-level, used by the director)

| Term | Value | Why |
|---|---|---|
| `cut_cost` | 0.15 per cut | Avoid cutting for small score gains |
| `line_cross_cost` | +0.20 if the cut jumps from port to starboard side | 180° rule — screen direction must not flip |
| `min_shot_s` | 3 s | No flash cuts (VR spectators need time to re-orient) |
| `max_shot_s` / `stale_cost_per_s` | 12 s / 0.03 | Avoid one shot forever |

---

## 2. Mapping to Sherzod's checklist

| Checklist item | Features that should predict it |
|---|---|
| Visibility ("I can see the player and the boat") | `visibility`, `occlusion_free`, `action_salience` |
| Clarity ("I understand what is happening") | `size_fit`, `composition`, `lead_room`, `action_salience` in turns |
| Comfort ("no discomfort / dizziness") | `comfort_rotation`, `horizon_level`, `subject_stability` |

**Rating format needed** (one row per rated clip, so `fit_weights()` can learn the weights):
`t_start,t_end,camera,rating` with rating 1–5 and times matching the telemetry `Time` column. About 10 or more rated clips per camera are needed before the learned weights mean anything.

---

## 3. FirstHand mapping (for Sardor A)

Same nine features, different keypoints: subject = both hands + the grabbed/poked object (weight 3) + head; action point = the hand–object contact. Expect `occlusion_free` (the hand blocking the object in over-the-shoulder shots) and `size_fit` with *close* targets to dominate. Line-of-action = the line between the player's head and the interacted object.

---

## 4. Requests to teammates

- **Sardor B (telemetry):** log at 10 Hz; add `CamPosX/Y/Z, CamRotX/Y/Z, FOV, BoatPitch, BoatRoll` per active camera; check the `HeadRotY = −2 × Heading` issue; or add `CameraQualityProbe.cs`, which logs all of this for every candidate camera.
- **Jahongir (NorthStar):** copy the real Transform values of `LeftDirectorCamera` / `RightDirectorCamera` into `rig_config.json`; build the proposed `TRAILING` and `WIDE` angles (yaw-only follow, smoothed) and record them so their occlusion is measured instead of assumed.
- **Sherzod (UX):** use the rating format above; rate the same time windows for every camera.
- **Islom (dataset):** name clips `{game}_{camera}_{t_start}-{t_end}.mp4` so ratings, video features and telemetry join on time.

## References
- L. He, M. F. Cohen, D. H. Salesin. *The Virtual Cinematographer: A Paradigm for Automatic Real-Time Camera Control and Directing.* SIGGRAPH 1996.
- C. Lino, M. Christie. *Intuitive and Efficient Camera Control with the Toric Space.* ACM TOG (SIGGRAPH) 2015.

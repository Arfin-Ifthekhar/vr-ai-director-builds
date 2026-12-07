import json, numpy as np, matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
plt.rcParams.update({"font.size": 10, "font.family": "DejaVu Sans", "axes.spines.top": False, "axes.spines.right": False})
R = json.load(open("/tmp/claude-0/a3/eval/results.json")); Dt = json.load(open("/tmp/claude-0/a3/eval/detail.json"))
CAM = ["Wide", "Follow", "Orbit", "CloseUp"]; COL = ["#5cb8ff", "#35e08a", "#ffc247", "#ff6f91"]
# 1. bars: per-tick agreement and balanced accuracy, mean over the 4 held-out sessions
ms = ["random", "majority", "rule", "learned", "learned+", "hybrid"]
labels = ["Random", "Always most\ncommon camera", "Rule-based", "Learned\n(19 features)", "Learned+\n(+ telemetry)", "Hybrid\n(rule+learned+)"]
fig, ax = plt.subplots(figsize=(8.6, 3.6)); x = np.arange(len(ms)); w = .38
a = [R["pooled"][m]["tick_acc"] for m in ms]; b = [R["pooled"][m]["tick_bal"] for m in ms]
ax.bar(x - w/2, a, w, color="#2b6f8f", label="Agreement with the human camera choice"); ax.bar(x + w/2, b, w, color="#e0a030", label="Balanced (each camera counts equally)")
for i, (u, v) in enumerate(zip(a, b)): ax.text(i - w/2, u + .01, f"{u:.2f}", ha="center", fontsize=8); ax.text(i + w/2, v + .01, f"{v:.2f}", ha="center", fontsize=8)
ax.set_xticks(x); ax.set_xticklabels(labels, fontsize=8.5); ax.set_ylim(0, .75); ax.set_ylabel("score (all held-out ticks, leave-one-session-out)"); ax.legend(frameon=False, fontsize=8.5, loc="upper right")
plt.tight_layout(); plt.savefig("/tmp/claude-0/a3/fig/eval_bars.png", dpi=170); plt.close()
# 2. timeline for the longest session
d = max(Dt, key=lambda q: len(q["_t"])); t = np.array(d["_t"]); t = t - t[0]
rows = [("Human", d["_human"])] + [(n, d["_shown_seed0"][m]) for n, m in [("Rule-based", "rule"), ("Learned+", "learned+"), ("Hybrid", "hybrid")]]
fig, ax = plt.subplots(figsize=(8.6, 2.9))
for r, (name, seq) in enumerate(rows):
    seq = np.array(seq); y = len(rows) - 1 - r
    for c in range(4):
        m = seq == c
        if m.any(): ax.scatter(t[m], np.full(m.sum(), y), marker="|", s=260, color=COL[c], label=CAM[c] if r == 0 else None)
ev = [e - d["_t"][0] for e in d["_events"] if d["_t"][0] <= e <= d["_t"][-1]]
ax.scatter(ev, np.full(len(ev), len(rows) - .35), marker="v", color="#ff3b47", s=26, label="Overtake event")
ax.set_yticks(range(len(rows))); ax.set_yticklabels([r[0] for r in rows][::-1]); ax.set_xlabel("seconds into the session"); ax.set_ylim(-.6, len(rows) + .1)
ax.legend(ncol=5, frameon=False, fontsize=8, loc="upper center", bbox_to_anchor=(.5, 1.28))
plt.tight_layout(); plt.savefig("/tmp/claude-0/a3/fig/eval_timeline.png", dpi=170); plt.close()
# 3. cuts per minute
fig, ax = plt.subplots(figsize=(6.4, 2.8))
names = ["Human", "Rule-based", "Learned", "Learned+", "Hybrid"]; keys = ["human", "rule", "learned", "learned+", "hybrid"]
v = [R["pooled"][k]["cuts_per_min"] for k in keys]
ax.barh(names[::-1], v[::-1], color=["#2b6f8f" if n != "Human" else "#555" for n in names][::-1])
for i, val in enumerate(v[::-1]): ax.text(val + .1, i, f"{val:.1f}", va="center", fontsize=8.5)
ax.set_xlabel("camera cuts per minute (after the anti-flicker switcher)"); plt.tight_layout(); plt.savefig("/tmp/claude-0/a3/fig/eval_cuts.png", dpi=170); plt.close()
print("ok", d["session"], len(ev))
# 4. architecture diagram
from matplotlib.patches import FancyBboxPatch, FancyArrowPatch
fig, ax = plt.subplots(figsize=(9.4, 5.0)); ax.set_xlim(0, 100); ax.set_ylim(0, 60); ax.axis("off")
def box(x, y, w, h, t, fc="#fff", ec="#333", fs=8.3, bold=False, ls="-"):
    ax.add_patch(FancyBboxPatch((x, y), w, h, boxstyle="round,pad=0.3,rounding_size=1.0", fc=fc, ec=ec, lw=1.1, linestyle=ls))
    ax.text(x + w/2, y + h/2, t, ha="center", va="center", fontsize=fs, fontweight="bold" if bold else "normal", linespacing=1.3)
def poly(pts, c="#333", ls="-", label=None, lx=0, ly=0, ha="center"):
    for a, b in zip(pts[:-2], pts[1:-1]): ax.plot([a[0], b[0]], [a[1], b[1]], color=c, lw=1.2, ls=ls)
    ax.add_patch(FancyArrowPatch(pts[-2], pts[-1], arrowstyle="-|>", mutation_scale=11, color=c, lw=1.2, linestyle=ls))
    if label: ax.text(lx, ly, label, fontsize=7.5, color=c, ha=ha, va="center")
ax.add_patch(FancyBboxPatch((1, 1), 84.5, 41, boxstyle="round,pad=0.3,rounding_size=1.5", fc="#eef5f9", ec="#2b6f8f", lw=1.4))
ax.text(3, 2.4, "GAME ON THE HEADSET  (Unity, C#, works with no network)", fontsize=8.5, fontweight="bold", color="#2b6f8f")
box(3, 24, 12, 10, "Game +\nadapter\n(Karting)"); box(18, 24, 13, 10, "Exhaustive\nTelemetry\n319 values, 10 Hz")
box(34, 24, 12, 10, "FAST LOOP\n10 Hz\nrules + MLP\n+ event table", fc="#d9f2e4", bold=True); box(49, 24, 11, 10, "Switch\nController\nanti-flicker")
box(49, 8, 11, 10, "4 cameras\nWide Follow\nOrbit CloseUp")
poly([(15, 29), (18, 29)]); poly([(31, 29), (34, 29)], label="features", lx=32.5, ly=36.2); poly([(46, 29), (49, 29)], label="scores", lx=47.5, ly=36.2)
poly([(52, 24), (52, 18)], label="cut", lx=54.2, ly=21)
box(67, 8, 16, 10, "Web server :8080\n/feed  /api/*  /admin", fs=8)
poly([(60, 13), (67, 13)], label="video", lx=63.5, ly=15.2)
poly([(24.5, 24), (24.5, 6), (75, 6), (75, 8)]); ax.text(30, 7.2, "telemetry JSON + CSV", fontsize=7.5)
box(87, 8, 12, 10, "ADMIN\nDASHBOARD\n(browser)", bold=True)
poly([(83, 13), (87, 13)]); ax.text(85, 15.5, "", fontsize=7.3, ha="center")
poly([(93, 18), (93, 21.5), (57, 21.5), (57, 24)], c="#c0392b", ls="--", label="override: camera, AI / manual, brain", lx=75, ly=23.6)
box(30, 47, 32, 10, "SLOW LOOP 0.2-0.5 Hz  (optional, off-device)\nLLM planner: reads a 2 s state summary,\nsets intent: focus, mood, shot length, camera bias", fc="#fdeccb", ec="#a06b00", fs=7.8, ls="--")
poly([(24.5, 34), (24.5, 52), (30, 52)], c="#a06b00", ls="--", label="state summary", lx=22.5, ly=49.5, ha="right")
poly([(40, 47), (40, 34)], c="#a06b00", ls="--", label="intent prior", lx=42, ly=39.5, ha="left")
plt.tight_layout(); plt.savefig("/tmp/claude-0/a3/fig/arch.png", dpi=170); plt.close()

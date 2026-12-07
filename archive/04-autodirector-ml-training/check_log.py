"""Validate and summarise AutoDirector session logs written by the Unity TelemetryLogger.

    python check_log.py path/to/session_*.jsonl [more files or folders]

Exit code 0 = every file is structurally valid; 1 = problems found. Prints per-file statistics:
rows, duration, label sources, camera usage, cuts per minute, mean shot length, and which camera was on air
0.5-3 s after each kind of game event.
"""
import glob
import json
import math
import os
import sys
from collections import Counter, defaultdict

KINDS = ["Wide", "Follow", "Orbit", "CloseUp"]
CAM_KEYS = ["kind", "inFrustum", "framing", "occluded", "dist", "subjectsInView", "speed"]
CTX_KEYS = ["ev", "evStrength", "sinceEvent", "playerSpeed", "current", "timeOnShot"]


def check(path):
    problems, meta, rows = [], None, []
    with open(path, "r", encoding="utf-8") as f:
        for ln, line in enumerate(f, 1):
            line = line.strip()
            if not line:
                continue
            try:
                row = json.loads(line)
            except json.JSONDecodeError as e:
                problems.append(f"line {ln}: invalid JSON ({e})")
                continue
            if "meta" in row:
                meta = row["meta"]
                continue
            rows.append((ln, row))

    if meta is None:
        problems.append("missing meta header line")
    elif meta.get("schema") != "autodirector-v1":
        problems.append(f"unexpected schema {meta.get('schema')!r}")
    if not rows:
        problems.append("no data rows")
        return problems, {}

    last_t = -math.inf
    for ln, r in rows:
        if r.get("t", -1) < last_t:
            problems.append(f"line {ln}: time goes backwards")
        last_t = r.get("t", last_t)
        cams = r.get("cams")
        if not isinstance(cams, list) or len(cams) != 4:
            problems.append(f"line {ln}: expected 4 cams")
            continue
        for i, c in enumerate(cams):
            for k in CAM_KEYS:
                if k not in c:
                    problems.append(f"line {ln}: cam {i} missing {k}")
                elif k != "kind" and not isinstance(c[k], (int, float)):
                    problems.append(f"line {ln}: cam {i} {k} not numeric")
                elif k != "kind" and (math.isnan(c[k]) or math.isinf(c[k])):
                    problems.append(f"line {ln}: cam {i} {k} is NaN/inf")
            if c.get("kind") != KINDS[i]:
                problems.append(f"line {ln}: cam {i} kind {c.get('kind')!r} != {KINDS[i]}")
        ctx = r.get("ctx", {})
        for k in CTX_KEYS:
            if k not in ctx:
                problems.append(f"line {ln}: ctx missing {k}")
        if r.get("chosen") not in KINDS:
            problems.append(f"line {ln}: bad chosen {r.get('chosen')!r}")
        if r.get("source") not in ("manual", "rule", "model"):
            problems.append(f"line {ln}: bad source {r.get('source')!r}")
        if len(problems) > 30:
            problems.append("... too many problems, stopping")
            break

    R = [r for _, r in rows]
    t0, t1 = R[0]["t"], R[-1]["t"]
    dur = max(t1 - t0, 1e-9)
    chosen = [r["chosen"] for r in R]
    cuts = sum(1 for a, b in zip(chosen, chosen[1:]) if a != b)
    stats = {
        "game": (meta or {}).get("game"),
        "rows": len(R),
        "duration_s": round(dur, 1),
        "sources": dict(Counter(r["source"] for r in R)),
        "camera_usage": {k: round(chosen.count(k) / len(R), 3) for k in KINDS},
        "cuts": cuts,
        "cuts_per_min": round(cuts / (dur / 60.0), 2),
        "mean_shot_s": round(dur / (cuts + 1), 2),
        "has_model_prob": any("prob" in c for r in R for c in r["cams"][:1]),
    }
    after = defaultdict(Counter)
    for r in R:
        ctx = r["ctx"]
        if ctx["ev"] != "None" and 0.5 <= ctx["sinceEvent"] <= 3.0:
            after[ctx["ev"]][r["chosen"]] += 1
    stats["on_air_0.5_to_3s_after_event"] = {
        ev: {k: round(c[k] / sum(c.values()), 2) for k in KINDS if c[k]} for ev, c in after.items()
    }
    return problems, stats


def main():
    files = []
    for p in sys.argv[1:] or ["."]:
        files += sorted(glob.glob(os.path.join(p, "*.jsonl"))) if os.path.isdir(p) else [p]
    if not files:
        print("no .jsonl files found")
        return 1
    bad = 0
    for f in files:
        problems, stats = check(f)
        print(f"== {f}")
        print(json.dumps(stats, indent=2))
        if problems:
            bad += 1
            print("PROBLEMS:")
            for p in problems[:30]:
                print("  -", p)
        else:
            print("OK: structurally valid")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())

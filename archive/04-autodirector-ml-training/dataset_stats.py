"""Summarise AutoDirector session logs and say whether there is enough labelled data to train.

    python dataset_stats.py <dirs or .jsonl files...> [--game NAME] [--json out.json]

Prints a Markdown report to stdout: a per-session table, totals, label balance per camera, event counts and a
READY TO TRAIN / NOT READY checklist (thresholds below). --json also writes the same numbers.

Exit code: 0 normally (also when the checklist says NOT READY); 2 if the input cannot be read: a path does not
exist, a folder has no .jsonl files, or no file contains a usable row.

Rows are accepted like autodirector_ml.data.load_session does (4 cams, a ctx and a chosen camera). The file is parsed
here instead of through load_session because this report needs no features, and load_session would stop on a
malformed row or a truncated multi-byte character. A damaged line is skipped, never fatal.
"""
import argparse
import glob
import json
import math
import os
import sys
from collections import Counter

import numpy as np

from autodirector_ml.schema import EVENT_TYPES, KINDS

# Readiness thresholds.
MIN_SESSIONS = 6
MIN_LABELLED_MINUTES = 30.0
MIN_CAMERA_SHARE = 0.08
REQUIRED_EVENTS = ["Lap", "Overtake", "Hit", "Custom"]
MIN_EVENTS = 10
EVENT_WINDOW_S = 0.2     # an event is counted at the first tick with 0 <= sinceEvent < this


class InputError(Exception):
    pass


def _num(v, default):
    if isinstance(v, bool) or not isinstance(v, (int, float)) or not math.isfinite(v):
        return default
    return float(v)


def read_session(path):
    """Per-tick arrays for one .jsonl file. Raises InputError if it cannot be read or has no usable row."""
    try:
        with open(path, "rb") as f:
            data = f.read()
    except OSError as e:
        raise InputError(f"cannot read {path}: {e.strerror or e}")
    game = "unknown"
    t, y, src, ev, since = [], [], [], [], []
    for raw in data.splitlines():
        line = raw.decode("utf-8", errors="replace").strip()
        if not line:
            continue
        try:
            row = json.loads(line)
        except ValueError:
            continue                                   # truncated or damaged line
        if not isinstance(row, dict):
            continue
        if "meta" in row:
            if isinstance(row["meta"], dict):
                game = str(row["meta"].get("game", "unknown"))
            continue
        cams, ctx, chosen = row.get("cams"), row.get("ctx"), row.get("chosen")
        if not isinstance(cams, list) or len(cams) != 4 or not isinstance(ctx, dict) or chosen not in KINDS:
            continue
        tt = _num(row.get("t"), None)
        if tt is None:
            continue
        t.append(tt)
        y.append(KINDS.index(chosen))
        src.append(str(row.get("source", "rule")))
        ev.append(str(ctx.get("ev", "None")))
        since.append(_num(ctx.get("sinceEvent"), -1.0))
    if not t:
        raise InputError(f"no usable rows in {path}")
    return {"file": os.path.basename(path), "game": game, "t": np.array(t, dtype=float),
            "y": np.array(y, dtype=int), "source": src, "ev": ev, "since": np.array(since, dtype=float)}


def count_events(ev, since):
    """Events per type. An event is counted once: at the first tick with 0 <= sinceEvent < EVENT_WINDOW_S.
    Consecutive in-window ticks of the same type belong to the same event. ev == "None" is ignored."""
    counts = Counter()
    prev_hit = None
    for e, s in zip(ev, since):
        hit = e != "None" and 0.0 <= s < EVENT_WINDOW_S
        if hit and prev_hit != e:
            counts[e] += 1
        prev_hit = e if hit else None
    return counts


def summarise_session(d):
    t, y, ev, since = d["t"], d["y"], d["ev"], d["since"]
    n = len(t)
    manual = np.array([s == "manual" for s in d["source"]], dtype=bool)
    minutes = max(0.0, (float(t[-1]) - float(t[0])) / 60.0)
    dt = np.clip(np.diff(t), 0.0, None)
    w = np.append(dt, float(np.median(dt)) if n > 1 else 0.0)   # seconds each tick stands for
    total_w = float(w.sum())
    cuts = int((np.diff(y) != 0).sum())
    return {
        "file": d["file"], "game": d["game"], "minutes": minutes, "ticks": n,
        "manual_ticks": int(manual.sum()), "manual_share": float(manual.mean()),
        "labelled_minutes": float(w[manual].sum()) / 60.0,
        "cuts": cuts,
        "cuts_per_min": cuts / minutes if minutes > 0 else None,
        "mean_shot_s": minutes * 60.0 / (cuts + 1) if minutes > 0 else None,
        "time_share": {k: (float(w[y == i].sum()) / total_w if total_w > 0 else None) for i, k in enumerate(KINDS)},
        "manual_by_camera": [int(((y == i) & manual).sum()) for i in range(len(KINDS))],
        "events": dict(count_events(ev, since)),
    }


def totals_of(rows):
    return {
        "sessions": len(rows),
        "minutes": sum(r["minutes"] for r in rows),
        "labelled_minutes": sum(r["labelled_minutes"] for r in rows),
        "labelled_ticks": sum(r["manual_ticks"] for r in rows),
        "labelled_sessions": sum(1 for r in rows if r["manual_ticks"] > 0),
    }


def label_balance(rows):
    counts = [sum(r["manual_by_camera"][i] for r in rows) for i in range(len(KINDS))]
    tot = sum(counts)
    return {"manual_ticks": tot,
            "by_camera": {k: counts[i] for i, k in enumerate(KINDS)},
            "share": {k: (counts[i] / tot if tot else None) for i, k in enumerate(KINDS)}}


def event_totals(rows):
    c = Counter()
    for r in rows:
        c.update(r["events"])
    return c


def readiness(totals, balance, events):
    """Return a list of {"ok": bool, "text": str} and the overall verdict."""
    checks = []
    n = totals["labelled_sessions"]
    checks.append({"ok": n >= MIN_SESSIONS,
                   "text": f"At least {MIN_SESSIONS} sessions with labels: {n} found."})
    m = totals["labelled_minutes"]
    checks.append({"ok": m >= MIN_LABELLED_MINUTES,
                   "text": f"At least {MIN_LABELLED_MINUTES:.0f} labelled minutes: {m:.1f} found."})
    shares = balance["share"]
    if balance["manual_ticks"] == 0:
        cam_ok, cam_text = False, "Every camera at least 8% of manual ticks: no manual ticks found."
    else:
        cam_ok = all(shares[k] >= MIN_CAMERA_SHARE for k in KINDS)
        parts = []
        for k in KINDS:
            tag = fmt_pct(shares[k])
            if shares[k] < MIN_CAMERA_SHARE:
                tag += " (below 8%)"
            parts.append(f"{k} {tag}")
        cam_text = f"Every camera at least {MIN_CAMERA_SHARE:.0%} of manual ticks: " + ", ".join(parts) + "."
    checks.append({"ok": cam_ok, "text": cam_text})
    for ev in REQUIRED_EVENTS:
        c = events.get(ev, 0)
        if c >= MIN_EVENTS:
            text = f"At least {MIN_EVENTS} {ev} events: {c} found."
        elif c == 0:
            text = (f"At least {MIN_EVENTS} {ev} events: 0 found "
                    f"(never logged in this game, needed for the Karting demo).")
        else:
            text = f"At least {MIN_EVENTS} {ev} events: {c} found."
        checks.append({"ok": c >= MIN_EVENTS, "text": text})
    return checks, all(c["ok"] for c in checks)


def fmt_pct(x):
    return "-" if x is None else f"{100.0 * x:.1f}%"


def fmt(x, nd=1):
    return "-" if x is None else f"{x:.{nd}f}"


def md_table(headers, rows):
    def cell(s):
        return str(s).replace("|", "\\|").replace("\n", " ")
    out = ["| " + " | ".join(cell(h) for h in headers) + " |", "|" + "---|" * len(headers)]
    out += ["| " + " | ".join(cell(c) for c in r) + " |" for r in rows]
    return out


def clean_for_json(o):
    if isinstance(o, dict):
        return {k: clean_for_json(v) for k, v in o.items()}
    if isinstance(o, (list, tuple)):
        return [clean_for_json(v) for v in o]
    if isinstance(o, float) and not math.isfinite(o):
        return None
    if isinstance(o, np.generic):
        return o.item()
    return o


def build_markdown(rows, totals, balance, events, checks, ready, warnings, synthetic, game_filter):
    L = ["# Dataset report", ""]
    if game_filter:
        L += [f"Game filter: `{game_filter}`", ""]
    if synthetic:
        L += ["> **Synthetic data.** Results on this data only validate the pipeline.", ""]

    L += ["## Sessions", ""]
    if rows:
        table = [[r["file"], r["game"], fmt(r["minutes"]), r["ticks"], fmt_pct(r["manual_share"]),
                  fmt(r["cuts_per_min"], 2), fmt(r["mean_shot_s"]),
                  *[fmt_pct(r["time_share"][k]) for k in KINDS]] for r in rows]
        L += md_table(["File", "Game", "Minutes", "Ticks", "Manual share", "Cuts/min", "Mean shot (s)",
                       *KINDS], table)
    else:
        L.append("No sessions after the filter.")
    L += ["", "## Totals", "",
          f"- Sessions: {totals['sessions']}",
          f"- Total minutes: {totals['minutes']:.1f}",
          f"- Labelled minutes (manual ticks): {totals['labelled_minutes']:.1f}",
          f"- Labelled ticks: {totals['labelled_ticks']}",
          f"- Sessions with labels: {totals['labelled_sessions']}", ""]

    L += ["## Label balance (manual ticks per camera)", ""]
    L += md_table(["Camera", "Manual ticks", "Share"],
                  [[k, balance["by_camera"][k], fmt_pct(balance["share"][k])] for k in KINDS])

    L += ["", "## Event counts", "",
          "An event is counted at the first tick where 0 <= sinceEvent < 0.2 s.", ""]
    extra = sorted(e for e in events if e not in EVENT_TYPES and e != "None")
    L += md_table(["Event", "Count"], [[e, events.get(e, 0)] for e in EVENT_TYPES + extra])

    L += ["", "## Readiness", ""]
    for c in checks:
        L.append(f"- [{'OK' if c['ok'] else 'MISSING'}] {c['text']}")
    if warnings:
        L += ["", "## Warnings", ""] + [f"- {w}" for w in warnings]
    L += ["", "READY TO TRAIN" if ready else "NOT READY", ""]
    return "\n".join(L)


def main(argv=None):
    ap = argparse.ArgumentParser(description="Summarise AutoDirector session logs and check readiness to train.")
    ap.add_argument("inputs", nargs="+", help="folders of .jsonl files and/or .jsonl files")
    ap.add_argument("--game", default=None, help="only sessions whose meta game is exactly this name")
    ap.add_argument("--json", default=None, help="also write the numbers to this file")
    a = ap.parse_args(argv)

    files, warnings = [], []
    for p in a.inputs:
        if os.path.isdir(p):
            found = sorted(glob.glob(os.path.join(p, "*.jsonl")))
            if not found:
                print(f"error: no .jsonl files in {p}", file=sys.stderr)
                return 2
            files += found
        elif os.path.isfile(p):
            files.append(p)
        else:
            print(f"error: no such file or folder: {p}", file=sys.stderr)
            return 2

    sessions = []
    for f in files:
        try:
            sessions.append(read_session(f))
        except InputError as e:
            warnings.append(f"skipped: {e}")
    if not sessions:
        print("error: none of the input files contains usable session data", file=sys.stderr)
        return 2
    if a.game is not None:
        sessions = [s for s in sessions if s["game"] == a.game]

    rows = [summarise_session(s) for s in sessions]
    totals = totals_of(rows)
    balance = label_balance(rows)
    events = event_totals(rows)
    checks, ready = readiness(totals, balance, events)
    synthetic = any("synthetic" in s["game"].lower() for s in sessions)

    md = build_markdown(rows, totals, balance, events, checks, ready, warnings, synthetic, a.game)
    sys.stdout.write(md)

    if a.json:
        out = clean_for_json({
            "sessions": rows, "totals": totals, "label_balance": balance,
            "events": dict(events), "readiness": {"ready": ready, "checks": checks},
            "warnings": warnings, "synthetic": synthetic, "game_filter": a.game,
        })
        with open(a.json, "w", encoding="utf-8") as f:
            json.dump(out, f, indent=2)
    return 0


if __name__ == "__main__":
    sys.exit(main())

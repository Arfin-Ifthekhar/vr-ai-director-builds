"""Agreement between two camera-choice sequences, corrected for chance (Cohen's kappa).

Use it to answer: "do two human directors agree with each other?" (the ceiling for any model) and
"how much does the model / rule-based director agree with a human beyond chance?".

    python kappa.py A.jsonl B.jsonl                    # two logs of the SAME play (or replay), aligned by time
    python kappa.py A.jsonl --vs-rule                  # human labels in A vs the logged rule-based scores
    python kappa.py A.jsonl --vs-model model.json      # human labels in A vs the learned model
    python kappa.py A.csv B.csv                        # CSV files with columns: t,camera  (e.g. labels typed while watching a recording)

Only ticks where source == "manual" in A are compared in the --vs modes. Reports kappa, raw agreement and a 95%
block-bootstrap interval (10 s blocks, because neighbouring ticks are not independent).
Rule of thumb for kappa: <0.2 poor, 0.2-0.4 fair, 0.4-0.6 moderate, 0.6-0.8 substantial, >0.8 near-perfect.
"""
import argparse
import csv
import json

import numpy as np

from autodirector_ml.data import load_session
from autodirector_ml.model import RankMLP
from autodirector_ml.schema import KINDS


def cohen_kappa(a, b, k=4):
    a, b = np.asarray(a), np.asarray(b)
    n = len(a)
    if n == 0:
        return float("nan")
    po = float((a == b).mean())
    pa = np.bincount(a, minlength=k) / n
    pb = np.bincount(b, minlength=k) / n
    pe = float((pa * pb).sum())
    if pe >= 1.0 - 1e-12:
        return 1.0 if po >= 1.0 - 1e-12 else 0.0
    return (po - pe) / (1.0 - pe)


def block_bootstrap_kappa(t, a, b, block=10.0, reps=1000, seed=0):
    t, a, b = np.asarray(t), np.asarray(a), np.asarray(b)
    ids = np.floor((t - t.min()) / block).astype(int)
    blocks = [np.where(ids == i)[0] for i in np.unique(ids)]
    rng = np.random.default_rng(seed)
    ks = []
    for _ in range(reps):
        pick = rng.integers(0, len(blocks), len(blocks))
        idx = np.concatenate([blocks[p] for p in pick])
        ks.append(cohen_kappa(a[idx], b[idx]))
    return float(np.nanpercentile(ks, 2.5)), float(np.nanpercentile(ks, 97.5))


def read_labels(path):
    """-> (t array, label index array). .jsonl: the logged 'chosen' per tick; .csv: columns t,camera."""
    if path.lower().endswith(".csv"):
        t, y = [], []
        with open(path, newline="", encoding="utf-8") as f:
            for row in csv.DictReader(f):
                t.append(float(row["t"]))
                y.append(KINDS.index(row["camera"].strip()))
        return np.array(t), np.array(y)
    s = load_session(path)
    return s.t, s.y


def align(ta, ya, tb, yb, step=0.5):
    """Sample both sequences on a common time grid (value in force at each grid time, i.e. last label at or before it)."""
    lo, hi = max(ta.min(), tb.min()), min(ta.max(), tb.max())
    if hi <= lo:
        raise SystemExit("The two files do not overlap in time.")
    grid = np.arange(lo, hi, step)
    ia = np.clip(np.searchsorted(ta, grid, side="right") - 1, 0, len(ta) - 1)
    ib = np.clip(np.searchsorted(tb, grid, side="right") - 1, 0, len(tb) - 1)
    return grid, ya[ia], yb[ib]


def report(name_a, name_b, t, a, b):
    k = cohen_kappa(a, b)
    lo, hi = block_bootstrap_kappa(t, a, b)
    cm = np.zeros((4, 4), dtype=int)
    for x, y in zip(a, b):
        cm[x, y] += 1
    lines = [f"{name_a} vs {name_b}: n={len(a)}  raw agreement={(a == b).mean():.3f}  kappa={k:.3f}  (95% CI {lo:.3f} to {hi:.3f})",
             "rows = " + name_a + ", cols = " + name_b + "   " + "  ".join(KINDS)]
    lines += ["  " + " ".join(f"{v:6d}" for v in row) for row in cm]
    return "\n".join(lines), k


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("a")
    ap.add_argument("b", nargs="?")
    ap.add_argument("--vs-rule", action="store_true")
    ap.add_argument("--vs-model", default=None)
    ap.add_argument("--json", default=None, help="also write the numbers to this file")
    args = ap.parse_args()

    if args.vs_rule or args.vs_model:
        s = load_session(args.a)
        m = s.source == "manual"
        if not m.any():
            raise SystemExit("No manual (human) ticks in " + args.a)
        s = s.subset(m)
        if args.vs_rule:
            R = s.rule_scores
            if np.isnan(R).any():
                raise SystemExit("This log has no rule scores.")
            other, name = R.argmax(1), "rule-based"
        else:
            net = RankMLP.from_json(open(args.vs_model, encoding="utf-8").read())
            other, name = net.predict_proba(s.X).argmax(1), "model"
        text, k = report("human", name, s.t, s.y, other)
    else:
        if not args.b:
            raise SystemExit("Give two files, or use --vs-rule / --vs-model.")
        ta, ya = read_labels(args.a)
        tb, yb = read_labels(args.b)
        t, a, b = align(ta, ya, tb, yb)
        text, k = report("A", "B", t, a, b)
    print(text)
    if args.json:
        json.dump({"kappa": k, "report": text}, open(args.json, "w"), indent=2)


if __name__ == "__main__":
    main()

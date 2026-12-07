"""Analyse the viewer study (protocol: docs/05_viewer_study_protocol.md). numpy + standard library only.

    python study_analysis.py --ratings ratings.csv [--preferences preferences.csv] [--out study_report.md]

ratings.csv       participant,clip,condition,rating          rating 1-5 (5 = best camera work)
preferences.csv   participant,clip,condition_a,condition_b,choice      choice = A, B or tie

Conditions are free text (e.g. random, rule, learned, human). For ratings it reports each condition's mean with a
95% bootstrap interval that resamples PARTICIPANTS (the same person's ratings are not independent), then every
pair of conditions: mean paired difference (same participant, same clip), its interval, and a sign-flip permutation
p-value with Holm correction across the pairs. For preferences it reports wins/losses/ties, win rate without ties,
a Wilson interval and an exact two-sided binomial test against 50%.
"""
import argparse
import csv
import itertools
import math
from collections import defaultdict

import numpy as np


def read_csv(path):
    with open(path, newline="", encoding="utf-8") as f:
        return list(csv.DictReader(f))


def boot_ci(by_participant, stat, reps=2000, seed=0):
    """by_participant: list of arrays (one per participant). Resample participants with replacement."""
    rng = np.random.default_rng(seed)
    n = len(by_participant)
    vals = []
    for _ in range(reps):
        pick = rng.integers(0, n, n)
        vals.append(stat(np.concatenate([by_participant[i] for i in pick])))
    return float(np.percentile(vals, 2.5)), float(np.percentile(vals, 97.5))


def sign_flip_p(per_participant_means, reps=20000, seed=0):
    """Two-sided permutation test: under 'no difference' each participant's mean difference is equally likely +/-."""
    d = np.asarray(per_participant_means, dtype=float)
    d = d[~np.isnan(d)]
    if len(d) == 0:
        return float("nan")
    obs = abs(d.mean())
    if len(d) <= 14:   # exact
        signs = np.array(list(itertools.product([-1.0, 1.0], repeat=len(d))))
        return float((np.abs((signs * d).mean(1)) >= obs - 1e-12).mean())
    rng = np.random.default_rng(seed)
    signs = rng.choice([-1.0, 1.0], size=(reps, len(d)))
    return float(((np.abs((signs * d).mean(1)) >= obs - 1e-12).sum() + 1) / (reps + 1))


def holm(ps):
    order = sorted(range(len(ps)), key=lambda i: ps[i])
    out, running = [None] * len(ps), 0.0
    for rank, i in enumerate(order):
        running = max(running, min(1.0, (len(ps) - rank) * ps[i]))
        out[i] = running
    return out


def binom_two_sided(k, n, p=0.5):
    if n == 0:
        return float("nan")
    probs = [math.comb(n, i) * p ** i * (1 - p) ** (n - i) for i in range(n + 1)]
    return float(min(1.0, sum(x for x in probs if x <= probs[k] * (1 + 1e-9))))


def wilson(k, n, z=1.96):
    if n == 0:
        return float("nan"), float("nan")
    ph = k / n
    den = 1 + z * z / n
    c = (ph + z * z / (2 * n)) / den
    h = z * math.sqrt(ph * (1 - ph) / n + z * z / (4 * n * n)) / den
    return c - h, c + h


def analyse_ratings(rows):
    cond_part = defaultdict(lambda: defaultdict(list))
    cell = defaultdict(dict)       # (participant, clip) -> {condition: rating}
    for r in rows:
        v = float(r["rating"])
        cond_part[r["condition"]][r["participant"]].append(v)
        cell[(r["participant"], r["clip"])][r["condition"]] = v
    conds = sorted(cond_part)
    L = ["## Ratings (1-5)", "", "| Condition | Participants | Ratings | Mean | 95% CI |", "|---|---|---|---|---|"]
    for c in conds:
        groups = [np.array(v) for v in cond_part[c].values()]
        allv = np.concatenate(groups)
        lo, hi = boot_ci(groups, np.mean)
        L.append(f"| {c} | {len(groups)} | {len(allv)} | {allv.mean():.2f} | {lo:.2f} to {hi:.2f} |")
    pairs = list(itertools.combinations(conds, 2))
    res = []
    for a, b in pairs:
        per_part = defaultdict(list)
        for (p, _), d in cell.items():
            if a in d and b in d:
                per_part[p].append(d[a] - d[b])
        if not per_part:
            continue
        groups = [np.array(v) for v in per_part.values()]
        diff = np.concatenate(groups)
        lo, hi = boot_ci(groups, np.mean)
        res.append((a, b, len(groups), len(diff), float(diff.mean()), lo, hi, sign_flip_p([g.mean() for g in groups])))
    if res:
        adj = holm([r[-1] for r in res])
        L += ["", "Paired differences (same participant, same clip), first minus second:", "",
              "| A | B | Participants | Pairs | Mean diff | 95% CI | p | p (Holm) |", "|---|---|---|---|---|---|---|---|"]
        for r, ph in zip(res, adj):
            L.append(f"| {r[0]} | {r[1]} | {r[2]} | {r[3]} | {r[4]:+.2f} | {r[5]:+.2f} to {r[6]:+.2f} | {r[7]:.4f} | {ph:.4f} |")
    return L


def analyse_prefs(rows):
    by_pair = defaultdict(lambda: {"win": 0, "loss": 0, "tie": 0})
    for r in rows:
        a, b, ch = r["condition_a"], r["condition_b"], r["choice"].strip().lower()
        key = tuple(sorted((a, b)))
        first = key[0]
        if ch == "tie":
            by_pair[key]["tie"] += 1
        else:
            winner = a if ch == "a" else b
            by_pair[key]["win" if winner == first else "loss"] += 1
    L = ["## Preferences (forced choice A/B/tie)", "",
         "| Pair (first vs second) | First wins | Second wins | Ties | First win rate (no ties) | 95% CI | p (binomial) |",
         "|---|---|---|---|---|---|---|"]
    for (a, b), d in sorted(by_pair.items()):
        n = d["win"] + d["loss"]
        rate = d["win"] / n if n else float("nan")
        lo, hi = wilson(d["win"], n)
        p = binom_two_sided(d["win"], n)
        L.append(f"| {a} vs {b} | {d['win']} | {d['loss']} | {d['tie']} | {rate:.2f} | {lo:.2f} to {hi:.2f} | {p:.4f} |")
    L += ["", "Note: trials from the same participant are not independent; with few participants treat the p-values as rough."]
    return L


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ratings")
    ap.add_argument("--preferences")
    ap.add_argument("--out", default="study_report.md")
    a = ap.parse_args()
    if not a.ratings and not a.preferences:
        raise SystemExit("Give --ratings and/or --preferences")
    L = ["# Viewer study results", ""]
    if a.ratings:
        L += analyse_ratings(read_csv(a.ratings)) + [""]
    if a.preferences:
        L += analyse_prefs(read_csv(a.preferences)) + [""]
    open(a.out, "w", encoding="utf-8").write("\n".join(L))
    print("\n".join(L))


if __name__ == "__main__":
    main()

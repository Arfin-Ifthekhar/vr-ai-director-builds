"""Train and evaluate the AutoDirector camera-choice model.

    python train.py data_dir_or_files... --out model_out [--include-rule-labels]

Reads JSONL sessions written by the Unity TelemetryLogger. Trains only on ticks where a human chose the camera
(source == "manual") unless --include-rule-labels is given. Writes:
    model_out/autodirector_model.json   (load this in Unity)
    model_out/report.md / report.json   (metrics vs baselines)
"""
import argparse
import json
import os

import numpy as np

from autodirector_ml.data import apply_label_lag, filter_games, load_sessions, split_sessions, stack
from autodirector_ml.model import RankMLP
from autodirector_ml.schema import EVENT_TYPES, KINDS
from autodirector_ml.switching import simulate, stream_stats


def accuracy(pred, y):
    return float((pred == y).mean()) if len(y) else float("nan")


def evaluate(net, test_sessions, switch_kw):
    rep = {}
    X, y = stack(test_sessions)
    P = net.predict_proba(X)
    pred = P.argmax(1)
    rep["n_test_ticks"] = int(len(y))
    rep["model_top1"] = accuracy(pred, y)
    rep["model_logloss"] = float(-np.log(P[np.arange(len(y)), y] + 1e-9).mean())
    rep["random_top1"] = 0.25
    rep["most_frequent_top1"] = accuracy(np.full_like(y, np.bincount(y, minlength=4).argmax()), y)
    rule_ok = [s.rule_scores for s in test_sessions]
    R = np.concatenate(rule_ok)
    if not np.isnan(R).any():
        rep["rule_based_top1"] = accuracy(R.argmax(1), y)
    cm = np.zeros((4, 4), dtype=int)
    for a, b in zip(y, pred):
        cm[a, b] += 1
    rep["confusion_rows_human_cols_model"] = cm.tolist()

    # Accuracy in the 3 s after an event (the moments where the choice matters most), by event type.
    by_event = {}
    ev = np.concatenate([s.ev for s in test_sessions])
    since = np.concatenate([s.since_event for s in test_sessions])
    for e in EVENT_TYPES:
        m = (ev == e) & (since >= 0) & (since <= 3.0)
        if m.sum() >= 20:
            entry = {"ticks": int(m.sum()), "model": accuracy(pred[m], y[m])}
            if not np.isnan(R).any():
                entry["rule"] = accuracy(R.argmax(1)[m], y[m])
            by_event[e] = entry
    rep["after_event_top1"] = by_event

    # What the viewer would actually see: model probabilities -> SwitchController, compared with the human's cuts.
    agree, stats_m, stats_h, stats_r = [], [], [], []
    for s in test_sessions:
        p = net.predict_proba(s.X)
        shown = simulate(s.t, p, s.event_strength, s.since_event, start=int(s.y[0]), **switch_kw)
        agree.append(float((shown == s.y).mean()))
        stats_m.append(stream_stats(s.t, shown))
        stats_h.append(stream_stats(s.t, s.y))
        if not np.isnan(s.rule_scores).any():
            from autodirector_ml.switching import SwitchController
            sc = SwitchController(start=int(s.y[0]), now=float(s.t[0]), **switch_kw)
            seq = []
            for t, r in zip(s.t, s.rule_scores):
                sc.update(float(t), r, False)
                seq.append(sc.current)
            seq = np.array(seq)
            stats_r.append({"agree": float((seq == s.y).mean()), **stream_stats(s.t, seq)})
    mean = lambda L, k: float(np.mean([d[k] for d in L]))
    rep["stream_sim"] = {
        "model_with_switcher": {"agreement_with_human": float(np.mean(agree)), "cuts_per_min": mean(stats_m, "cuts_per_min"),
                                "mean_shot_s": mean(stats_m, "mean_shot_s")},
        "human": {"cuts_per_min": mean(stats_h, "cuts_per_min"), "mean_shot_s": mean(stats_h, "mean_shot_s")},
    }
    if stats_r:
        rep["stream_sim"]["rule_with_switcher"] = {"agreement_with_human": mean(stats_r, "agree"),
                                                   "cuts_per_min": mean(stats_r, "cuts_per_min"),
                                                   "mean_shot_s": mean(stats_r, "mean_shot_s")}
    return rep


def write_markdown(rep, info, path):
    L = ["# " + info.get("title", "AutoDirector training report"), "",
         info.get("data_line") or (f"- Data: {info['n_sessions']} sessions, split {info['split_mode']}; "
                                   f"train/val/test ticks = {info['n_train']}/{info['n_val']}/{info['n_test']}"),
         f"- Label sources used: {', '.join(info['sources'])}",
         f"- Games: {', '.join(info.get('games', ['?']))}; label lag {info.get('label_lag', 0.0)} s",
         f"- Model: hidden layers {info['hidden']}", "",
         "## Per-tick agreement with the human director (test set)", "", "| Method | Top-1 agreement |", "|---|---|",
         f"| Random | {rep['random_top1']:.3f} |", f"| Always most frequent camera | {rep['most_frequent_top1']:.3f} |"]
    if "rule_based_top1" in rep:
        L.append(f"| Rule-based director | {rep['rule_based_top1']:.3f} |")
    L += [f"| **Learned model** | **{rep['model_top1']:.3f}** |", "", f"Log-loss of the model: {rep['model_logloss']:.3f}", "",
          "## Agreement in the 3 s after an event", "", "| Event | Ticks | Model | Rule |", "|---|---|---|---|"]
    for e, d in rep["after_event_top1"].items():
        L.append(f"| {e} | {d['ticks']} | {d['model']:.3f} | {d.get('rule', float('nan')):.3f} |")
    s = rep["stream_sim"]
    L += ["", "## Simulated stream (after the anti-flicker SwitchController)", "",
          "| | Agreement with human | Cuts/min | Mean shot (s) |", "|---|---|---|---|"]
    for name, key in (("Learned model", "model_with_switcher"), ("Rule-based", "rule_with_switcher")):
        if key in s:
            d = s[key]
            L.append(f"| {name} | {d['agreement_with_human']:.3f} | {d['cuts_per_min']:.1f} | {d['mean_shot_s']:.1f} |")
    L.append(f"| Human director | - | {s['human']['cuts_per_min']:.1f} | {s['human']['mean_shot_s']:.1f} |")
    L += ["", "## Confusion matrix (rows = human, columns = model)", "", "| | " + " | ".join(KINDS) + " |", "|---|---|---|---|---|"]
    for k, row in zip(KINDS, rep["confusion_rows_human_cols_model"]):
        L.append(f"| {k} | " + " | ".join(str(v) for v in row) + " |")
    if info.get("synthetic"):
        L += ["", "> **Synthetic data.** This run only validates the pipeline. The 'human' is a made-up function."]
    open(path, "w", encoding="utf-8").write("\n".join(L) + "\n")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("inputs", nargs="+")
    ap.add_argument("--out", default="model_out")
    ap.add_argument("--hidden", default="32,16")
    ap.add_argument("--epochs", type=int, default=200)
    ap.add_argument("--lr", type=float, default=3e-3)
    ap.add_argument("--l2", type=float, default=1e-4)
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument("--include-rule-labels", action="store_true",
                    help="also train on ticks where the rule-based director chose (weak labels; use only to bootstrap)")
    ap.add_argument("--margin", type=float, default=0.15, help="SwitchController margin for the stream simulation")
    ap.add_argument("--min-shot", type=float, default=2.5)
    ap.add_argument("--label-lag", type=float, default=0.0,
                    help="seconds a human takes to react (pair features at t with the label at t+lag). 0.3-0.6 is typical; try it and compare val loss")
    ap.add_argument("--game", default=None, help="comma separated game names to train on (meta 'game'); default all")
    ap.add_argument("--exclude-game", default=None, help="comma separated game names to leave out (e.g. hold one game out for cross-game testing)")
    a = ap.parse_args()

    sources = ("manual", "rule") if a.include_rule_labels else ("manual",)
    sessions = filter_games(load_sessions(a.inputs), a.game, a.exclude_game)
    if not sessions:
        raise SystemExit("No sessions left after the --game / --exclude-game filter.")
    sessions = [apply_label_lag(s, a.label_lag) for s in sessions]
    train, val, test, mode = split_sessions(sessions, sources=sources)
    if not train or not test:
        raise SystemExit("Not enough labelled data. Record sessions with a human director (F1-F4) first.")
    Xtr, ytr = stack(train)
    Xva, yva = stack(val) if val else (None, None)
    hidden = tuple(int(h) for h in a.hidden.split(","))
    print(f"{len(sessions)} sessions; split={mode}; train/val/test ticks = {len(ytr)}/{0 if yva is None else len(yva)}/{sum(len(s) for s in test)}")

    net = RankMLP(hidden=hidden, seed=a.seed)
    net.fit(Xtr, ytr, Xva, yva, epochs=a.epochs, lr=a.lr, l2=a.l2, seed=a.seed)

    rep = evaluate(net, test, dict(margin=a.margin, min_shot=a.min_shot))
    os.makedirs(a.out, exist_ok=True)
    synthetic = all("synthetic" in s.game for s in sessions)
    info = {"n_sessions": len(sessions), "split_mode": mode, "n_train": len(ytr), "n_val": 0 if yva is None else len(yva),
            "n_test": rep["n_test_ticks"], "sources": list(sources), "hidden": list(hidden), "synthetic": synthetic,
            "games": sorted(set(s.game for s in sessions)), "label_lag": a.label_lag}
    with open(os.path.join(a.out, "autodirector_model.json"), "w") as f:
        f.write(net.to_json({"trainedOn": info}))
    json.dump({"info": info, "metrics": rep}, open(os.path.join(a.out, "report.json"), "w"), indent=2)
    write_markdown(rep, info, os.path.join(a.out, "report.md"))
    print(open(os.path.join(a.out, "report.md")).read())


if __name__ == "__main__":
    main()

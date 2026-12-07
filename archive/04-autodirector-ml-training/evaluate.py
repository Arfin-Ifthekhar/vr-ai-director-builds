"""Evaluate an exported model on session logs it was NOT trained on (e.g. another game, or new sessions).

    python evaluate.py --model model_out/autodirector_model.json data_dir_or_files... [--game karting] [--label-lag 0.4] [--out eval_out]

Every labelled tick (source "manual") of the selected sessions is used as test data. Same report as train.py:
agreement with the human vs random / most-frequent / rule-based, per event type, simulated stream.

Cross-game transfer experiment:
    python train.py data --game northstar --out model_ns
    python evaluate.py --model model_ns/autodirector_model.json data --game karting --out eval_ns_on_karting
"""
import argparse
import json
import os

from autodirector_ml.data import apply_label_lag, filter_games, label_mask, load_sessions
from autodirector_ml.model import RankMLP
from train import evaluate, write_markdown


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("inputs", nargs="+")
    ap.add_argument("--model", required=True)
    ap.add_argument("--out", default="eval_out")
    ap.add_argument("--game", default=None)
    ap.add_argument("--exclude-game", default=None)
    ap.add_argument("--label-lag", type=float, default=0.0)
    ap.add_argument("--include-rule-labels", action="store_true")
    ap.add_argument("--margin", type=float, default=0.15)
    ap.add_argument("--min-shot", type=float, default=2.5)
    a = ap.parse_args()

    net = RankMLP.from_json(open(a.model, encoding="utf-8").read())
    sessions = filter_games(load_sessions(a.inputs), a.game, a.exclude_game)
    sessions = [apply_label_lag(s, a.label_lag) for s in sessions]
    sources = ("manual", "rule") if a.include_rule_labels else ("manual",)
    test = [s.subset(label_mask(s, sources)) for s in sessions]
    test = [s for s in test if len(s) > 0]
    if not test:
        raise SystemExit("No labelled ticks in the selected sessions (need source 'manual').")

    rep = evaluate(net, test, dict(margin=a.margin, min_shot=a.min_shot))
    os.makedirs(a.out, exist_ok=True)
    n = rep["n_test_ticks"]
    info = {"title": "AutoDirector evaluation (external data)", "n_sessions": len(test), "split_mode": "all data is test",
            "n_train": 0, "n_val": 0, "n_test": n, "sources": list(sources), "hidden": [l.shape[1] for l in net.W[:-1]],
            "synthetic": all("synthetic" in s.game for s in test), "games": sorted(set(s.game for s in test)),
            "label_lag": a.label_lag,
            "data_line": f"- Data: {len(test)} sessions, {n} labelled ticks, none used for training. Model file: {os.path.basename(a.model)}"}
    json.dump({"info": info, "metrics": rep}, open(os.path.join(a.out, "report.json"), "w"), indent=2)
    write_markdown(rep, info, os.path.join(a.out, "report.md"))
    print(open(os.path.join(a.out, "report.md")).read())


if __name__ == "__main__":
    main()

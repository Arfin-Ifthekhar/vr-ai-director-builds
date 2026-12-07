"""Tests for the extra tools: label lag, game filter, evaluate.py, kappa.py, study_analysis.py.
    python test_tools.py
Uses made-up data only (pipeline checks, not results).
"""
import csv
import json
import os
import subprocess
import sys
import tempfile

import numpy as np

from autodirector_ml.data import Session, apply_label_lag, filter_games, load_sessions
from autodirector_ml.synthetic import make_session
import kappa
import study_analysis as sa

HERE = os.path.dirname(os.path.abspath(__file__))


def toy_session(n=20, game="g"):
    t = np.arange(n, dtype=np.float32) * 0.1
    y = np.array([0] * 10 + [2] * 10)
    return Session("toy", t, np.zeros((n, 4, 19), np.float32), y, np.array(["manual"] * n), np.array(["None"] * n),
                   np.full(n, -1.0, np.float32), np.zeros(n, np.float32), np.full((n, 4), np.nan, np.float32), game)


def test_label_lag():
    s = toy_session()
    out = apply_label_lag(s, 0.3)               # 3 ticks
    assert len(out) == 17
    assert list(out.y[:7]) == [0] * 7 and list(out.y[7:]) == [2] * 10, out.y  # label switch seen 3 ticks earlier
    assert apply_label_lag(s, 0.0) is s
    print("PASS label lag")


def test_filter_games():
    a, b = toy_session(game="x"), toy_session(game="y")
    assert [s.game for s in filter_games([a, b], "x")] == ["x"]
    assert [s.game for s in filter_games([a, b], None, "x")] == ["y"]
    assert len(filter_games([a, b])) == 2
    print("PASS game filter")


def test_kappa():
    rng = np.random.default_rng(0)
    a = rng.integers(0, 4, 4000)
    assert abs(kappa.cohen_kappa(a, a) - 1.0) < 1e-9
    assert abs(kappa.cohen_kappa(a, rng.integers(0, 4, 4000))) < 0.05
    assert kappa.cohen_kappa([0, 0, 0], [0, 0, 0]) == 1.0
    ta = np.arange(0, 100, 1.0); tb = ta + 0.2
    _, x, y = kappa.align(ta, (ta // 10).astype(int) % 4, tb, (tb // 10).astype(int) % 4)
    assert (x == y).mean() > 0.95
    print("PASS kappa")


def test_study_stats():
    rng = np.random.default_rng(1)
    rows, prefs = [], []
    for p in range(12):
        bias = rng.normal(0, 0.4)
        for c in range(6):
            for cond, mu in (("random", 2.2), ("rule", 3.0), ("learned", 3.0), ("human", 4.0)):
                rows.append({"participant": f"p{p}", "clip": f"c{c}", "condition": cond,
                             "rating": float(np.clip(round(mu + bias + rng.normal(0, 0.6)), 1, 5))})
        for c in range(6):
            prefs.append({"participant": f"p{p}", "clip": f"c{c}", "condition_a": "learned", "condition_b": "random",
                          "choice": "A" if rng.random() < 0.85 else "B"})
            prefs.append({"participant": f"p{p}", "clip": f"c{c}", "condition_a": "rule", "condition_b": "learned",
                          "choice": ["A", "B", "tie"][int(rng.integers(0, 3))]})
    text = "\n".join(sa.analyse_ratings(rows) + sa.analyse_prefs(prefs))
    # learned >> random must be significant; rule vs learned (same true mean) must not
    line = [l for l in text.splitlines() if l.startswith("| learned | random")][0]
    assert float(line.split("|")[-3]) < 0.01, line
    line = [l for l in text.splitlines() if l.startswith("| learned | rule")][0]
    assert float(line.split("|")[-3]) > 0.05, line
    assert abs(sa.binom_two_sided(5, 10) - 1.0) < 1e-9 and sa.binom_two_sided(0, 10) < 0.003
    assert sa.holm([0.01, 0.04, 0.03]) == [0.03, 0.06, 0.06]
    lo, hi = sa.wilson(8, 10)
    assert 0.45 < lo < 0.5 and 0.9 < hi < 0.97
    print("PASS study statistics")


def test_cli_end_to_end():
    rng = np.random.default_rng(7)
    with tempfile.TemporaryDirectory() as d:
        for i, game in enumerate(["synthetic-a"] * 4 + ["synthetic-b"] * 2):
            meta, rows = make_session(4, rng, game=game)
            with open(os.path.join(d, f"s{i}.jsonl"), "w") as f:
                f.write(json.dumps({"meta": meta}) + "\n")
                for r in rows:
                    f.write(json.dumps(r, separators=(",", ":")) + "\n")
        run = lambda *a: subprocess.run([sys.executable, *a], cwd=HERE, capture_output=True, text=True)
        r = run("train.py", d, "--game", "synthetic-a", "--label-lag", "0.4", "--epochs", "40", "--out", os.path.join(d, "m"))
        assert r.returncode == 0, r.stderr[-800:]
        assert "label lag 0.4" in open(os.path.join(d, "m", "report.md")).read()
        r = run("evaluate.py", d, "--model", os.path.join(d, "m", "autodirector_model.json"), "--game", "synthetic-b",
                "--out", os.path.join(d, "e"))
        assert r.returncode == 0, r.stderr[-800:]
        rep = json.load(open(os.path.join(d, "e", "report.json")))
        assert rep["metrics"]["model_top1"] > 0.4, rep["metrics"]["model_top1"]   # same synthetic "human", other sessions
        r = run("kappa.py", os.path.join(d, "s4.jsonl"), "--vs-model", os.path.join(d, "m", "autodirector_model.json"))
        assert r.returncode == 0 and "kappa=" in r.stdout, r.stderr[-800:]
        r = run("kappa.py", os.path.join(d, "s4.jsonl"), "--vs-rule")
        assert r.returncode == 0 and "kappa=" in r.stdout, r.stderr[-800:]
        r = run("kappa.py", os.path.join(d, "s4.jsonl"), os.path.join(d, "s4.jsonl"))
        assert "kappa=1.000" in r.stdout, r.stdout
        with open(os.path.join(d, "r.csv"), "w", newline="") as f:
            w = csv.writer(f); w.writerow(["participant", "clip", "condition", "rating"])
            for p in range(4):
                for c in range(3):
                    w.writerow([f"p{p}", f"c{c}", "rule", 3]); w.writerow([f"p{p}", f"c{c}", "learned", 4])
        r = run("study_analysis.py", "--ratings", os.path.join(d, "r.csv"), "--out", os.path.join(d, "study.md"))
        assert r.returncode == 0 and "learned" in r.stdout, r.stderr[-800:]
    print("PASS command-line tools end to end")


if __name__ == "__main__":
    test_label_lag()
    test_filter_games()
    test_kappa()
    test_study_stats()
    test_cli_end_to_end()

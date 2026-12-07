"""Sanity tests: gradient correctness, JSON round trip, and parity vectors for the C# implementation.
    python test_pipeline.py
"""
import json
import os
import numpy as np

from autodirector_ml.model import RankMLP
from autodirector_ml.schema import D, encode_tick
from autodirector_ml.switching import SwitchController


def test_gradients():
    rng = np.random.default_rng(0)
    net = RankMLP(hidden=(7, 5), seed=1)
    for i in range(len(net.W)):                 # float64 for a clean numeric check (the last bias has a true gradient of 0: softmax is shift-invariant)
        net.W[i] = net.W[i].astype(np.float64)
        net.b[i] = (rng.standard_normal(net.b[i].shape) * 0.1).astype(np.float64)
    X = rng.standard_normal((6, 4, D)).astype(np.float64)
    y = rng.integers(0, 4, 6)
    _, gW, gb = net.loss_and_grads(X, y, l2=1e-3, label_smoothing=0.05)
    worst = 0.0
    eps = 1e-6
    for params, grads in ((net.W, gW), (net.b, gb)):
        for p, g in zip(params, grads):
            it = np.nditer(p, flags=["multi_index"])
            for _ in it:
                idx = it.multi_index
                old = p[idx]
                p[idx] = old + eps; lp, _, _ = net.loss_and_grads(X, y, 1e-3, 0.05)
                p[idx] = old - eps; lm, _, _ = net.loss_and_grads(X, y, 1e-3, 0.05)
                p[idx] = old
                num = (lp - lm) / (2 * eps)
                worst = max(worst, abs(num - g[idx]) / max(1e-3, abs(num) + abs(g[idx])))
    assert worst < 1e-4, f"gradient mismatch {worst}"
    print(f"PASS gradient check (worst relative error {worst:.2e})")


def test_roundtrip_and_parity_vectors(out="parity_cases.json"):
    rng = np.random.default_rng(3)
    net = RankMLP(hidden=(16, 8), seed=5)
    for i in range(len(net.b)):
        net.b[i] = (rng.standard_normal(net.b[i].shape) * 0.2).astype(np.float32)
    net2 = RankMLP.from_json(net.to_json())
    X = rng.random((5, 4, D)).astype(np.float32)
    assert np.allclose(net.logits(X), net2.logits(X), atol=1e-6)
    print("PASS json round trip")
    cases = []
    evs = ["None", "SpeakerChanged", "Hit", "Teleport", "Interaction"]
    for k in range(25):
        cams = [{"inFrustum": float(rng.integers(0, 2)), "framing": float(rng.random()), "occluded": float(rng.integers(0, 2)),
                 "dist": float(rng.random() * 40), "subjectsInView": float(rng.random()), "speed": float(rng.random() * 12)}
                for _ in range(4)]
        ctx = {"ev": evs[k % len(evs)], "evStrength": float(rng.random()), "sinceEvent": float(rng.random() * 6) if k % 5 else -1.0,
               "playerSpeed": float(rng.random() * 8)}
        x = encode_tick(cams, ctx)
        cases.append({"cams": cams, "ctx": ctx, "logits": net.logits(x[None])[0].tolist(), "probs": net.predict_proba(x[None])[0].tolist()})
    json.dump({"model": json.loads(net.to_json()), "cases": cases}, open(out, "w"))
    print(f"wrote {out} ({len(cases)} cases) for the C# parity test")


def test_switcher_mirror():
    s = SwitchController(start=0, now=0.0)
    assert not s.update(1.0, np.array([0.3, 0.9, 0.2, 0.1]), False)
    assert s.update(3.0, np.array([0.3, 0.9, 0.2, 0.1]), False) and s.current == 1
    print("PASS switcher mirror")


if __name__ == "__main__":
    test_gradients()
    test_roundtrip_and_parity_vectors()
    test_switcher_mirror()

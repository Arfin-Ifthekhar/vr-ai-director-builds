"""Assignment 3, part 3: initial tests of the director plan on the pilot data.

    python director_eval.py PILOT_DIR --out eval_a3

Question answered: with the data we have today (4 Karting sessions, one labeller), can we already tell the
rule-based, learned and hybrid directors apart? Leave-one-session-out (LOSO), because neighbouring ticks of one
session are almost identical, so any random split would leak.

Methods (all produce 4 camera scores per tick; the SAME SwitchController then turns scores into cuts):
  random            uniform
  majority          camera the human used most in the training sessions
  rule              the C# RuleBasedDirector's own logged scores
  learned           RankMLP on the 19 logged features (what ships today)
  learned+          RankMLP on those 19 + the extra exhaustive-telemetry features (kart speeds, distances, recent events)
  hybrid            0.5 * rule score + 0.5 * learned+ probability, and a forced cut right after a strong event
                    towards the camera the human chose most often after that event type in the training sessions
"""
import argparse, glob, json, os, time
import numpy as np

from autodirector_ml.data import load_session, apply_label_lag
from autodirector_ml.model import RankMLP, softmax
from autodirector_ml.schema import KINDS, EVENT_TYPES, D
from autodirector_ml.switching import SwitchController, learned_force, stream_stats

EXTRA = ["nearest_kart_dist", "max_kart_speed", "events_last10s", "since_event_norm"]


def raw_rows(path):
    rows = [json.loads(l) for l in open(path, encoding="utf-8") if l.strip()]
    return [r for r in rows if "t" in r and r.get("cams") and "chosen" in r]


def extra_features(rows):
    """Per-tick shared features computed from what the exhaustive telemetry also records (positions -> speeds, distances)."""
    out, prev, ev_times = [], {}, []
    for i, r in enumerate(rows):
        t = r["t"]
        subs = r["subjects"]
        pl = next((s for s in subs if s["id"] == "player"), subs[0])["pos"]
        d = [np.linalg.norm(np.subtract(s["pos"], pl)) for s in subs if s["id"] != "player"]
        speeds = []
        for s in subs:
            if s["id"] in prev:
                pt, pp = prev[s["id"]]
                if t > pt:
                    speeds.append(np.linalg.norm(np.subtract(s["pos"], pp)) / (t - pt))
            prev[s["id"]] = (t, s["pos"])
        if r["events"]:
            ev_times.append(t)
        n10 = sum(1 for e in ev_times if t - e <= 10.0)
        since = r["ctx"].get("sinceEvent", -1.0)
        out.append([min(min(d) if d else 30.0, 30.0) / 30.0, min(max(speeds) if speeds else 0.0, 20.0) / 20.0,
                    min(n10, 5) / 5.0, 0.0 if since < 0 else min(since, 10.0) / 10.0])
    return np.array(out, dtype=np.float32)


def build(path, lag):
    s = load_session(path)                       # X (N,4,19), y, source, ev, since_event, rule_scores
    rows = raw_rows(path)
    assert len(rows) == len(s), (len(rows), len(s))
    ex = extra_features(rows)
    s_ev_now = np.array([bool(r['events']) for r in rows])
    X2 = np.concatenate([s.X, np.repeat(ex[:, None, :], 4, axis=1), s.rule_scores[:, :, None]], axis=2)
    s.X2 = X2
    s.ex = ex
    s.ev_now = s_ev_now
    # label lag: pair features at t with the label at t+lag, keep only human-labelled (manual) ticks
    j = np.searchsorted(s.t, s.t + (lag - 1e-3), side="left")
    ok = j < len(s.t)
    keep = ok & (s.source[np.minimum(j, len(s.t) - 1)] == "manual")
    idx = np.where(keep)[0]
    s.sel = idx
    s.lab = s.y[j[idx]]
    return s


def train_net(Xs, ys, dim, seed, epochs=60):
    X = np.concatenate(Xs); y = np.concatenate(ys)
    net = RankMLP(dim, hidden=(16,), seed=seed)
    net.fit(X, y, epochs=epochs, lr=3e-3, l2=1e-3, patience=10 ** 6, verbose=False, class_balance=True, seed=seed)
    return net


def bal_acc(y, p):
    cls = [c for c in range(4) if (y == c).any()]
    return float(np.mean([(p[y == c] == c).mean() for c in cls])) if cls else float("nan")


def event_table(train):
    """For each event type: the camera the human had on screen 0.4-3 s after it (most frequent), from training sessions."""
    cnt = {e: np.zeros(4) for e in EVENT_TYPES}
    for s in train:
        for k, i in enumerate(s.sel):
            if s.ev[i] in cnt and 0 <= s.since_event[i] <= 3.0:
                cnt[s.ev[i]][s.lab[k]] += 1
    return {e: int(np.argmax(c)) for e, c in cnt.items() if c.sum() > 0}


def run_fold(test, train, seed):
    sel = test.sel
    y = test.lab
    t = test.t[sel]
    out = {}
    rng = np.random.default_rng(seed)
    prior = np.bincount(np.concatenate([s.lab for s in train]), minlength=4)
    probs = {}
    probs["random"] = rng.dirichlet(np.ones(4), size=len(sel))
    probs["majority"] = np.tile(np.eye(4)[np.argmax(prior)] * 0.97 + 0.0075, (len(sel), 1))
    probs["rule"] = test.rule_scores[sel] / np.maximum(test.rule_scores[sel].sum(1, keepdims=True), 1e-6)
    n1 = train_net([s.X[s.sel] for s in train], [s.lab for s in train], D, seed)
    probs["learned"] = n1.predict_proba(test.X[sel])
    D2 = test.X2.shape[2]
    n2 = train_net([s.X2[s.sel] for s in train], [s.lab for s in train], D2, seed)
    probs["learned+"] = n2.predict_proba(test.X2[sel])
    probs["hybrid"] = 0.5 * probs["rule"] + 0.5 * probs["learned+"]
    table = event_table(train)
    for name, pr in probs.items():
        sc = SwitchController(start=int(y[0]), now=float(t[0]))
        shown = np.empty(len(sel), dtype=np.int64)
        for k in range(len(sel)):
            force = False
            if name == "hybrid":
                e = test.ev[sel[k]]; st = test.event_strength[sel[k]]; se = test.since_event[sel[k]]
                if e in table and st >= 0.7 and 0 <= se <= 0.4 and table[e] != sc.current:
                    pr = pr.copy() if k == 0 else pr
                    pr[k] = np.eye(4)[table[e]] * 0.6 + pr[k] * 0.4
                    force = True
            else:
                force = name in ("learned", "learned+") and learned_force(test.event_strength[sel[k]], test.since_event[sel[k]], pr[k], sc.current)
            sc.update(float(t[k]), pr[k], force)
            shown[k] = sc.current
        st = stream_stats(t, shown)
        ll = float(-np.log(np.clip(pr[np.arange(len(y)), y], 1e-3, 1)).mean()) if name != "random" else float("nan")
        out[name] = dict(tick_acc=float((pr.argmax(1) == y).mean()), tick_bal=bal_acc(y, pr.argmax(1)),
                         stream_acc=float((shown == y).mean()), stream_bal=bal_acc(y, shown),
                         cuts_per_min=st["cuts_per_min"], mean_shot_s=st["mean_shot_s"], logloss=ll, shown=shown.tolist(), pred=pr.argmax(1).tolist())
    hs = stream_stats(t, y)
    out["human"] = dict(cuts_per_min=hs["cuts_per_min"], mean_shot_s=hs["mean_shot_s"])
    return out


def main():
    ap = argparse.ArgumentParser(); ap.add_argument("data"); ap.add_argument("--out", default="eval_a3"); ap.add_argument("--lag", type=float, default=0.4)
    a = ap.parse_args(); os.makedirs(a.out, exist_ok=True)
    files = sorted(glob.glob(os.path.join(a.data, "session_*.jsonl")))
    S = [build(f, a.lag) for f in files]
    S = [s for s in S if len(s.sel) > 50]
    names = [s.name for s in S]
    methods = ["random", "majority", "rule", "learned", "learned+", "hybrid"]
    res = {m: [] for m in methods + ["human"]}
    detail = []
    for k, test in enumerate(S):
        train = [s for j, s in enumerate(S) if j != k]
        seeds = []
        for seed in range(3):
            seeds.append(run_fold(test, train, seed))
        agg = {}
        for m in methods + ["human"]:
            agg[m] = {key: float(np.mean([sd[m][key] for sd in seeds])) for key in seeds[0][m] if key not in ("shown", "pred")}
            agg[m]["n"] = int(len(test.sel))
            res[m].append(agg[m])
        agg["_shown_seed0"] = {m: seeds[0][m]["shown"] for m in methods}
        agg["_t"] = test.t[test.sel].tolist(); agg["_human"] = test.lab.tolist()
        agg["_events"] = [float(test.t[i]) for i in range(len(test.t)) if test.ev_now[i]]
        agg["session"] = test.name
        detail.append(agg)
    # pooled (weighted by ticks)
    pooled = {}
    for m in methods + ["human"]:
        w = np.array([r["n"] for r in res[m]], float)
        pooled[m] = {key: float(np.average([r[key] for r in res[m]], weights=w)) for key in res[m][0] if key not in ("n",) and not np.isnan([r[key] for r in res[m]]).any()}
    macro = {m: {key: float(np.nanmean([r[key] for r in res[m]])) for key in res[m][0] if key != "n"} for m in methods + ["human"]}
    # event response of the human (overtakes)
    resp = []
    for s in S:
        t = s.t; man = (s.source == "manual")
        ev_t = [t[i] for i in range(len(t)) if s.ev_now[i]]
        sw_t = [t[i] for i in range(1, len(t)) if man[i] and man[i - 1] and s.y[i] != s.y[i - 1]]
        ev_t_man = [e for e in ev_t if man[np.searchsorted(t, e)]]
        n_with = sum(1 for e in ev_t_man if any(0 <= w - e <= 3.0 for w in sw_t))
        ev_t = ev_t_man
        manual_time = float(man.sum() * 0.1)
        resp.append(dict(session=s.name, events=len(ev_t), switches=len(sw_t), manual_s=manual_time, events_with_switch_in_3s=n_with,
                         expected_by_chance=len(ev_t) * min(1.0, len(sw_t) * 3.0 / max(manual_time, 1))))
    # decision-loop timing (python, this machine)
    net = train_net([S[0].X2[S[0].sel]], [S[0].lab], S[0].X2.shape[2], 0, epochs=5)
    x = S[0].X2[:1]; t0 = time.perf_counter()
    for _ in range(2000): net.predict_proba(x)
    py_us = (time.perf_counter() - t0) / 2000 * 1e6
    json.dump(dict(sessions=names, per_fold=res, pooled=pooled, macro=macro, event_response=resp, python_forward_us=py_us, extra_features=EXTRA, lag=a.lag),
              open(os.path.join(a.out, "results.json"), "w"), indent=1)
    json.dump(detail, open(os.path.join(a.out, "detail.json"), "w"))
    print(json.dumps(pooled, indent=1)); print(json.dumps(resp, indent=1)); print("forward us", py_us)


if __name__ == "__main__":
    main()

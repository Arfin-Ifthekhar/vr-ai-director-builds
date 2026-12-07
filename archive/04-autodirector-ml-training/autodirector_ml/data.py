"""Load AutoDirector JSONL sessions into arrays."""
import glob
import json
import os
from dataclasses import dataclass

import numpy as np

from .schema import KINDS, encode_tick


@dataclass
class Session:
    name: str
    t: np.ndarray            # (N,) seconds
    X: np.ndarray            # (N, 4, D) float32 encoded features
    y: np.ndarray            # (N,) int label (index of chosen camera)
    source: np.ndarray       # (N,) str: "manual" | "rule" | "model"
    ev: np.ndarray           # (N,) str: last event type or "None"
    since_event: np.ndarray  # (N,) float, -1 if none
    event_strength: np.ndarray
    rule_scores: np.ndarray  # (N, 4) logged rule-based scores (NaN if missing)
    game: str = "unknown"

    def __len__(self):
        return len(self.y)

    def subset(self, mask):
        return Session(self.name, self.t[mask], self.X[mask], self.y[mask], self.source[mask], self.ev[mask],
                       self.since_event[mask], self.event_strength[mask], self.rule_scores[mask], self.game)


def load_session(path):
    t, X, y, src, ev, since, strength, rules = [], [], [], [], [], [], [], []
    game = "unknown"
    with open(path, "r", encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                row = json.loads(line)
            except json.JSONDecodeError:
                continue  # a truncated last line (e.g. crash) is fine
            if "meta" in row:
                game = row["meta"].get("game", "unknown")
                continue
            cams, ctx = row.get("cams"), row.get("ctx")
            if not cams or len(cams) != 4 or ctx is None or "chosen" not in row:
                continue
            t.append(row["t"])
            X.append(encode_tick(cams, ctx))
            y.append(KINDS.index(row["chosen"]))
            src.append(row.get("source", "rule"))
            ev.append(ctx.get("ev", "None"))
            since.append(ctx.get("sinceEvent", -1.0))
            strength.append(ctx.get("evStrength", 0.0))
            rules.append([c.get("score", np.nan) for c in cams])
    if not t:
        raise ValueError(f"No usable rows in {path}")
    return Session(os.path.basename(path), np.array(t, dtype=np.float32), np.stack(X), np.array(y, dtype=np.int64),
                   np.array(src), np.array(ev), np.array(since, dtype=np.float32),
                   np.array(strength, dtype=np.float32), np.array(rules, dtype=np.float32), game)


def load_sessions(paths_or_dirs):
    files = []
    for p in paths_or_dirs:
        if os.path.isdir(p):
            files += sorted(glob.glob(os.path.join(p, "*.jsonl")))
        else:
            files.append(p)
    if not files:
        raise FileNotFoundError("No .jsonl session files found")
    return [load_session(f) for f in files]


def label_mask(session, sources=("manual",)):
    return np.isin(session.source, list(sources))


def split_sessions(sessions, val_frac=0.15, test_frac=0.15, sources=("manual",)):
    """Split by SESSION when there are >= 3 sessions (no leakage between neighbouring ticks).
    With fewer sessions, fall back to a chronological block split inside each session (still no shuffling)."""
    labelled = [(s, label_mask(s, sources)) for s in sessions]
    labelled = [(s.subset(m), m) for s, m in labelled if m.sum() > 0]
    sess = [s for s, _ in labelled]
    if len(sess) >= 3:
        n_test = max(1, round(len(sess) * test_frac))
        n_val = max(1, round(len(sess) * val_frac))
        test, val, train = sess[-n_test:], sess[-n_test - n_val:-n_test], sess[:-n_test - n_val]
        mode = "by-session"
    else:
        train, val, test = [], [], []
        for s in sess:
            n = len(s)
            a, b = int(n * (1 - val_frac - test_frac)), int(n * (1 - test_frac))
            idx = np.arange(n)
            train.append(s.subset(idx < a))
            val.append(s.subset((idx >= a) & (idx < b)))
            test.append(s.subset(idx >= b))
        mode = "chronological-blocks"
    return train, val, test, mode


def stack(sessions):
    X = np.concatenate([s.X for s in sessions])
    y = np.concatenate([s.y for s in sessions])
    return X, y


def apply_label_lag(session, lag):
    """A human reacts to what they SAW about `lag` seconds ago, so the label typed at time t belongs to the
    situation at t - lag. We pair the features at time t with the label at time t + lag. Ticks in the last `lag`
    seconds have no label yet and are dropped. lag <= 0 returns the session unchanged."""
    if lag <= 0 or len(session) == 0:
        return session
    j = np.searchsorted(session.t, session.t + (lag - 1e-3), side="left")  # 1 ms tolerance for float rounding
    ok = j < len(session.t)
    if not ok.any():
        raise ValueError(f"label lag {lag}s is longer than session {session.name}")
    out = session.subset(ok)
    out.y = session.y[j[ok]]
    out.source = session.source[j[ok]]
    return out


def filter_games(sessions, include=None, exclude=None):
    """Keep sessions whose meta 'game' is in `include` (if given) and not in `exclude`. Both are comma separated strings or lists."""
    def as_set(v):
        if not v:
            return None
        return set(x.strip() for x in (v.split(",") if isinstance(v, str) else v) if x.strip())
    inc, exc = as_set(include), as_set(exclude) or set()
    return [s for s in sessions if (inc is None or s.game in inc) and s.game not in exc]

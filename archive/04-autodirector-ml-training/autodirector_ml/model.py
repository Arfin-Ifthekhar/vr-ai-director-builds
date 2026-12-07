"""A small ranking MLP in plain numpy (no torch needed), with manual backprop and Adam.

Each camera gets a score from the same network; a softmax over the 4 cameras gives P(human picks this camera).
"""
import json

import numpy as np

from .schema import D, FEATURE_NAMES, KINDS


def softmax(z):
    z = z - z.max(axis=1, keepdims=True)
    e = np.exp(z)
    return e / e.sum(axis=1, keepdims=True)


class RankMLP:
    def __init__(self, in_dim=D, hidden=(32, 16), seed=0):
        rng = np.random.default_rng(seed)
        sizes = [in_dim, *hidden, 1]
        self.W = [(rng.standard_normal((a, b)) * np.sqrt(2.0 / a)).astype(np.float32) for a, b in zip(sizes[:-1], sizes[1:])]
        self.b = [np.zeros(b, dtype=np.float32) for b in sizes[1:]]

    # -- inference -----------------------------------------------------------------------------
    def logits(self, X):
        """X: (N, 4, D) -> (N, 4)"""
        n = X.shape[0]
        h = X.reshape(n * 4, -1).astype(np.float32)
        for i, (W, b) in enumerate(zip(self.W, self.b)):
            h = h @ W + b
            if i < len(self.W) - 1:
                h = np.maximum(h, 0.0)
        return h.reshape(n, 4)

    def predict_proba(self, X):
        return softmax(self.logits(X))

    # -- training ------------------------------------------------------------------------------
    def loss_and_grads(self, X, y, l2=1e-4, label_smoothing=0.05, sample_weight=None):
        n = X.shape[0]
        h = X.reshape(n * 4, -1).astype(np.float32)
        acts, pre = [h], []
        for i, (W, b) in enumerate(zip(self.W, self.b)):
            z = h @ W + b
            pre.append(z)
            h = np.maximum(z, 0.0) if i < len(self.W) - 1 else z
            acts.append(h)
        logits = h.reshape(n, 4)
        p = softmax(logits)

        target = np.full((n, 4), label_smoothing / 4.0, dtype=np.float32)
        target[np.arange(n), y] += 1.0 - label_smoothing
        w = np.ones(n, dtype=np.float32) if sample_weight is None else sample_weight.astype(np.float32)
        wsum = w.sum()

        ce = -(target * np.log(p + 1e-9)).sum(axis=1)
        loss = float((w * ce).sum() / wsum) + 0.5 * l2 * sum(float((W ** 2).sum()) for W in self.W)

        dlog = ((p - target) * w[:, None] / wsum).reshape(n * 4, 1)
        gW, gb = [None] * len(self.W), [None] * len(self.W)
        d = dlog
        for i in reversed(range(len(self.W))):
            gW[i] = acts[i].T @ d + l2 * self.W[i]
            gb[i] = d.sum(axis=0)
            if i > 0:
                d = (d @ self.W[i].T) * (pre[i - 1] > 0)
        return loss, gW, gb

    def fit(self, Xtr, ytr, Xva=None, yva=None, epochs=200, batch=512, lr=3e-3, l2=1e-4, label_smoothing=0.05,
            patience=25, seed=0, verbose=True, class_balance=False):
        rng = np.random.default_rng(seed)
        m = [np.zeros_like(p) for p in self.W + self.b]
        v = [np.zeros_like(p) for p in self.W + self.b]
        step, best, best_state, bad = 0, np.inf, None, 0
        weights = None
        if class_balance:
            counts = np.bincount(ytr, minlength=4).astype(np.float32)
            weights = (len(ytr) / (4.0 * np.maximum(counts, 1.0)))[ytr]
        history = []
        for ep in range(1, epochs + 1):
            order = rng.permutation(len(ytr))
            for s in range(0, len(order), batch):
                idx = order[s:s + batch]
                _, gW, gb = self.loss_and_grads(Xtr[idx], ytr[idx], l2, label_smoothing,
                                                None if weights is None else weights[idx])
                step += 1
                params, grads = self.W + self.b, gW + gb
                for k, (p, g) in enumerate(zip(params, grads)):
                    m[k] = 0.9 * m[k] + 0.1 * g
                    v[k] = 0.999 * v[k] + 0.001 * g * g
                    mh, vh = m[k] / (1 - 0.9 ** step), v[k] / (1 - 0.999 ** step)
                    p -= (lr * mh / (np.sqrt(vh) + 1e-8)).astype(np.float32)
            tr_loss = self.eval_loss(Xtr, ytr)
            if Xva is not None and len(yva):
                va_loss = self.eval_loss(Xva, yva)
                va_acc = float((self.logits(Xva).argmax(1) == yva).mean())
            else:
                va_loss, va_acc = tr_loss, float("nan")
            history.append((ep, tr_loss, va_loss, va_acc))
            if verbose and (ep % 10 == 0 or ep == 1):
                print(f"epoch {ep:3d}  train loss {tr_loss:.4f}  val loss {va_loss:.4f}  val acc {va_acc:.3f}")
            if va_loss < best - 1e-5:
                best, bad = va_loss, 0
                best_state = ([w.copy() for w in self.W], [b.copy() for b in self.b])
            else:
                bad += 1
                if bad >= patience:
                    if verbose:
                        print(f"early stop at epoch {ep} (best val loss {best:.4f})")
                    break
        if best_state is not None:
            self.W, self.b = best_state
        return history

    def eval_loss(self, X, y):
        p = self.predict_proba(X)
        return float(-np.log(p[np.arange(len(y)), y] + 1e-9).mean())

    # -- export --------------------------------------------------------------------------------
    def to_json(self, extra=None):
        layers = []
        for i, (W, b) in enumerate(zip(self.W, self.b)):
            layers.append({
                "inDim": int(W.shape[0]), "outDim": int(W.shape[1]),
                "activation": "relu" if i < len(self.W) - 1 else "none",
                "w": [float(x) for x in W.flatten()],   # row-major [in][out]
                "b": [float(x) for x in b],
            })
        obj = {"schema": "autodirector-model-v1", "inputDim": int(self.W[0].shape[0]),
               "features": FEATURE_NAMES, "kinds": KINDS, "layers": layers}
        if extra:
            obj.update(extra)
        return json.dumps(obj)

    @staticmethod
    def from_json(text):
        obj = json.loads(text)
        net = RankMLP(obj["inputDim"], hidden=tuple(l["outDim"] for l in obj["layers"][:-1]))
        net.W = [np.array(l["w"], dtype=np.float32).reshape(l["inDim"], l["outDim"]) for l in obj["layers"]]
        net.b = [np.array(l["b"], dtype=np.float32) for l in obj["layers"]]
        return net

"""Turn the training, evaluation, kappa and viewer-study outputs into one demo summary (Markdown + HTML).

    python demo_report.py --train model_out/report.json [--eval eval_out/report.json] [--kappa kappa.json]
                          [--study study_report.md] [--title TEXT] --out demo_summary

Writes demo_summary.md and demo_summary.html. The HTML is one self-contained file: inline CSS and inline SVG, no
scripts, no external fonts or images. Every piece of text taken from the inputs is escaped. Optional inputs that are
not given are skipped. If info.synthetic is true, a warning box says the results only validate the pipeline.
Numbers are copied from the report files; nothing is recomputed here.
"""
import argparse
import html
import json
import math
import os
import re
import sys

from autodirector_ml.schema import EVENT_TYPES, KINDS


class InputError(Exception):
    pass


CSS = """
:root {
  --bg: #f7f7f5; --fg: #1d1f24; --muted: #5b6170; --card: #ffffff; --line: #d9dce3;
  --accent: #2357c6; --base: #aab1bf; --track: #e6e9ef;
  --warn-bg: #fff3cd; --warn-fg: #4a3700; --warn-line: #c98a00;
}
@media (prefers-color-scheme: dark) {
  :root:not([data-theme="light"]) {
    --bg: #14161b; --fg: #e7e9ee; --muted: #a2a8b5; --card: #1c1f26; --line: #353a45;
    --accent: #7aa2ff; --base: #5a6172; --track: #2a2e38;
    --warn-bg: #3a2e0b; --warn-fg: #ffe9a8; --warn-line: #e0a800;
  }
}
:root[data-theme="dark"] {
  --bg: #14161b; --fg: #e7e9ee; --muted: #a2a8b5; --card: #1c1f26; --line: #353a45;
  --accent: #7aa2ff; --base: #5a6172; --track: #2a2e38;
  --warn-bg: #3a2e0b; --warn-fg: #ffe9a8; --warn-line: #e0a800;
}
* { box-sizing: border-box; }
body { margin: 0; background: var(--bg); color: var(--fg);
       font: 16px/1.55 system-ui, -apple-system, "Segoe UI", Roboto, Helvetica, Arial, sans-serif; }
main { max-width: 880px; margin: 0 auto; padding: 24px 16px 64px; }
h1 { font-size: 1.7rem; margin: 0 0 .5rem; line-height: 1.25; overflow-wrap: anywhere; }
h2 { font-size: 1.2rem; margin: 2rem 0 .6rem; padding-bottom: .3rem; border-bottom: 1px solid var(--line); }
h3 { font-size: 1.05rem; margin: 1.5rem 0 .4rem; }
h4 { font-size: 1rem; margin: 1.2rem 0 .3rem; }
p { margin: .5rem 0; overflow-wrap: anywhere; }
.warning { border: 2px solid var(--warn-line); background: var(--warn-bg); color: var(--warn-fg);
           border-radius: 8px; padding: 12px 14px; margin: 16px 0; }
.table-wrap { overflow-x: auto; margin: .6rem 0; border: 1px solid var(--line); border-radius: 6px;
              background: var(--card); }
table { border-collapse: collapse; width: 100%; font-size: .95rem; }
th, td { padding: 7px 10px; border-bottom: 1px solid var(--line); text-align: left; vertical-align: top; }
th { font-weight: 600; }
th:not(:first-child), td:not(:first-child) { text-align: right; font-variant-numeric: tabular-nums; }
tr:last-child td { border-bottom: 0; }
pre { background: var(--card); border: 1px solid var(--line); border-radius: 6px; padding: 10px 12px;
      overflow-x: auto; font: .85rem/1.45 ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; }
svg { display: block; width: 100%; max-width: 620px; height: auto; margin: .6rem 0; }
.bar-track { fill: var(--track); }
.bar-base { fill: var(--base); }
.bar-model { fill: var(--accent); }
.svg-label, .svg-value { fill: var(--fg); font-family: system-ui, sans-serif; font-size: 16px; }
.svg-value { font-weight: 600; font-variant-numeric: tabular-nums; }
"""


# ---------------------------------------------------------------- small helpers

def _missing(x):
    return x is None or (isinstance(x, float) and math.isnan(x))


def pct(x):
    return "n/a" if _missing(x) else f"{100.0 * float(x):.1f}%"


def num(x, nd=1):
    return "n/a" if _missing(x) else f"{float(x):.{nd}f}"


def esc(s):
    return html.escape(str(s), quote=True)


def md_text(s):
    """Keep user text from being read as HTML in the Markdown file."""
    return str(s).replace("<", "&lt;").replace(">", "&gt;")


def kappa_word(k):
    if _missing(k):
        return "n/a"
    if k < 0.2:
        return "poor"
    if k < 0.4:
        return "fair"
    if k < 0.6:
        return "moderate"
    if k < 0.8:
        return "substantial"
    return "near-perfect"


def load_json(path, what):
    try:
        with open(path, encoding="utf-8") as f:
            return json.load(f)
    except OSError as e:
        raise InputError(f"cannot read {what} {path}: {e.strerror or e}")
    except ValueError as e:
        raise InputError(f"{what} {path} is not valid JSON ({e})")


def load_report(path):
    d = load_json(path, "report")
    if not isinstance(d, dict) or not isinstance(d.get("info"), dict) or not isinstance(d.get("metrics"), dict):
        raise InputError(f"{path} is not a train.py or evaluate.py report (needs 'info' and 'metrics')")
    for key in ("random_top1", "most_frequent_top1", "model_top1", "n_test_ticks"):
        if key not in d["metrics"]:
            raise InputError(f"{path}: metrics has no '{key}'")
    return d


def load_kappa(path):
    d = load_json(path, "kappa file")
    if not isinstance(d, dict) or "kappa" not in d:
        raise InputError(f"{path} is not a kappa.py --json file (needs 'kappa')")
    return d


def read_text(path):
    try:
        with open(path, encoding="utf-8") as f:
            return f.read()
    except (OSError, ValueError) as e:
        raise InputError(f"cannot read study file {path}: {e}")


def short_name(path):
    """Last two path parts, so 'model_out/report.json' is not confused with 'eval_out/report.json'."""
    parts = os.path.normpath(path).split(os.sep)
    return "/".join(parts[-2:]) if len(parts) > 1 else path


def baselines(m):
    out = [("random", m["random_top1"]), ("always the most frequent camera", m["most_frequent_top1"])]
    if m.get("rule_based_top1") is not None:
        out.append(("the rule-based director", m["rule_based_top1"]))
    return out


# ---------------------------------------------------------------- text

def summary_paragraph(info, m, einfo, em, has_study, synthetic):
    n = m["n_test_ticks"]
    base = baselines(m)
    best_name, best = max(base, key=lambda kv: kv[1])
    model = m["model_top1"]
    parts = [f"On {n:,} held-out labelled ticks (split mode: {info.get('split_mode', 'unknown')}), "
             f"the learned model chose the same camera as the human director {pct(model)} of the time."]
    parts.append("For comparison: " + "; ".join(f"{pct(v)} for {k}" for k, v in base) + ".")
    diff = model - best
    if diff >= 0.02:
        parts.append(f"That is {100 * diff:.1f} percentage points above the best baseline ({best_name}).")
    elif diff > 0:
        parts.append(f"That is only {100 * diff:.1f} percentage points above the best baseline ({best_name}), "
                     "a small margin.")
    else:
        parts.append(f"It does not beat the best baseline ({best_name}) on this data.")
    ss = m.get("stream_sim", {})
    if "model_with_switcher" in ss and "human" in ss:
        sm, hu = ss["model_with_switcher"], ss["human"]
        parts.append(f"After the anti-flicker switcher, the model's stream cuts {num(sm['cuts_per_min'])} times a minute "
                     f"with an average shot of {num(sm['mean_shot_s'])} s; the human director cuts "
                     f"{num(hu['cuts_per_min'])} times a minute with an average shot of {num(hu['mean_shot_s'])} s.")
    if em:
        eb_name, eb = max(baselines(em), key=lambda kv: kv[1])
        parts.append(f"On external sessions not used for training ({em['n_test_ticks']:,} labelled ticks), the "
                     f"evaluated model agreed with the human {pct(em['model_top1'])} of the time, against "
                     f"{pct(eb)} for {eb_name}.")
    if synthetic:
        parts.append("The data is synthetic, so these numbers only show that the pipeline runs. They say nothing "
                     "about real viewers.")
    elif has_study:
        parts.append("Agreement with recorded choices is not the same as viewer preference; the viewer study below "
                     "measures that.")
    else:
        parts.append("Agreement with recorded choices is not the same as viewer preference, so a viewer study is "
                     "needed before claiming that viewers prefer these cuts.")
    return " ".join(parts)


# ---------------------------------------------------------------- study markdown

def demote_study(md):
    """Nest the study's headings under this report's section heading."""
    out = []
    for ln in md.splitlines():
        if ln.startswith("# "):
            continue                       # the study's own title; this report has its own
        out.append("#" + ln if ln.startswith("#") else ln)
    return "\n".join(out)


def split_row(row):
    return [c.strip() for c in row.strip().strip("|").split("|")]


def is_separator(row):
    cells = split_row(row)
    return bool(cells) and all(re.fullmatch(r":?-{2,}:?", c) for c in cells if c)


def md_to_html(md):
    lines = md.splitlines()
    out, i = [], 0
    while i < len(lines):
        ln = lines[i].strip()
        if not ln:
            i += 1
            continue
        m = re.match(r"^(#{1,6})\s+(.*)$", ln)
        if m:
            lvl = min(len(m.group(1)), 4)
            out.append(f"<h{lvl}>{esc(m.group(2))}</h{lvl}>")
            i += 1
            continue
        if ln.startswith("|"):
            rows = []
            while i < len(lines) and lines[i].strip().startswith("|"):
                rows.append(lines[i].strip())
                i += 1
            body = [r for r in rows if not is_separator(r)]
            if body:
                out.append(html_table(split_row(body[0]), [split_row(r) for r in body[1:]]))
            continue
        para = [ln]                        # the first line always belongs to this paragraph
        i += 1
        while i < len(lines) and lines[i].strip() and not lines[i].strip().startswith(("|", "#")):
            para.append(lines[i].strip())
            i += 1
        text = esc(" ".join(para))
        out.append("<p>" + re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", text) + "</p>")
    return "\n".join(out)


# ---------------------------------------------------------------- SVG bars

def svg_bars(items, label):
    width, row_h, bar_h = 520, 56, 18
    height = len(items) * row_h
    out = [f'<svg viewBox="0 0 {width} {height}" role="img" aria-label="{esc(label)}">']
    for i, (name, value, is_model) in enumerate(items):
        y = i * row_h
        cls = "bar-model" if is_model else "bar-base"
        w = width * max(0.0, min(1.0, float(value)))
        out.append(f'<text x="0" y="{y + 16}" class="svg-label">{esc(name)}</text>')
        out.append(f'<text x="{width}" y="{y + 16}" text-anchor="end" class="svg-value">{esc(pct(value))}</text>')
        out.append(f'<rect x="0" y="{y + 24}" width="{width}" height="{bar_h}" rx="4" class="bar-track"/>')
        out.append(f'<rect x="0" y="{y + 24}" width="{w:.1f}" height="{bar_h}" rx="4" class="{cls}"/>')
    out.append("</svg>")
    return "".join(out)


def bars_text(items):
    lines = []
    for name, value, _ in items:
        bar = "#" * int(round(20 * max(0.0, min(1.0, float(value)))))
        lines.append(f"{name:<32} {bar:<20} {pct(value)}")
    return lines


# ---------------------------------------------------------------- blocks -> HTML / Markdown

def html_table(headers, rows):
    th = "".join(f"<th>{esc(h)}</th>" for h in headers)
    trs = "".join("<tr>" + "".join(f"<td>{esc(c)}</td>" for c in r) + "</tr>" for r in rows)
    return (f'<div class="table-wrap"><table><thead><tr>{th}</tr></thead>'
            f"<tbody>{trs}</tbody></table></div>")


def render_html(title, blocks):
    body = [f"<h1>{esc(title)}</h1>"]
    for b in blocks:
        kind = b[0]
        if kind == "h":
            body.append(f"<h{b[1]}>{esc(b[2])}</h{b[1]}>")
        elif kind == "p":
            body.append(f"<p>{esc(b[1])}</p>")
        elif kind == "warn":
            body.append(f'<div class="warning" role="note"><strong>{esc(b[1])}</strong> {esc(b[2])}</div>')
        elif kind == "table":
            body.append(html_table(b[1], b[2]))
        elif kind == "bars":
            body.append(svg_bars(b[1], b[2]))
        elif kind == "pre":
            body.append(f"<pre>{esc(b[1])}</pre>")
        elif kind == "md":
            body.append(md_to_html(b[1]))
    return ("<!doctype html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n"
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n"
            f"<title>{esc(title)}</title>\n<style>{CSS}</style>\n</head>\n<body>\n<main>\n"
            + "\n".join(body) + "\n</main>\n</body>\n</html>\n")


def md_table_lines(headers, rows):
    def cell(s):
        return md_text(str(s)).replace("|", "\\|").replace("\n", " ")
    out = ["| " + " | ".join(cell(h) for h in headers) + " |", "|" + "---|" * len(headers)]
    out += ["| " + " | ".join(cell(c) for c in r) + " |" for r in rows]
    return out


def render_md(title, blocks):
    out = [f"# {md_text(title)}", ""]
    for b in blocks:
        kind = b[0]
        if kind == "h":
            out += ["#" * b[1] + " " + md_text(b[2]), ""]
        elif kind == "p":
            out += [md_text(b[1]), ""]
        elif kind == "warn":
            out += [f"> **{md_text(b[1])}** {md_text(b[2])}", ""]
        elif kind == "table":
            out += md_table_lines(b[1], b[2]) + [""]
        elif kind == "bars":
            out += ["```text"] + bars_text(b[1]) + ["```", ""]
        elif kind == "pre":
            out += ["```text", md_text(b[1]), "```", ""]
        elif kind == "md":
            out += [md_text(b[1]).rstrip(), ""]
    return "\n".join(out).rstrip() + "\n"


# ---------------------------------------------------------------- content

def build_blocks(a, train, ev, kappa, study):
    info, m = train["info"], train["metrics"]
    einfo, em = (ev["info"], ev["metrics"]) if ev else ({}, None)
    synthetic = bool(info.get("synthetic")) or bool(einfo.get("synthetic"))

    names = [f"training report ({short_name(a.train)})"]
    if ev:
        names.append(f"evaluation report ({short_name(a.eval)})")
    if kappa is not None:
        names.append(f"kappa ({short_name(a.kappa)})")
    if study is not None:
        names.append(f"viewer study ({short_name(a.study)})")
    B = [("p", "Inputs: " + "; ".join(names) + ".")]
    if synthetic:
        B.append(("warn", "Synthetic data.",
                  "These results only validate the pipeline. The 'human' director in this data is a made-up "
                  "function, so none of the numbers say anything about real viewers."))

    B.append(("h", 2, "Summary"))
    B.append(("p", summary_paragraph(info, m, einfo, em, study is not None, synthetic)))

    # top-1 agreement
    B.append(("h", 2, "Top-1 agreement with the human director"))
    head = ["Method", "Test split (train.py)"] + (["External data (evaluate.py)"] if em else [])

    def agree_row(label, key):
        r = [label, pct(m.get(key))]
        if em:
            r.append(pct(em.get(key)))
        return r

    rows = [agree_row("Random", "random_top1"), agree_row("Always most frequent camera", "most_frequent_top1")]
    if "rule_based_top1" in m or (em and "rule_based_top1" in em):
        rows.append(agree_row("Rule-based director", "rule_based_top1"))
    rows.append(agree_row("Learned model", "model_top1"))
    B.append(("table", head, rows))
    B.append(("p", f"Test ticks: {m['n_test_ticks']:,}. Top-1 agreement is the share of ticks where a method picked "
                   "the same camera as the human label."))
    chart = [("Random", m["random_top1"], False), ("Always most frequent camera", m["most_frequent_top1"], False)]
    if "rule_based_top1" in m:
        chart.append(("Rule-based director", m["rule_based_top1"], False))
    chart.append(("Learned model", m["model_top1"], True))
    B.append(("h", 3, "Chart: top-1 agreement, test split"))
    B.append(("bars", chart, "Top-1 agreement with the human director, test split"))

    # simulated stream
    ss = m.get("stream_sim", {})
    srows = []

    def stream_row(name, d):
        return [name, pct(d.get("agreement_with_human")), num(d.get("cuts_per_min")), num(d.get("mean_shot_s"))]

    if "model_with_switcher" in ss:
        srows.append(stream_row("Learned model", ss["model_with_switcher"]))
    if "rule_with_switcher" in ss:
        srows.append(stream_row("Rule-based director", ss["rule_with_switcher"]))
    if em and "model_with_switcher" in em.get("stream_sim", {}):
        srows.append(stream_row("Learned model, external data", em["stream_sim"]["model_with_switcher"]))
    if "human" in ss:
        srows.append(["Human director", "-", num(ss["human"]["cuts_per_min"]), num(ss["human"]["mean_shot_s"])])
    if srows:
        B.append(("h", 2, "Simulated stream (after the anti-flicker switcher)"))
        B.append(("table", ["Stream", "Agreement with human", "Cuts/min", "Mean shot (s)"], srows))

    # per-event accuracy
    ae = m.get("after_event_top1", {})
    B.append(("h", 2, "Per-event accuracy (3 s after the event)"))
    if ae:
        order = [e for e in EVENT_TYPES if e in ae] + sorted(e for e in ae if e not in EVENT_TYPES)
        erows = [[e, str(ae[e]["ticks"]), pct(ae[e].get("model")), pct(ae[e].get("rule"))] for e in order]
        B.append(("table", ["Event", "Ticks", "Learned model", "Rule-based"], erows))
    else:
        B.append(("p", "No event type had at least 20 labelled ticks in the 3 s after it, so there is no per-event table."))

    # confusion matrix
    cm = m.get("confusion_rows_human_cols_model")
    if cm:
        B.append(("h", 2, "Confusion matrix"))
        B.append(("p", "Rows: what the human chose. Columns: what the model chose. Counts of test ticks."))
        B.append(("table", ["Human / model", *KINDS], [[KINDS[i], *[str(v) for v in row]] for i, row in enumerate(cm)]))

    # kappa
    if kappa is not None:
        k = kappa.get("kappa")
        B.append(("h", 2, "Chance-corrected agreement (Cohen's kappa)"))
        B.append(("p", f"kappa = {num(k, 3)} ({kappa_word(k)}). Rule of thumb: below 0.2 poor, 0.2-0.4 fair, "
                       "0.4-0.6 moderate, 0.6-0.8 substantial, above 0.8 near-perfect."))
        if kappa.get("report"):
            B.append(("pre", str(kappa["report"])))

    # viewer study
    if study is not None:
        B.append(("h", 2, "Viewer study"))
        B.append(("md", demote_study(study)))

    B.append(("p", "Every number here is copied from the report files named above; nothing was recomputed."))
    return B


def main(argv=None):
    ap = argparse.ArgumentParser(description="Write one demo summary (Markdown + HTML) from the training outputs.")
    ap.add_argument("--train", required=True, help="report.json written by train.py")
    ap.add_argument("--eval", default=None, help="report.json written by evaluate.py")
    ap.add_argument("--kappa", default=None, help="kappa.json written by kappa.py --json")
    ap.add_argument("--study", default=None, help="markdown written by study_analysis.py")
    ap.add_argument("--title", default="AutoDirector demo summary")
    ap.add_argument("--out", default="demo_summary", help="base path: writes <out>.md and <out>.html")
    a = ap.parse_args(argv)

    try:
        train = load_report(a.train)
        ev = load_report(a.eval) if a.eval else None
        kappa = load_kappa(a.kappa) if a.kappa else None
        study = read_text(a.study) if a.study else None
    except InputError as e:
        print(f"error: {e}", file=sys.stderr)
        return 2

    blocks = build_blocks(a, train, ev, kappa, study)
    base = re.sub(r"\.(md|html?)$", "", a.out)
    folder = os.path.dirname(os.path.abspath(base))
    os.makedirs(folder, exist_ok=True)
    with open(base + ".md", "w", encoding="utf-8") as f:
        f.write(render_md(a.title, blocks))
    with open(base + ".html", "w", encoding="utf-8") as f:
        f.write(render_html(a.title, blocks))
    print(f"wrote {base}.md and {base}.html")
    return 0


if __name__ == "__main__":
    sys.exit(main())

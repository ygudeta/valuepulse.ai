"""Aggregate a run's records into a Markdown table: accuracy, latency, cost, cost per correct answer."""
import json
import statistics
from collections import defaultdict

from . import config


def _pct(xs, p):
    xs = sorted(xs)
    return xs[min(len(xs) - 1, int(round(p / 100 * (len(xs) - 1))))] if xs else None


def summarize(run_id):
    recs = [json.loads(l) for l in (config.RUNS / run_id / "records.jsonl").read_text().splitlines() if l.strip()]
    groups = defaultdict(list)
    for r in recs:
        groups[(r["model"], r["arm"], r["evidence_track"])].append(r)
    rows = []
    for (model, arm, ev), rs in sorted(groups.items()):
        lat = [r["latency_ms"] for r in rs if r.get("latency_ms") is not None]
        correct = sum(r["ex"] for r in rs)
        cost = sum(r.get("cost_usd") or 0 for r in rs)
        outcomes = defaultdict(int)
        for r in rs:
            outcomes[r["outcome"]] += 1
        rows.append({"model": model, "arm": arm, "evidence": ev, "n": len(rs), "correct": correct,
                     "ex_pct": round(100 * correct / len(rs), 1), "median_ms": statistics.median(lat) if lat else None,
                     "p90_ms": _pct(lat, 90), "cost_usd": round(cost, 4),
                     "cost_per_correct": round(cost / correct, 5) if correct else None, "outcomes": dict(outcomes),
                     "mock": all(r.get("mock") for r in rs)})
    return rows


def markdown(run_id):
    rows = summarize(run_id)
    lines = [f"# Run {run_id}", "",
             "| Model | Arm | Evidence | n | EX % | Median ms | p90 ms | Cost $ | $ / correct | Outcomes |",
             "|---|---|---|---|---|---|---|---|---|---|"]
    for r in rows:
        oc = ", ".join(f"{k} {v}" for k, v in sorted(r["outcomes"].items()))
        lines.append(f"| {r['model']}{' (mock)' if r['mock'] else ''} | {r['arm']} | {r['evidence']} | {r['n']} | {r['ex_pct']} | "
                     f"{r['median_ms']} | {r['p90_ms']} | {r['cost_usd']} | {r['cost_per_correct']} | {oc} |")
    if any(r["mock"] for r in rows):
        lines += ["", "_Mock rows are plumbing checks and are excluded from every published table._"]
    text = "\n".join(lines) + "\n"
    (config.RUNS / run_id / "report.md").write_text(text)
    return text

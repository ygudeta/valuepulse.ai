"""Final results: docs/RESULTS.md, generated only from run records (every number traces to a log line).

SQL (T1/T2): execution accuracy (EX) per model x arm x evidence with 95% bootstrap intervals that resample databases
(cluster bootstrap), paired deltas against C1 on identical questions, cost per correct answer, latency.
Research (T3) and boards (T4): blind cross-graded scores (0-10 overall, required-fact share), time, cost, hangs.
"""
import json
import random
import statistics
from collections import defaultdict

from . import config

ARMS = ("C0", "C1", "C2", "C3", "C4", "C2m", "C3m", "C4m")
ARM_LABEL = {"C0": "schema", "C1": "+ BIRD descriptions", "C2": "+ generic profile", "C3": "+ ValuePulse",
             "C4": "ValuePulse only", "C2m": "C2 size-matched", "C3m": "C3 size-matched", "C4m": "C4 size-matched"}
MODELS = ("claude-haiku-5-5", "gpt-6-luna", "composer-2.5")
SHORT = {"claude-haiku-5-5": "Haiku 5.5", "gpt-6-luna": "GPT-6 Luna", "composer-2.5": "Composer 2.5"}
B = 2000


def _load(path):
    return [json.loads(l) for l in path.read_text().splitlines() if l.strip()] if path.exists() else []


def _cluster_ci(by_db_vals, stat=lambda xs: sum(xs) / len(xs), seed=7):
    """95% interval resampling databases (each keeps its questions)."""
    rng = random.Random(seed)
    dbs = list(by_db_vals)
    sims = []
    for _ in range(B):
        pick = [rng.choice(dbs) for _ in dbs]
        xs = [v for d in pick for v in by_db_vals[d]]
        sims.append(stat(xs))
    sims.sort()
    return sims[int(0.025 * B)], sims[int(0.975 * B) - 1]


def sql_section(run_id):
    recs = [r for r in _load(config.RUNS / run_id / "records.jsonl") if not r.get("mock")]
    if not recs:
        return ["## Text-to-SQL", "", "_No records yet._"]
    cell = defaultdict(dict)  # (model, ev, arm) -> qid -> record
    for r in recs:
        cell[(r["model"], r["evidence_track"], r["arm"])][r["question_id"]] = r
    out = ["## Text-to-SQL (BIRD dev, 125 frozen questions, 11 databases)", "",
           f"{len(recs):,} graded calls. EX = BIRD execution accuracy (official rule: same result set). "
           "Intervals: 95% bootstrap over databases.", ""]
    for ev in ("off", "on"):
        out += [f"### Evidence {ev} {'(primary: no question-specific hints)' if ev == 'off' else '(BIRD hints given)'}", "",
                "| Context | " + " | ".join(SHORT[m] for m in MODELS) + " |", "|---|" + "---|" * len(MODELS)]
        for arm in ARMS:
            row = [f"{arm} {ARM_LABEL[arm]}"]
            for m in MODELS:
                c = cell.get((m, ev, arm), {})
                if not c:
                    row.append("–")
                    continue
                by_db = defaultdict(list)
                for r in c.values():
                    by_db[r["db_id"]].append(r["ex"])
                acc = 100 * sum(r["ex"] for r in c.values()) / len(c)
                lo, hi = _cluster_ci(by_db)
                row.append(f"{acc:.1f}% ({100 * lo:.0f}–{100 * hi:.0f}) n={len(c)}")
            out.append("| " + " | ".join(row) + " |")
        out.append("")
        out += ["Paired gain vs C1 on the same questions (percentage points, 95% CI):", "",
                "| Comparison | " + " | ".join(SHORT[m] for m in MODELS) + " |", "|---|" + "---|" * len(MODELS)]
        for arm in ("C0", "C2", "C3", "C4", "C3m", "C4m"):
            row = [f"{arm} − C1"]
            for m in MODELS:
                a, b = cell.get((m, ev, arm), {}), cell.get((m, ev, "C1"), {})
                common = sorted(set(a) & set(b))
                if not common:
                    row.append("–")
                    continue
                by_db = defaultdict(list)
                for q in common:
                    by_db[a[q]["db_id"]].append(a[q]["ex"] - b[q]["ex"])
                d = 100 * statistics.mean(v for vs in by_db.values() for v in vs)
                lo, hi = _cluster_ci(by_db)
                sig = " *" if lo > 0 or hi < 0 else ""
                row.append(f"{d:+.1f} ({100 * lo:+.0f} to {100 * hi:+.0f}){sig}")
            out.append("| " + " | ".join(row) + " |")
        out += ["", "`*` interval excludes zero.", ""]
    # cost, latency, difficulty (evidence off)
    out += ["### Cost and latency (evidence off)", "",
            "| Model | Context | $ / call | $ / correct | Median s | p90 s |", "|---|---|---|---|---|---|"]
    for m in MODELS:
        for arm in ("C0", "C1", "C2", "C3", "C4"):
            c = list(cell.get((m, "off", arm), {}).values())
            if not c:
                continue
            cost = sum(r.get("cost_usd") or 0 for r in c)
            ok = sum(r["ex"] for r in c)
            lat = sorted((r.get("latency_ms") or 0) / 1000 for r in c)
            out.append(f"| {SHORT[m]} | {arm} | {cost / len(c):.4f} | {cost / ok if ok else float('nan'):.4f} | "
                       f"{statistics.median(lat):.1f} | {lat[int(0.9 * (len(lat) - 1))]:.1f} |")
    out += ["", "### By difficulty (evidence off, EX %)", "",
            "| Model | Context | simple | moderate | challenging |", "|---|---|---|---|---|"]
    for m in MODELS:
        for arm in ("C1", "C3"):
            c = list(cell.get((m, "off", arm), {}).values())
            if not c:
                continue
            parts = []
            for dfc in ("simple", "moderate", "challenging"):
                xs = [r["ex"] for r in c if r["difficulty"] == dfc]
                parts.append(f"{100 * sum(xs) / len(xs):.0f}% (n={len(xs)})" if xs else "–")
            out.append(f"| {SHORT[m]} | {arm} | " + " | ".join(parts) + " |")
    outcomes = defaultdict(int)
    for r in recs:
        outcomes[r["outcome"]] += 1
    out += ["", "Outcomes over all calls: " + ", ".join(f"{k} {v:,}" for k, v in sorted(outcomes.items(), key=lambda x: -x[1])),
            f"Total SQL spend: ${sum(r.get('cost_usd') or 0 for r in recs):.2f}.", ""]
    return out


def tasks_section():
    graded = _load(config.RUNS / "judging/records.jsonl")
    out = ["## Deep research (T3) and PulseBI boards (T4)", "",
           "Exploratory case studies (6 questions, 4 boards, 3 repeats): no significance claims. C1 = plain research "
           "loop with BIRD descriptions; C3 = the same question inside ValuePulse (research mode / dashboard builder) "
           "with every AI component on the model. Graded blind by the two models that did not produce the output.", ""]
    if not graded:
        return out + ["_Not graded yet._"]
    for kind, title in (("research", "Research"), ("board", "Boards")):
        rows = [g for g in graded if g["kind"] == kind]
        if not rows:
            continue
        out += [f"### {title}", "", "| Model | Arm | n | Overall (0–10) | Required facts met | Median s | Hangs/errors | Flagged for review |",
                "|---|---|---|---|---|---|---|---|"]
        for m in MODELS:
            for arm in ("C1", "C3"):
                rs = [g for g in rows if g["model"] == m and g["arm"] == arm]
                if not rs:
                    continue
                ov = [g["overall"] for g in rs if g["overall"] is not None]
                fs = [g["fact_score"] for g in rs if g["fact_score"] is not None]
                secs = sorted(g.get("seconds") or 0 for g in rs)
                errs = sum(1 for g in rs if g.get("error"))
                out.append(f"| {SHORT[m]} | {arm} | {len(rs)} | {statistics.mean(ov):.1f} | {100 * statistics.mean(fs):.0f}% | "
                           f"{statistics.median(secs):.0f} | {errs} | {sum(g['needs_human_review'] for g in rs)} |")
        out.append("")
        per_task = defaultdict(list)
        for g in rows:
            if g["overall"] is not None:
                per_task[(g["task"], g["arm"])].append(g["overall"])
        out += ["Per task (mean overall, all models):", "", "| Task | C1 | C3 |", "|---|---|---|"]
        for t in sorted({k[0] for k in per_task}):
            c1, c3 = per_task.get((t, "C1")), per_task.get((t, "C3"))
            out.append(f"| {t} | {statistics.mean(c1):.1f} | " if c1 else f"| {t} | – | ")
            out[-1] += f"{statistics.mean(c3):.1f} |" if c3 else "– |"
        out.append("")
    out.append(f"Grading spend: ${json.loads((config.RUNS / 'judging/ledger.json').read_text())['spent_usd']:.2f}.")
    return out


RETEST_ARMS = ("C0", "C1", "C2", "C4n", "C4v", "C3n", "C3v")
RETEST_LABEL = {"C0": "schema", "C1": "+ BIRD descriptions", "C2": "+ generic profile",
                "C4n": "ValuePulse, before (control)", "C4v": "ValuePulse + value dictionaries",
                "C3n": "BIRD descriptions + ValuePulse before", "C3v": "BIRD descriptions + ValuePulse + values"}
RETEST_PAIRS = (("C4v", "C4n", "the change itself"), ("C4v", "C1", "ValuePulse alone vs human docs"),
                ("C3v", "C1", "adds on top of human docs"), ("C4v", "C2", "vs generic profile"),
                ("C3v", "C3n", "the change, with BIRD docs"))


def retest_section(run_id="retest-values-2026-11-14"):
    recs = [r for r in _load(config.RUNS / run_id / "records.jsonl") if not r.get("mock")]
    out = ["## Re-test: value dictionaries (pre-registered, fresh questions)", "",
           "125 new BIRD questions (`splits/final2.json`, disjoint from the main study), evidence off. Design and "
           "expectations were written before the run: `docs/retest-plan.md`.", ""]
    if not recs:
        return out + ["_No records yet._"]
    cell = defaultdict(dict)
    for r in recs:
        cell[(r["model"], r["arm"])][r["question_id"]] = r
    out += [f"{len(recs):,} graded calls.", "", "| Context | " + " | ".join(SHORT[m] for m in MODELS) + " |",
            "|---|" + "---|" * len(MODELS)]
    for arm in RETEST_ARMS:
        row = [f"{arm} {RETEST_LABEL[arm]}"]
        for m in MODELS:
            c = cell.get((m, arm), {})
            if not c:
                row.append("–")
                continue
            by_db = defaultdict(list)
            for r in c.values():
                by_db[r["db_id"]].append(r["ex"])
            lo, hi = _cluster_ci(by_db)
            row.append(f"{100 * sum(r['ex'] for r in c.values()) / len(c):.1f}% ({100 * lo:.0f}–{100 * hi:.0f}) n={len(c)}")
        out.append("| " + " | ".join(row) + " |")
    out += ["", "Pre-registered comparisons (paired, same questions; points, 95% CI; `*` excludes zero):", "",
            "| Comparison | Meaning | " + " | ".join(SHORT[m] for m in MODELS) + " |", "|---|---|" + "---|" * len(MODELS)]
    for a_arm, b_arm, meaning in RETEST_PAIRS:
        row = [f"{a_arm} − {b_arm}", meaning]
        for m in MODELS:
            a, b = cell.get((m, a_arm), {}), cell.get((m, b_arm), {})
            common = sorted(set(a) & set(b))
            if not common:
                row.append("–")
                continue
            by_db = defaultdict(list)
            for q in common:
                by_db[a[q]["db_id"]].append(a[q]["ex"] - b[q]["ex"])
            d = 100 * statistics.mean(v for vs in by_db.values() for v in vs)
            lo, hi = _cluster_ci(by_db)
            row.append(f"{d:+.1f} ({100 * lo:+.0f} to {100 * hi:+.0f}){' *' if lo > 0 or hi < 0 else ''}")
        out.append("| " + " | ".join(row) + " |")
    cost = defaultdict(float)
    for r in recs:
        cost[(r["model"], r["arm"])] += r.get("cost_usd") or 0
    out += ["", "Cost per correct answer ($): " + "; ".join(
        f"{SHORT[m]} C1 {cost[(m, 'C1')] / max(1, sum(x['ex'] for x in cell[(m, 'C1')].values())):.4f}, "
        f"C4v {cost[(m, 'C4v')] / max(1, sum(x['ex'] for x in cell[(m, 'C4v')].values())):.4f}" for m in MODELS),
            f"Re-test spend: ${sum(r.get('cost_usd') or 0 for r in recs):.2f}.", ""]
    return out


def write(core_run="core-2026-11-13"):
    lines = ["# ContextLift Bench: results", "",
             "_Generated by `vpbench final` from run records; do not edit by hand. Pilot numbers are in "
             "docs/pilot-results.md._", ""]
    lines += sql_section(core_run) + [""] + retest_section() + [""] + tasks_section()
    path = config.ROOT / "docs/RESULTS.md"
    path.write_text("\n".join(lines) + "\n")
    return path

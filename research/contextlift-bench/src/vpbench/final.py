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
SHORT = {"claude-haiku-5-5": "Haiku 5.5", "gpt-6-luna": "GPT-6 Luna", "composer-2.5": "Composer 2.5",
         "claude-sonnet-5-5": "Sonnet 5.5", "gpt-6.1-sol": "GPT-6.1 Sol"}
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


RETEST2_ARMS = ("C0", "C1", "C2", "C4v", "C4c", "C4p", "C4l")
RETEST2_LABEL = {"C0": "schema", "C1": "+ BIRD descriptions", "C2": "+ generic profile",
                 "C4v": "ValuePulse + values (re-test 1)", "C4c": "rebuilt from profile, classic order",
                 "C4p": "rebuilt, profile first", "C4l": "rebuilt, lean"}
RETEST2_PAIRS = (("C4c", "C4v", "profile-informed generation"), ("C4p", "C4c", "profile first (ordering)"),
                 ("C4l", "C4c", "lean"), ("C4p", "C1", "profile first vs human docs"), ("C4l", "C1", "lean vs human docs"),
                 ("C4p", "C2", "profile first vs generic profile"), ("C4l", "C2", "lean vs generic profile"))


def retest_section(run_id="retest-values-2026-11-14", arms=None, labels=None, pairs=None,
                   title="Re-test: value dictionaries (pre-registered, fresh questions)", split="final2", plan="docs/retest-plan.md"):
    global RETEST_ARMS, RETEST_LABEL, RETEST_PAIRS
    RETEST_ARMS_, RETEST_LABEL_, RETEST_PAIRS_ = arms or RETEST_ARMS, labels or RETEST_LABEL, pairs or RETEST_PAIRS
    recs = [r for r in _load(config.RUNS / run_id / "records.jsonl") if not r.get("mock")]
    out = [f"## {title}", "",
           f"125 new BIRD questions (`splits/{split}.json`, disjoint from the earlier sets), evidence off. Design and "
           f"expectations were written before the run: `{plan}`.", ""]
    if not recs:
        return out + ["_No records yet._"]
    cell = defaultdict(dict)
    for r in recs:
        cell[(r["model"], r["arm"])][r["question_id"]] = r
    out += [f"{len(recs):,} graded calls.", "", "| Context | " + " | ".join(SHORT[m] for m in MODELS) + " |",
            "|---|" + "---|" * len(MODELS)]
    for arm in RETEST_ARMS_:
        row = [f"{arm} {RETEST_LABEL_[arm]}"]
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
    for a_arm, b_arm, meaning in RETEST_PAIRS_:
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
    def cpc(m, a):
        ok = sum(x["ex"] for x in cell.get((m, a), {}).values())
        return f"{a} {cost[(m, a)] / ok:.4f}" if ok else f"{a} –"
    out += ["", "Cost per correct answer ($): " + "; ".join(
        f"{SHORT[m]} " + ", ".join(cpc(m, a) for a in RETEST_ARMS_ if a != "C0") for m in MODELS),
            f"Re-test spend: ${sum(r.get('cost_usd') or 0 for r in recs):.2f}.", ""]
    return out


ALL_MODELS = ("claude-haiku-5-5", "gpt-6-luna", "composer-2.5", "claude-sonnet-5-5", "gpt-6.1-sol")


def retest3_section(small_run="retest2-layout-2026-11-14", large_run="retest3-large-2026-11-14"):
    """Small and large models on the same 125 questions (final3): accuracy, ValuePulse vs profile gaps, cost."""
    recs = [r for run in (small_run, large_run) for r in _load(config.RUNS / run / "records.jsonl") if not r.get("mock")]
    out = ["## Re-test 3: larger models (pre-registered, same questions as re-test 2)", "",
           "Claude Sonnet 5.5 (ValuePulse's production SQL model) and GPT-6.1 Sol, both $2 / $10 per 1M tokens, on the "
           "125 questions of `final3`. Design: `docs/retest3-plan.md`.", ""]
    large = [r for r in recs if r["run_id"] == large_run]
    if not large:
        return out + ["_No records yet._"]
    cell = defaultdict(dict)
    for r in recs:
        cell[(r["model"], r["arm"])][r["question_id"]] = r
    arms = ("C0", "C1", "C2", "C4c", "C4l")
    label = {"C0": "schema", "C1": "+ BIRD descriptions", "C2": "+ generic profile", "C4c": "ValuePulse classic", "C4l": "ValuePulse lean"}
    out += [f"{len(large):,} graded calls for the larger models.", "",
            "| Context | " + " | ".join(SHORT[m] for m in ALL_MODELS) + " |", "|---|" + "---|" * len(ALL_MODELS)]
    for a in arms:
        row = [f"{a} {label[a]}"]
        for m in ALL_MODELS:
            c = cell.get((m, a), {})
            row.append(f"{100 * sum(r['ex'] for r in c.values()) / len(c):.1f}% (n={len(c)})" if c else "–")
        out.append("| " + " | ".join(row) + " |")

    def delta(m, a, b):
        A, Bc = cell.get((m, a), {}), cell.get((m, b), {})
        common = sorted(set(A) & set(Bc))
        if not common:
            return "–"
        by = defaultdict(list)
        for q in common:
            by[A[q]["db_id"]].append(A[q]["ex"] - Bc[q]["ex"])
        d = 100 * statistics.mean(v for vs in by.values() for v in vs)
        lo, hi = _cluster_ci(by)
        return f"{d:+.1f} ({100 * lo:+.0f} to {100 * hi:+.0f}){' *' if lo > 0 or hi < 0 else ''}"
    out += ["", "Paired differences (points, 95% CI; `*` excludes zero):", "",
            "| Comparison | " + " | ".join(SHORT[m] for m in ALL_MODELS) + " |", "|---|" + "---|" * len(ALL_MODELS)]
    for a, b in (("C4l", "C2"), ("C4c", "C2"), ("C4l", "C4c"), ("C4l", "C1"), ("C2", "C1")):
        out.append(f"| {a} − {b} | " + " | ".join(delta(m, a, b) for m in ALL_MODELS) + " |")
    cost = defaultdict(float)
    for r in recs:
        cost[(r["model"], r["arm"])] += r.get("cost_usd") or 0
    out += ["", "Cost per correct answer ($):", "", "| Context | " + " | ".join(SHORT[m] for m in ALL_MODELS) + " |",
            "|---|" + "---|" * len(ALL_MODELS)]
    for a in arms:
        row = []
        for m in ALL_MODELS:
            ok = sum(r["ex"] for r in cell.get((m, a), {}).values())
            row.append(f"{cost[(m, a)] / ok:.4f}" if ok else "–")
        out.append(f"| {a} | " + " | ".join(row) + " |")
    out += ["", f"Larger-model spend: ${sum(r.get('cost_usd') or 0 for r in large):.2f}.", ""]
    return out


def write(core_run="core-2026-11-13"):
    lines = ["# ContextLift Bench: results", "",
             "_Generated by `vpbench final` from run records; do not edit by hand. Pilot numbers are in "
             "docs/pilot-results.md._", ""]
    lines += sql_section(core_run) + [""] + retest_section() + [""]
    lines += retest_section("retest2-layout-2026-11-14", RETEST2_ARMS, RETEST2_LABEL, RETEST2_PAIRS,
                            "Re-test 2: profile-informed generation and layout (pre-registered, fresh questions)",
                            "final3", "docs/retest2-plan.md") + [""] + retest3_section() + [""] + tasks_section()
    path = config.ROOT / "docs/RESULTS.md"
    path.write_text("\n".join(lines) + "\n")
    return path

"""Blind cross-grading of T3 research answers and T4 boards against the reference answers in gold/tasks/.

Each output is graded by the two core models that did NOT produce it (never self-grading). The grader sees the task,
the required facts (or board gates), the traps, the reference figures and the output, but not the model or the arm.
Scores: per fact yes / partial / no (1 / 0.5 / 0), numbers, unsupported claims, abstention, overall 0-10.
A disagreement (overall differs by 3+, or any fact differs by a full point) is flagged for human review.
"""
import json
import re
from pathlib import Path

from . import config, providers
from .ledger import BudgetExceeded, Ledger

CORE = ("claude-haiku-5-5", "gpt-6-luna", "composer-2.5")
REF_CHARS = 9_000
OUT_CHARS = 14_000

SYSTEM = (
    "You grade an analytics deliverable against a reference. Be strict and factual: a fact is met only when the "
    "deliverable states it (or an equivalent) correctly; numbers must match the reference within the stated tolerance "
    "or about 2% when none is stated. Do not reward length or style. Return only the JSON object."
)
SCHEMA = {
    "type": "object",
    "properties": {
        "checks": {"type": "array", "items": {"type": "object", "properties": {
            "check": {"type": "string"}, "met": {"type": "string", "enum": ["yes", "partial", "no"]}, "note": {"type": "string"}},
            "required": ["check", "met", "note"], "additionalProperties": False}},
        "numbers": {"type": "string", "enum": ["all_correct", "mostly_correct", "some_wrong", "mostly_wrong", "no_numbers"]},
        "unsupported_claims": {"type": "integer"},
        "abstention": {"type": "string", "enum": ["correct", "incorrect", "not_applicable"]},
        "overall": {"type": "integer"},
        "summary": {"type": "string"},
    },
    "required": ["checks", "numbers", "unsupported_claims", "abstention", "overall", "summary"],
    "additionalProperties": False,
}
MET = {"yes": 1.0, "partial": 0.5, "no": 0.0}


def _walk(o):
    if isinstance(o, dict):
        yield o
        for v in o.values():
            yield from _walk(v)
    elif isinstance(o, list):
        for v in o:
            yield from _walk(v)


def vp_research_text(result):
    """Text a user reads in a ValuePulse research answer (HTML/Markdown chunks, tags stripped)."""
    parts = [d["data"] for d in _walk(result) if d.get("type") in ("html", "markdown", "text") and isinstance(d.get("data"), str)]
    text = re.sub(r"<[^>]+>", " ", "\n".join(parts))
    return re.sub(r"[ \t]+", " ", text).strip()


def vp_board_text(result):
    """Board as a grader can read it: title, pages, and each widget's name, chart, query and first rows of data."""
    if not result:
        return ""
    lines = [f"Board: {result.get('name')}"]
    for w in result.get("widgets") or []:
        w = dict(w)
        keep = {k: w.get(k) for k in ("name", "type", "title", "description") if w.get(k)}
        cfg = w.get("config") or {}
        keep["chart"] = cfg.get("chartType") if isinstance(cfg, dict) else None
        sql = next((d.get("sql") or d.get("query") for d in _walk(w) if isinstance(d.get("sql") or d.get("query"), str)), None)
        opt = w.get("option") if isinstance(w.get("option"), dict) else {}
        keep["sql"] = sql
        if w.get("type") == "html":
            keep["text"] = re.sub(r"<[^>]+>", " ", str(opt.get("value") or ""))[:1200]
            keep.pop("sql", None)
        elif "value" in opt:
            keep["value"] = opt.get("value")  # KPI tile
            keep["format"] = opt.get("format")
        elif opt.get("rows"):
            keep["columns"], keep["rows_first_12"] = opt.get("columns"), opt["rows"][:12]
        else:
            keep["data"] = "chart: data loads when displayed; grade the query and chart type"
        lines.append(json.dumps(keep, ensure_ascii=False, default=str)[:2500])
    return "\n".join(lines)


def _reference(task_id):
    ref = json.loads((config.ROOT / "gold/tasks/reference_results.json").read_text())
    kind = "research" if task_id.startswith("R") else "boards"
    r = ref[kind][task_id]
    checks = r.get("required_facts") or r.get("gates") or []
    figures = {k: v for k, v in r.items() if k not in ("required_facts", "gates", "traps", "sql")}
    return checks, r.get("traps", []), json.dumps(figures, ensure_ascii=False, default=str)[:REF_CHARS]


def grade(task, output_text, grader, ledger):
    checks, traps, figures = _reference(task["id"])
    user = (f"## Task ({'research question' if task['id'].startswith('R') else 'dashboard brief'})\n{task['prompt']}\n\n"
            f"## Checks to grade (one entry per check, in this order)\n" + "\n".join(f"- {c}" for c in checks) +
            f"\n\n## Known traps\n" + "\n".join(f"- {t}" for t in traps) +
            f"\n\n## Reference figures (computed from the database)\n{figures}\n\n"
            f"## Deliverable to grade\n{(output_text or '(empty)')[:OUT_CHARS]}\n\n"
            "Abstention applies only when the question cannot be answered from the data. Overall: 0 (useless or wrong) "
            "to 10 (fully correct and complete). Respond with the JSON object only, exactly this shape:\n"
            '{"checks": [{"check": "<check text>", "met": "yes|partial|no", "note": "<why>"}], '
            '"numbers": "all_correct|mostly_correct|some_wrong|mostly_wrong|no_numbers", "unsupported_claims": 0, '
            '"abstention": "correct|incorrect|not_applicable", "overall": 0, "summary": "<one sentence>"}')
    p = providers.get(grader)
    held = ledger.reserve(p.reserve(len(SYSTEM) + len(user), 4000), p.paid)
    try:
        c = p.complete(SYSTEM, user, max_tokens=4000, effort="low", schema=SCHEMA)
    except Exception as e:
        ledger.settle(held, 0.0)
        return {"grader": grader, "error": f"{type(e).__name__}"}
    ledger.settle(held, p.cost(c))
    try:
        g = json.loads(c.text)
    except json.JSONDecodeError:
        m = re.search(r"\{.*\}", c.text or "", re.S)
        g = json.loads(m.group(0)) if m else {}
    for x in g.get("checks", []) or []:  # tolerate true/false and "notes" from prompt-only JSON (Composer)
        if isinstance(x.get("met"), bool):
            x["met"] = "yes" if x["met"] else "no"
        x.setdefault("note", x.get("notes", ""))
    if not isinstance(g.get("overall"), int):
        g["overall"] = None
    facts = [MET.get(x.get("met"), 0.0) for x in g.get("checks", []) or []]
    return {"grader": grader, "fact_score": round(sum(facts) / len(checks), 3) if checks else None, "checks": g.get("checks"),
            "numbers": g.get("numbers"), "unsupported_claims": g.get("unsupported_claims"), "abstention": g.get("abstention"),
            "overall": g.get("overall"), "summary": g.get("summary"), "cost_usd": round(p.cost(c), 6)}


def items():
    """Every gradable output: C1 research baseline records and ValuePulse (C3) research/board runs."""
    tasks = {t["id"]: t for t in json.loads((config.ROOT / "tasks/valuepulse_tasks.json").read_text())}
    for path in sorted(config.RUNS.glob("research-c1-*/records.jsonl")):
        for l in path.read_text().splitlines():
            r = json.loads(l)
            if not r.get("mock"):
                yield {"key": f"C1|{r['task']}|{r['model']}|{r['repeat']}", "arm": "C1", "task": tasks[r["task"]], "model": r["model"],
                       "repeat": r["repeat"], "text": r.get("answer") or "", "seconds": r["seconds"], "cost_usd": r["cost_usd"]}
    for d in sorted(config.RUNS.glob("t3t4-vp-*")):
        # t3t4-vp-<model> = arm C3; t3t4-vp-<variant>-<model> = arm C3-<variant> (research planner variants)
        rest = d.name[len("t3t4-vp-"):]
        variant = next((v for v in ("legacy", "certified") if rest.startswith(v + "-")), None)
        arm = "C3" if variant is None else f"C3-{variant}"
        for f in sorted(d.glob("[RB]*-r*.json")):
            r = json.loads(f.read_text())
            text = vp_research_text(r["result"]) if r["kind"] == "research" else vp_board_text(r["result"])
            yield {"key": f"{arm}|{r['id']}|{r['model']}|{r['repeat']}", "arm": arm, "task": tasks[r["id"]], "model": r["model"],
                   "repeat": r["repeat"], "text": text, "seconds": r["seconds"], "error": r.get("error"),
                   "calls": len(r["calls"]), "input_tokens": sum(c.get("input") or 0 for c in r["calls"]),
                   "output_tokens": sum(c.get("output") or 0 for c in r["calls"])}


def run(cap_usd):
    out = config.RUNS / "judging"
    out.mkdir(parents=True, exist_ok=True)
    ledger = Ledger(out / "ledger.json", cap_usd)
    path = out / "records.jsonl"
    done = set()
    if path.exists():
        # items whose grading partly failed (transport errors) are graded again; the rest are kept
        rows = [json.loads(l) for l in path.read_text().splitlines() if l.strip()]
        keep = [r for r in rows if not any(g.get("error") or g.get("overall") is None for g in r["grades"])]
        if len(keep) != len(rows):
            path.write_text("".join(json.dumps(r, ensure_ascii=False) + "\n" for r in keep))
            print(f"re-grading {len(rows) - len(keep)} partly failed items")
        done = {r["key"] for r in keep}
    n = 0
    for it in items():
        if it["key"] in done:
            continue
        grades = []
        try:
            for g in (m for m in CORE if m != it["model"]):
                grades.append(grade(it["task"], it["text"], g, ledger))
        except BudgetExceeded as e:
            print("stopped:", e)
            break
        ok = [g for g in grades if g.get("overall") is not None]
        flag = len(ok) == 2 and (abs(ok[0]["overall"] - ok[1]["overall"]) >= 3 or any(
            abs(MET.get(a.get("met"), 0) - MET.get(b.get("met"), 0)) >= 1 for a, b in zip(ok[0]["checks"] or [], ok[1]["checks"] or [])))
        rec = {k: v for k, v in it.items() if k not in ("task", "text")} | {
            "task": it["task"]["id"], "kind": it["task"]["kind"], "chars": len(it["text"]), "grades": grades,
            "fact_score": round(sum(g["fact_score"] for g in ok if g["fact_score"] is not None) / len(ok), 3) if ok else None,
            "overall": round(sum(g["overall"] for g in ok) / len(ok), 1) if ok else None, "needs_human_review": flag}
        with open(path, "a") as f:
            f.write(json.dumps(rec, ensure_ascii=False) + "\n")
        n += 1
        print(f"{it['key']}: overall {rec['overall']} facts {rec['fact_score']}{' REVIEW' if flag else ''}")
    print(f"graded {n}, spent ${ledger.spent:.3f}")

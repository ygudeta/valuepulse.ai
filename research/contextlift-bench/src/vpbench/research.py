"""T3 baseline (arm C1): a plain research loop with no ValuePulse involved.

The model sees the question and the C1 context (schema + BIRD descriptions). Each turn it returns JSON: either
{"action": "sql", "sql": ...} to run a read-only SQLite query, or {"action": "answer", "answer": ...} with a Markdown
report citing query numbers like [Q2]. At most MAX_QUERIES queries; then it must answer. Every turn sends the whole
transcript as one prompt, so all three providers (including Composer, which has no multi-turn API here) see identical
input. The ValuePulse arm (C3) runs the same questions inside ValuePulse (ModelSwapLive).
"""
import datetime as dt
import json
import time

from . import config, context, providers, sqlexec
from .ledger import BudgetExceeded, Ledger

MAX_QUERIES = 8
ROWS_SHOWN = 30
MAX_TOKENS = 16_000
EFFORT = "medium"

SYSTEM = (
    "You are a data analyst answering a business research question from a SQLite database. Work step by step: run "
    "queries to gather evidence, then write the answer. Each response is one JSON object with three string fields: "
    "\"action\" (\"sql\" or \"answer\"), \"sql\" (the query when action is sql, else empty), \"answer\" (the final "
    "Markdown report when action is answer, else empty). The report states the direct answer first, gives the key "
    "figures, cites the query behind every figure as [Q1], [Q2]..., names data limitations, and says plainly when the "
    "data cannot answer the question. Never invent numbers."
)
SCHEMA = {
    "type": "object",
    "properties": {"action": {"type": "string", "enum": ["sql", "answer"]}, "sql": {"type": "string"}, "answer": {"type": "string"}},
    "required": ["action", "sql", "answer"],
    "additionalProperties": False,
}


def _parse(text):
    try:
        obj = json.loads(text)
    except (json.JSONDecodeError, TypeError):
        import re
        m = re.search(r"\{.*\}", text or "", re.S)
        try:
            obj = json.loads(m.group(0)) if m else {}
        except json.JSONDecodeError:
            obj = {}
    return obj if isinstance(obj, dict) else {}


def _show(rows, cols):
    head = [" | ".join(cols)] + [" | ".join("" if v is None else str(v)[:60] for v in r) for r in rows[:ROWS_SHOWN]]
    more = f"\n... {len(rows) - ROWS_SHOWN} more rows" if len(rows) > ROWS_SHOWN else ""
    return f"{len(rows)} rows\n" + "\n".join(head) + more


def _run_sql(db, sql):
    import sqlite3
    con = sqlite3.connect(f"file:{config.DB_DIR / db / (db + '.sqlite')}?mode=ro", uri=True)
    con.text_factory = lambda b: b.decode(errors="replace")
    deadline = time.monotonic() + config.SQL_TIMEOUT_S
    con.set_progress_handler(lambda: 1 if time.monotonic() > deadline else 0, 10_000)
    try:
        cur = con.execute(sql)
        cols = [c[0] for c in cur.description or []]
        return _show(cur.fetchmany(10_000), cols)
    except Exception as e:
        return f"ERROR: {str(e)[:300]}"
    finally:
        con.close()


def solve(task, provider, ledger):
    db = task["db"]
    ctx = context.build("C1", db)
    transcript, queries, turns = [], [], []
    answer, start = None, time.monotonic()
    for step in range(MAX_QUERIES + 1):
        must_answer = step == MAX_QUERIES
        user = (f"# Database: {db}\n{ctx}\n\n## Research question\n{task['question']}\n\n## Work so far\n"
                + ("\n\n".join(transcript) or "(nothing yet)")
                + ("\n\nYou have used all queries: respond with action \"answer\" now." if must_answer else ""))
        held = ledger.reserve(provider.reserve(len(SYSTEM) + len(user), MAX_TOKENS), provider.paid)
        try:
            c = provider.complete(SYSTEM, user, max_tokens=MAX_TOKENS, effort=EFFORT, schema=SCHEMA)
        except Exception as e:
            ledger.settle(held, 0.0)
            turns.append({"error": f"{type(e).__name__}: {e}"[:300]})
            break
        cost = provider.cost(c)
        ledger.settle(held, cost)
        turns.append({"input": c.input_tokens, "cached": c.cached_input_tokens, "output": c.output_tokens,
                      "reasoning": c.reasoning_tokens, "latency_ms": c.latency_ms, "cost_usd": round(cost, 6)})
        obj = _parse(c.text)
        if obj.get("action") == "answer" and obj.get("answer", "").strip() or must_answer:
            answer = obj.get("answer") or c.text
            break
        sql = (obj.get("sql") or "").strip()
        if not sql:
            transcript.append(f"[note] Response was not a valid action; reply with JSON.")
            continue
        n = len(queries) + 1
        result = _run_sql(db, sql)
        queries.append({"n": n, "sql": sql, "result_head": result[:2000]})
        transcript.append(f"[Q{n}] {sql}\nResult: {result}")
    return {"answer": answer, "queries": queries, "turns": turns, "seconds": round(time.monotonic() - start, 1),
            "cost_usd": round(sum(t.get("cost_usd", 0) for t in turns), 6),
            "input_tokens": sum(t.get("input", 0) for t in turns), "output_tokens": sum(t.get("output", 0) for t in turns)}


def run(run_id, models, repeats=3, cap_usd=None, task_ids=None):
    tasks = json.loads((config.ROOT / "tasks/research.json").read_text())
    if task_ids:
        tasks = [t for t in tasks if t["id"] in task_ids]
    out = config.RUNS / run_id
    out.mkdir(parents=True, exist_ok=True)
    ledger = Ledger(out / "ledger.json", cap_usd)
    rec_path = out / "records.jsonl"
    done = {json.loads(l)["key"] for l in rec_path.read_text().splitlines()} if rec_path.exists() else set()
    for rep in range(repeats):
        for t in tasks:
            for m in models:
                key = f"{t['id']}|{m}|{rep}"
                if key in done:
                    continue
                p = providers.get(m)
                try:
                    res = solve(t, p, ledger)
                except BudgetExceeded as e:
                    print("stopped:", e)
                    return
                rec = {"key": key, "run_id": run_id, "task": t["id"], "db": t["db"], "question": t["question"], "arm": "C1",
                       "model": m, "repeat": rep, "at": dt.datetime.now(dt.timezone.utc).isoformat(), "mock": not p.paid, **res}
                with open(rec_path, "a") as f:
                    f.write(json.dumps(rec, ensure_ascii=False) + "\n")
                print(f"{key}: {res['seconds']}s, {len(res['queries'])} queries, ${res['cost_usd']:.4f}, answer {'yes' if res['answer'] else 'NO'}")

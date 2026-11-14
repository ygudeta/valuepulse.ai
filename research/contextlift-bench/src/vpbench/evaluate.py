"""BIRD execution accuracy (EX), same rule as the official evaluator: set(predicted rows) == set(gold rows).

Gold results are computed here and cached per question; they never leave this module except as the score and a
short result preview written to the record after generation.
"""
import sqlite3
import threading

from . import data, sqlexec

GOLD_TIMEOUT_S = 600.0
_gold_cache = {}
_lock = threading.Lock()


def gold_rows(qid, db_id):
    with _lock:
        if qid in _gold_cache:
            return _gold_cache[qid]
    # the reference answer gets a generous limit: the 30 s limit applies to model-written SQL, not to computing gold
    rows, _ = sqlexec.execute(db_id, data.gold_sql(qid), timeout_s=GOLD_TIMEOUT_S)
    with _lock:
        _gold_cache[qid] = rows
    return rows


def preview(rows, n=10):
    return {"rows": len(rows), "head": [list(map(_jsonable, r)) for r in rows[:n]]}


def _jsonable(v):
    return v if isinstance(v, (int, float, str)) or v is None else repr(v)


def score(qid, db_id, sql):
    """Returns dict: ex (0/1), outcome, error, pred/gold previews, exec_ms."""
    out = {"ex": 0, "outcome": None, "error": None, "pred": None, "gold": None, "exec_ms": None}
    if not sql or not sql.strip():
        out["outcome"] = "no_sql"
        return out
    try:
        gold = gold_rows(qid, db_id)
    except Exception as e:  # never let a reference-answer problem stop a run: record it and exclude the item
        out.update(outcome="gold_error", error=f"{type(e).__name__}: {e}"[:300])
        return out
    out["gold"] = preview(gold)
    try:
        pred, ms = sqlexec.execute(db_id, sql)
    except sqlexec.SqlTimeout as e:
        out.update(outcome="timeout", error=str(e))
        return out
    except sqlite3.Error as e:
        msg = str(e)
        out.update(outcome="syntax_error" if "syntax error" in msg or "incomplete input" in msg else "execution_error", error=msg[:500])
        return out
    except Exception as e:  # e.g. multiple statements
        out.update(outcome="execution_error", error=f"{type(e).__name__}: {e}"[:500])
        return out
    out["pred"], out["exec_ms"] = preview(pred), ms
    out["ex"] = int(set(pred) == set(gold))
    out["outcome"] = "correct" if out["ex"] else "wrong_result"
    return out

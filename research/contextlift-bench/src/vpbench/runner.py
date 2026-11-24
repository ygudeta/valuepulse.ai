"""Run a split × arms × models × evidence tracks × repeats grid, one JSONL record per attempt-group.

Resume: records already in records.jsonl (same key) are skipped. No selective reruns: a completed key is never redone.
Prompts are stored once per SHA-256 under prompts/ so the published records can link to the exact text.
"""
import datetime as dt
import itertools
import json
import platform
import random
import threading
import time
from concurrent.futures import ThreadPoolExecutor, as_completed

from . import config, context, evaluate, prompt, providers, splits
from .ledger import BudgetExceeded, Ledger


def _key(q, arm, model, ev, rep):
    return f"{q['question_id']}|{arm}|{model}|{ev}|{rep}"


def plan(split, arms, models, evidence, repeats, seed=config.SEED):
    qs = splits.load(split)
    jobs = [dict(q=q, arm=a, model=m, ev=e, rep=r) for q, a, e, r, m in itertools.product(qs, arms, evidence, range(repeats), models)]
    random.Random(seed).shuffle(jobs)  # interleave models and arms so drift over time hits all equally
    return jobs


def run(run_id, split, arms, models, evidence=("off",), repeats=1, cap_usd=None, concurrency=config.CONCURRENCY, limit=None):
    out = config.RUNS / run_id
    (out / "prompts").mkdir(parents=True, exist_ok=True)
    rec_path = out / "records.jsonl"
    done = set()
    if rec_path.exists():
        done = {json.loads(l)["key"] for l in rec_path.read_text().splitlines() if l.strip()}
    jobs = [j for j in plan(split, arms, models, evidence, repeats) if _key(j["q"], j["arm"], j["model"], j["ev"], j["rep"]) not in done]
    if limit:
        jobs = jobs[:limit]
    provs = {m: providers.get(m) for m in models}
    mock_only = all(config.MODELS[m]["provider"] == "mock" for m in models)
    manifest = {
        "run_id": run_id, "split": split, "arms": arms, "models": models, "evidence": list(evidence), "repeats": repeats,
        "cap_usd": cap_usd, "concurrency": concurrency, "prompt_version": prompt.PROMPT_VERSION, "system_prompt": prompt.SYSTEM,
        "prices": {m: config.MODELS[m]["price"] for m in models}, "prices_read": config.PRICES_READ,
        "settings": {m: provs[m].settings() for m in models},
        "python": platform.python_version(), "started": dt.datetime.now(dt.timezone.utc).isoformat(), "mock": mock_only,
    }
    (out / "manifest.json").write_text(json.dumps(manifest, indent=1))
    ledger = Ledger(out / "ledger.json", cap_usd)
    write_lock = threading.Lock()
    stop = threading.Event()

    def one(j):
        if stop.is_set():
            return None
        q, arm, model, ev = j["q"], j["arm"], j["model"], j["ev"]
        p = provs[model]
        ctx = context.build(arm, q["db_id"], question=q["question"])
        user = prompt.user(q["db_id"], ctx, q["question"], q["evidence"] if ev == "on" else None)
        psha = context.fingerprint(prompt.SYSTEM + "\n\x00\n" + user)
        ppath = out / "prompts" / f"{psha}.txt"
        if not ppath.exists():
            ppath.write_text(user)
        attempts, comp, err = [], None, None
        for attempt in range(config.MAX_RETRIES + 1):
            try:
                held = ledger.reserve(p.reserve(len(prompt.SYSTEM) + len(user), config.SQL_MAX_TOKENS), p.paid)
            except BudgetExceeded as e:
                stop.set()
                err = f"budget: {e}"
                break
            t0 = time.time()
            try:
                comp = p.complete(prompt.SYSTEM, user)
                ledger.settle(held, p.cost(comp))
                attempts.append({"ok": True, "at": t0})
                break
            except providers.TransientError as e:
                ledger.settle(held, 0.0)  # a failed transport call is logged; providers do not bill it
                attempts.append({"ok": False, "error": str(e), "at": t0})
                err = f"provider_error: {e}"
                time.sleep(2 ** attempt)
            except Exception as e:  # non-transient: do not retry
                ledger.settle(held, 0.0)
                attempts.append({"ok": False, "error": f"{type(e).__name__}: {e}"[:300], "at": t0})
                err = f"provider_error: {type(e).__name__}"
                break
        if comp is None and err and err.startswith("budget"):
            return None  # not recorded: the key stays open for a resumed run with a higher cap
        rec = {"key": _key(q, arm, model, ev, j["rep"]), "run_id": run_id, "split": split, "question_id": q["question_id"],
               "db_id": q["db_id"], "difficulty": q["difficulty"], "question": q["question"], "evidence_track": ev,
               "arm": arm, "context_sha256": context.fingerprint(ctx), "context_chars": len(ctx), "prompt_sha256": psha,
               "model": model, "provider": p.name, "repeat": j["rep"], "settings_unmatched": list(p.unmatched),
               "attempts": attempts, "mock": not p.paid}
        if comp is None:
            rec.update(outcome="provider_error", error=err, ex=0, cost_usd=0.0)
        else:
            sql, basis, note = prompt.parse(comp.text)
            rec.update(raw_output=comp.text, sql=sql, answer_basis=basis, parse=note,
                       input_tokens=comp.input_tokens, cached_input_tokens=comp.cached_input_tokens,
                       output_tokens=comp.output_tokens, reasoning_tokens=comp.reasoning_tokens,
                       latency_ms=comp.latency_ms, ttft_ms=comp.ttft_ms, cost_usd=round(p.cost(comp), 8), provider_meta=comp.meta)
            rec.update(evaluate.score(q["question_id"], q["db_id"], sql))
        with write_lock, open(rec_path, "a") as f:
            f.write(json.dumps(rec, ensure_ascii=False, default=str) + "\n")
        return rec

    results = []
    with ThreadPoolExecutor(max_workers=concurrency) as pool:
        for fut in as_completed([pool.submit(one, j) for j in jobs]):
            r = fut.result()
            if r:
                results.append(r)
    manifest.update(finished=dt.datetime.now(dt.timezone.utc).isoformat(), spent_usd=round(ledger.spent, 6),
                    stopped_by_budget=stop.is_set(), records_written=len(results), records_total=len(done) + len(results))
    (out / "manifest.json").write_text(json.dumps(manifest, indent=1))
    return manifest

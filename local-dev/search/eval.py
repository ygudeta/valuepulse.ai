"""Search relevance evaluation: runs eval_set.json through GET /search/everything for each variant and reports
nDCG@10 (graded, by score across groups), group MRR (rank of the best answer within its own group, as people see it),
Recall@10, empty-query accuracy and forbidden leaks (must be 0).
  python3 eval.py                         # default variants
  python3 eval.py scan arangosearch+auth  # chosen variants: engine[+auth][+autorerank|+rerank]"""
import json, math, os, sys, urllib.parse, urllib.request, concurrent.futures as cf
HERE = os.path.dirname(os.path.abspath(__file__)); TOK = os.environ.get("ISO_TOKENS", os.path.join(HERE, "tok"))
B = "http://localhost:5276"
SET = json.load(open(os.path.join(HERE, "eval_set.json")))["queries"]

def run(q, user, engine, auth, rerank):
    qs = urllib.parse.urlencode({"q": q, "engine": engine, "authority": str(auth).lower(), "rerank": rerank})
    r = urllib.request.Request(f"{B}/search/everything?{qs}", headers={"authorization": "Bearer " + open(f"{TOK}/token_{user}.txt").read().strip()})
    with urllib.request.urlopen(r, timeout=300) as x: return json.loads(x.read())

def hit(h, kind, sub):
    return (not kind or h["kind"].lower() == kind or (kind == "document" and h["kind"].lower() in ("document", "wiki"))) and sub.lower() in h["name"].lower()

def score(case, res):
    ranked = res["ranked"]; groups = {g["key"]: g["hits"] for g in res["groups"]}
    m = {"forbidden": sum(1 for k, s in case.get("forbid", []) for h in ranked if hit(h, k, s))}
    if case.get("empty"):
        m["empty_ok"] = 1.0 if res["total"] == 0 else 0.0
        return m
    exp = [(k, s, g) for k, s, g in case.get("expect", [])]
    if not exp: return m
    gains, used = [], set()
    for h in ranked[:10]:
        # each expected item is credited once, at its best-ranked match
        cand = [(gr, i) for i, (k, s, gr) in enumerate(exp) if i not in used and hit(h, k, s)]
        if cand:
            g, i = max(cand); used.add(i); gains.append(g)
        else:
            gains.append(0)
    dcg = sum((2 ** g - 1) / math.log2(i + 2) for i, g in enumerate(gains))
    ideal = sorted([g for _, _, g in exp], reverse=True)[:10]
    idcg = sum((2 ** g - 1) / math.log2(i + 2) for i, g in enumerate(ideal))
    m["ndcg"] = dcg / idcg if idcg else 0
    best = [e for e in exp if e[2] == max(x[2] for x in exp)]
    rr = 0.0
    for k, s, _ in best:
        for hits in groups.values():
            for i, h in enumerate(hits):
                if hit(h, k, s): rr = max(rr, 1 / (i + 1)); break
    m["mrr"] = rr
    m["recall"] = sum(1 for k, s, _ in exp if any(hit(h, k, s) for h in ranked[:10])) / len(exp)
    return m

def evaluate(variant):
    parts = variant.split("+"); engine = parts[0]; auth = "auth" in parts
    rerank = "always" if "rerank" in parts else "auto" if "autorerank" in parts else "off"
    import time
    def timed(c):
        t = time.time(); r = run(c["q"], c.get("user", 13), engine, auth, rerank); r["_ms"] = (time.time() - t) * 1000; return r
    with cf.ThreadPoolExecutor(int(os.environ.get("EVAL_WORKERS", "4"))) as ex:
        res = list(ex.map(timed, SET))
    per = [(c, score(c, r)) for c, r in zip(SET, res)]
    agg = lambda k: [m[k] for _, m in per if k in m]
    avg = lambda xs: sum(xs) / len(xs) if xs else 0
    return {"variant": variant, "nDCG@10": avg(agg("ndcg")), "groupMRR": avg(agg("mrr")), "Recall@10": avg(agg("recall")),
            "empty": avg(agg("empty_ok")), "forbidden": sum(agg("forbidden")), "ms": sorted(r["_ms"] for r in res)[len(res) // 2], "per": per}

if __name__ == "__main__":
    variants = sys.argv[1:] or ["scan", "arangosearch", "arangosearch+auth", "arangosearch+auth+autorerank", "arangosearch+auth+rerank"]
    rows = [evaluate(v) for v in variants]
    print(f"{'variant':<28}{'nDCG@10':>9}{'groupMRR':>10}{'Recall@10':>11}{'empty':>7}{'leaks':>7}{'p50 ms':>8}")
    for r in rows: print(f"{r['variant']:<28}{r['nDCG@10']:>9.3f}{r['groupMRR']:>10.3f}{r['Recall@10']:>11.3f}{r['empty']:>7.2f}{r['forbidden']:>7}{r['ms']:>8.0f}")
    last = rows[-1]
    weak = sorted([(m.get("mrr", 1), c["q"]) for c, m in last["per"] if "mrr" in m])[:12]
    print("\nweakest (group MRR) in", last["variant"], ":", ", ".join(f"{q!r}={v:.2f}" for v, q in weak))
    json.dump([{k: v for k, v in r.items() if k != "per"} | {"per": [{"q": c["q"], "user": c.get("user", 13), **m} for c, m in r["per"]]} for r in rows],
              open(os.path.join(HERE, "eval_last.json"), "w"), indent=1)
    sys.exit(1 if any(r["forbidden"] for r in rows) else 0)

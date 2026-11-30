"""Promotion end to end (local): dev = company 2 (user 2), prod = Promotion Target (prod) (user 26, see mkprod.js).
Tokens: ISO_TOKENS folder with token_2.txt, token_13.txt, token_19.txt, token_26.txt."""
import json, os, subprocess, sys, tempfile, urllib.request
HERE = os.path.dirname(os.path.abspath(__file__)); TOK = os.environ.get("ISO_TOKENS", os.path.join(HERE, "tok"))
VP = [sys.executable, os.path.join(HERE, "vpctl.py")]
ENV = dict(os.environ, VPCTL_DEV_TOKEN_FILE=f"{TOK}/token_2.txt", VPCTL_PROD_TOKEN_FILE=f"{TOK}/token_26.txt")
MAP = os.path.join(HERE, "mapping.example.json"); BOARD = os.environ.get("PROMO_BOARD", "3375643")
fails = []
def ok(c, m): print(("PASS " if c else "FAIL ") + m); c or fails.append(m)
def vp(*a): r = subprocess.run(VP + list(a), env=ENV, capture_output=True, text=True); return r.returncode, r.stdout + r.stderr
def call(u, m, p, b=None):
    r = urllib.request.Request("http://localhost:5276" + p, method=m, data=None if b is None else json.dumps(b).encode(),
                               headers={"authorization": "Bearer " + open(f"{TOK}/token_{u}.txt").read().strip(), "content-type": "application/json"})
    try:
        with urllib.request.urlopen(r, timeout=300) as x: return x.status, json.loads(x.read() or b"{}")
    except urllib.error.HTTPError as e:
        raw = e.read()
        try: return e.code, json.loads(raw or b"{}")
        except ValueError: return e.code, {}
d = tempfile.mkdtemp(); bundle = os.path.join(d, "b.json")
code, out = vp("export", "--env", "dev", "--boards", BOARD, "-o", bundle); ok(code == 0, "export from dev")
b = json.load(open(bundle)); t = json.dumps(b)
ok("Table/" not in t.replace("Table/{{", "") and "{{table:" in t, "bundle has logical table references, no raw table keys")
code, out = vp("plan", "--env", "prod", bundle); ok(code == 1 and "map" in out, "plan without mapping explains the missing connection")
code, out = vp("apply", "--env", "prod", bundle); ok(code == 1 and "nothing was applied" in out, "apply with plan errors applies nothing")
code, out = vp("apply", "--env", "prod", bundle, "--map", MAP); ok(code == 0, "apply with mapping")
code, out = vp("plan", "--env", "prod", bundle, "--map", MAP); ok(code == 0 and "update" not in out and "create" not in out, "re-plan: everything unchanged (idempotent)")
key = [l for l in out.splitlines() if "dashboard" in l][0].split("→ ")[1].split()[0]
st, board = call(26, "GET", f"/bi/{key}"); board = board.get("data", board)
pid = [s["entity"]["id"] if isinstance(s.get("entity"), dict) else s.get("entity") for s in board.get("sources", [])][0]
st, prod = call(26, "GET", f"/products/{pid}"); prod = prod.get("data", prod)
conns = {(a.get("connection") or {}).get("id") for a in prod.get("assets", [])} or {(prod.get("connection") or {}).get("id")}
st2, c40 = call(26, "GET", "/connections?limit=50"); mine = {c["id"] for c in (c40.get("data", c40) if isinstance(c40, dict) else c40)}
ok(all(str(c) in {str(x) for x in mine} for c in conns), "prod dashboard → prod product → prod connection")
# models: ontology, semantic views, KPIs travel with the products and work on the target's tables
has_ont = [p for p in b["products"] if p.get("ontology")]
ok(has_ont and b.get("semanticViews") and b.get("kpis"), "bundle carries ontology, semantic views and KPIs")
target_pid = [i for i in out.splitlines() if "ontology" in i and "→" in i]
code, again = vp("plan", "--env", "prod", bundle, "--map", MAP)
ok(code == 0 and "[update]" not in again and "[create]" not in again, "models are idempotent too (ontology, views, KPIs)")
oid = next(l for l in again.splitlines() if "ontology" in l).split("ontology_")[1].split()[0]
st, ont = call(26, "GET", f"/products/{oid}/ontology"); ont = ont.get("data", ont)
ent = (ont.get("entities") or ont.get("nodes"))[0]
st, rows = call(26, "GET", f"/products/{oid}/ontology/data/{ent.get('key') or ent.get('id')}?limit=2")
ok(st == 200 and rows, "promoted ontology reads rows through the target's connection")
v2 = json.loads(json.dumps(b)); w = v2["boards"][0]["document"]["widgets"][0]; w["name"] = (w.get("name") or "W") + " (v2)"
b2 = os.path.join(d, "b2.json"); json.dump(v2, open(b2, "w"))
code, out = vp("apply", "--env", "prod", b2, "--map", MAP); ok(code == 0 and "1 update" in out, "a dev change applies as an update")
code, out = vp("apply", "--env", "prod", bundle, "--map", MAP); st, board = call(26, "GET", f"/bi/{key}"); board = board.get("data", board)
ok(not board["widgets"][0].get("name", "").endswith("(v2)"), "rollback = apply the previous bundle")
ok(call(19, "POST", "/promotion/export", {"boards": [BOARD]})[0] == 404, "another company can't export your dashboard")
ok(call(13, "POST", "/promotion/apply", {"bundle": b})[0] == 403, "applying needs create/update permissions")
bad = json.loads(json.dumps(b)); bad["boards"][0]["document"]["widgets"] = [{"name": "no type"}]
st, res = call(26, "POST", "/promotion/apply", {"bundle": bad, "mapping": json.load(open(MAP))})
ok(st == 409 and any("isn't valid" in " ".join(i.get("notes", [])) for i in res.get("plan", {}).get("items", [])), "a malformed dashboard is refused, nothing written")
ok(call(26, "GET", "/bi?limit=100")[0] == 200, "prod dashboards list still loads")
print(f"\n{len(fails)} failure(s)" if fails else "\nALL PASSED"); sys.exit(1 if fails else 0)

"""Two-company isolation suite. Company 2 = owner (user 2), company 3 = attacker (user 19, every permission).
Each check: the attacker is refused AND the owner still gets through. Read-only, except a POST that must be refused."""
import json, subprocess, urllib.request, os, sys
HERE=os.path.dirname(os.path.abspath(__file__)); os.chdir(HERE)
B="http://localhost:5276"; TOK=os.environ.get("ISO_TOKENS", os.path.join(HERE, "tok"))  # folder with token_2.txt (owner) and token_19.txt (attacker)
tok=lambda u: open(f"{TOK}/token_{u}.txt").read().strip()
OWNER, ATT = 2, 19
def call(u, method, path, body=None, timeout=90):
    r=urllib.request.Request(B+path, method=method, data=None if body is None else json.dumps(body).encode(),
                             headers={"authorization":"Bearer "+tok(u), "content-type":"application/json"})
    try:
        with urllib.request.urlopen(r, timeout=timeout) as x: return x.status, x.read()
    except urllib.error.HTTPError as e: return e.code, e.read()
fails=[]
def check(name, ok, detail=""):
    print(("PASS " if ok else "FAIL ")+name+(f"  [{detail}]" if detail else "")); ok or fails.append(name)
refused=lambda st: st in (401,403,404)
# --- discover the owner's targets the way an attacker would have (now through the owner's own view)
st,b=call(OWNER,"GET","/repository?limit=100&search=laboratory"); rows=json.loads(b); rows=rows.get("data",rows)
lab=[r for r in rows if (r.get("name") or "").lower()=="laboratory"]
check("owner lists own tables", st==200 and lab, f"{st}, {len(rows)} rows")
TABLE=lab[0]["id"] if lab else None
PRODUCT, EXPLORER = 214, 27
# 1. catalog listing
st,b=call(ATT,"GET","/repository?limit=100"); rows=json.loads(b) if st==200 else {}; rows=rows.get("data",rows) if isinstance(rows,dict) else rows
check("attacker's catalog has none of the owner's tables", st==200 and not any((r.get("name") or "").lower() in ("laboratory","suppliers","orders") for r in rows), f"{len(rows)} rows")
st,_=call(ATT,"GET","/repository?from=connection&entity=20"); check("attacker can't list owner's connection contents", refused(st), str(st))
st,_=call(OWNER,"GET","/repository?from=connection&entity=20"); check("owner lists own connection contents", st==200, str(st))
# 2. table details + SQL
for path in [f"/repository/{TABLE}", f"/repository/{TABLE}/semantics", f"/repository/{TABLE}/lineage"]:
    st,_=call(ATT,"GET",path); check(f"attacker refused GET {path.split('/')[-1] if path.count('/')>2 else 'table'}", refused(st), str(st))
st,_=call(OWNER,"GET",f"/repository/{TABLE}"); check("owner opens own table", st==200, str(st))
SQL={"input":'SELECT COUNT(*) AS n FROM "public"."laboratory"'}
st,b=call(ATT,"POST",f"/repository/{TABLE}/query",SQL); check("attacker can't run SQL on owner's table", refused(st), f"{st} {b[:60]!r}")
st,b=call(OWNER,"POST",f"/repository/{TABLE}/query",SQL); check("owner runs SQL on own table", st==200 and b"13908" in b, str(st))
# 3. removed metadata endpoints
for path in ["/api/DatabaseMetadata/databases","/api/v1/internal/metadata/2"]:
    st,_=call(ATT,"GET",path); check(f"removed endpoint {path}", st==404, str(st))
# 4. product model (semantics / ontology)
for sub in ["semantics","ontology","ontology/graph","ontology/constraints","ontology/engines"]:
    st,_=call(ATT,"GET",f"/products/{PRODUCT}/{sub}"); check(f"attacker refused product {sub}", refused(st), str(st))
for sub in ["semantics","ontology","ontology/graph"]:
    st,_=call(OWNER,"GET",f"/products/{PRODUCT}/{sub}"); check(f"owner reads product {sub}", st==200, str(st))
st,_=call(ATT,"POST",f"/products/{PRODUCT}/ontology/graph/query",{"query":"patient"}); check("attacker refused ontology graph query", refused(st), str(st))
st,_=call(ATT,"POST",f"/products/{PRODUCT}/ontology/investigate",{"question":"how many patients"}); check("attacker refused ontology investigate", refused(st), str(st))
st,_=call(ATT,"GET",f"/explorer/{EXPLORER}/semantics"); check("attacker refused explorer semantics", refused(st), str(st))
st,_=call(OWNER,"GET",f"/explorer/{EXPLORER}/semantics"); check("owner reads explorer semantics", st==200, str(st))
st,_=call(ATT,"GET",f"/semantic-views/tables/{TABLE}/latest"); check("attacker refused table semantic view", refused(st), str(st))
st,_=call(ATT,"POST","/semantic-views/regenerate-all"); check("attacker can't regenerate every company's semantics", refused(st), str(st))
# 5. connections
CONN=json.load(open(f"{HERE}/connection_test_payload.json"))
st,b=call(ATT,"POST","/connections/test",CONN); check("attacker can't test owner's connection", refused(st), str(st))
fake=subprocess.Popen([sys.executable, f"{HERE}/fakepg.py"], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True); import time; time.sleep(1)
moved=json.loads(json.dumps(CONN)); moved["resource"]["host"]="127.0.0.1"; moved["resource"]["port"]=55432
st,b=call(ATT,"POST","/connections/test",moved); check("attacker can't move owner's connection to another host", refused(st), str(st))
st,b=call(OWNER,"POST","/connections/test",moved); check("stored password not sent to a new host (owner)", b"No password has been provided" in b, b[:90].decode("utf-8","ignore"))
fake.terminate()
st,b=call(OWNER,"POST","/connections/test",CONN); check("owner tests own connection", st==200, f"{st} {b[:60]!r}")
# 6. jobs, platform, tenants, reindex
st,_=call(ATT,"POST","/jobs/trigger-job",{"connectionId":"20"}); check("attacker can't trigger/see jobs on owner's connection", refused(st), str(st))
st,_=call(ATT,"GET","/jobs/dags/active"); check("tenant user can't read Airflow (all companies)", refused(st), str(st))
st,_=call(ATT,"GET","/platform/services"); check("tenant admin can't see platform servers", refused(st), str(st))
st,_=call(OWNER,"GET","/platform/services"); check("operator (back office) sees platform servers", st==200, str(st))
st,_=call(ATT,"GET","/api/admin/search/reindex-all"); check("tenant user can't reindex every company", refused(st), str(st))
st,_=call(ATT,"DELETE","/companies/3"); check("tenant user can't delete the company", refused(st), str(st))
st,_=call(ATT,"POST","/companies",{"name":"x","departments":[]}); check("tenant user can't create companies", refused(st), str(st))
# 7. dashboards of the owner
st,b=call(OWNER,"GET","/bi?limit=5"); boards=json.loads(b); boards=boards.get("data",boards)
bid=boards[0]["id"]
for path in [f"/bi/{bid}", f"/bi/{bid}/deliveries", f"/bi/{bid}/general-access"]:
    st,_=call(ATT,"GET",path); check(f"attacker refused {path.replace(bid,'<board>')}", refused(st), str(st))
st,_=call(OWNER,"GET",f"/bi/{bid}"); check("owner opens own board", st==200, str(st))
# 8. search hub
def hub(u, q, product=None):
    args=["node", f"{HERE}/iso_hub.mjs", f"{TOK}/token_{u}.txt", q] + ([str(product)] if product else [])
    r=subprocess.run(args, cwd=os.path.expanduser("~/Documents/valuepulse/web-spa-client-prod"), capture_output=True, text=True, timeout=400)
    return json.loads(r.stdout.strip().splitlines()[-1])
o=hub(OWNER,"thrombosis laboratory"); a=hub(ATT,"thrombosis laboratory", PRODUCT)
owner_hits=o["enterprise"].lower().count("laboratory"); # the "nothing matches <query>" message echoes the query: only results count
att_text="" if "data-search-empty" in a["enterprise"] else a["enterprise"].lower()
att_hits=att_text.count("laboratory")+att_text.count("thrombosis")
check("search: owner finds own thrombosis data", owner_hits>0, f"{owner_hits} mentions")
check("search: attacker finds none of it", att_hits==0, f"{att_hits} mentions")
check("chat on owner's product refused for attacker", "13908" not in a.get("product","") and ("not" in a.get("product","").lower() or "ERROR" in a.get("product","") or "access" in a.get("product","").lower()), a.get("product","")[:120])
print(f"\n{len(fails)} failure(s)" if fails else "\nALL PASSED"); sys.exit(1 if fails else 0)

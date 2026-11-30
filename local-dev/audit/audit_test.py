"""Audit trail end to end: actions through every channel (browser session, REST, integration, MCP, chat, an admin
change, a denied access) must appear in the company audit log with the right person, actor type and channel."""
import json, os, subprocess, sys, time, urllib.request, urllib.parse, http.cookiejar
HERE = os.path.dirname(os.path.abspath(__file__)); TOK = os.environ.get("ISO_TOKENS", os.path.join(HERE, "tok"))
B = "http://localhost:5276"; tok = lambda u: open(f"{TOK}/token_{u}.txt").read().strip()
fails = []
def ok(c, m): print(("PASS " if c else "FAIL ") + m); c or fails.append(m)
def call(method, path, body=None, bearer=None, opener=None, form=None, headers=None):
    h = {"content-type": "application/json", **(headers or {})}
    data = None if body is None else json.dumps(body).encode()
    if form is not None: data = urllib.parse.urlencode(form).encode(); h["content-type"] = "application/x-www-form-urlencoded"
    if bearer: h["authorization"] = "Bearer " + bearer
    r = urllib.request.Request(B + path, method=method, data=data, headers=h)
    try:
        with (opener or urllib.request.build_opener()).open(r, timeout=120) as x: t = x.read(); return x.status, (json.loads(t) if t and x.headers.get_content_type() == "application/json" else t)
    except urllib.error.HTTPError as e:
        t = e.read()
        try: return e.code, json.loads(t)
        except ValueError: return e.code, t
start = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime(time.time() - 5))
# a table of the admin's company to query
st, rows = call("GET", "/repository?limit=100&search=laboratory", bearer=tok(2)); rows = rows.get("data", rows)
table = next(r["id"] for r in rows if r.get("name") == "laboratory")
SQL = {"input": 'SELECT COUNT(*) AS n FROM "public"."laboratory"'}
# 1 browser session (cookie) — ui: the business user opens a dashboard (admins may be held at two-step verification)
jar = http.cookiejar.CookieJar(); op = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
call("POST", "/bff/dev/session", bearer=tok(13), opener=op, headers={"origin": "http://localhost:5276"})
st, _ = call("GET", "/bi/3375643", opener=op); ok(st == 200, f"ui dashboard opened in a browser session ({st})")
# 2 REST with the admin's token — api
st, _ = call("POST", f"/repository/{table}/query", SQL, bearer=tok(2)); ok(st == 200, f"api query ran ({st})")
# 3 an integration — service / api, and 4 MCP — mcp
st, created = call("POST", "/access/integrations", {"name": "Audit test integration", "roleId": 4}, bearer=tok(2))
sp_id, cid, secret = created["integration"]["id"], created["integration"]["clientId"], created["secret"]
st, t = call("POST", "/oauth/token", form={"grant_type": "client_credentials", "client_id": cid, "client_secret": secret}); spt = t["access_token"]
st, _ = call("GET", "/products/214/semantics", bearer=spt)
st, _ = call("POST", "/mcp", {"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": "list_products", "arguments": {}}}, bearer=spt, headers={"accept": "application/json, text/event-stream"})
ok(st == 200, f"mcp tool call ({st})")
# 5 chat — the business user asks a question over the search hub
subprocess.run(["node", os.path.join(HERE, "..", "isolation", "iso_hub.mjs"), f"{TOK}/token_13.txt", "audit trail test question"], cwd=os.path.expanduser("~/Documents/valuepulse/web-spa-client-prod"), capture_output=True, timeout=400)
# 6 an admin change (no-op) — governance settings
st, g = call("GET", "/governance/settings", bearer=tok(2)); st, _ = call("PUT", "/governance/settings", {"accessDefault": g["accessDefault"]}, bearer=tok(2)); ok(st == 200, f"admin change ({st})")
# 7 a denied access — the business user opens the restricted product
st, _ = call("GET", "/products/208", bearer=tok(13)); ok(st in (403, 404), f"business user refused the restricted product ({st})")
time.sleep(2)
st, log = call("GET", f"/audit/log?From={start}&Limit=200", bearer=tok(2)); events = log["events"]
def find(**kw): return [e for e in events if all((e.get(k) or "").startswith(v) if isinstance(v, str) else e.get(k) == v for k, v in kw.items())]
ui = [e for e in events if e["channel"] == "ui" and e["kind"] == "bi_board" and e["user"] and e["user"]["id"] == "13"]
ok(ui and ui[0]["resourceName"] == "Thrombosis Key Metrics Monthly Trends", "dashboard open recorded: channel ui, person, dashboard name")
q_api = find(action="query.run", channel="api")
ok(q_api and q_api[0]["rows"] == 1 and "laboratory" in (q_api[0]["detail"] or "") and q_api[0]["actorType"] == "user" and q_api[0]["resourceName"],
   "REST query recorded: channel api, person, connection name, rows, SQL in the detail")
sp = [e for e in events if e["user"] and e["user"]["id"] == sp_id]
ok(any(e["actorType"] == "service" and e["channel"] == "api" for e in sp), "integration recorded as actor 'service' on channel api")
ok(find(action="mcp.list_products", channel="mcp"), "MCP tool call recorded on channel mcp")
chat = find(action="chat.ask", channel="chat")
ok(chat and chat[0]["user"]["id"] == "13" and "audit trail test question" in chat[0]["detail"], "chat question recorded with the asker and the question")
ok(find(action="governance.Put"), "admin change recorded (governance.Put)")
ok(any(not e["allowed"] and e["user"] and e["user"]["id"] == "13" for e in events), "denied access recorded for the business user")
ok(find(action="sp.create"), "integration creation recorded")
st, _ = call("GET", "/audit/log", bearer=tok(13)); ok(st == 403, f"a business user can't read the audit log ({st})")
st, csv = call("GET", f"/audit/log/csv?From={start}&Channel=mcp", bearer=tok(2))
ok(st == 200 and b"mcp.list_products" in csv and csv.splitlines()[0].startswith(b"\xef\xbb\xbftime_utc"), "CSV export of a filtered view")
st, f = call("GET", "/audit/log/facets", bearer=tok(2)); ok({"ui", "api", "mcp", "chat"} <= set(f["channels"]), f"filter values include every channel ({f['channels']})")
call("DELETE", f"/access/integrations/{sp_id}", bearer=tok(2))
print(f"\n{len(fails)} failure(s)" if fails else "\nALL PASSED"); sys.exit(1 if fails else 0)

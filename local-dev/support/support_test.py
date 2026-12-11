"""Provider support access: tenant grants → provider enters (reason, 1 h max) → acts as the tenant's support admin →
tenant revokes → visit ends; exit returns home; audit on both sides; nobody else can enter.
ISO_TOKENS = token folder: 2 = provider (back office), 35 = Acme Air admin (company 5), 13 = business user (company 2), 19 = other company."""
import http.cookiejar, json, os, sys, urllib.request, urllib.error
S = os.environ["ISO_TOKENS"]; B = "http://localhost:5276"; ORIGIN = "https://localhost:7771"; ACME = 5
def tok(u): return open(f"{S}/token_{u}.txt").read().strip()
def call(m, path, body=None, user=None, opener=None):
    h = {"Content-Type": "application/json", "Origin": ORIGIN}
    if user: h["Authorization"] = f"Bearer {tok(user)}"
    r = urllib.request.Request(B + path, method=m, data=json.dumps(body).encode() if body is not None else (b"" if m == "POST" else None), headers=h)
    try:
        with (opener or urllib.request.build_opener()).open(r, timeout=60) as x:
            b = x.read(); return x.status, json.loads(b) if b else None
    except urllib.error.HTTPError as e:
        b = e.read()
        try: return e.code, json.loads(b)
        except Exception: return e.code, b.decode()[:200]
fails = 0
def ok(c, what):
    global fails; print(("PASS " if c else "FAIL ") + what); fails += 0 if c else 1

call("POST", "/access/support/revoke", user=35)
st, b = call("POST", f"/bo/support/{ACME}/enter", {"reason": "help with setup"}, user=2); ok(st == 403, f"no entry without a grant ({st})")
st, b = call("GET", "/access/support", user=13); ok(st == 403, f"a business user can't manage support access ({st})")
st, b = call("POST", "/access/support/grant", {"hours": 5}, user=35); ok(st == 400, "only 1 h / 24 h / 3 d / 7 d")
st, b = call("POST", "/access/support/grant", {"hours": 1, "note": "Please check our Snowflake connection"}, user=35); ok(st == 200, f"Acme admin grants 1 hour ({st})")
st, g = call("GET", "/bo/support", user=2); ok(str(ACME) in g, "provider sees the grant")
st, b = call("POST", f"/bo/support/{ACME}/enter", {"reason": "hi"}, user=2); ok(st == 400, "a reason is required")
st, b = call("POST", f"/bo/support/{ACME}/enter", {"reason": "help with setup"}, user=19); ok(st == 403, f"someone who isn't a provider admin can't enter ({st})")

jar = http.cookiejar.CookieJar(); visit = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
st, b = call("POST", f"/bo/support/{ACME}/enter", {"reason": "Check the Snowflake connection setup"}, user=2, opener=visit); ok(st == 200, f"provider enters with a reason ({st})")
st, me = call("GET", "/users/me", opener=visit); me = (me or {}).get("data", me) or {}
ok(me.get("company", {}).get("name", "").startswith("Acme Air") and me.get("name", "").startswith("ValuePulse support"), f"inside as {me.get('name')} in {me.get('company', {}).get('name')}")
st, s = call("GET", "/support/session", opener=visit); ok(s.get("active") and s.get("reason", "").startswith("Check"), "banner info: active, with the reason")
st, b = call("GET", "/products?limit=5", opener=visit); ok(st == 200, f"can use the organisation ({st})")
st, b = call("POST", "/access/support/grant", {"hours": 168}, opener=visit); ok(st == 403, f"the visit can't extend its own access ({st})")
st, b = call("GET", "/bo/usage", opener=visit); ok(st == 403, f"no back office from inside ({st})")
st, b = call("POST", "/access/support/revoke", user=35); ok(st == 200, "Acme admin revokes")
import time; time.sleep(11)  # the guard re-checks the grant at most every 10 s
st, b = call("GET", "/products?limit=5", opener=visit); ok(st == 401 and isinstance(b, dict) and b.get("code") == "support_ended", f"the visit ends at once ({st})")

call("POST", "/access/support/grant", {"hours": 24}, user=35)
jar2 = http.cookiejar.CookieJar(); visit2 = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar2))
st, b = call("POST", f"/bo/support/{ACME}/enter", {"reason": "Follow-up on the connection"}, user=2, opener=visit2); ok(st == 200, "enter again after a new grant")
st, b = call("POST", "/support/exit", opener=visit2); ok(st == 200 and b.get("home"), f"return to my organisation ({st})")
st, me = call("GET", "/users/me", opener=visit2); me = (me or {}).get("data", me) or {}
ok(me.get("company", {}).get("name") == "valuepulse" and me.get("isBO"), f"back home as {me.get('name')} in {me.get('company', {}).get('name')}")

st, log = call("GET", "/audit/log?action=support&limit=20", user=35)
acts = [e["action"] for e in log.get("events", [])]
ok(all(a in acts for a in ["support.grant", "support.enter", "support.revoke", "support.exit"]), f"Acme's audit log has grant, enter, revoke, exit ({sorted(set(acts))})")
ok(any(e.get("actorType") == "support" for e in log.get("events", [])), "visits are recorded as provider support")
st, mine = call("GET", "/audit/log?action=support.enter&limit=5", user=2); ok(any(e.get("action") == "support.enter" for e in mine.get("events", [])), "the provider's own audit log records the visit")
st, u = call("GET", "/bo/usage", user=2); acme = next(t for t in u["tenants"] if t["companyId"] == ACME); ok(acme["people"] == 1, f"the support account isn't billed as a person (people={acme['people']})")
call("POST", "/access/support/revoke", user=35)
print("\nALL PASSED" if fails == 0 else f"\n{fails} FAILED"); sys.exit(1 if fails else 0)

"""Chargeback: plans, assignment, estimates, month close (frozen), CSV, access. ISO_TOKENS = token folder (user 2 = provider, 13 = tenant user)."""
import json, os, sys, urllib.request, urllib.error
S = os.environ["ISO_TOKENS"]; B = "http://localhost:5276"
def tok(u): return open(f"{S}/token_{u}.txt").read().strip()
def call(m, path, body=None, user=2, raw=False):
    r = urllib.request.Request(B + path, method=m, data=json.dumps(body).encode() if body is not None else None,
                               headers={"Authorization": f"Bearer {tok(user)}", "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(r, timeout=120) as x:
            b = x.read(); return x.status, (b.decode("utf-8-sig") if raw else (json.loads(b) if b else None))
    except urllib.error.HTTPError as e:
        b = e.read(); 
        try: return e.code, json.loads(b)
        except Exception: return e.code, b.decode()
fails = 0
def ok(c, what):
    global fails; print(("PASS " if c else "FAIL ") + what); fails += 0 if c else 1

# remember the real setup, put it back at the end
before = {o["companyId"]: (o.get("planId"), o.get("discountPercent", 0)) for o in call("GET", "/bo/billing/organisations")[1]["organisations"]}

# clean slate for the test plans
for p in call("GET", "/bo/billing/plans")[1]:
    if p["name"].startswith("Test ·"):
        for o in call("GET", "/bo/billing/organisations")[1]["organisations"]:
            if o.get("planId") == p["id"]: call("PUT", f"/bo/billing/organisations/{o['companyId']}", {"planId": None, "discountPercent": 0})
        call("DELETE", f"/bo/billing/plans/{p['id']}")

st, m = call("GET", "/bo/billing/metrics"); ok(st == 200 and any(x["key"] == "aiCost" for x in m), f"metric list ({len(m)} metrics)")
st, b = call("POST", "/bo/billing/plans", {"name": "", "currency": "USD", "baseFee": 10, "rates": []}); ok(st == 400, "a plan needs a name")
st, b = call("POST", "/bo/billing/plans", {"name": "Test · bad", "currency": "USD", "baseFee": 10, "rates": [{"metric": "nope", "price": 1, "per": 1, "included": 0}]}); ok(st == 400, "unknown metric refused")
st, starter = call("POST", "/bo/billing/plans", {"name": "Test · Starter", "currency": "USD", "baseFee": 500, "rates": [
    {"metric": "people", "price": 20, "per": 1, "included": 5},
    {"metric": "connections", "price": 50, "per": 1, "included": 2},
    {"metric": "aiCost", "price": 1.2, "per": 1, "included": 0}]})
ok(st == 200, "create plan Starter")
st, biz = call("POST", "/bo/billing/plans", {"name": "Test · Business", "currency": "USD", "baseFee": 2000, "rates": [
    {"metric": "people", "price": 15, "per": 1, "included": 25},
    {"metric": "dataProducts", "price": 5, "per": 1, "included": 100},
    {"metric": "queryRuns", "price": 2, "per": 1000, "included": 0},
    {"metric": "aiCost", "price": 1.15, "per": 1, "included": 0}]})
ok(st == 200, "create plan Business")
st, _ = call("PUT", "/bo/billing/organisations/2", {"planId": biz["id"], "discountPercent": 10}); ok(st == 200, "valuepulse → Business, 10% off")
st, _ = call("PUT", "/bo/billing/organisations/5", {"planId": starter["id"], "discountPercent": 0}); ok(st == 200, "Acme Air → Starter")
st, _ = call("PUT", "/bo/billing/organisations/5", {"planId": starter["id"], "discountPercent": 120}); ok(st == 400, "discount over 100% refused")

st, orgs = call("GET", "/bo/billing/organisations"); o = {x["companyId"]: x for x in orgs["organisations"]}
e = o[2]["estimate"]; lines = {l["metric"]: l for l in e["lines"]}
ok(e["planName"] == "Test · Business" and "base" in lines and lines["base"]["amount"] == 2000, "estimate: Business base fee")
dp = lines["dataProducts"]; ok(dp["billable"] == max(0, dp["quantity"] - 100) and abs(dp["amount"] - dp["billable"] * 5) < 0.01, f"estimate: data products over the allowance ({dp['quantity']} − 100 → {dp['amount']})")
ai = lines["aiCost"]; ok(abs(ai["amount"] - round(ai["quantity"] * 1.15, 2)) < 0.02, f"estimate: AI passed through at +15% ({ai['quantity']} → {ai['amount']})")
ok(abs(e["discount"] - round(e["subtotal"] * 0.10, 2)) < 0.01 and abs(e["total"] - (e["subtotal"] - e["discount"])) < 0.01, f"estimate: 10% discount ({e['subtotal']} − {e['discount']} = {e['total']})")
ok(o[3].get("planName") is None and o[3]["estimate"].get("total", 0) == 0, "organisation without a plan isn't charged")
st, u = call("GET", "/bo/usage"); ok(u["charges"]["2"].get("total") == e["total"], "Usage page shows the same charges")

st, b = call("POST", "/bo/billing/statements/close?month=2026-11"); ok(st == 400, "the running month can't be closed")
st, b = call("POST", "/bo/billing/statements/close?month=2026-10&replace=true"); ok(st == 200 and b["statements"] >= 4, f"close October ({b})")
st, s1 = call("GET", "/bo/billing/statements?month=2026-10"); t1 = {x["companyId"]: x["total"] for x in s1["statements"]}
ok(t1.get(2, 0) > 0 and t1.get(3) == 0, f"October statements ({t1})")
# a price change after closing doesn't touch the closed month
call("PUT", f"/bo/billing/plans/{biz['id']}", {"name": "Test · Business", "currency": "USD", "baseFee": 9999, "rates": []})
st, b = call("POST", "/bo/billing/statements/close?month=2026-10"); ok(st == 200 and b["statements"] == 0, "closing again keeps existing statements")
st, s2 = call("GET", "/bo/billing/statements?month=2026-10"); ok({x["companyId"]: x["total"] for x in s2["statements"]} == t1, "closed month unchanged after a price change")
st, csv = call("GET", "/bo/billing/statements/csv?month=2026-10", raw=True)
rows = [r for r in csv.splitlines()[1:] if r]; ok(st == 200 and csv.startswith("month,company_id") and any("Base fee" in r for r in rows), f"statement CSV ({len(rows)} lines)")
for path in ["/bo/billing/plans", "/bo/billing/organisations", "/bo/billing/statements"]:
    st, _ = call("GET", path, user=13); ok(st == 403, f"tenant user refused {path} ({st})")
# restore: assignments, test plans removed, October recalculated on the real plans
for cid, (pid, disc) in before.items(): call("PUT", f"/bo/billing/organisations/{cid}", {"planId": pid, "discountPercent": disc or 0})
for p in call("GET", "/bo/billing/plans")[1]:
    if p["name"].startswith("Test ·"): call("DELETE", f"/bo/billing/plans/{p['id']}")
call("POST", "/bo/billing/statements/close?month=2026-10&replace=true")
print("\nALL PASSED" if fails == 0 else f"\n{fails} FAILED"); sys.exit(1 if fails else 0)

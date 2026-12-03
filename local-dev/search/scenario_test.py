"""Business-user search scenarios (local catalog): what a business user (user 13) and an admin (user 2) find for everyday
questions — products, dashboards, KPIs, documents, concepts, typos, synonyms — and what the business user must not see."""
import json, os, re, subprocess, sys, concurrent.futures as cf
HERE = os.path.dirname(os.path.abspath(__file__)); TOK = os.environ.get("ISO_TOKENS", os.path.join(HERE, "tok"))
HUB = os.environ.get("SEARCH_HUB_SCRIPT", os.path.join(HERE, "..", "isolation", "iso_hub.mjs"))
SPA = os.path.expanduser("~/Documents/valuepulse/web-spa-client-prod")
def search(user, q):
    r = subprocess.run(["node", HUB, f"{TOK}/token_{user}.txt", q], cwd=SPA, capture_output=True, text=True, timeout=400)
    chunks = json.loads(json.loads(r.stdout.strip().splitlines()[-1])["enterprise"])
    html = "".join(c.get("data", "") for c in chunks if isinstance(c.get("data"), str))
    head = re.search(r"data-search-overview><span>(.*?)</span>", html)
    groups = {g.group(1): [n.replace("&#183;", "·") for n in re.findall(r'data-name="([^"]+)"', g.group(0))] for g in re.finditer(r'data-search-group="(\w+)".*?</section>', html, re.S)}
    order = [g.group(1) for g in re.finditer(r'data-search-group="(\w+)"', html)]
    return {"head": re.sub("<[^>]+>", "", head.group(1)) if head else "", "groups": groups, "order": order}
first = lambda r, g: (r["groups"].get(g) or [""])[0]
anyof = lambda r, g, s: any(s.lower() in n.lower() for n in r["groups"].get(g, []))
B, A = 13, 2  # business user, admin
CASES = [
    (B, "loan portfolio", lambda r: first(r, "products") == "Loan Portfolio Records" and anyof(r, "dashboards", "Loan Portfolio"), "loan product first, loan dashboards"),
    (B, "school meal eligibility", lambda r: first(r, "products") == "California School Meal Program Eligibility" and anyof(r, "dashboards", "Meal Eligibility"), "meal eligibility product and dashboard"),
    (B, "which dashboards show fuel sales?", lambda r: r["order"][:1] == ["dashboards"] and "Fuel Sales" in first(r, "dashboards"), "a 'which dashboards' question lists dashboards first"),
    (B, "airline on-time performance dashboard", lambda r: first(r, "dashboards") == "Airline Operations Performance Overview" and not anyof(r, "dashboards", "Constructor"), "airline dashboard first, no F1 'performance' noise"),
    (B, "constructor performance", lambda r: "Constructor Performance" in first(r, "dashboards"), "constructor dashboards first"),
    (B, "credit card spending at gas stations", lambda r: first(r, "dashboards") == "Gas Station Card Spend Dashboard" and anyof(r, "products", "Debit Card"), "synonyms: credit card spending → card spend dashboard, debit card products"),
    (B, "flight delays", lambda r: anyof(r, "dashboards", "Airline Operations") and anyof(r, "products", "Flight"), "flight delays → airline dashboard and flight products"),
    (B, "revenue forecast", lambda r: first(r, "files") == "Revenue forecast.md", "the revenue forecast document"),
    (B, "q3 board update", lambda r: r["head"].endswith("q3 board update") and first(r, "files") == "Q3 Board Update.md", "'q3' is kept; the board update document"),
    (B, "meeting action items", lambda r: first(r, "files") == "Meeting notes.md" and not anyof(r, "dashboards", "Transaction") and not anyof(r, "dashboards", "Card Spend"), "no 'transaction' matches for 'action'"),
    (B, "student club events", lambda r: first(r, "products") == "Student Club 360" and not anyof(r, "concepts", "Flight Event"), "club products; no flight events for one shared word"),
    (B, "formla 1", lambda r: "you typed formla 1" in r["head"] and first(r, "products") == "Formula 1 360", "typo corrected with a visible note"),
    (B, "loan portfollio", lambda r: "you typed" in r["head"] and first(r, "products") == "Loan Portfolio Records", "typo corrected"),
    (B, "unicorn spaceship", lambda r: sum(len(v) for v in r["groups"].values()) == 0, "nonsense finds nothing (no 'close in meaning' filler)"),
    # permissions: the business user can't see Thrombosis 360, its tables, KPIs or concepts — but can see its dashboard
    (B, "thrombosis", lambda r: list(r["groups"]) == ["dashboards"] and first(r, "dashboards") == "Thrombosis Key Metrics Monthly Trends", "business user: only the dashboard they may open"),
    (B, "patient", lambda r: "kpis" not in r["groups"] and "tables" not in r["groups"] and not anyof(r, "products", "Thrombosis"), "business user: no KPIs, tables or hidden products"),
    (B, "thrombosys", lambda r: "you typed thrombosys" in r["head"] and list(r["groups"]) == ["dashboards"], "a typo correction reveals nothing hidden"),
    (A, "thrombosis", lambda r: first(r, "products") == "Thrombosis Prediction 360" and "kpis" in r["groups"] and "dashboards" in r["groups"], "admin: product, KPIs and dashboard"),
    (A, "laboratory test results", lambda r: first(r, "products") == "Patient Laboratory Test Results", "admin: the lab product first"),
]
with cf.ThreadPoolExecutor(4) as ex: results = list(ex.map(lambda c: search(c[0], c[1]), CASES))
fails = 0
for (user, q, check, what), r in zip(CASES, results):
    good = False
    try: good = bool(check(r))
    except Exception: pass
    print(("PASS " if good else "FAIL ") + f"[{'business' if user == B else 'admin'}] {q!r}: {what}" + ("" if good else f"\n      got {r['head']!r} {json.dumps({k: v[:3] for k, v in r['groups'].items()})}"))
    fails += not good
print(f"\n{fails} failure(s)" if fails else "\nALL PASSED"); sys.exit(1 if fails else 0)

"""Every ValuePulse asset kind is searchable, and only by people who could open it.
User 2 (admin, company 2), user 13 (Bea, business user, company 2), user 19 (company 3). ISO_TOKENS = token folder."""
import json, os, sys, urllib.parse, urllib.request
S = os.environ["ISO_TOKENS"]
def search(user, q):
    tok = open(f"{S}/token_{user}.txt").read().strip()
    r = urllib.request.Request(f"http://localhost:5276/search/everything?q={urllib.parse.quote(q)}&rerank=off", headers={"Authorization": f"Bearer {tok}"})
    d = json.loads(urllib.request.urlopen(r, timeout=60).read())
    return [(h["kind"], h["name"]) for g in d.get("groups", []) for h in g["hits"]]
fails = 0
def check(ok, what):
    global fails
    print(("PASS " if ok else "FAIL ") + what); fails += 0 if ok else 1
def has(user, q, kind, name=None):
    return any(k == kind and (name is None or name.lower() in n.lower()) for k, n in search(user, q))

check(has(2, "Databricks", "connection"), "a connection by name")
check(not has(13, "Databricks", "connection"), "a business user without connection access sees no connections")
check(has(2, "Yared", "person"), "a person by name")
check(has(2, "crew recovery", "scenario"), "a DecisionIQ scenario")
check(has(2, "Q4 business review", "meeting") and has(2, "Q4 business review", "recording"), "a meeting and its recording")
check(not has(13, "Q4 business review", "meeting"), "a meeting the person wasn't in stays hidden")
check(has(2, "airline-360", "channel", "#airline-360"), "a channel with a hyphenated name")
check(has(2, "Meeting notes", "folder", "Meeting notes"), "a WorkIQ folder")
check(not has(13, "Meeting notes", "folder"), "someone else's private folder stays hidden")
check(has(13, "company handbook", "wikispace"), "a company-wide wiki space")
check(not has(13, "Sharing test", "wikispace", "Leadership"), "a members-only wiki space stays hidden")
check(not has(2, "lineage space", "wikispace"), "an archived wiki space isn't offered")
check(has(2, "ATL proposal", "message"), "chat message text")
check(not any(k == "message" and "Q4" in n for k, n in search(13, "ATL proposal")), "messages of a private meeting chat stay hidden")
check(has(2, "weather cancellations", "email"), "email in the person's own inbox")
check(not has(13, "weather cancellations", "email"), "nobody else's inbox")
for q in ["Databricks", "Yared", "Meeting notes", "ATL proposal", "weather cancellations", "airline-360", "crew recovery"]:
    check(not search(19, q) or all(k not in ("connection", "person", "folder", "message", "email", "channel", "scenario", "meeting") for k, _ in search(19, q)), f"another company sees nothing for {q!r}")
print("\nALL PASSED" if fails == 0 else f"\n{fails} FAILED"); sys.exit(1 if fails else 0)

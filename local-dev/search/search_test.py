"""Enterprise search regression ("revenue note" and friends). Seeds: see README (6 files for user 13, one private file
for user 8). Runs the real search hub (Enterprise mode) and checks what is found, in what order, and for whom."""
import json, os, re, subprocess, sys
HERE = os.path.dirname(os.path.abspath(__file__)); TOK = os.environ.get("ISO_TOKENS", os.path.join(HERE, "tok"))
HUB = os.environ.get("SEARCH_HUB_SCRIPT", os.path.join(HERE, "..", "isolation", "iso_hub.mjs"))
SPA = os.path.expanduser("~/Documents/valuepulse/web-spa-client-prod")
fails = []
def ok(c, m): print(("PASS " if c else "FAIL ") + m); c or fails.append(m)
def search(user, q):
    r = subprocess.run(["node", HUB, f"{TOK}/token_{user}.txt", q], cwd=SPA, capture_output=True, text=True, timeout=400)
    chunks = json.loads(json.loads(r.stdout.strip().splitlines()[-1])["enterprise"])
    html = "".join(c.get("data", "") for c in chunks if isinstance(c.get("data"), str))
    head = re.search(r"data-search-overview><span>(.*?)</span>", html)
    files = re.search(r'data-search-group="files".*?</section>', html, re.S)
    names = re.findall(r'data-name="([^"]+)"', files.group(0)) if files else []
    return (re.sub("<[^>]+>", "", head.group(1)) if head else ""), names
head, names = search(13, "revenue note")
print("   files:", names)
pos = {n: i for i, n in enumerate(names)}
ok(head.endswith("revenue note"), f"header keeps both words ({head!r})")
ok(names[:1] == ["Revenue note.md"], "the file named 'Revenue note' is first")
ok("Q3 Board Update.md" in pos, "a revenue note deep inside a long document is found")
ok("Revenue forecast.md" in pos, "a revenue-only file is still found")
ok(pos.get("Q3 Board Update.md", 99) < pos.get("Revenue forecast.md", -1), "a document with the exact phrase ranks above one with only 'revenue'")
generic = [n for n in ("Meeting notes.md", "Notes - 1-1 with manager.md", "Weekly notes.md") if n in pos]
revenue = [pos[n] for n in ("Revenue note.md", "Q3 Board Update.md", "Revenue forecast.md") if n in pos]
ok(all(pos[g] > max(revenue) for g in generic), f"generic notes rank below every revenue file (present: {generic})")
ok("Revenue note - confidential.md" not in pos, "another person's private file isn't shown")
head8, names8 = search(8, "revenue note")
ok("Revenue note - confidential.md" in names8, "its owner does find it")
headT, _ = search(13, "thrombosis")
ok("thrombosi " not in headT + " " and headT.endswith("thrombosis"), f"'thrombosis' isn't cut to 'thrombosi' ({headT!r})")
headD, namesD = search(13, "notes")
ok(any("note" in n.lower() for n in namesD), "a question that is only a file type ('notes') still finds notes")
print(f"\n{len(fails)} failure(s)" if fails else "\nALL PASSED"); sys.exit(1 if fails else 0)

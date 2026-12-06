#!/usr/bin/env python3
"""Rebuild seed/products/*.json from a source environment (the products, dashboards and saved queries named in
seed/products/manifest.json), then scan them for personal data.

  VP_URL=… VP_TOKEN_FILE=… python3 seed/tools/export.py [--only formula-1.json] [--dry-run]

Export from a test company that holds nothing but the sample products — never from a real organisation's company.
Each file is a promotion bundle (valuepulse.bundle/v1, the format of POST /promotion/export and vpctl) made
environment-neutral:
  * connections and tables refer to the seed's connection names ("BIRD · formula_1 · PostgreSQL");
  * people are the placeholder "admin" (the importer becomes the owner), custodians are dropped;
  * the dashboard gets a stable key ("seed-formula-1"); widget-level copies of product records are dropped
    (the board's own sources keep the reference);
  * the saved queries named in the manifest are added (the promotion export only brings queries a dashboard uses);
  * a KPI generated twice for a table (same title and SQL) is kept once;
  * a "seed" block says which connection to create and what to certify after applying.
"""
import argparse
import json
import os

import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scan  # noqa: E402
import vp  # noqa: E402

PRODUCTS = os.path.join(HERE, "..", "products")
PEOPLE_KEYS = {"by", "byname", "reviewedby", "editedby", "updatedby", "createdby", "certifiedby", "author", "owner", "requestedby"}
DEPARTMENT = "Data & Analytics"  # a core domain every new company has
LICENSE = "Built on the BIRD benchmark dev databases (https://bird-bench.github.io/), CC BY-NC 4.0 — non-commercial use, with attribution."


def by_name(items, name, what):
    hits = [x for x in items if (x.get("name") or "").strip().lower() == name.strip().lower()]
    if not hits:
        sys.exit(f"export: {what} \"{name}\" not found in the source environment")
    return hits[0]


def people_to_placeholder(node):
    if isinstance(node, dict):
        for k, v in list(node.items()):
            if k.lower() in PEOPLE_KEYS and isinstance(v, (str, dict)):
                node[k] = "admin" if isinstance(v, str) else {"Id": None}
            elif k.lower() in ("byid", "reviewerid", "ownerid"):
                node[k] = None
            else:
                people_to_placeholder(v)
    elif isinstance(node, list):
        for v in node:
            people_to_placeholder(v)


def drop_widget_copies(node):
    """Widgets keep hydrated copies of their product (source company's ids, names, domains): keep the board's own
    source references only, as the app does for widgets it creates."""
    for w in node.get("widgets") or []:
        if any(isinstance(s, dict) and isinstance(s.get("entity"), dict) for s in w.get("sources") or []):
            w["sources"] = []


def saved_query(q, product_ref, product_id):
    src = q.get("source") or {}
    ent = src.get("entity")
    ent_id = str(ent.get("id")) if isinstance(ent, dict) else str(ent)
    if (src.get("from") or "").lower() != "product" or ent_id != str(product_id):
        sys.exit(f"export: saved query \"{q['name']}\" isn't on the product being exported")
    return {
        "name": q["name"], "note": q.get("note"), "input": q.get("input") or "", "engine": q.get("engine"), "grid": None,
        "sourceFrom": "product", "source": "{{product:%s}}" % product_ref, "semantic": q.get("semantic"),
    }


def export_one(entry, products, boards, queries):
    product = by_name(products, entry["product"], "data product")
    board = by_name(boards, entry["board"]["name"], "dashboard")
    bundle = vp.call("POST", "/promotion/export", {"boards": [board.get("key") or board.get("id")], "products": [int(product["id"])]},
                     what=f"export {entry['product']}")
    conn = entry["connection"]["name"]
    if len(bundle["connections"]) != 1:
        sys.exit(f"export: {entry['product']} uses {len(bundle['connections'])} connections; a seed product must use one")
    bundle["source"] = {"company": "seed", "by": "admin"}
    bundle["connections"][0]["alias"] = conn
    for t in bundle["tables"]:
        t["connection"] = conn
    for p in bundle["products"]:
        p["owner"] = "admin"
        p["custodians"] = []
        p["department"] = DEPARTMENT
        if p.get("ontology"):
            people_to_placeholder(p["ontology"])
    # the same KPI (title and SQL) generated twice for a table: keep the first
    for g in bundle["kpis"]:
        seen, keep = set(), []
        for k in g["items"]:
            sig = ((k.get("title") or "").strip().lower(), (k.get("sql") or "").strip())
            if sig not in seen:
                seen.add(sig)
                keep.append(k)
        g["items"] = keep
    for b in bundle["boards"]:
        b["key"] = entry["board"]["key"]
        b["owner"] = "admin"
        drop_widget_copies(b["document"])
        people_to_placeholder(b["document"])
        doc = b["document"]
        for k in ("thread", "favoritedBy", "viewedBy", "grants", "images", "preview", "outline", "warnings"):
            doc.pop(k, None)
    # saved queries named in the manifest (the export already has the ones the dashboard uses)
    ref = next(p["ref"] for p in bundle["products"] if p["name"] == product["name"])
    have = {q["name"] for q in bundle["queries"]}
    n = len(bundle["queries"])
    for name in entry.get("queries", []):
        if name in have:
            continue
        q = vp.data(vp.call("GET", f"/explorer/{by_name(queries, name, 'saved query')['id']}"))
        n += 1
        bundle["queries"].append({"ref": f"q{n}", **saved_query(q, ref, product["id"])})
    bundle["seed"] = {
        "connection": entry["connection"],
        "certify": entry.get("certify", {}),
        "license": LICENSE,
    }
    return bundle


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--only", help="one file of the manifest")
    ap.add_argument("--dry-run", action="store_true", help="export and scan, don't write")
    a = ap.parse_args()
    manifest = json.load(open(os.path.join(PRODUCTS, "manifest.json")))
    products = vp.data(vp.call("GET", "/products?limit=1000"))
    boards = vp.data(vp.call("GET", "/bi?limit=1000"))
    queries = vp.data(vp.call("GET", "/explorer?limit=1000"))
    for b in boards:
        b.setdefault("key", b.get("id") or b.get("_key"))
    failures = 0
    for entry in manifest["products"]:
        if a.only and entry["file"] != a.only:
            continue
        bundle = export_one(entry, products, boards, queries)
        out = os.path.join(PRODUCTS, entry["file"])
        tmp = out + ".tmp"
        json.dump(bundle, open(tmp, "w"), indent=1, ensure_ascii=False)
        found = scan.scan_file(tmp)
        counts = f"{len(bundle['products'])} products, {len(bundle['semanticViews'])} semantic views, " \
                 f"{sum(len(k['items']) for k in bundle['kpis'])} KPIs, {len(bundle['queries'])} saved queries, {len(bundle['boards'])} dashboard"
        if found:
            failures += 1
            print(f"{entry['file']}: NOT written — {len(found)} personal-data finding(s):")
            for p, why in found[:30]:
                print(f"   {why}   at {p}")
            os.remove(tmp)
        elif a.dry_run:
            print(f"{entry['file']}: clean ({counts}) — dry run, not written")
            os.remove(tmp)
        else:
            os.replace(tmp, out)
            print(f"{entry['file']}: written ({counts})")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())

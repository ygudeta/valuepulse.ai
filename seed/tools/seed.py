#!/usr/bin/env python3
"""Apply the sample data products in seed/products to a ValuePulse install (run through seed/seed.sh).

For each product file in the manifest:
  1. its connection: reused when one with the same name exists, otherwise created from VP_SAMPLES_<ENGINE>_* settings;
  2. waits until the connection's catalog has the product's tables and its first sync jobs have finished;
  3. promotion plan, then apply (products, semantic views, KPIs, ontology, saved queries, dashboard);
  4. certifies the ontology when the file asks for it (every entity reviewed, then certified);
then queues a search re-index. Running it again changes nothing that is already in place.
"""
import argparse
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import vp  # noqa: E402

PRODUCTS = os.path.join(HERE, "..", "products")
ENGINES = {  # engine → platform key, label, settings prefix, setup.sh defaults (host inside its network, port, user/password variables)
    "postgres": ("postgresql", "PostgreSQL", "VP_SAMPLES_PG", ("local-postgres", 5432, "SRC_PG_USER", "SRC_PG_PASSWORD")),
    "mysql": ("mysql", "MySQL", "VP_SAMPLES_MYSQL", ("local-mysql", 3306, "SRC_MYSQL_USER", "SRC_MYSQL_PASSWORD")),
}
SETUP = bool(os.environ.get("VP_NETWORK") or os.environ.get("VP_COMPOSE_PROJECT"))  # run by setup.sh
WANTED = {e.strip().lower() for e in os.environ.get("VP_SAMPLE_ENGINES", "").split(",") if e.strip()}
TIMEOUT = int(os.environ.get("VP_SEED_TIMEOUT", "2700"))
RUNNING = {"queued", "running", "pending", "scheduled", "processing", "enqueued", "awaiting"}


def log(msg):
    print(msg, flush=True)


def find_connection(name):
    for c in vp.data(vp.call("GET", "/connections?limit=1000")):
        if (c.get("name") or "").lower() == name.lower():
            return c
    return None


def connection_payload(spec):
    """How the API reaches the sample database: VP_SAMPLES_<ENGINE>_HOST/_PORT/_USER/_PASSWORD, or setup.sh's
    containers (local-postgres:5432, local-mysql:3306 with SRC_* credentials from deploy/.env)."""
    engine = spec["engine"]
    if engine not in ENGINES:
        return None  # warehouses: seed/warehouses/seed-warehouse.sh creates the connection first
    platform, label, prefix, (dhost, dport, duser, dpass) = ENGINES[engine]
    host = os.environ.get(f"{prefix}_HOST") or (dhost if SETUP else None)
    if not host:
        return None
    return {
        "name": spec["name"], "status": "active", "platform": platform,
        "note": f"BIRD benchmark sample database \"{spec['database']}\" (https://bird-bench.github.io/, CC BY-NC 4.0). Created by seed/seed.sh.",
        "resource": {"host": host, "port": int(os.environ.get(f"{prefix}_PORT") or (dport if SETUP else ENGINE_PORT[engine])), "database": spec["database"]},
        "auth": {"method": "userpass", "credentials": {"username": os.environ.get(f"{prefix}_USER") or os.environ.get(duser, ""),
                                                        "password": os.environ.get(f"{prefix}_PASSWORD") or os.environ.get(dpass, "")}},
    }


ENGINE_PORT = {"postgres": 5432, "mysql": 3306}


CREATED = set()  # connections this run created: only their first sync is waited for


def ensure_connection(spec, dry):
    c = find_connection(spec["name"])
    if c:
        log(f"  connection \"{spec['name']}\" exists (id {c['id']})")
        CREATED.discard(c["id"])
        return c["id"]
    payload = connection_payload(spec)
    if payload is None:
        why = f"{ENGINES[spec['engine']][2]}_HOST isn't set" if spec["engine"] in ENGINES else "create it first"
        log(f"  skip: no connection \"{spec['name']}\" ({why})")
        return None
    if dry:
        log(f"  would create connection \"{spec['name']}\" → {payload['resource']['host']}:{payload['resource']['port']}/{spec['database']}")
        return None
    test = vp.call("POST", "/connections/test", payload, ok=None)
    if (test.get("status") or "").lower() not in ("connected", "ok", "success"):
        raise SystemExit(f"seed: can't reach {spec['name']} at {payload['resource']['host']}:{payload['resource']['port']}: {test.get('message') or test}")
    c = vp.data(vp.call("POST", "/connections", payload, what=f"create connection {spec['name']}"))
    log(f"  created connection \"{spec['name']}\" (id {c['id']}); its catalog is being read")
    CREATED.add(c["id"])
    return c["id"]


def plan(bundle, mapping, apply=False):
    status, res = vp._raw("POST", "/promotion/" + ("apply" if apply else "plan"), {"bundle": bundle, "mapping": mapping}, vp.token())
    if status == 409 and "plan" in res:
        return res["plan"], False
    if status != 200:
        raise vp.ApiError(status, res, "promotion " + ("apply" if apply else "plan"))
    return res, True


def errors(result, kinds=None):
    return [i for i in result.get("items", []) if i["action"] == "error" and (kinds is None or i["kind"] in kinds)]


def wait_for_catalog(bundle, mapping, conn_id):
    """Until every table of the bundle is in the catalog and the connection's sync jobs are done: idle for two polls
    in a row (table jobs are queued a little after the catalog appears), or stalled — nothing running and nothing
    changing for VP_SEED_STALL seconds (steps queued behind a failed one, e.g. AI steps without an AI key, never run)."""
    start, last, idle = time.time(), "", 0
    stall = int(os.environ.get("VP_SEED_STALL", "180"))
    seen, since = None, time.time()
    while True:
        result, _ = plan(bundle, mapping)
        missing = errors(result, {"connection", "table"})
        running, queued, signature = (0, 0, None) if missing else jobs_state(conn_id)
        if signature != seen:
            seen, since = signature, time.time()
        stalled = not missing and queued + running > 0 and time.time() - since >= stall
        idle = idle + 1 if not missing and (running + queued == 0 or stalled) else 0
        if idle >= 2 or stalled:
            if stalled:
                log(f"  {running + queued} sync step(s) made no progress for {stall}s (steps behind a failed one, e.g. AI steps without an AI key, don't run); going on")
            return result
        state = (f"{len(missing)} table(s) not in the catalog yet" if missing else
                 f"{running + queued} sync step(s) to finish" if running + queued else "sync jobs settling")
        if time.time() - start > TIMEOUT:
            raise SystemExit(f"seed: gave up after {TIMEOUT}s: {state} (VP_SEED_TIMEOUT)")
        if state != last:
            log(f"  waiting: {state}")
            last = state
        time.sleep(15)


def jobs_state(conn_id):
    """(running, queued, signature) of the sync steps (catalog, descriptions, KPIs, semantic views) of the connection's
    latest run. The seed's semantic views and KPIs are applied after them, so a late step doesn't overwrite them."""
    if conn_id is None or os.environ.get("VP_SEED_WAIT_JOBS", "1") == "0":
        return 0, 0, None
    status, res = vp._raw("GET", f"/jobs/connection/{conn_id}", None, vp.token())
    if status != 200:
        return 0, 0, None
    runs = res.get("runs") or []
    tasks = runs[0].get("tasks", []) if runs else []
    states = [(t.get("status") or "").lower() for t in tasks]
    running = sum(1 for x in states if x in ("running", "processing"))
    queued = sum(1 for x in states if x in RUNNING) - running
    if not tasks and (res.get("status") or "").lower() in RUNNING:
        running = 1
    # progress = steps finishing; failed steps that Hangfire retries flip between states without progressing
    return running, queued, sum(1 for x in states if x in ("succeeded", "completed", "done"))


def show(result):
    icons = {"create": "+", "update": "~", "unchanged": "=", "delete": "-", "error": "!"}
    counts = {}
    for i in result.get("items", []):
        counts.setdefault(i["kind"], {}).setdefault(i["action"], 0)
        counts[i["kind"]][i["action"]] += 1
        if i["action"] in ("error",) or i["kind"] in ("dashboard", "ontology") and i["action"] != "unchanged":
            log(f"    {icons.get(i['action'], '?')} {i['kind']} {i['name']} [{i['action']}]" + (f" → {i['targetId']}" if i.get("targetId") else ""))
            for n in i.get("notes", []):
                log(f"        {n}")
    log("    " + "; ".join(f"{k}: " + ", ".join(f"{n} {a}" for a, n in sorted(v.items())) for k, v in counts.items()))


def certify_ontology(product_name):
    products = vp.data(vp.call("GET", "/products?limit=1000"))
    p = next((x for x in products if x.get("name") == product_name and x.get("kit") == "360"), None)
    if not p:
        log(f"  certify: product \"{product_name}\" not found")
        return False
    o = vp.call("GET", f"/products/{p['id']}/ontology", ok=None)
    if not o.get("entities"):
        log("  certify: no ontology")
        return False
    if (o.get("certification") or {}).get("status") == "certified":
        log("  ontology already certified")
        return True
    keys = [e["key"] for e in o["entities"] if (e.get("review") or {}).get("reviewed") is not True]
    if keys:
        vp.call("POST", f"/products/{p['id']}/ontology/review", {"version": o["version"], "keys": keys, "reviewed": True}, what="review ontology")
        o = vp.call("GET", f"/products/{p['id']}/ontology")
    r = vp.call("POST", f"/products/{p['id']}/ontology/certify", {"version": o["version"]}, ok=None)
    ok = (r.get("certification") or {}).get("status") == "certified"
    log("  ontology certified" if ok else f"  ontology not certified: {r.get('message') or r.get('error') or r}")
    return ok


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--plan", action="store_true", help="dry run: show what would change, create nothing")
    ap.add_argument("--only", help="one product file, e.g. formula-1.json")
    ap.add_argument("--map", help="extra mapping file (connection / database names that differ here)")
    ap.add_argument("--products-dir", default=PRODUCTS, help="folder with manifest.json and the product files (default: seed/products)")
    a = ap.parse_args()

    manifest = json.load(open(os.path.join(a.products_dir, "manifest.json")))
    extra = json.load(open(a.map)) if a.map else {}
    failed, done, skipped = [], [], []
    log(f"ValuePulse seed → {vp.URL}" + ("  (plan only)" if a.plan else ""))
    for entry in manifest["products"]:
        if a.only and entry["file"] != a.only:
            continue
        bundle = json.load(open(os.path.join(a.products_dir, entry["file"])))
        seed = bundle.get("seed") or {}
        spec = seed.get("connection") or entry["connection"]
        log(f"\n{entry['product']}  ({entry['file']})")
        if WANTED and spec["engine"] in ENGINES and spec["engine"] not in WANTED:
            log(f"  skip: {spec['engine']} isn't in VP_SAMPLE_ENGINES ({', '.join(sorted(WANTED))})")
            skipped.append(entry["product"])
            continue
        mapping = {"connections": dict(extra.get("connections", {})), "databases": dict(extra.get("databases", {})),
                   "replaceKpis": os.environ.get("VP_SEED_REPLACE_KPIS", "1") != "0"}
        try:
            target_name = mapping["connections"].get(spec["name"], spec["name"])
            conn_id = ensure_connection({**spec, "name": target_name}, a.plan)
            if conn_id is None and not find_connection(target_name):
                skipped.append(entry["product"])
                continue
            if a.plan:
                result, _ = plan(bundle, mapping)
                show(result)
                (failed if errors(result) else done).append(entry["product"])
                continue
            # a connection that was already there: its first sync is long done, its tables are enough
            result = wait_for_catalog(bundle, mapping, conn_id if conn_id in CREATED else None)
            if errors(result):
                show(result)
                failed.append(entry["product"])
                continue
            result, ok = plan(bundle, mapping, apply=True)
            show(result)
            if not ok:
                failed.append(entry["product"])
                continue
            if (seed.get("certify") or {}).get("ontology"):
                certify_ontology(entry["product"])
            done.append(entry["product"])
        except vp.ApiError as e:
            log(f"  failed: {e}")
            failed.append(entry["product"])

    if done and not a.plan and os.environ.get("VP_SEED_REINDEX", "1") != "0":
        status, _ = vp._raw("GET", "/api/admin/search/reindex-all", None, vp.token())
        log("\nsearch re-index queued" if status in (200, 202) else
            f"\nsearch re-index not queued (HTTP {status}: needs a back-office admin, e.g. the bootstrap Superadmin)")
    log(f"\n{'planned' if a.plan else 'seeded'}: {len(done)}" + (f", skipped: {', '.join(skipped)}" if skipped else "")
        + (f", FAILED: {', '.join(failed)}" if failed else ""))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

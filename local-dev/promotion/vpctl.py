#!/usr/bin/env python3
"""vpctl — promote ValuePulse dashboards, data products and saved queries between environments.

  vpctl export --env dev --boards 3375643 [--products 208] -o bundles/thrombosis.json
  vpctl plan   --env prod bundles/thrombosis.json [--map mappings/prod.json]
  vpctl apply  --env prod bundles/thrombosis.json [--map mappings/prod.json]

Environments come from vpctl.json (next to this file, or --config) :
  { "environments": { "dev":  { "url": "https://api-dev.example.com" },
                      "prod": { "url": "https://api.example.com" } } }
and credentials from an integration (Access management → Integrations) in each environment:
  VPCTL_<ENV>_CLIENT_ID / VPCTL_<ENV>_CLIENT_SECRET   (e.g. VPCTL_PROD_CLIENT_SECRET)
or, for local testing, VPCTL_<ENV>_TOKEN_FILE pointing at a bearer token.

The bundle is a plain JSON file: commit it, review it in a pull request, and let CI run plan on the pull request
and apply on merge. Exit codes: 0 ok, 1 plan/apply has errors, 2 usage or connection problems.
"""
import argparse, json, os, sys, urllib.request, urllib.parse, urllib.error

HERE = os.path.dirname(os.path.abspath(__file__))


def fail(msg, code=2):
    print(f"vpctl: {msg}", file=sys.stderr)
    sys.exit(code)


def env_config(name, config_path):
    path = config_path or os.path.join(HERE, "vpctl.json")
    try:
        envs = json.load(open(path))["environments"]
    except FileNotFoundError:
        fail(f"no config at {path}")
    if name not in envs:
        fail(f"environment '{name}' isn't in {path} (have: {', '.join(envs)})")
    return envs[name]["url"].rstrip("/")


def token_for(name, url):
    key = name.upper().replace("-", "_")
    tf = os.environ.get(f"VPCTL_{key}_TOKEN_FILE")
    if tf:
        return open(tf).read().strip()
    cid, secret = os.environ.get(f"VPCTL_{key}_CLIENT_ID"), os.environ.get(f"VPCTL_{key}_CLIENT_SECRET")
    if not cid or not secret:
        fail(f"set VPCTL_{key}_CLIENT_ID and VPCTL_{key}_CLIENT_SECRET (an integration in that environment)")
    body = urllib.parse.urlencode({"grant_type": "client_credentials", "client_id": cid, "client_secret": secret}).encode()
    status, res = http("POST", f"{url}/oauth/token", None, body, "application/x-www-form-urlencoded")
    if status != 200:
        fail(f"{name}: sign-in failed ({status}): {res.get('error_description') or res}")
    return res["access_token"]


def http(method, url, token, body=None, ctype="application/json"):
    headers = {"content-type": ctype, "accept": "application/json"}
    if token:
        headers["authorization"] = "Bearer " + token
    req = urllib.request.Request(url, method=method, data=body, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=600) as r:
            raw = r.read()
            return r.status, (json.loads(raw) if raw else {})
    except urllib.error.HTTPError as e:
        raw = e.read()
        try:
            return e.code, json.loads(raw)
        except ValueError:
            return e.code, {"message": raw[:300].decode("utf-8", "ignore")}
    except urllib.error.URLError as e:
        fail(f"can't reach {url}: {e.reason}")


def show(result, verb):
    icons = {"create": "+", "update": "~", "unchanged": "=", "delete": "-", "error": "!"}
    for i in result.get("items", []):
        target = f" → {i['targetId']}" if i.get("targetId") else ""
        print(f"  {icons.get(i['action'], '?')} {i['kind']:<10} {i['name']}{target}  [{i['action']}]")
        for n in i.get("notes", []):
            print(f"      {n}")
    counts = {}
    for i in result.get("items", []):
        counts[i["action"]] = counts.get(i["action"], 0) + 1
    print(f"\n{verb}: " + ", ".join(f"{v} {k}" for k, v in sorted(counts.items())))
    if result.get("notIncluded"):
        print("Not promoted (by design): " + "; ".join(result["notIncluded"]))
    return sum(1 for i in result.get("items", []) if i["action"] == "error")


def main():
    ap = argparse.ArgumentParser(prog="vpctl", description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--config")
    sub = ap.add_subparsers(dest="cmd", required=True)
    ex = sub.add_parser("export", help="write a bundle from an environment")
    ex.add_argument("--env", required=True)
    ex.add_argument("--boards", default="", help="dashboard keys, comma-separated")
    ex.add_argument("--products", default="", help="data product ids, comma-separated")
    ex.add_argument("-o", "--out", required=True)
    for name in ("plan", "apply"):
        p = sub.add_parser(name, help=f"{name} a bundle in an environment")
        p.add_argument("bundle")
        p.add_argument("--env", required=True)
        p.add_argument("--map", help="mapping file: connection and database names that differ in this environment")
    a = ap.parse_args()

    url = env_config(a.env, a.config)
    token = token_for(a.env, url)
    if a.cmd == "export":
        body = {"boards": [x for x in a.boards.split(",") if x], "products": [int(x) for x in a.products.split(",") if x]}
        status, res = http("POST", f"{url}/promotion/export", token, json.dumps(body).encode())
        if status != 200:
            fail(f"export failed ({status}): {res.get('message', res)}")
        os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
        json.dump(res, open(a.out, "w"), indent=2, ensure_ascii=False)
        print(f"wrote {a.out}: {len(res['boards'])} dashboards, {len(res['products'])} data products, "
              f"{len(res['queries'])} saved queries, {len(res['tables'])} tables on {len(res['connections'])} connections")
        return 0
    bundle = json.load(open(a.bundle))
    mapping = json.load(open(a.map)) if a.map else {}
    status, res = http("POST", f"{url}/promotion/{a.cmd}", token, json.dumps({"bundle": bundle, "mapping": mapping}).encode())
    if status == 409 and "plan" in res:
        print(res["message"])
        show(res["plan"], "plan")
        return 1
    if status != 200:
        fail(f"{a.cmd} failed ({status}): {res.get('message', res)}")
    errors = show(res, "applied" if a.cmd == "apply" else "plan")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())

"""--check: read-only verification of the privileges and settings seed-warehouse.sh needs, before it creates anything.

Only reads: SHOW / DESC statements in Snowflake, GET requests in Databricks, describe / get-iam-policy / list calls in
Google Cloud. Prints what is in place (✓), what is missing (✗, with the fix) and what can't be confirmed from here (?).
With --dry-run it prints the read calls it would make and runs none.
"""
import json
import os
import subprocess
import urllib.error
import urllib.request

OK, MISSING, UNKNOWN = "✓", "✗", "?"


class Report:
    def __init__(self, dry):
        self.dry, self.rows = dry, []

    def add(self, status, item, detail="", fix=""):
        self.rows.append((status, item, detail, fix))

    def show(self, title):
        print(f"\n{title}")
        for status, item, detail, fix in self.rows:
            print(f"  {status} {item}" + (f" — {detail}" if detail else ""))
            if fix and status != OK:
                print(f"      fix: {fix}")
        missing = sum(1 for r in self.rows if r[0] == MISSING)
        unknown = sum(1 for r in self.rows if r[0] == UNKNOWN)
        print(f"\n{missing} missing, {unknown} to confirm by hand" + ("" if missing else " — nothing blocks the load"))
        return 1 if missing else 0


def _read(cmd, dry, label=None):
    """Runs a read-only command and returns its JSON output (None when it fails or in a dry run)."""
    if dry:
        print("  would read: " + (label or " ".join(cmd)))
        return None
    try:
        out = subprocess.run(cmd, capture_output=True, text=True, timeout=120)
    except (OSError, subprocess.TimeoutExpired) as e:
        return {"_error": str(e)}
    if out.returncode:
        return {"_error": (out.stderr or out.stdout).strip()[:300]}
    try:
        return json.loads(out.stdout or "null")
    except ValueError:
        return {"_text": out.stdout.strip()}


def _err(x):
    return isinstance(x, dict) and ("_error" in x)


# ------------------------------------------------------------------ Snowflake

def snowflake(db, schema, owns_top, dry):
    r = Report(dry)
    conn = ["-c", os.environ["VP_SNOWFLAKE_CLI_CONNECTION"]] if os.environ.get("VP_SNOWFLAKE_CLI_CONNECTION") else []

    def sql(q):
        res = _read(["snow", "sql", "-q", q, "--format", "json"] + conn, dry, f"snow sql -q \"{q}\"")
        return res if not _err(res) else res

    who = sql("SELECT CURRENT_USER() AS U, CURRENT_ROLE() AS R, CURRENT_ACCOUNT() AS A")
    role = os.environ.get("VP_SNOWFLAKE_ROLE") or (who[0].get("R") if isinstance(who, list) and who else None) or "<role>"
    user = os.environ.get("VP_SNOWFLAKE_USER") or (who[0].get("U") if isinstance(who, list) and who else "<user>")
    if dry:
        r.add(UNKNOWN, "Snowflake CLI signs in", "dry run")
    elif _err(who) or not who:
        r.add(MISSING, "Snowflake CLI signs in", (who or {}).get("_error", ""), "configure a `snow` connection (snow connection add) and set VP_SNOWFLAKE_CLI_CONNECTION")
        return r
    else:
        r.add(OK, "Snowflake CLI signs in", f"user {user}, role {role}")

    grants = sql(f"SHOW GRANTS TO ROLE {role}")
    have = set()
    if isinstance(grants, list):
        for g in grants:
            have.add((str(g.get("privilege", "")).upper(), str(g.get("granted_on", "")).upper(), str(g.get("name", "")).upper().replace('"', "")))
    powerful = role.upper() in ("ACCOUNTADMIN", "SYSADMIN")

    def granted(priv, on, name=""):
        return powerful or any(p in (priv, "OWNERSHIP") and o == on and (not name or n == name.upper() or n.endswith("." + name.upper())) for p, o, n in have)

    def need(item, priv, on, name, fix):
        if dry:
            r.add(UNKNOWN, item, "dry run")
        elif granted(priv, on, name):
            r.add(OK, item)
        else:
            r.add(UNKNOWN if not isinstance(grants, list) else MISSING, item,
                  f"not granted to {role} directly (it may come through another role)", fix)

    dbs = sql(f"SHOW DATABASES LIKE '{db}'")
    exists = isinstance(dbs, list) and len(dbs) > 0
    if dry:
        r.add(UNKNOWN, f"database {db}", "dry run")
    elif exists:
        r.add(OK, f"database {db} exists")
        need(f"CREATE SCHEMA on database {db}", "CREATE SCHEMA", "DATABASE", db, f"GRANT CREATE SCHEMA, USAGE ON DATABASE {db} TO ROLE {role};")
    elif owns_top:
        need(f"CREATE DATABASE (to create {db})", "CREATE DATABASE", "ACCOUNT", "",
             f"GRANT CREATE DATABASE ON ACCOUNT TO ROLE {role}; — or set VP_SNOWFLAKE_DATABASE to an existing database")
    else:
        r.add(MISSING, f"database {db}", "doesn't exist (VP_SNOWFLAKE_DATABASE)", "create it, or leave VP_SNOWFLAKE_DATABASE unset to let the script create VALUEPULSE_SAMPLES")
    wh = os.environ.get("VP_SNOWFLAKE_WAREHOUSE", "<warehouse>")
    need(f"USAGE on warehouse {wh}", "USAGE", "WAREHOUSE", wh, f"GRANT USAGE ON WAREHOUSE {wh} TO ROLE {role};")

    vol = os.environ.get("VP_SNOWFLAKE_EXTERNAL_VOLUME", "SNOWFLAKE_MANAGED")
    if vol == "SNOWFLAKE_MANAGED":
        r.add(OK, "external volume", "SNOWFLAKE_MANAGED (Snowflake's own storage, nothing to grant)")
    elif os.environ.get("VP_SNOWFLAKE_VOLUME_URL"):
        need(f"CREATE EXTERNAL VOLUME (to create {vol})", "CREATE EXTERNAL VOLUME", "ACCOUNT", "",
             f"GRANT CREATE EXTERNAL VOLUME ON ACCOUNT TO ROLE {role}; (ACCOUNTADMIN), then let Snowflake's identity (DESC EXTERNAL VOLUME {vol}) write to the bucket")
    else:
        vols = sql(f"SHOW EXTERNAL VOLUMES LIKE '{vol}'")
        if dry:
            r.add(UNKNOWN, f"external volume {vol}", "dry run")
        elif isinstance(vols, list) and vols:
            need(f"USAGE on external volume {vol}", "USAGE", "EXTERNAL_VOLUME", vol, f"GRANT USAGE ON EXTERNAL VOLUME {vol} TO ROLE {role};")
        else:
            r.add(MISSING, f"external volume {vol}", "not found", "create it (VP_SNOWFLAKE_VOLUME_URL lets the script do it) or use SNOWFLAKE_MANAGED")

    # ValuePulse's own user: key pair (Horizon catalog tokens are signed with it) and network policy
    vp_user = os.environ.get("VP_SNOWFLAKE_USER", user)
    desc = sql(f"DESC USER {vp_user}")
    if dry:
        r.add(UNKNOWN, f"key pair on user {vp_user}", "dry run")
    elif isinstance(desc, list):
        fp = next((d.get("value") for d in desc if str(d.get("property", "")).upper() == "RSA_PUBLIC_KEY_FP"), None)
        r.add(OK if fp and fp != "null" else MISSING, f"key pair on user {vp_user}", fp or "no RSA_PUBLIC_KEY",
              f"ALTER USER {vp_user} SET RSA_PUBLIC_KEY = '<public key>'; and give ValuePulse the private key (VP_SNOWFLAKE_PRIVATE_KEY_FILE)")
    else:
        r.add(UNKNOWN, f"key pair on user {vp_user}", "can't DESC USER with this role", f"how to check: DESC USER {vp_user}; → RSA_PUBLIC_KEY_FP is set")
    for scope in (f"USER {vp_user}", "ACCOUNT"):
        p = sql(f"SHOW PARAMETERS LIKE 'NETWORK_POLICY' IN {scope}")
        if dry:
            continue
        val = p[0].get("value") if isinstance(p, list) and p else None
        if val:
            r.add(UNKNOWN, f"network policy on {scope.lower()}", val,
                  f"how to check: DESC NETWORK POLICY {val}; — its allowed list must include the ValuePulse server's address (and the engines' address for Horizon)")
        elif isinstance(p, list):
            r.add(OK, f"network policy on {scope.lower()}", "none")
    reader = os.environ.get("VP_SNOWFLAKE_ROLE", role)
    r.add(UNKNOWN, f"Horizon Iceberg REST reads for role {reader}",
          "the engines ask Horizon for the role in the token's scope (session:role:<role>)",
          f"how to check: SHOW GRANTS TO ROLE {reader}; → USAGE on database {db} and schema {schema}, SELECT on its tables (owning them counts)")
    return r


# ------------------------------------------------------------------ Databricks

def databricks(catalog, schema, owns_top, dry):
    r = Report(dry)
    host = os.environ.get("DATABRICKS_HOST", "https://<workspace>").rstrip("/")

    def get(path):
        if dry:
            print(f"  would read: GET {host}{path}")
            return None, None
        req = urllib.request.Request(host + path, headers={"authorization": "Bearer " + os.environ.get("DATABRICKS_TOKEN", "")})
        try:
            with urllib.request.urlopen(req, timeout=60) as x:
                return x.status, json.loads(x.read() or b"{}")
        except urllib.error.HTTPError as e:
            return e.code, {}
        except urllib.error.URLError as e:
            return 0, {"_error": str(e.reason)}

    st, me = get("/api/2.0/preview/scim/v2/Me")
    principal = (me or {}).get("userName") or "<you>"
    reader = os.environ.get("VP_DATABRICKS_READER", principal)
    if not dry and st != 200:
        r.add(MISSING, "token works", f"HTTP {st}", "set DATABRICKS_HOST and DATABRICKS_TOKEN (a personal access token)")
        return r
    r.add(UNKNOWN if dry else OK, "token works", "dry run" if dry else f"as {principal}")

    def privileges(kind, name, who):
        s, p = get(f"/api/2.1/unity-catalog/effective-permissions/{kind}/{name}?principal={urllib.request.quote(who)}")
        out = set()
        for a in (p or {}).get("privilege_assignments", []):
            out |= {x.get("privilege") for x in a.get("privileges", [])}
        return s, out

    st, assign = get("/api/2.1/unity-catalog/current-metastore-assignment")
    mid = (assign or {}).get("metastore_id", "<metastore>")
    st, ms = get(f"/api/2.1/unity-catalog/metastores/{mid}")
    if dry:
        r.add(UNKNOWN, "metastore External data access", "dry run")
    else:
        ext = (ms or {}).get("external_access_enabled")
        r.add(OK if ext else MISSING, "metastore External data access", str(ext),
              "a metastore admin turns on Catalog Explorer → (gear) Metastore → External data access; how to check: "
              f"GET /api/2.1/unity-catalog/metastores/{mid} → external_access_enabled")

    st, cat = get(f"/api/2.1/unity-catalog/catalogs/{catalog}")
    if dry:
        r.add(UNKNOWN, f"catalog {catalog}", "dry run")
    elif st == 200:
        r.add(OK, f"catalog {catalog} exists")
        s, privs = privileges("catalog", catalog, principal)
        ok = {"USE_CATALOG", "CREATE_SCHEMA"} <= privs or "ALL_PRIVILEGES" in privs or cat.get("owner") == principal
        r.add(OK if ok else MISSING, f"USE CATALOG + CREATE SCHEMA on {catalog}", ", ".join(sorted(privs)) or "none",
              f"GRANT USE CATALOG, CREATE SCHEMA ON CATALOG `{catalog}` TO `{principal}`")
    elif owns_top:
        s, privs = privileges("metastore", mid, principal)
        r.add(OK if "CREATE_CATALOG" in privs or "ALL_PRIVILEGES" in privs else MISSING, f"CREATE CATALOG (to create {catalog})",
              ", ".join(sorted(privs)) or "none", f"GRANT CREATE CATALOG ON METASTORE TO `{principal}` — or set VP_DATABRICKS_CATALOG to an existing catalog")
        if not (ms or {}).get("storage_root") and not os.environ.get("VP_DATABRICKS_MANAGED_LOCATION"):
            r.add(MISSING, "managed storage for a new catalog", "the metastore has no storage root",
                  "set VP_DATABRICKS_MANAGED_LOCATION to an external location path you may use (CREATE MANAGED STORAGE on it)")
    else:
        r.add(MISSING, f"catalog {catalog}", "doesn't exist (VP_DATABRICKS_CATALOG)", "create it, or leave VP_DATABRICKS_CATALOG unset to let the script create valuepulse_samples")

    st, sch = get(f"/api/2.1/unity-catalog/schemas/{catalog}.{schema}")
    if not dry and st == 200:
        s, privs = privileges("schema", f"{catalog}.{schema}", reader)
        ok = "EXTERNAL_USE_SCHEMA" in privs or "ALL_PRIVILEGES" in privs
        r.add(OK if ok else MISSING, f"EXTERNAL USE SCHEMA on {catalog}.{schema} for {reader}", ", ".join(sorted(privs)) or "none",
              f"GRANT EXTERNAL USE SCHEMA ON SCHEMA `{catalog}`.`{schema}` TO `{reader}` (not possible on default-storage schemas in Free Edition)")
    else:
        r.add(UNKNOWN, f"EXTERNAL USE SCHEMA on {catalog}.{schema}", "the schema doesn't exist yet",
              "set VP_DATABRICKS_READER (the principal of ValuePulse's token) and the load grants it; how to check afterwards: "
              f"GET /api/2.1/unity-catalog/effective-permissions/schema/{catalog}.{schema}")
    wid = os.environ.get("VP_DATABRICKS_WAREHOUSE_ID", "<warehouse>")
    st, w = get(f"/api/2.0/sql/warehouses/{wid}")
    if dry:
        r.add(UNKNOWN, f"SQL warehouse {wid}", "dry run")
    else:
        r.add(OK if st == 200 else MISSING, f"SQL warehouse {wid}", (w or {}).get("state", f"HTTP {st}"), "set VP_DATABRICKS_WAREHOUSE_ID; you need CAN USE on it")
    r.add(UNKNOWN, "managed Iceberg tables", f"VP_DATABRICKS_TABLE_FORMAT={os.environ.get('VP_DATABRICKS_TABLE_FORMAT', 'iceberg')}",
          "if CREATE TABLE … USING ICEBERG is refused (preview not enabled), use VP_DATABRICKS_TABLE_FORMAT=uniform")
    return r


# ------------------------------------------------------------------ BigQuery

def bigquery(project, dataset, dry):
    r = Report(dry)
    loc = os.environ.get("VP_BIGQUERY_LOCATION", "US")
    bucket = os.environ.get("VP_BIGQUERY_BUCKET", "<bucket>").removeprefix("gs://").rstrip("/")
    conn = os.environ.get("VP_BIGQUERY_CONNECTION", f"{project}.{loc.lower()}.<connection>")
    key = os.environ.get("VP_BIGQUERY_KEY_FILE")
    reader = json.load(open(key)).get("client_email") if key and os.path.exists(key) else None

    acct = _read(["gcloud", "config", "get-value", "account", "--format=json"], dry)
    me = acct if isinstance(acct, str) else None
    r.add(UNKNOWN if dry else (OK if me else MISSING), "gcloud signed in", "dry run" if dry else (me or str(acct)), "gcloud auth login")
    domain = me.rpartition("@")[2].lower() if me else ""  # service accounts are …@<x>.gserviceaccount.com
    is_sa = domain == "gserviceaccount.com" or domain.endswith(".gserviceaccount.com")
    member = (("serviceAccount:" if is_sa else "user:") + me) if me else None

    svcs = _read(["gcloud", "services", "list", "--enabled", f"--project={project}", "--format=json(config.name)"], dry)
    names = {s.get("config", {}).get("name") for s in svcs} if isinstance(svcs, list) else set()
    for api in ("bigquery.googleapis.com", "bigqueryconnection.googleapis.com", "biglake.googleapis.com", "storage.googleapis.com"):
        r.add(UNKNOWN if dry or not isinstance(svcs, list) else (OK if api in names else MISSING), f"API {api}",
              "dry run" if dry else "", f"gcloud services enable {api} --project={project}")

    policy = _read(["gcloud", "projects", "get-iam-policy", project, "--format=json"], dry)

    def roles_of(m):
        return {b["role"] for b in (policy or {}).get("bindings", []) if m in b.get("members", [])} if isinstance(policy, dict) and "bindings" in policy else None

    def need_roles(who, m, wanted, fix):
        got = roles_of(m) if m else None
        if dry or got is None:
            r.add(UNKNOWN, f"{who}: {' + '.join(wanted)}", "dry run" if dry else "can't read the project's IAM policy", fix)
            return
        strong = {"roles/owner", "roles/editor", "roles/bigquery.admin"}
        missing = [w for w in wanted if w not in got and not (got & strong and w.startswith("roles/bigquery"))]
        r.add(OK if not missing else MISSING, f"{who}: {' + '.join(wanted)}", ", ".join(sorted(got)) or "none", fix + " ".join(missing))

    need_roles(f"you ({me or '?'})", member, ["roles/bigquery.dataEditor", "roles/bigquery.jobUser"],
               f"gcloud projects add-iam-policy-binding {project} --member={member or 'user:<you>'} --role=")
    if reader:
        need_roles(f"ValuePulse ({reader})", "serviceAccount:" + reader, ["roles/bigquery.dataViewer", "roles/bigquery.jobUser", "roles/biglake.viewer"],
                   f"gcloud projects add-iam-policy-binding {project} --member=serviceAccount:{reader} --role=")
    else:
        r.add(UNKNOWN, "ValuePulse's service account", "VP_BIGQUERY_KEY_FILE not set", "set it to the key JSON ValuePulse will use")

    c = _read(["bq", "show", "--connection", "--format=json", conn], dry)
    csa = (c or {}).get("cloudResource", {}).get("serviceAccountId") if isinstance(c, dict) else None
    if dry:
        r.add(UNKNOWN, f"BigQuery connection {conn}", "dry run")
    else:
        r.add(OK if csa else MISSING, f"BigQuery connection {conn}", csa or (c or {}).get("_error", "not found"),
              f"bq mk --connection --location={loc} --project_id={project} --connection_type=CLOUD_RESOURCE <id>; set VP_BIGQUERY_CONNECTION=project.location.id")
    bpol = _read(["gcloud", "storage", "buckets", "get-iam-policy", f"gs://{bucket}", "--format=json"], dry)

    def bucket_roles(m):
        return {b["role"] for b in (bpol or {}).get("bindings", []) if m in b.get("members", [])} if isinstance(bpol, dict) and "bindings" in bpol else None

    for who, m, ok_roles, fix_role in (("the connection's service account", f"serviceAccount:{csa}" if csa else None, {"roles/storage.objectAdmin", "roles/storage.objectUser"}, "roles/storage.objectAdmin"),
                                       ("ValuePulse's service account", f"serviceAccount:{reader}" if reader else None, {"roles/storage.objectViewer", "roles/storage.objectAdmin", "roles/storage.objectUser"}, "roles/storage.objectViewer")):
        got = bucket_roles(m) if m else None
        fix = f"gcloud storage buckets add-iam-policy-binding gs://{bucket} --member={m or '<member>'} --role={fix_role}"
        if dry or got is None:
            r.add(UNKNOWN, f"{who} on gs://{bucket}", "dry run" if dry else "can't read (bucket IAM or the member is unknown)", fix)
        else:
            r.add(OK if got & ok_roles else MISSING, f"{who} on gs://{bucket}", ", ".join(sorted(got)) or "none", fix)

    wh = os.environ.get("VP_BIGQUERY_ICEBERG_WAREHOUSE", f"bq://projects/{project}")
    cat = os.environ.get("VP_BIGQUERY_ICEBERG_CATALOG")
    if cat:
        d = _read(["gcloud", "alpha", "biglake", "iceberg", "catalogs", "describe", cat, f"--project={project}", "--format=json"], dry)
        text = json.dumps(d or {}).upper()
        r.add(UNKNOWN if dry else (OK if "VENDED" in text else MISSING), f"BigLake metastore catalog {cat} with vended credentials",
              "dry run" if dry else (d or {}).get("_error", "credential mode " + ("vended" if "VENDED" in text else "not vended")),
              f"gcloud alpha biglake iceberg catalogs update {cat} --project={project} --credential-mode=vended-credentials")
    else:
        r.add(UNKNOWN, "BigLake metastore Iceberg REST catalog", f"engines use warehouse {wh}",
              "to read through a BigLake catalog with vended credentials set VP_BIGQUERY_ICEBERG_CATALOG and "
              "VP_BIGQUERY_ICEBERG_WAREHOUSE=bl://projects/<project>/catalogs/<catalog>; how to check: gcloud alpha biglake iceberg catalogs describe <catalog>")
    return r

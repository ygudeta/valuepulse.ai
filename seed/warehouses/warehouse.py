#!/usr/bin/env python3
"""Load BIRD sample databases into a cloud warehouse and seed the matching data products there.

  seed/warehouses/seed-warehouse.sh snowflake|bigquery|databricks [--products thrombosis-prediction,formula-1] [--check] [--teardown]
                                    [--dry-run] [--skip-load] [--skip-seed]

1. load    each product's BIRD database (SQLite, from the BIRD dev set) into one schema / dataset,
           `valuepulse_samples` (VP_WAREHOUSE_SCHEMA), keeping table and column names exactly as in the
           PostgreSQL / MySQL samples (quoted where needed);
2. retarget the product files to it: connection and table references, and every SQL text (KPIs, semantic views,
           dashboard widgets, saved queries) transpiled with sqlglot to the warehouse's dialect. Product, dashboard
           and query names get a " · <Warehouse>" suffix so they sit next to the PostgreSQL/MySQL ones. Anything that
           doesn't transpile is left out and listed;
3. connect creates the ValuePulse connection "BIRD samples · <Warehouse>" (unless it exists) and
4. seed    applies the retargeted files with seed/tools/seed.py (plan, apply, certify, re-index).

--dry-run writes the load scripts and the retargeted files under seed/warehouses/out/<warehouse>/ and calls
nothing (no cloud, no ValuePulse API). Settings: see seed/README.md ("Warehouses").
"""
import argparse
import copy
import csv
import json
import os
import re
import shutil
import sqlite3
import subprocess
import sys
import time
import urllib.error
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
SEED = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(SEED, "tools"))

try:
    import sqlglot
    from sqlglot import exp
    from sqlglot.optimizer.normalize_identifiers import normalize_identifiers
except ImportError:  # seed-warehouse.sh installs it in a virtual environment
    sys.exit("warehouse: needs the sqlglot package (seed-warehouse.sh installs it in seed/warehouses/.venv)")

LABEL = {"snowflake": "Snowflake", "bigquery": "BigQuery", "databricks": "Databricks"}
PLATFORM = {"snowflake": "snowflake", "bigquery": "bigquery", "databricks": "databricks"}
SCHEMA = os.environ.get("VP_WAREHOUSE_SCHEMA", "valuepulse_samples")
SQL_KEYS = {"sql", "query", "querytemplate", "input"}
EXPR_KEYS = {"expression"}
PLACEHOLDER = re.compile(r"\{\{[^{}]+\}\}")


def log(msg):
    print(msg, flush=True)


def env(name, required=True, default=None):
    v = os.environ.get(name, default)
    if required and not v:
        sys.exit(f"warehouse: set {name} (see seed/README.md, Warehouses)")
    return v


# ------------------------------------------------------------------ settings per warehouse

OWN_TOP = "VALUEPULSE_SAMPLES"  # database (Snowflake) / catalog (Databricks) the script creates when none is given


def owns_top(wh):
    """True when the script creates (and on --teardown drops) the database / catalog itself: none was given."""
    return (wh == "snowflake" and not os.environ.get("VP_SNOWFLAKE_DATABASE")) or \
           (wh == "databricks" and not os.environ.get("VP_DATABRICKS_CATALOG"))


def target(wh, dry):
    """Where the samples go: (database / project / catalog, schema / dataset) as the ValuePulse catalog names them.
    Snowflake and Databricks: an existing database / catalog (VP_SNOWFLAKE_DATABASE / VP_DATABRICKS_CATALOG), or — when
    none is given — VALUEPULSE_SAMPLES / valuepulse_samples, created if the role may (--check tells). BigQuery: the
    project must exist; the dataset is created."""
    if wh == "snowflake":
        return (os.environ.get("VP_SNOWFLAKE_DATABASE") or OWN_TOP).upper(), SCHEMA.upper()
    if wh == "bigquery":
        return env("VP_BIGQUERY_PROJECT", not dry, "my-project"), SCHEMA
    return os.environ.get("VP_DATABRICKS_CATALOG") or OWN_TOP.lower(), SCHEMA


# ------------------------------------------------------------------ 1. load

def sqlite_path(db):
    root = env("VP_BIRD_DEV_DIR", True)
    for cand in (os.path.join(root, db, f"{db}.sqlite"), os.path.join(root, "dev_databases", db, f"{db}.sqlite")):
        if os.path.exists(cand):
            return cand
    sys.exit(f"warehouse: {db}.sqlite not found under VP_BIRD_DEV_DIR={root} (the BIRD dev set: dev_databases/<db>/<db>.sqlite)")


def affinity(decl):
    d = (decl or "").upper()
    if "INT" in d:
        return "int"
    if any(x in d for x in ("REAL", "FLOA", "DOUB", "NUMERIC", "DECIMAL")):
        return "float"
    return "text"


TYPES = {  # Iceberg-compatible column types
    "snowflake": {"int": "NUMBER(38,0)", "float": "DOUBLE", "text": "STRING"},
    "bigquery": {"int": "INT64", "float": "FLOAT64", "text": "STRING"},
    "databricks": {"int": "BIGINT", "float": "DOUBLE", "text": "STRING"},
}


def read_tables(db):
    """Table → [(column, type)] in the same lowercase table names the PostgreSQL / MySQL samples use."""
    con = sqlite3.connect(sqlite_path(db))
    out = {}
    for (name,) in con.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name"):
        cols = [(r[1], affinity(r[2])) for r in con.execute(f'PRAGMA table_info("{name}")')]
        out[name] = cols
    return con, out


def write_csv(con, table, cols, path):
    with open(path, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow([c for c, _ in cols])
        for row in con.execute(f'SELECT {", ".join(chr(34) + c + chr(34) for c, _ in cols)} FROM "{table}"'):
            w.writerow(["" if v is None else (v.decode("utf-8", "replace") if isinstance(v, bytes) else v) for v in row])


def _pg_rules():
    """The PostgreSQL sample loader's identifier rule (deploy/samples/load_bird.py): simple, non-reserved names fold to
    lowercase, others keep their spelling. Read from that file so the warehouse tables match the PostgreSQL ones."""
    import ast
    src = os.path.join(SEED, "..", "deploy", "samples", "load_bird.py")
    simple, reserved = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*$"), set()
    if os.path.exists(src):
        for node in ast.parse(open(src).read()).body:
            if isinstance(node, ast.Assign) and getattr(node.targets[0], "id", "") == "PG_RESERVED":
                reserved = set(ast.literal_eval(node.value))
    return simple, reserved


_SIMPLE, _PG_RESERVED = _pg_rules()


def pg_name(name):
    return name.lower() if _SIMPLE.match(name) and name.lower() not in _PG_RESERVED else name


def ident(engine, name):
    """A table or column name as the product's source engine has it (MySQL keeps the SQLite spelling)."""
    return pg_name(name) if engine == "postgres" else name


def q(wh, ident):
    return f"`{ident}`" if wh in ("bigquery", "databricks") else '"' + ident.replace('"', '""') + '"'


def sql_str(v):
    return "'" + v.replace("'", "''") + "'"


def load(wh, dbs, out, dry):
    """dbs: [(database, source engine)]"""
    db_target, schema = target(wh, dry)
    os.makedirs(out, exist_ok=True)
    csv_dir = os.path.join(out, "csv")
    os.makedirs(csv_dir, exist_ok=True)
    seen = {}
    plan = []  # (table, cols, csv path)
    for db, engine in dbs:
        con, tables = read_tables(db)
        for t, cols in tables.items():
            name = ident(engine, t)
            cols = [(ident(engine, c), a, c) for c, a in cols]
            if name in seen:
                sys.exit(f"warehouse: table {name} is in both {seen[name]} and {db}; load them into separate schemas (VP_WAREHOUSE_SCHEMA)")
            seen[name] = db
            path = os.path.join(csv_dir, f"{name}.csv")
            if not dry:
                write_csv(con, t, [(c0, a) for _, a, c0 in cols], path)
            plan.append((name, [(c, a) for c, a, _ in cols], path))
    log(f"load: {len(plan)} Iceberg tables from {', '.join(d for d, _ in dbs)} → {LABEL[wh]} {db_target}.{schema}" + (" (dry run: nothing is run)" if dry else ""))
    {"snowflake": load_snowflake, "bigquery": load_bigquery, "databricks": load_databricks}[wh](plan, db_target, schema, out, dry)


# ---- Snowflake: Snowflake-managed Iceberg tables (CATALOG = 'SNOWFLAKE'), read through Horizon's Iceberg REST catalog

def snowflake_volume_sql():
    """The external volume, created only when its storage is given (otherwise an existing one, default SNOWFLAKE_MANAGED)."""
    vol = os.environ.get("VP_SNOWFLAKE_EXTERNAL_VOLUME", "SNOWFLAKE_MANAGED")
    url = os.environ.get("VP_SNOWFLAKE_VOLUME_URL")  # s3://…, gcs://…, azure://<account>.blob.core.windows.net/<container>/…
    if not url:
        return vol, []
    loc = [f"NAME = 'valuepulse-samples'", f"STORAGE_BASE_URL = {sql_str(url)}"]
    if url.startswith("s3"):
        loc += ["STORAGE_PROVIDER = 'S3'", f"STORAGE_AWS_ROLE_ARN = {sql_str(env('VP_SNOWFLAKE_VOLUME_AWS_ROLE_ARN'))}"]
    elif url.startswith("gcs"):
        loc += ["STORAGE_PROVIDER = 'GCS'"]
    elif url.startswith("azure"):
        loc += ["STORAGE_PROVIDER = 'AZURE'", f"AZURE_TENANT_ID = {sql_str(env('VP_SNOWFLAKE_VOLUME_AZURE_TENANT_ID'))}"]
    else:
        sys.exit("warehouse: VP_SNOWFLAKE_VOLUME_URL must start with s3://, gcs:// or azure://")
    return vol, [f"CREATE EXTERNAL VOLUME IF NOT EXISTS {vol} STORAGE_LOCATIONS = (({', '.join(loc)})) ALLOW_WRITES = TRUE;"]


def snow(script, dry, label):
    if dry:
        log(f"  would run with the Snowflake CLI ({label}):")
        for line in open(script).read().splitlines():
            log("    " + line)
        return
    run(["snow", "sql", "-f", script] + (["-c", os.environ["VP_SNOWFLAKE_CLI_CONNECTION"]] if os.environ.get("VP_SNOWFLAKE_CLI_CONNECTION") else []), False)


def load_snowflake(plan, db, schema, out, dry):
    vol, volume_sql = snowflake_volume_sql()
    custom = vol != "SNOWFLAKE_MANAGED"
    ff = "FILE_FORMAT = (TYPE = CSV SKIP_HEADER = 1 FIELD_OPTIONALLY_ENCLOSED_BY = '\"' EMPTY_FIELD_AS_NULL = TRUE NULL_IF = (''))"
    lines = volume_sql + ([f"CREATE DATABASE IF NOT EXISTS {db};"] if owns_top("snowflake") else []) + \
        [f"CREATE SCHEMA IF NOT EXISTS {db}.{schema};", f"USE SCHEMA {db}.{schema};",
                          f"CREATE STAGE IF NOT EXISTS VP_SEED_STAGE {ff};"]
    for t, cols, path in plan:
        coldefs = ", ".join(f"{q('snowflake', c)} {TYPES['snowflake'][a]}" for c, a in cols)
        base = f" BASE_LOCATION = {sql_str(schema.lower() + '/' + t)}" if custom else ""
        lines += [
            f"CREATE OR REPLACE ICEBERG TABLE {q('snowflake', t)} ({coldefs}) CATALOG = 'SNOWFLAKE' EXTERNAL_VOLUME = {sql_str(vol)}{base};",
            f"PUT 'file://{os.path.abspath(path)}' @VP_SEED_STAGE/{t}/ AUTO_COMPRESS = TRUE OVERWRITE = TRUE;",
            f"COPY INTO {q('snowflake', t)} FROM @VP_SEED_STAGE/{t}/ {ff} ON_ERROR = ABORT_STATEMENT PURGE = TRUE;",
        ]
    script = os.path.join(out, "load.snowflake.sql")
    open(script, "w").write("\n".join(lines) + "\n")
    snow(script, dry, "load")


# ---- BigQuery: BigQuery tables for Apache Iceberg (BigLake Iceberg tables) on a Cloud Storage bucket

def load_bigquery(plan, project, dataset, out, dry):
    loc = os.environ.get("VP_BIGQUERY_LOCATION", "US")
    bucket = env("VP_BIGQUERY_BUCKET", not dry, "my-iceberg-bucket").removeprefix("gs://").rstrip("/")
    conn = env("VP_BIGQUERY_CONNECTION", not dry, f"{project}.{loc.lower()}.biglake")  # project.location.connection_id
    prefix = f"gs://{bucket}/{dataset}"
    bq = ["bq", f"--project_id={project}", f"--location={loc}"]
    cmds = [bq + ["mk", "--force", "--dataset", f"{project}:{dataset}"]]
    for t, cols, path in plan:
        coldefs = ", ".join(f"{q('bigquery', c)} {TYPES['bigquery'][a]}" for c, a in cols)
        fq = f"`{project}.{dataset}.{t}`"
        cmds += [
            ["gcloud", "storage", "cp", path, f"{prefix}/_staging/{t}.csv"],
            bq + ["query", "--use_legacy_sql=false", f"DROP TABLE IF EXISTS {fq}"],
            ["gcloud", "storage", "rm", "--recursive", "--quiet", f"{prefix}/{t}/**"],  # an Iceberg table needs an empty location
            bq + ["query", "--use_legacy_sql=false",
                  f"CREATE TABLE {fq} ({coldefs}) WITH CONNECTION `{conn}` OPTIONS (file_format = 'PARQUET', table_format = 'ICEBERG', storage_uri = '{prefix}/{t}')"],
            bq + ["query", "--use_legacy_sql=false",
                  f"LOAD DATA INTO {fq} FROM FILES (format = 'CSV', skip_leading_rows = 1, allow_quoted_newlines = true, uris = ['{prefix}/_staging/{t}.csv'])"],
        ]
    cmds.append(["gcloud", "storage", "rm", "--recursive", "--quiet", f"{prefix}/_staging"])
    open(os.path.join(out, "load.bigquery.sh"), "w").write("set -e\n" + "\n".join(" ".join(shell(x) for x in c) for c in cmds) + "\n")
    for c in cmds:
        run(c, dry, tolerate=c[:3] == ["gcloud", "storage", "rm"])


# ---- Databricks: Unity Catalog managed Iceberg tables (or Delta + UniForm Iceberg reads), read through UC's Iceberg REST endpoint

def databricks_table_sql(catalog, schema, t, cols, volume):
    fmt = os.environ.get("VP_DATABRICKS_TABLE_FORMAT", "iceberg").lower()
    ddl = ", ".join(f"{q('databricks', c)} {TYPES['databricks'][a]}" for c, a in cols)
    using = ("USING ICEBERG" if fmt == "iceberg" else
             "TBLPROPERTIES ('delta.columnMapping.mode' = 'name', 'delta.enableIcebergCompatV2' = 'true', "
             "'delta.universalFormat.enabledFormats' = 'iceberg')")
    return (f"CREATE OR REPLACE TABLE {q('databricks', catalog)}.{q('databricks', schema)}.{q('databricks', t)} {using} AS "
            f"SELECT * FROM read_files('{volume}/{t}.csv', format => 'csv', header => true, multiLine => true, schema => {sql_str(ddl)})")


def load_databricks(plan, catalog, schema, out, dry):
    host = env("DATABRICKS_HOST", not dry, "https://example.cloud.databricks.com").rstrip("/")
    volume = f"/Volumes/{catalog}/{schema}/_staging"
    loc = os.environ.get("VP_DATABRICKS_MANAGED_LOCATION")  # needed when the metastore has no storage root
    pre = ([f"CREATE CATALOG IF NOT EXISTS {q('databricks', catalog)}" + (f" MANAGED LOCATION {sql_str(loc)}" if loc else "")]
           if owns_top("databricks") else [])
    pre += [f"CREATE SCHEMA IF NOT EXISTS {q('databricks', catalog)}.{q('databricks', schema)}",
           f"CREATE VOLUME IF NOT EXISTS {q('databricks', catalog)}.{q('databricks', schema)}.`_staging`"]
    if os.environ.get("VP_DATABRICKS_READER"):  # the principal of ValuePulse's token: what the engines read through UC's Iceberg REST
        r = q("databricks", os.environ["VP_DATABRICKS_READER"])
        pre += [f"GRANT USE CATALOG ON CATALOG {q('databricks', catalog)} TO {r}",
                f"GRANT USE SCHEMA, SELECT, EXTERNAL USE SCHEMA ON SCHEMA {q('databricks', catalog)}.{q('databricks', schema)} TO {r}"]
    tables = [databricks_table_sql(catalog, schema, t, cols, volume) for t, cols, _ in plan]
    uploads = [(path, f"{volume}/{t}.csv") for t, _, path in plan]
    post = [f"DROP VOLUME IF EXISTS {q('databricks', catalog)}.{q('databricks', schema)}.`_staging`"]
    open(os.path.join(out, "load.databricks.sql"), "w").write(";\n".join(pre + tables + post) + ";\n")
    for st in pre:
        databricks_sql(host, st, dry)
    for local, remote in uploads:
        if dry:
            log(f"  would PUT {host}/api/2.0/fs/files{remote}?overwrite=true  ({os.path.basename(local)})")
        else:
            databricks_upload(host, local, remote)
    for s in tables + post:
        databricks_sql(host, s, dry)


def databricks_req(host, method, path, body=None, raw=None):
    headers = {"authorization": "Bearer " + env("DATABRICKS_TOKEN")}
    if raw is None:
        headers["content-type"] = "application/json"
    req = urllib.request.Request(host + path, method=method, headers=headers,
                                 data=raw if raw is not None else (json.dumps(body).encode() if body is not None else None))
    try:
        with urllib.request.urlopen(req, timeout=300) as r:
            b = r.read()
            return json.loads(b) if b else {}
    except urllib.error.HTTPError as e:
        sys.exit(f"warehouse: Databricks {method} {path}: HTTP {e.code} {e.read()[:300]!r}")


def databricks_upload(host, local, remote):
    with open(local, "rb") as f:
        databricks_req(host, "PUT", "/api/2.0/fs/files" + remote + "?overwrite=true", raw=f.read())
    log(f"  uploaded {os.path.basename(local)}")


def databricks_sql(host, statement, dry=False):
    if dry:
        log(f"  would run on SQL warehouse {os.environ.get('VP_DATABRICKS_WAREHOUSE_ID', '<VP_DATABRICKS_WAREHOUSE_ID>')}: {statement}")
        return
    r = databricks_req(host, "POST", "/api/2.0/sql/statements",
                       {"warehouse_id": env("VP_DATABRICKS_WAREHOUSE_ID"), "statement": statement, "wait_timeout": "50s", "on_wait_timeout": "CONTINUE"})
    while r.get("status", {}).get("state") in ("PENDING", "RUNNING"):
        time.sleep(3)
        r = databricks_req(host, "GET", f"/api/2.0/sql/statements/{r['statement_id']}")
    if r.get("status", {}).get("state") != "SUCCEEDED":
        sys.exit(f"warehouse: Databricks statement failed: {r.get('status')}\n  {statement[:300]}")
    log("  ok: " + statement[:90])


# ---- teardown of what load() created

def teardown_warehouse(wh, out, dry):
    db, schema = target(wh, dry)
    os.makedirs(out, exist_ok=True)
    if wh == "snowflake":
        vol, volume_sql = snowflake_volume_sql()
        lines = ([f"DROP DATABASE IF EXISTS {db} CASCADE;"] if owns_top("snowflake") else [f"DROP SCHEMA IF EXISTS {db}.{schema} CASCADE;"]) + \
            ([f"DROP EXTERNAL VOLUME IF EXISTS {vol};"] if volume_sql else [])
        script = os.path.join(out, "teardown.snowflake.sql")
        open(script, "w").write("\n".join(lines) + "\n")
        snow(script, dry, "teardown")
    elif wh == "bigquery":
        loc = os.environ.get("VP_BIGQUERY_LOCATION", "US")
        bucket = env("VP_BIGQUERY_BUCKET", not dry, "my-iceberg-bucket").removeprefix("gs://").rstrip("/")
        run(["bq", f"--project_id={db}", f"--location={loc}", "rm", "-r", "-f", "-d", f"{db}:{schema}"], dry)
        run(["gcloud", "storage", "rm", "--recursive", "--quiet", f"gs://{bucket}/{schema}"], dry, tolerate=True)
    else:
        databricks_sql(env("DATABRICKS_HOST", not dry, "https://example.cloud.databricks.com").rstrip("/"),
                       f"DROP CATALOG IF EXISTS {q('databricks', db)} CASCADE" if owns_top("databricks") else
                       f"DROP SCHEMA IF EXISTS {q('databricks', db)}.{q('databricks', schema)} CASCADE", dry)


def shell(x):
    return x if re.fullmatch(r"[A-Za-z0-9_./:=@%+,-]+", x) else "'" + x.replace("'", "'\\''") + "'"


def run(cmd, dry, tolerate=False):
    if dry:
        log("  would run: " + " ".join(shell(x) for x in cmd))
        return
    log("  $ " + " ".join(shell(x) for x in cmd)[:200])
    r = subprocess.run(cmd)
    if r.returncode and not tolerate:
        sys.exit(f"warehouse: command failed ({r.returncode})")


# ------------------------------------------------------------------ 2. retarget

class Retarget:
    def __init__(self, wh, src_engine, src_db, src_schema, tables, db, schema):
        self.wh, self.read = wh, {"postgres": "postgres", "mysql": "mysql"}[src_engine]
        self.write = {"snowflake": "snowflake", "bigquery": "bigquery", "databricks": "databricks"}[wh]
        self.src_db, self.src_schema, self.tables, self.db, self.schema = src_db, src_schema, tables, db, schema
        self.failed = []

    def sql(self, text, as_expression=False):
        if not isinstance(text, str) or not text.strip():
            return text
        holes = {}

        def hide(m):
            key = f"__vp_ph{len(holes)}__"
            holes[key] = m.group(0)
            return key
        src = PLACEHOLDER.sub(hide, text)
        tree = sqlglot.parse_one(src, read=self.read)
        tree = normalize_identifiers(tree, dialect=self.read)
        for t in tree.find_all(exp.Table):
            if t.name.lower() in self.tables:
                t.set("catalog", exp.to_identifier(self.db, quoted=True))
                t.set("db", exp.to_identifier(self.schema, quoted=True))
        out = tree.sql(dialect=self.write, identify=True)
        for key, original in holes.items():
            for quoted in (f'"{key}"', f"`{key}`", key):
                out = out.replace(quoted, original)
        # parse once more as the target dialect: what doesn't read back isn't kept
        sqlglot.parse_one(PLACEHOLDER.sub("0", out), read=self.write)
        return out

    def walk(self, node, path, strict):
        """Transpiles SQL fields in place; returns the paths that failed (strict: the caller drops the item)."""
        bad = []
        if isinstance(node, dict):
            for k, v in list(node.items()):
                p = f"{path}.{k}"
                if isinstance(v, str) and (k.lower() in SQL_KEYS or k.lower() in EXPR_KEYS) and not v.startswith("{{"):
                    if k.lower() in SQL_KEYS and not re.match(r"\s*(select|with|\()", v, re.I):
                        continue
                    try:
                        node[k] = self.sql(v, k.lower() in EXPR_KEYS)
                    except Exception as e:  # sqlglot.errors.* and anything unexpected in an odd expression
                        bad.append(f"{p}: {str(e).splitlines()[0][:120]}")
                elif k.lower() == "dialect" and isinstance(v, str):
                    node[k] = self.write
                else:
                    bad += self.walk(v, p, strict)
        elif isinstance(node, list):
            for i, v in enumerate(node):
                bad += self.walk(v, f"{path}[{i}]", strict)
        return bad


def retarget_bundle(bundle, entry, wh, db, schema):
    b = copy.deepcopy(bundle)
    label = LABEL[wh]
    spec = b["seed"]["connection"]
    src_db = spec["database"]
    src_schema = b["tables"][0]["schema"]
    tables = {t["name"].lower() for t in b["tables"]}
    rt = Retarget(wh, spec["engine"], src_db, src_schema, tables, db, schema)
    report = {"dropped": [], "kept_unchanged": []}
    conn_name = f"BIRD samples · {label}"

    b["connections"] = [{"alias": conn_name, "platform": PLATFORM[wh], "databases": [db]}]
    for t in b["tables"]:
        t.update(connection=conn_name, database=db, schema=schema)
    suffix = f" · {label}"
    for p in b["products"]:
        p["name"] += suffix
    for qy in b["queries"]:
        qy["name"] += suffix
    for bd in b["boards"]:
        bd["key"] = f"{bd['key']}-{wh}"
        bd["name"] = (bd.get("name") or "") + suffix
        bd["document"]["name"] = bd["name"]

    # KPIs, saved queries and widgets that don't transpile are left out; semantic-view expressions stay as they were
    for g in b["kpis"]:
        keep = []
        for k in g["items"]:
            bad = rt.walk(k, f"kpi {k.get('title')}", True)
            (report["dropped"].append(f"KPI \"{k.get('title')}\": {bad[0]}") if bad else keep.append(k))
        g["items"] = keep
    keep = []
    for qy in b["queries"]:
        bad = rt.walk(qy, f"query {qy['name']}", True)
        (report["dropped"].append(f"saved query \"{qy['name']}\": {bad[0]}") if bad else keep.append(qy))
    b["queries"] = keep
    for bd in b["boards"]:
        widgets = []
        for w in bd["document"].get("widgets", []):
            bad = rt.walk(w, f"widget {w.get('name')}", True)
            (report["dropped"].append(f"widget \"{w.get('name')}\": {bad[0]}") if bad else widgets.append(w))
        bd["document"]["widgets"] = widgets
        for k, v in bd["document"].items():
            if k != "widgets":
                report["kept_unchanged"] += rt.walk(v, f"board.{k}", False)
    for sv in b["semanticViews"]:
        report["kept_unchanged"] += rt.walk(sv["view"], f"semantic view {sv['table']}", False)
    for p in b["products"]:
        if p.get("ontology"):
            report["kept_unchanged"] += rt.walk(p["ontology"], f"ontology {p['name']}", False)

    # plain-text references to the source tables (provenance, descriptions)
    text = json.dumps(b, ensure_ascii=False)
    text = text.replace(f"{src_db}.{src_schema}.", f"{db}.{schema}.")
    text = re.sub(r'("sourceSystem":\s*")(Postgres|PostgreSQL|MySQL)(")', rf"\g<1>{label}\g<3>", text)
    b = json.loads(text)
    b["seed"] = {**b["seed"], "connection": {"name": conn_name, "engine": wh, "database": db, "schema": schema},
                 "retargetedFrom": f"{entry['file']} ({spec['name']})"}
    return b, report


# ------------------------------------------------------------------ 3. connection, engine catalogs

def connection_payload(wh, db, schema):
    name = f"BIRD samples · {LABEL[wh]}"
    note = "BIRD benchmark sample databases (https://bird-bench.github.io/, CC BY-NC 4.0) as Iceberg tables, loaded by seed/warehouses/seed-warehouse.sh."
    if wh == "snowflake":
        key_file = os.environ.get("VP_SNOWFLAKE_PRIVATE_KEY_FILE")
        # a key pair is what Horizon's Iceberg REST catalog accepts for the engines' tokens; a password works for SQL only
        auth = ({"method": "keypair", "credentials": {"username": env("VP_SNOWFLAKE_USER"), "privateKey": open(key_file).read()}} if key_file else
                {"method": "userpass", "credentials": {"username": env("VP_SNOWFLAKE_USER"), "password": env("VP_SNOWFLAKE_PASSWORD")}})
        resource = {"account": env("VP_SNOWFLAKE_ACCOUNT"), "warehouse": env("VP_SNOWFLAKE_WAREHOUSE"), "database": db, "schema": schema,
                    "role": os.environ.get("VP_SNOWFLAKE_ROLE")}
    elif wh == "bigquery":
        key = json.load(open(env("VP_BIGQUERY_KEY_FILE")))
        auth = {"method": "serviceaccount", "credentials": key}
        resource = {"project": db, "dataset": schema, "region": os.environ.get("VP_BIGQUERY_LOCATION", "US")}
    else:
        auth = {"method": "userpass", "credentials": {"username": "token", "password": env("DATABRICKS_TOKEN")}}
        resource = {"host": env("DATABRICKS_HOST").rstrip("/"), "cluster": env("VP_DATABRICKS_WAREHOUSE_ID"), "catalog": db}
    return {"name": name, "status": "active", "platform": PLATFORM[wh], "note": note, "resource": resource, "auth": auth}


def find_connection(name):
    import vp
    return next((c for c in vp.data(vp.call("GET", "/connections?limit=1000")) if (c.get("name") or "").lower() == name.lower()), None)


def ensure_connection(wh, db, schema, dry):
    """Creates the warehouse connection, or brings an existing one (same name) up to date. Returns its id."""
    import vp
    name = f"BIRD samples · {LABEL[wh]}"
    if dry:
        log(f"would create or update the ValuePulse connection \"{name}\" ({PLATFORM[wh]}, {db}.{schema})")
        return None
    payload = connection_payload(wh, db, schema)
    test = vp.call("POST", "/connections/test", payload, ok=None)
    if (test.get("status") or "").lower() not in ("connected", "ok", "success"):
        sys.exit(f"warehouse: ValuePulse can't connect to {LABEL[wh]}: {test.get('message') or test}")
    c = find_connection(name)
    if c:
        vp.call("PUT", f"/connections/{c['id']}", payload, what=f"update connection {name}")
        log(f"connection \"{name}\" updated (id {c['id']})")
        return int(c["id"])
    c = vp.data(vp.call("POST", "/connections", payload))
    log(f"connection \"{name}\" created (id {c['id']})")
    return int(c["id"])


def engine_catalog(wh, db, conn_id):
    """The Iceberg REST view of the connection for Trino / Spark / DuckDB (tokens are minted from the connection)."""
    kind = {"snowflake": "snowflake-horizon", "databricks": "unity", "bigquery": "biglake"}[wh]
    warehouse = {"snowflake": db, "databricks": db,
                 "bigquery": os.environ.get("VP_BIGQUERY_ICEBERG_WAREHOUSE", f"bq://projects/{db}")}[wh]
    cat = {"name": os.environ.get("VP_ENGINE_CATALOG", f"bird_samples_{wh}"), "connectionId": conn_id, "kind": kind, "warehouse": warehouse}
    if wh == "bigquery":
        cat["project"] = db
    return cat


def ensure_engine_catalogs(wh, db, conn_id, dry, remove=False):
    """Adds (or with remove=True takes away) the samples' catalog on the composable engines (VP_SEED_ENGINES: engine
    keys, default every engine the company has). An install without engines is fine: nothing to do."""
    import vp
    if dry:
        verb = "remove" if remove else "add or update"
        log(f"would {verb} the Iceberg catalog {json.dumps(engine_catalog(wh, db, conn_id or 0))} on the composable engines ({os.environ.get('VP_SEED_ENGINES', 'all')})")
        return
    status, res = vp._raw("GET", "/composable-engines", None, vp.token())
    engines = vp.data(res) if status == 200 else []
    wanted = {k.strip() for k in os.environ.get("VP_SEED_ENGINES", "").split(",") if k.strip()}
    engines = [e for e in engines if not wanted or e["key"] in wanted]
    if not engines:
        log("composable engines: none here, no Iceberg catalog to register (add one under Connections → Composable engines, then run again)")
        return
    for e in engines:
        cats = [{"name": c["name"], "connectionId": c["connectionId"], "kind": c.get("kind"), "warehouse": c.get("warehouse", ""),
                 "uri": c.get("uri") if c.get("customUri") else None, "project": c.get("project")} for c in e.get("catalogs", [])]
        mine = engine_catalog(wh, db, conn_id or 0)
        others = [c for c in cats if c["name"] != mine["name"]]
        new = others if remove else others + [mine]
        if new == cats:
            log(f"engine {e['name']}: catalog {mine['name']} {'absent' if remove else 'up to date'}")
            continue
        vp.call("PUT", f"/composable-engines/{e['key']}", {"name": e["name"], "type": e["type"], "endpoint": e["endpoint"],
                                                            "username": e.get("username"), "password": None,
                                                            "description": e.get("description"), "catalogs": new})
        log(f"engine {e['name']}: catalog {mine['name']} {'removed' if remove else 'registered'}")


def teardown_valuepulse(wh, db, dry):
    """Removes what the warehouse seed made in ValuePulse: its products, dashboards, saved queries, engine catalog, connection."""
    import vp
    suffix, name = f" · {LABEL[wh]}", f"BIRD samples · {LABEL[wh]}"
    if dry:
        log(f"would delete the products, dashboards and saved queries named \"…{suffix}\", the engine catalog bird_samples_{wh} and the connection \"{name}\"")
        return
    products = [str(p["id"]) for p in vp.data(vp.call("GET", "/products?limit=1000")) if (p.get("name") or "").endswith(suffix)]
    boards = [str(b.get("key") or b.get("id")) for b in vp.data(vp.call("GET", "/bi?limit=1000")) if str(b.get("key") or b.get("id")).endswith(f"-{wh}") and (b.get("name") or "").endswith(suffix)]
    queries = [str(x["id"]) for x in vp.data(vp.call("GET", "/explorer?limit=1000")) if (x.get("name") or "").endswith(suffix)]
    if boards:
        vp.call("DELETE", "/bi", {"boards": boards})
    if queries:
        vp.call("DELETE", "/explorer", {"queries": queries})
    if products:
        vp.call("DELETE", "/products", {"products": products})
    c = find_connection(name)
    ensure_engine_catalogs(wh, db, int(c["id"]) if c else 0, False, remove=True)
    if c:
        vp.call("DELETE", "/connections", {"connections": [int(c["id"])]})
    log(f"ValuePulse: removed {len(products)} products, {len(boards)} dashboards, {len(queries)} saved queries" + (f", connection {c['id']}" if c else ""))


# ------------------------------------------------------------------ main

def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("warehouse", choices=sorted(LABEL))
    ap.add_argument("--products", default="thrombosis-prediction,formula-1", help="product files (without .json), comma-separated")
    ap.add_argument("--dry-run", action="store_true", help="print the SQL and CLI calls; run nothing, call nothing")
    ap.add_argument("--skip-load", action="store_true", help="the samples are already in the warehouse")
    ap.add_argument("--skip-seed", action="store_true", help="load and retarget only")
    ap.add_argument("--teardown", action="store_true", help="remove the samples from the warehouse and what the seed made in ValuePulse")
    ap.add_argument("--check", action="store_true", help="read-only: verify the privileges and settings the load needs, print what's missing")
    a = ap.parse_args()
    wh, dry = a.warehouse, a.dry_run
    out = os.path.join(HERE, "out", wh)
    db, schema = target(wh, dry)

    if a.check:
        import check
        r = {"snowflake": lambda: check.snowflake(db, schema, owns_top(wh), dry), "databricks": lambda: check.databricks(db, schema, owns_top(wh), dry),
             "bigquery": lambda: check.bigquery(db, schema, dry)}[wh]()
        return r.show(f"{LABEL[wh]}: what seed-warehouse.sh needs for {db}.{schema}" + (" (dry run: no calls made)" if dry else ""))

    if a.teardown:
        teardown_valuepulse(wh, db, dry)
        teardown_warehouse(wh, out, dry)
        return 0

    manifest = json.load(open(os.path.join(SEED, "products", "manifest.json")))
    wanted = [x.strip() for x in a.products.split(",") if x.strip()]
    entries = [e for e in manifest["products"] if e["file"][:-5] in wanted]
    if len(entries) != len(wanted):
        sys.exit(f"warehouse: unknown product file(s); have: {', '.join(e['file'][:-5] for e in manifest['products'])}")
    shutil.rmtree(os.path.join(out, "products"), ignore_errors=True)
    os.makedirs(os.path.join(out, "products"), exist_ok=True)

    if not a.skip_load:
        if dry and not os.environ.get("VP_BIRD_DEV_DIR"):
            log("load: skipped in this dry run (set VP_BIRD_DEV_DIR to print the load calls too)")
        else:
            load(wh, [(e["connection"]["database"], e["connection"]["engine"]) for e in entries], out, dry)

    new_manifest = {"about": f"Retargeted to {LABEL[wh]} by seed/warehouses/warehouse.py; generated, don't edit.", "products": []}
    for e in entries:
        bundle = json.load(open(os.path.join(SEED, "products", e["file"])))
        rb, report = retarget_bundle(bundle, e, wh, db, schema)
        json.dump(rb, open(os.path.join(out, "products", e["file"]), "w"), indent=1, ensure_ascii=False)
        kpis = sum(len(g["items"]) for g in rb["kpis"])
        widgets = sum(len(bd["document"].get("widgets", [])) for bd in rb["boards"])
        log(f"retarget {e['file']}: {kpis} KPIs, {widgets} widgets, {len(rb['queries'])} saved queries in {LABEL[wh]} SQL; "
            f"left out {len(report['dropped'])}; kept as written {len(report['kept_unchanged'])}")
        for d in report["dropped"][:20]:
            log(f"   left out: {d}")
        for d in report["kept_unchanged"][:5]:
            log(f"   kept as written: {d}")
        new_manifest["products"].append({**e, "product": e["product"] + f" · {LABEL[wh]}", "connection": rb["seed"]["connection"],
                                         "board": {"name": rb["boards"][0]["name"], "key": rb["boards"][0]["key"]}})
    json.dump(new_manifest, open(os.path.join(out, "products", "manifest.json"), "w"), indent=1, ensure_ascii=False)
    log(f"retargeted files: {os.path.relpath(os.path.join(out, 'products'))}")

    if a.skip_seed:
        return 0
    conn_id = ensure_connection(wh, db, schema, dry)
    ensure_engine_catalogs(wh, db, conn_id, dry)
    if dry:
        log("would apply the retargeted files: seed/tools/seed.py --products-dir " + os.path.relpath(os.path.join(out, "products")))
        return 0
    return subprocess.run([sys.executable, os.path.join(SEED, "tools", "seed.py"), "--products-dir", os.path.join(out, "products")]).returncode


if __name__ == "__main__":
    sys.exit(main())

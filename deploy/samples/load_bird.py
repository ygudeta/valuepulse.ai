#!/usr/bin/env python3
"""Drop leftover industry objects if any, then load BIRD SQLite databases
into Postgres / MySQL / SQL Server / Oracle.

Dev databases are loaded onto every engine (official eval split).
Train databases are packed by size across the four engines.
"""
from __future__ import annotations

import csv
import json
import os
import re
import sqlite3
import subprocess
import sys
import time
from pathlib import Path

HOME = Path.home()
# Where the sample databases are reached. Defaults: the laptop layout (~/local-databases, published ports on 127.0.0.1,
# containers local-mysql / local-sqlserver). setup.sh --with-samples runs this inside a container on the compose network
# and sets these to the service addresses instead.
BASE = Path(os.environ.get("VP_SAMPLES_DIR") or HOME / "local-databases")


def _addr(var: str, default: str) -> tuple[str, int]:
    host, _, port = (os.environ.get(var) or default).rpartition(":")
    return host, int(port)


PG_HOST, PG_PORT = _addr("SAMPLES_PG", "127.0.0.1:5434")
MY_HOST, MY_PORT = _addr("SAMPLES_MYSQL", "127.0.0.1:3307")
MS_HOST, MS_PORT = _addr("SAMPLES_MSSQL", "127.0.0.1:1433")
ORA_HOST, ORA_PORT = _addr("SAMPLES_ORACLE", "127.0.0.1:1521")
MYSQL_CONTAINER = os.environ.get("SAMPLES_MYSQL_CONTAINER", "local-mysql")
MSSQL_CONTAINER = os.environ.get("SAMPLES_MSSQL_CONTAINER", "local-sqlserver")
BIRD = BASE / "bird"
DEV_SQLITE_ROOT = BIRD / "dev" / "dev_databases" / "dev_databases"
TRAIN_SQLITE_ROOT = BIRD / "train" / "train_databases" / "train_databases"
CSV_DIR = BIRD / "csv_tmp"
STATE_PATH = BIRD / "load_state.json"
ENV = {}
if (BASE / ".env").exists():
    for line in (BASE / ".env").read_text().splitlines():
        if line and not line.startswith("#") and "=" in line:
            k, v = line.split("=", 1)
            ENV[k] = v
else:  # credentials from the environment (setup.sh)
    ENV = dict(os.environ)

os.environ["PATH"] = str(HOME / ".homebrew/bin") + ":" + os.environ.get("PATH", "")
if "DOCKER_HOST" not in os.environ and (HOME / ".colima/default/docker.sock").exists():
    os.environ["DOCKER_HOST"] = f"unix://{HOME}/.colima/default/docker.sock"

PG_RESERVED = {
    "all", "analyse", "analyze", "and", "any", "array", "as", "asc", "asymmetric",
    "authorization", "between", "bigint", "binary", "bit", "boolean", "both",
    "case", "cast", "char", "character", "check", "coalesce", "collate",
    "collation", "column", "concurrently", "constraint", "create", "cross",
    "current_catalog", "current_date", "current_role", "current_schema",
    "current_time", "current_timestamp", "current_user", "dec", "decimal",
    "default", "deferrable", "desc", "distinct", "do", "else", "end", "except",
    "exists", "extract", "false", "fetch", "filter", "float", "for", "foreign",
    "freeze", "from", "full", "grant", "greatest", "group", "grouping", "groups",
    "having", "ilike", "in", "initially", "inner", "inout", "int", "integer",
    "intersect", "interval", "into", "is", "isnull", "join", "json", "jsonb",
    "lateral", "leading", "least", "left", "like", "limit", "localtime",
    "localtimestamp", "match", "natural", "nchar", "none", "normalize", "not",
    "notnull", "null", "nullif", "numeric", "offset", "on", "only", "or", "order",
    "out", "outer", "over", "overlaps", "overlay", "partition", "placing",
    "position", "precision", "primary", "range", "real", "references",
    "returning", "right", "row", "rows", "select", "session_user", "similar",
    "smallint", "some", "substring", "symmetric", "table", "tablesample", "text",
    "then", "time", "timestamp", "to", "trailing", "treat", "trim", "true",
    "union", "unique", "user", "using", "values", "varchar", "variadic", "verbose",
    "when", "where", "window", "with", "xml",
}
ORA_RESERVED = {
    "ACCESS", "ADD", "ALL", "ALTER", "AND", "ANY", "AS", "ASC", "AUDIT", "BETWEEN",
    "BY", "CHAR", "CHECK", "CLUSTER", "COLUMN", "COMMENT", "COMPRESS", "CONNECT",
    "CREATE", "CURRENT", "DATE", "DECIMAL", "DEFAULT", "DELETE", "DESC", "DISTINCT",
    "DROP", "ELSE", "EXCLUSIVE", "EXISTS", "FILE", "FLOAT", "FOR", "FROM", "GRANT",
    "GROUP", "HAVING", "IDENTIFIED", "IMMEDIATE", "IN", "INCREMENT", "INDEX",
    "INITIAL", "INSERT", "INTEGER", "INTERSECT", "INTO", "IS", "LEVEL", "LIKE",
    "LOCK", "LONG", "MAXEXTENTS", "MINUS", "MLSLABEL", "MODE", "MODIFY", "NOAUDIT",
    "NOCOMPRESS", "NOT", "NOWAIT", "NULL", "NUMBER", "OF", "OFFLINE", "ON", "ONLINE",
    "OPTION", "OR", "ORDER", "PCTFREE", "PRIOR", "PUBLIC", "RAW", "RENAME",
    "RESOURCE", "REVOKE", "ROW", "ROWID", "ROWNUM", "ROWS", "SELECT", "SESSION",
    "SET", "SHARE", "SIZE", "SMALLINT", "START", "SUCCESSFUL", "SYNONYM",
    "SYSDATE", "TABLE", "THEN", "TO", "TRIGGER", "UID", "UNION", "UNIQUE",
    "UPDATE", "USER", "VALIDATE", "VALUES", "VARCHAR", "VARCHAR2", "VIEW",
    "WHENEVER", "WHERE", "WITH", "COMMENT", "TYPE", "RANGE", "CROSS", "INNER",
    "LEFT", "RIGHT", "FULL", "JOIN", "OUTER", "NATURAL",
}
SIMPLE = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*$")


def docker(*args, input_bytes=None, timeout=600):
    r = subprocess.run(["docker", *args], input=input_bytes, capture_output=True, timeout=timeout)
    if r.returncode != 0:
        err = (r.stderr or b"").decode()[-2500:]
        out = (r.stdout or b"").decode()[-1500:]
        raise RuntimeError(f"docker {' '.join(args[:8])} failed\n{out}\n{err}")
    return r


def load_state():
    if STATE_PATH.exists():
        return json.loads(STATE_PATH.read_text())
    return {"done": []}


def save_state(state):
    STATE_PATH.parent.mkdir(parents=True, exist_ok=True)
    STATE_PATH.write_text(json.dumps(state, indent=2))


def mark_done(engine, db_id):
    st = load_state()
    key = f"{engine}:{db_id}"
    if key not in st["done"]:
        st["done"].append(key)
        save_state(st)


def is_done(engine, db_id):
    return f"{engine}:{db_id}" in load_state().get("done", [])


def needs_quote_pg(name: str) -> bool:
    lower = name.lower()
    return (not SIMPLE.match(name)) or lower in PG_RESERVED


def q_pg(name: str) -> str:
    if needs_quote_pg(name):
        return '"' + name.replace('"', '""') + '"'
    return name  # folds to lowercase — matches Mini-Dev PG gold SQL


def q_my(name: str) -> str:
    return "`" + name.replace("`", "``") + "`"


def q_ms(name: str) -> str:
    return "[" + name.replace("]", "]]") + "]"


def q_ora(name: str) -> str:
    # Always quote: Oracle unquoted names cannot start with "_" and fold to UPPER.
    return '"' + name.replace('"', '""') + '"'


def sqlite_type(decl: str, engine: str) -> str:
    d = (decl or "").strip().upper()
    text = {
        "postgres": "TEXT",
        "mysql": "LONGTEXT",
        "sqlserver": "NVARCHAR(MAX)",
        "oracle": "CLOB",
    }[engine]
    # BIRD SQLite is loosely typed (e.g. Player.height declared INTEGER, values like 182.88)
    integ = {
        "postgres": "DOUBLE PRECISION",
        "mysql": "DOUBLE",
        "sqlserver": "FLOAT",
        "oracle": "NUMBER",
    }[engine]
    real = {
        "postgres": "DOUBLE PRECISION",
        "mysql": "DOUBLE",
        "sqlserver": "FLOAT",
        "oracle": "BINARY_DOUBLE",
    }[engine]
    blob = {
        "postgres": "BYTEA",
        "mysql": "LONGBLOB",
        "sqlserver": "VARBINARY(MAX)",
        "oracle": "BLOB",
    }[engine]
    if not d:
        return text
    if "BLOB" in d or "BINARY" in d:
        return blob
    if "INT" in d:
        return integ
    if any(x in d for x in ("REAL", "FLOA", "DOUB", "DEC", "NUM")):
        return real
    return text


def fmt_cell(v):
    if v is None:
        return "\\N"
    if isinstance(v, bytes):
        try:
            v = v.decode("utf-8")
        except UnicodeDecodeError:
            v = v.decode("latin-1", "replace")
    s = str(v)
    if "\x00" in s:
        s = s.replace("\x00", "")
    return s


def find_sqlite_dbs(root: Path) -> list[tuple[str, Path]]:
    found = []
    if not root.exists():
        return found
    for dbdir in sorted(root.iterdir()):
        if not dbdir.is_dir() or dbdir.name.startswith(".") or dbdir.name == "__MACOSX":
            continue
        sqlite = dbdir / f"{dbdir.name}.sqlite"
        if sqlite.exists():
            found.append((dbdir.name, sqlite))
    return found


def table_meta(sqlite_path: Path):
    con = sqlite3.connect(str(sqlite_path))
    con.row_factory = sqlite3.Row
    cur = con.cursor()
    tables = [
        r[0]
        for r in cur.execute(
            "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name"
        )
    ]
    meta = []
    for t in tables:
        cols = list(cur.execute(f'PRAGMA table_info("{t}")'))
        n = cur.execute(f'SELECT COUNT(*) FROM "{t}"').fetchone()[0]
        meta.append({"name": t, "cols": [(c[1], c[2] or "") for c in cols], "n": n})
    con.close()
    return meta


def export_table_csv(sqlite_path: Path, table: str, dest: Path):
    dest.parent.mkdir(parents=True, exist_ok=True)
    con = sqlite3.connect(str(sqlite_path))
    cur = con.cursor()
    cur.execute(f'SELECT * FROM "{table}"')
    colnames = [d[0] for d in cur.description]
    with dest.open("w", newline="", encoding="utf-8") as f:
        w = csv.writer(f, lineterminator="\n", quoting=csv.QUOTE_MINIMAL)
        w.writerow(colnames)
        while True:
            rows = cur.fetchmany(20000)
            if not rows:
                break
            for row in rows:
                w.writerow([fmt_cell(c) for c in row])
    con.close()
    return colnames


def create_sql(engine: str, table: str, cols: list[tuple[str, str]]) -> str:
    q = {"postgres": q_pg, "mysql": q_my, "sqlserver": q_ms, "oracle": q_ora}[engine]
    col_ddl = ", ".join(f"{q(c)} {sqlite_type(t, engine)}" for c, t in cols)
    return f"CREATE TABLE {q(table)} ({col_ddl})"


# ---------- Postgres ----------
def pg_conn(dbname="appdb"):
    import psycopg2
    return psycopg2.connect(
        host=PG_HOST, port=PG_PORT,
        user=ENV["POSTGRES_USER"], password=ENV["POSTGRES_PASSWORD"],
        dbname=dbname,
    )


def ensure_pg_db(db_id: str):
    conn = pg_conn("appdb")
    conn.autocommit = True
    cur = conn.cursor()
    cur.execute("SELECT 1 FROM pg_database WHERE datname=%s", (db_id,))
    if not cur.fetchone():
        cur.execute(f'CREATE DATABASE {q_pg(db_id)} OWNER {ENV["POSTGRES_USER"]}')
    conn.close()


def load_postgres(db_id: str, sqlite_path: Path, tables: list[dict], csv_root: Path):
    ensure_pg_db(db_id)
    conn = pg_conn(db_id)
    conn.autocommit = True
    cur = conn.cursor()
    cur.execute(
        "SELECT tablename FROM pg_tables WHERE schemaname='public'"
    )
    for (t,) in cur.fetchall():
        cur.execute(f'DROP TABLE IF EXISTS {q_pg(t)} CASCADE')
    for t in tables:
        cur.execute(create_sql("postgres", t["name"], t["cols"]))
        csv_path = csv_root / f"{t['name']}.csv"
        cols = ", ".join(q_pg(c) for c, _ in t["cols"])
        sql = (
            f"COPY {q_pg(t['name'])} ({cols}) FROM STDIN WITH "
            f"(FORMAT csv, HEADER true, NULL '\\N', ENCODING 'UTF8')"
        )
        with csv_path.open("r", encoding="utf-8") as f:
            cur.copy_expert(sql, f)
        print(f"    pg {t['name']}: {t['n']} rows")
    conn.close()


# ---------- MySQL ----------
def mysql_root():
    import pymysql
    return pymysql.connect(
        host=MY_HOST, port=MY_PORT,
        user="root", password=ENV["MYSQL_ROOT_PASSWORD"],
        charset="utf8mb4", autocommit=True, local_infile=True,
    )


def load_mysql(db_id: str, sqlite_path: Path, tables: list[dict], csv_root: Path):
    import pymysql
    conn = mysql_root()
    cur = conn.cursor()
    try:
        cur.execute("SET GLOBAL max_allowed_packet=1073741824")
    except Exception:
        pass
    cur.execute(f"DROP DATABASE IF EXISTS {q_my(db_id)}")
    cur.execute(
        f"CREATE DATABASE {q_my(db_id)} CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci"
    )
    cur.execute(f"GRANT ALL PRIVILEGES ON {q_my(db_id)}.* TO {q_my(ENV['MYSQL_USER'])}@'%'")
    cur.execute("FLUSH PRIVILEGES")
    conn.close()

    conn = pymysql.connect(
        host=MY_HOST, port=MY_PORT,
        user="root", password=ENV["MYSQL_ROOT_PASSWORD"],
        database=db_id, charset="utf8mb4", autocommit=True, local_infile=True,
    )
    cur = conn.cursor()
    cur.execute("SET FOREIGN_KEY_CHECKS=0")
    cur.execute("SET UNIQUE_CHECKS=0")
    for t in tables:
        cur.execute(create_sql("mysql", t["name"], t["cols"]))
        csv_path = csv_root / f"{t['name']}.csv"
        dest = f"/var/lib/mysql-files/{db_id}__{t['name']}.csv"
        docker("cp", str(csv_path), f"{MYSQL_CONTAINER}:{dest}")
        vars_ = ", ".join(f"@v{i}" for i in range(len(t["cols"])))
        sets = ", ".join(
            f"{q_my(c)} = NULLIF(@v{i}, '\\\\N')" for i, (c, _) in enumerate(t["cols"])
        )
        cur.execute(
            f"""
            LOAD DATA INFILE '{dest}'
            INTO TABLE {q_my(t['name'])}
            CHARACTER SET utf8mb4
            FIELDS TERMINATED BY ',' OPTIONALLY ENCLOSED BY '"' ESCAPED BY '"'
            LINES TERMINATED BY '\\n'
            IGNORE 1 LINES
            ({vars_})
            SET {sets}
            """
        )
        docker("exec", MYSQL_CONTAINER, "rm", "-f", dest)
        print(f"    my {t['name']}: {t['n']} rows")
    conn.close()


# ---------- SQL Server ----------
def mssql_sa(database="master"):
    import pytds
    return pytds.connect(
        server=MS_HOST, port=MS_PORT, user="sa",
        password=ENV["MSSQL_SA_PASSWORD"], database=database,
        autocommit=True, timeout=600,
    )


def load_sqlserver(db_id: str, sqlite_path: Path, tables: list[dict], csv_root: Path):
    conn = mssql_sa("master")
    c = conn.cursor()
    c.execute(f"SELECT 1 FROM sys.databases WHERE name = '{db_id}'")
    if c.fetchone():
        c.execute(f"ALTER DATABASE {q_ms(db_id)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE")
        c.execute(f"DROP DATABASE {q_ms(db_id)}")
    c.execute(f"CREATE DATABASE {q_ms(db_id)}")
    conn.close()

    conn = mssql_sa(db_id)
    c = conn.cursor()
    c.execute(f"""
        IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'appuser')
            CREATE USER [appuser] FOR LOGIN [appuser];
        ALTER ROLE db_owner ADD MEMBER [appuser];
    """)
    bulk_dir = f"/tmp/bird_bulk/{db_id}"
    docker("exec", "-u", "0", MSSQL_CONTAINER, "bash", "-lc",
           f"mkdir -p {bulk_dir} && chmod 777 /tmp/bird_bulk {bulk_dir}")
    for t in tables:
        c.execute(create_sql("sqlserver", t["name"], t["cols"]))
        csv_path = csv_root / f"{t['name']}.csv"
        mssql_csv = csv_root / f"{t['name']}.mssql.csv"
        if not mssql_csv.exists():
            with csv_path.open(encoding="utf-8", newline="") as src, mssql_csv.open(
                "w", encoding="utf-8", newline=""
            ) as dst:
                reader = csv.reader(src)
                writer = csv.writer(dst, lineterminator="\n", quoting=csv.QUOTE_MINIMAL)
                for row in reader:
                    writer.writerow(["" if x == "\\N" else x for x in row])
        dest = f"{bulk_dir}/{t['name']}.csv"
        docker("cp", str(mssql_csv), f"{MSSQL_CONTAINER}:{dest}")
        docker("exec", "-u", "0", MSSQL_CONTAINER, "bash", "-lc",
               f"chown mssql:root {dest} && chmod 644 {dest}")
        # FORMAT=CSV available on SQL Server 2017+/Azure SQL Edge
        try:
            c.execute(f"""
                BULK INSERT {q_ms(t['name'])}
                FROM '{dest}'
                WITH (
                    FORMAT = 'CSV',
                    FIRSTROW = 2,
                    FIELDQUOTE = '"',
                    TABLOCK,
                    KEEPNULLS
                );
            """)
        except Exception as e:
            print(f"    mssql BULK INSERT failed for {t['name']}: {e}; falling back to row insert")
            insert_sqlserver_rows(c, t, sqlite_path)
        print(f"    ms {t['name']}: {t['n']} rows")
    conn.close()


def insert_sqlserver_rows(cur, t, sqlite_path: Path):
    con = sqlite3.connect(str(sqlite_path))
    sc = con.cursor()
    sc.execute(f'SELECT * FROM "{t["name"]}"')
    cols = ", ".join(q_ms(c) for c, _ in t["cols"])
    placeholders = ", ".join(["%s"] * len(t["cols"]))
    sql = f"INSERT INTO {q_ms(t['name'])} ({cols}) VALUES ({placeholders})"
    while True:
        rows = sc.fetchmany(1000)
        if not rows:
            break
        payload = []
        for row in rows:
            payload.append(tuple(None if (isinstance(x, str) and x == "\\N") else x for x in row))
        cur.executemany(sql, payload)
    con.close()


# ---------- Oracle ----------
def ora_sys():
    import oracledb
    return oracledb.connect(
        user="SYSTEM", password=ENV["ORACLE_PASSWORD"],
        dsn=f"{ORA_HOST}:{ORA_PORT}/FREEPDB1",
    )


def ora_schema(db_id: str):
    import oracledb
    return oracledb.connect(
        user=db_id, password=ENV["APP_USER_PASSWORD"],
        dsn=f"{ORA_HOST}:{ORA_PORT}/FREEPDB1",
    )


def ensure_ora_user(db_id: str):
    conn = ora_sys()
    cur = conn.cursor()
    cur.execute(
        "SELECT 1 FROM all_users WHERE username = :u",
        {"u": db_id.upper()},
    )
    exists = cur.fetchone()
    ident = db_id  # unquoted simple names
    pw = ENV["APP_USER_PASSWORD"].replace('"', '""')
    if exists:
        cur.execute(f'DROP USER {ident} CASCADE')
    cur.execute(
        f'CREATE USER {ident} IDENTIFIED BY "{pw}" QUOTA UNLIMITED ON USERS'
    )
    cur.execute(f"GRANT CONNECT, RESOURCE, CREATE VIEW, UNLIMITED TABLESPACE TO {ident}")
    conn.commit()
    conn.close()


def load_oracle(db_id: str, sqlite_path: Path, tables: list[dict], csv_root: Path):
    ensure_ora_user(db_id)
    conn = ora_schema(db_id)
    for t in tables:
        cur = conn.cursor()
        cur.execute(create_sql("oracle", t["name"], t["cols"]))
        con = sqlite3.connect(str(sqlite_path))
        sc = con.cursor()
        sc.execute(f'SELECT * FROM "{t["name"]}"')
        cols = ", ".join(q_ora(c) for c, _ in t["cols"])
        placeholders = ", ".join(f":{i+1}" for i in range(len(t["cols"])))
        sql = f"INSERT INTO {q_ora(t['name'])} ({cols}) VALUES ({placeholders})"
        import oracledb
        bind_types = []
        for _, decl in t["cols"]:
            mapped = sqlite_type(decl, "oracle")
            if mapped == "CLOB":
                bind_types.append(oracledb.DB_TYPE_CLOB)
            elif mapped == "BLOB":
                bind_types.append(None)
            elif mapped in ("NUMBER", "BINARY_DOUBLE"):
                bind_types.append(None)
            else:
                bind_types.append(None)
        cur.setinputsizes(*bind_types)
        n = 0
        while True:
            rows = sc.fetchmany(500)
            if not rows:
                break
            payload = []
            for row in rows:
                item = []
                for v, (_, decl) in zip(row, t["cols"]):
                    mapped = sqlite_type(decl, "oracle")
                    if v is None:
                        item.append(None)
                    elif mapped == "BLOB" or isinstance(v, bytes):
                        item.append(None)  # skip binary; BIRD gold SQL does not need blobs
                    elif mapped in ("NUMBER", "BINARY_DOUBLE"):
                        try:
                            item.append(float(v))
                        except (TypeError, ValueError):
                            item.append(None)
                    else:
                        item.append(str(v))
                payload.append(tuple(item))
            cur.executemany(sql, payload)
            conn.commit()
            n += len(payload)
            if n % 50000 == 0:
                print(f"      ora {t['name']} {n}/{t['n']}")
        con.close()
        print(f"    ora {t['name']}: {t['n']} rows")
    conn.close()


LOADERS = {
    "postgres": load_postgres,
    "mysql": load_mysql,
    "sqlserver": load_sqlserver,
    "oracle": load_oracle,
}


def load_one(engine: str, db_id: str, sqlite_path: Path):
    if is_done(engine, db_id):
        print(f"  skip {engine}:{db_id} (already loaded)")
        return
    print(f"\n=== {engine}  {db_id}  ({sqlite_path.stat().st_size/1e6:.1f} MB) ===")
    t0 = time.time()
    tables = table_meta(sqlite_path)
    csv_root = CSV_DIR / db_id
    csv_root.mkdir(parents=True, exist_ok=True)
    for t in tables:
        dest = csv_root / f"{t['name']}.csv"
        if not dest.exists() or dest.stat().st_size == 0:
            print(f"  export {t['name']} ({t['n']} rows)")
            export_table_csv(sqlite_path, t["name"], dest)
    LOADERS[engine](db_id, sqlite_path, tables, csv_root)
    mark_done(engine, db_id)
    print(f"  done {engine}:{db_id} in {time.time()-t0:.1f}s")


def pack_train(dbs: list[tuple[str, Path]]):
    """Greedy bin-pack train DBs across 4 engines by sqlite file size.

    Files >= 200MB go to Postgres/MySQL/SQL Server (bulk loaders).
    Smaller files are spread across all four, including Oracle.
    """
    fast = ["postgres", "mysql", "sqlserver"]
    all_e = fast + ["oracle"]
    bins = {e: 0 for e in all_e}
    assign = {e: [] for e in all_e}
    large, small = [], []
    for db_id, path in dbs:
        (large if path.stat().st_size >= 200 * 1024 * 1024 else small).append((db_id, path))
    for group, engines in ((large, fast), (small, all_e)):
        for db_id, path in sorted(group, key=lambda x: -x[1].stat().st_size):
            e = min(engines, key=lambda eng: bins[eng])
            assign[e].append((db_id, path))
            bins[e] += path.stat().st_size
    return assign, bins


def main():
    CSV_DIR.mkdir(parents=True, exist_ok=True)
    engines = sys.argv[1:] or ["postgres", "mysql", "sqlserver", "oracle"]
    split = os.environ.get("BIRD_SPLIT", "dev")  # dev | train | all

    dev = find_sqlite_dbs(DEV_SQLITE_ROOT)
    train = find_sqlite_dbs(TRAIN_SQLITE_ROOT)
    print(f"found {len(dev)} dev DBs, {len(train)} train DBs")
    if not dev:
        raise SystemExit(f"no dev sqlite under {DEV_SQLITE_ROOT}")

    mapping = {"dev_all_engines": [d for d, _ in dev], "train": {}}

    if split in ("dev", "all"):
        # smallest first so we fail fast on converter bugs
        only = os.environ.get("BIRD_ONLY")
        for db_id, path in sorted(dev, key=lambda x: x[1].stat().st_size):
            if only and db_id != only:
                continue
            for engine in engines:
                load_one(engine, db_id, path)
            # free CSV after all engines have this DB
            import shutil
            shutil.rmtree(CSV_DIR / db_id, ignore_errors=True)

    if split in ("train", "all") and train:
        assign, bins = pack_train(train)
        mapping["train"] = {e: [d for d, _ in v] for e, v in assign.items()}
        mapping["train_bytes"] = bins
        (BIRD / "engine_mapping.json").write_text(json.dumps(mapping, indent=2))
        for engine in engines:
            for db_id, path in assign[engine]:
                load_one(engine, db_id, path)
                import shutil
                shutil.rmtree(CSV_DIR / db_id, ignore_errors=True)
    else:
        (BIRD / "engine_mapping.json").write_text(json.dumps(mapping, indent=2))

    print("\nALL REQUESTED LOADS COMPLETE")


if __name__ == "__main__":
    main()

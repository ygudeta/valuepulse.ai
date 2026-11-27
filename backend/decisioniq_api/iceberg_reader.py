"""DuckDB as a composable engine: attach Iceberg REST catalogs (Unity Catalog, Snowflake Horizon, BigLake) with a
short-lived bearer token from ValuePulse and read tables straight from object storage with vended credentials.

A catalog spec: {"name", "kind", "endpoint", "warehouse", "token", "headers": {..}}.
"""
from __future__ import annotations

import os
import re
import time

import duckdb

import catalog_relay

EXTENSIONS = ("httpfs", "iceberg", "azure")
_SAFE = re.compile(r"[^A-Za-z0-9_]")


def connect() -> duckdb.DuckDBPyConnection:
    db = duckdb.connect(":memory:")
    for e in EXTENSIONS:
        db.execute(f"LOAD {e}").fetchall()
    return db


def catalog_relay_port() -> int:
    return int(os.environ.get("DECISIONIQ_PORT", "8001"))


def _q(s: str) -> str:
    return "'" + str(s).replace("'", "''") + "'"


def ident(s: str) -> str:
    return '"' + str(s).replace('"', '""') + '"'


def attach(db: duckdb.DuckDBPyConnection, cat: dict, alias: str | None = None) -> str:
    """Attaches the catalog (as `alias`, default an alias derived from its name); returns the alias."""
    alias = alias or "c_" + _SAFE.sub("_", cat["name"]).lower()
    if db.execute("SELECT count(*) FROM duckdb_databases() WHERE database_name = ?", [alias]).fetchall()[0][0]:
        return alias
    secret = alias + "_secret"
    db.execute(f"CREATE OR REPLACE SECRET {secret} (TYPE iceberg, TOKEN {_q(cat['token'])})").fetchall()
    endpoint, warehouse = cat["endpoint"], cat["warehouse"]
    if cat.get("kind") == "biglake":  # BigLake needs a header DuckDB can't scope to the catalog: go via the relay
        project = (cat.get("headers") or {}).get("x-goog-user-project") or warehouse.split("/")[3]
        endpoint = catalog_relay.endpoint(f"http://127.0.0.1:{catalog_relay_port()}", project)
        warehouse = catalog_relay.plain_warehouse(warehouse)
    opts = [f"TYPE iceberg", f"SECRET {secret}", f"ENDPOINT {_q(endpoint)}", "ACCESS_DELEGATION_MODE 'vended_credentials'"]
    db.execute(f"ATTACH {_q(warehouse)} AS {alias} ({', '.join(opts)})").fetchall()
    return alias


def tables(db: duckdb.DuckDBPyConnection, alias: str) -> list[str]:
    rows = db.execute("SELECT table_schema, table_name FROM information_schema.tables WHERE table_catalog = ? "
                      "AND lower(table_schema) <> 'information_schema' ORDER BY 1, 2", [alias]).fetchall()
    return [f"{s}.{t}" for s, t in rows]


def read(db: duckdb.DuckDBPyConnection, cat: dict, namespace: str, table: str, columns: list[str], limit: int, where: str | None = None):
    """Reads the given columns of one Iceberg table into an Arrow table. `where` is the scenario's row filter, built and
    validated by the backend from (column, operator, values); never user-typed SQL."""
    alias = attach(db, cat)
    cols = ", ".join(ident(c) for c in columns) if columns else "*"
    cond = f" WHERE {where}" if where else ""
    sql = f"SELECT {cols} FROM {alias}.{ident(namespace)}.{ident(table)}{cond} LIMIT {int(limit)}"
    t0 = time.perf_counter()
    tbl = db.sql(sql).to_arrow_table()  # DuckDB 2.0: relation API
    return tbl, sql, round((time.perf_counter() - t0) * 1000, 1)


def test(cat: dict, sample: bool = True) -> dict:
    """Catalog reachable (tables listed), then a count(*) on the first table (needs vended storage credentials)."""
    out = {"name": cat["name"], "ok": False, "stage": "catalog", "tables": [], "rows": None, "sample": None, "error": None}
    t0 = time.perf_counter()
    try:
        db = connect()
        alias = attach(db, cat)
        out["tables"] = tables(db, alias)
        out["stage"] = "catalog"
        if sample and out["tables"]:
            ns, t = out["tables"][0].split(".", 1)
            out["sample"] = out["tables"][0]
            out["rows"] = db.execute(f"SELECT count(*) FROM {alias}.{ident(ns)}.{ident(t)}").fetchall()[0][0]
            out["stage"] = "read"
        out["ok"] = True
    except Exception as e:  # report, the caller shows it per catalog
        out["error"] = str(e)[:500]
    out["ms"] = round((time.perf_counter() - t0) * 1000, 1)
    return out

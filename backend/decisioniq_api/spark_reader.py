"""Apache Spark (Spark Connect) as a composable engine: each run opens its own Spark Connect session, registers the
Iceberg REST catalogs (Unity Catalog, Snowflake Horizon, BigLake) with the short-lived tokens ValuePulse minted, and
reads tables from object storage with vended credentials. Results come back as Arrow.

A catalog spec: {"name", "kind", "endpoint", "warehouse", "token", "headers": {..}}.
"""
from __future__ import annotations

import re
import time

_SAFE = re.compile(r"[^A-Za-z0-9_]")


def session(remote: str):
    from pyspark.sql import SparkSession
    return SparkSession.builder.remote(remote).create()  # a new session per run: catalogs carry this run's tokens


def register(spark, cat: dict, name: str | None = None) -> str:
    name = name or "c_" + _SAFE.sub("_", cat["name"]).lower()
    props = {
        "": "org.apache.iceberg.spark.SparkCatalog",
        ".type": "rest",
        ".uri": cat["endpoint"],
        ".warehouse": cat["warehouse"],
        ".token": cat["token"],
        ".header.X-Iceberg-Access-Delegation": "vended-credentials",
    }
    for k, v in (cat.get("headers") or {}).items():
        props[f".header.{k}"] = v
    for k, v in props.items():
        spark.conf.set(f"spark.sql.catalog.{name}{k}", v)
    if cat.get("kind") == "snowflake-horizon":
        # Snowflake writes strings with Parquet DELTA_LENGTH_BYTE_ARRAY, which Iceberg's vectorized reader rejects
        spark.conf.set("spark.sql.iceberg.vectorization.enabled", "false")
    return name


def ident(s: str) -> str:
    return "`" + str(s).replace("`", "``") + "`"


def tables(spark, name: str) -> list[str]:
    out = []
    for ns in spark.sql(f"SHOW NAMESPACES IN {name}").collect():
        n = ns[0]
        if n.lower() in ("information_schema",):
            continue
        out += [f"{n}.{r.tableName}" for r in spark.sql(f"SHOW TABLES IN {name}.{ident(n)}").collect()]
    return sorted(out)


def read(remote: str, cat: dict, namespace: str, table: str, columns: list[str], limit: int, where: str | None = None):
    """`where` is the scenario's row filter, built and validated by the backend (never user-typed SQL)."""
    t0 = time.perf_counter()
    spark = session(remote)
    try:
        name = register(spark, cat)

        def load(vectorized: bool):
            r = spark.read if vectorized else spark.read.option("vectorization-enabled", "false")
            df = r.table(f"{name}.{ident(namespace)}.{ident(table)}")
            if where:
                df = df.where(where)
            if columns:
                df = df.select(*[ident(c) for c in columns])
            return df.limit(int(limit)).toArrow()

        try:
            tbl = load(True)
        except Exception as e:
            # files written by other engines (e.g. Trino UPDATEs use Parquet v2 string encodings) can't be read by
            # Iceberg's vectorized reader; the row reader handles them
            if "vectorized reads" not in str(e):
                raise
            tbl = load(False)
    finally:
        spark.stop()
    sql = f"SELECT {', '.join(columns) or '*'} FROM {cat['name']}.{namespace}.{table}{(' WHERE ' + where) if where else ''} LIMIT {limit}"
    return tbl, sql, round((time.perf_counter() - t0) * 1000, 1)


def test(remote: str, cats: list[dict]) -> dict:
    results, version = [], None
    try:
        spark = session(remote)
        version = f"Apache Spark {spark.version}"
    except Exception as e:  # engine unreachable: every catalog fails the same way
        return {"engine": None, "catalogs": [{"name": c["name"], "ok": False, "stage": "engine", "tables": [], "rows": None,
                                               "sample": None, "ms": 0, "error": f"Spark Connect at {remote} is not reachable: {str(e)[:300]}"} for c in cats]}
    try:
        for cat in cats:
            out = {"name": cat["name"], "ok": False, "stage": "catalog", "tables": [], "rows": None, "sample": None, "error": None}
            t0 = time.perf_counter()
            try:
                name = register(spark, cat)
                out["tables"] = tables(spark, name)
                if out["tables"]:
                    ns, t = out["tables"][0].split(".", 1)
                    out["sample"] = out["tables"][0]
                    out["rows"] = spark.table(f"{name}.{ident(ns)}.{ident(t)}").count()
                    out["stage"] = "read"
                out["ok"] = True
            except Exception as e:
                out["error"] = str(e)[:500]
            out["ms"] = round((time.perf_counter() - t0) * 1000, 1)
            results.append(out)
    finally:
        spark.stop()
    return {"engine": version, "catalogs": results}

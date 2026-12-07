"""DecisionIQ solver service: optimisation templates over ontology-bound datasets, solved with HiGHS (via PuLP).

GET  /health
GET  /templates             template specs (datasets, fields, parameters) used for binding in the backend/UI
POST /solve                 {template, datasets: {name: {columns, rows}}, params, options: {timeLimit, gapRel}}
"""
from __future__ import annotations

import logging
import time
from typing import Any

import duckdb
import highspy
import pulp
from fastapi import FastAPI, HTTPException, Request, Response
from fastapi.concurrency import run_in_threadpool

import catalog_relay
from pydantic import BaseModel, Field

from core import DataError, ObjectiveError, Workspace, resolve_params
from templates import REGISTRY

app = FastAPI(title="ValuePulse DecisionIQ", version="1.0.0")
log = logging.getLogger("decisioniq")


class Dataset(BaseModel):
    """Either JSON rows whose columns are the template field names, or an Arrow IPC stream (base64) from the source
    engine plus `mapping` (template field -> source column)."""
    columns: list[str] = Field(default_factory=list)
    rows: list[list[Any]] = Field(default_factory=list)
    arrow: str | None = None
    mapping: dict[str, str] = Field(default_factory=dict)
    iceberg: dict[str, Any] | None = None
    spark: dict[str, Any] | None = None  # {remote: sc://host:15002, catalog, namespace, table, columns, limit}  # {catalog: {name, endpoint, warehouse, token}, namespace, table, columns, limit}


class SolveRequest(BaseModel):
    template: str
    datasets: dict[str, Dataset] = Field(default_factory=dict)
    params: dict[str, Any] = Field(default_factory=dict)
    options: dict[str, Any] = Field(default_factory=dict)
    objective: dict[str, Any] | None = None
    rules: list[dict[str, Any]] = Field(default_factory=list)  # enabled ontology decision rules for the template's subject
    # rule id -> the data a rule takes its limit from (one column of an ontology entity, read like a dataset; first value)
    ruleInputs: dict[str, Dataset] = Field(default_factory=dict)


@app.api_route("/iceberg-relay/biglake/{project}/{path:path}", methods=["GET", "HEAD", "POST", "DELETE"], include_in_schema=False)
async def biglake_relay(project: str, path: str, request: Request):
    """BigLake catalog relay for DuckDB and Trino (see catalog_relay)."""
    body = await request.body()
    st, ct, data = await run_in_threadpool(catalog_relay.forward, project, path, request.url.query, request.method, dict(request.headers), body)
    return Response(content=data, status_code=st, media_type=ct)


@app.get("/health")
def health():
    return {"status": "ok", "solver": "HiGHS", "highs": highspy.Highs().version(), "pulp": pulp.__version__,
            "templates": list(REGISTRY)}


def resolve_rule_limits(rules: list[dict], inputs: dict[str, dict]) -> dict[str, dict]:
    """Rules whose limit comes from data: read the linked column (pushdown Arrow or an engine) and use its first value."""
    from core import DatasetSpec, FieldSpec
    out: dict[str, dict] = {}
    for r in rules:
        data = inputs.get(r.get("id"))
        if not data:
            continue
        p = r.setdefault("params", {})
        src = p.get("limitFrom") or {}
        where = f"{src.get('entityName') or 'the linked entity'} · {src.get('attribute') or src.get('column')}"
        spec = TemplateSpec_one(DatasetSpec("v", "Rule limit", "", [FieldSpec("value", "Value", "number")]))
        try:
            w = Workspace(spec, {"v": data})
            row = w.rows('SELECT value FROM v WHERE value IS NOT NULL LIMIT 1')
        except DataError as e:
            raise DataError(f"Rule \"{r.get('name')}\" takes its limit from {where}: {e}") from e
        if not row:
            raise DataError(f"Rule \"{r.get('name')}\" takes its limit from {where}, which has no value.")
        p["limit"] = float(row[0]["value"])
        p["limitSource"] = where
        n = w.rows("SELECT count(*) AS n FROM v")[0]["n"]
        out[r["id"]] = {"limit": p["limit"], "source": where, "rows": n}
    return out


def TemplateSpec_one(ds):
    from core import TemplateSpec
    return TemplateSpec(id="rule_limit", name="", category="", problem="", description="", datasets=[ds], params=[])


@app.get("/rules")
def rule_catalog():
    """Decision rule shapes and the rule packs (FAA Part 117, FMCSA Hours of Service) an ontology can start from."""
    import rules
    return rules.catalog()


@app.get("/templates")
def templates():
    return [spec.to_json() for spec, _ in REGISTRY.values()]


@app.post("/solve")
def solve(req: SolveRequest):
    if req.template not in REGISTRY:
        raise HTTPException(404, f"Unknown template '{req.template}'.")
    spec, run = REGISTRY[req.template]
    t0 = time.perf_counter()
    try:
        ws = Workspace(spec, {k: v.model_dump() for k, v in req.datasets.items()})
        rule_limits = resolve_rule_limits(req.rules, {k: v.model_dump() for k, v in req.ruleInputs.items()})
        params, param_info = resolve_params(spec, ws, req.params)
        import solvers
        solvers.CURRENT.set({"id": (req.options or {}).get("solver") or "highs", "config": (req.options or {}).get("solverConfig") or {}})
        result = run(ws, params, {**(req.options or {}), "objective": req.objective, "rules": req.rules})
    except (DataError, ObjectiveError) as e:
        return {"status": "data_error", "error": str(e), "template": spec.id}
    except Exception:  # unexpected: logged here with its traceback; the caller gets a generic message
        log.exception("solve failed unexpectedly (template %s)", spec.id)
        return {"status": "error", "error": "The solver failed unexpectedly; details are in the DecisionIQ service log.", "template": spec.id}
    stats = result.get("stats") or {}
    model = stats.pop("model", None)  # the formulation and model files travel next to the result
    status = "optimal" if stats.get("optimal") else ("feasible" if stats.get("objective") is not None and not stats.get("failedStep") else "infeasible")
    return {
        "status": status,
        "template": spec.id,
        "params": param_info,
        "dataChecks": ws.checks,
        "icebergReads": ws.reads,
        "ruleLimits": rule_limits,
        "timings": {"loadMs": ws.load_ms, "buildMs": stats.get("buildMs"), "solveMs": round((stats.get("seconds") or 0) * 1000, 1),
                    "totalMs": round((time.perf_counter() - t0) * 1000, 1)},
        **result,
        "model": model,
    }


class SolverCatalogRequest(BaseModel):
    config: dict[str, Any] = {}


@app.post("/solvers")
def solver_catalog(req: SolverCatalogRequest):
    """Solvers this service can run with the company's configuration (licence, cuOpt server)."""
    import solvers
    return solvers.catalog(req.config)


@app.get("/templates/{template_id}/source")
def template_source(template_id: str):
    """The Python that builds a template's model (shown under a run next to its formulation)."""
    import inspect
    import sys as _sys
    if template_id not in REGISTRY:
        raise HTTPException(404, f"Unknown template '{template_id}'.")
    _, run = REGISTRY[template_id]
    path = inspect.getsourcefile(_sys.modules[run.__module__])
    with open(path, encoding="utf-8") as fh:
        return {"file": "templates/" + path.replace("\\", "/").split("/")[-1], "code": fh.read()}


class IcebergTestRequest(BaseModel):
    catalogs: list[dict[str, Any]]
    sample: bool = True


@app.post("/iceberg/test")
def iceberg_test(req: IcebergTestRequest):
    """DuckDB engine check: attach each Iceberg REST catalog, list tables, count rows of the first one."""
    import iceberg_reader
    return {"engine": f"DuckDB {duckdb.__version__}", "catalogs": [iceberg_reader.test(c, req.sample) for c in req.catalogs]}


class SparkTestRequest(BaseModel):
    remote: str
    catalogs: list[dict[str, Any]]


@app.post("/spark/test")
def spark_test(req: SparkTestRequest):
    """Spark engine check through Spark Connect: register each catalog, list tables, count rows of the first one."""
    import spark_reader
    return spark_reader.test(req.remote, req.catalogs)


class EngineSqlRequest(BaseModel):
    engine: str  # duckdb | spark
    remote: str | None = None  # Spark Connect URL
    catalogs: list[dict[str, Any]]
    sql: str
    limit: int = 100000


class EngineExecRequest(BaseModel):
    engine: str  # duckdb | spark
    remote: str | None = None
    catalogs: list[dict[str, Any]]
    statements: list[str]


def _has_rows_to_delete(statement: str, scalar) -> bool:
    """A DELETE … WHERE … runs only when it matches rows: deleting writes Iceberg delete files, which some catalogs
    (Unity Catalog below format v3) refuse, and a first publish has nothing to delete. Other statements always run."""
    import re
    # only the head is matched by the pattern (anchored, starts with a literal, no overlapping repeats); the condition
    # is the rest of the statement, taken by slicing, so long inputs can't make the match backtrack
    s = statement.lstrip()
    m = re.match(r"DELETE\s+FROM\s+(\S+)\s+WHERE\s", s, re.I)
    where = s[m.end():].lstrip() if m else ""
    if not where:
        return True
    return int(scalar(f"SELECT count(*) FROM {m.group(1)} WHERE {where}") or 0) > 0


@app.post("/engine/exec")
def engine_exec(req: EngineExecRequest):
    """DecisionIQ publish on a composable engine: attach the catalogs, run the statements in order (CREATE TABLE IF NOT
    EXISTS, DELETE this run's rows, INSERT …) against the Iceberg catalog. The backend builds and checks them; nothing
    here accepts free SQL from a user. Returns how many statements ran."""
    done = 0
    try:
        if req.engine == "spark":
            import spark_reader
            spark = spark_reader.session(req.remote or "sc://vp-spark:15002")
            try:
                for c in req.catalogs:
                    spark_reader.register(spark, c, c["name"])
                for st in req.statements:
                    if not _has_rows_to_delete(st, lambda q: spark.sql(q).collect()[0][0]):
                        done += 1
                        continue
                    spark.sql(st).collect()
                    done += 1
            finally:
                spark.stop()
        else:
            import iceberg_reader
            db = iceberg_reader.connect()
            for c in req.catalogs:
                iceberg_reader.attach(db, c, c["name"])
            for st in req.statements:
                if not _has_rows_to_delete(st, lambda q: db.execute(q).fetchall()[0][0]):
                    done += 1
                    continue
                db.execute(st).fetchall()
                done += 1
    except Exception as e:
        raise HTTPException(400, f"statement {done + 1} of {len(req.statements)} failed: {str(e)[:800]}") from e
    return {"statements": done}


@app.post("/engine/sql")
def engine_sql(req: EngineSqlRequest):
    """Explorer on a composable engine: attach the catalogs under their own names, run the (already translated,
    read-only checked) statement, return Arrow IPC. X-VP-Capped: 1 when the limit cut the result."""
    import io

    import pyarrow as pa
    from fastapi import Response

    try:
        if req.engine == "spark":
            import spark_reader
            spark = spark_reader.session(req.remote or "sc://vp-spark:15002")
            try:
                for c in req.catalogs:
                    spark_reader.register(spark, c, c["name"])
                tbl = spark.sql(req.sql).limit(req.limit + 1).toArrow()
            finally:
                spark.stop()
        else:
            import iceberg_reader
            db = iceberg_reader.connect()
            for c in req.catalogs:
                iceberg_reader.attach(db, c, c["name"])
            tbl = db.sql(f"SELECT * FROM ({req.sql}) AS vp_q LIMIT {int(req.limit) + 1}").to_arrow_table()
    except Exception as e:
        raise HTTPException(400, str(e)[:800]) from e
    capped = tbl.num_rows > req.limit
    if capped:
        tbl = tbl.slice(0, req.limit)
    sink = io.BytesIO()
    with pa.ipc.new_stream(sink, tbl.schema) as w:
        w.write_table(tbl)
    return Response(content=sink.getvalue(), media_type="application/vnd.apache.arrow.stream",
                    headers={"X-VP-Capped": "1" if capped else "0", "X-VP-Rows": str(tbl.num_rows)})

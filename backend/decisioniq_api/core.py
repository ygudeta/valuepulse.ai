"""DecisionIQ core: template specs, dataset loading into DuckDB, data checks and the HiGHS solve wrapper.

A template declares the datasets it needs (each bound to a certified ontology entity by the backend), the fields of
each dataset (bound to ontology properties = physical columns), and its parameters. The backend sends rows with the
field names as columns; nothing here knows about tables or connections.
"""
from __future__ import annotations

import math
import time
from dataclasses import asdict, dataclass, field
from datetime import date, datetime
from typing import Any, Callable

import duckdb
import highspy
import pulp

FIELD_TYPES = ("string", "number", "integer", "datetime", "date", "boolean")


@dataclass
class FieldSpec:
    name: str
    label: str
    type: str = "string"
    required: bool = True
    hints: list[str] = field(default_factory=list)
    description: str = ""


@dataclass
class DatasetSpec:
    name: str
    label: str
    description: str
    fields: list[FieldSpec]
    required: bool = True
    hints: list[str] = field(default_factory=list)
    key: str | None = None  # identity field; checked for duplicates
    refs: dict[str, str] = field(default_factory=dict)  # field -> "dataset.field" it must exist in


@dataclass
class ParamSpec:
    name: str
    label: str
    type: str = "number"  # number | integer | date | select
    default: Any = None
    unit: str = ""
    description: str = ""
    min: float | None = None
    max: float | None = None
    options: list[dict] | None = None
    source: str | None = None  # "dataset.field": default taken from the first row of that bound dataset
    group: str = "costs"  # costs | levers | solver


@dataclass
class ObjectiveSpec:
    """A KPI the model can compute exactly as a linear expression, so it can be optimised or bounded."""
    name: str
    label: str
    sense: str = "min"  # the direction that is "better": min | max
    unit: str = ""
    description: str = ""


@dataclass
class TemplateSpec:
    id: str
    name: str
    category: str
    problem: str  # LP | MIP
    description: str
    datasets: list[DatasetSpec]
    params: list[ParamSpec]
    icon: str = "chart"
    objectives: list[ObjectiveSpec] = field(default_factory=list)  # first = the weighted (default) objective
    # ontology decision rules this template enforces: {"subject": dataset the rules apply to, "kinds": [rule kinds]}
    rules: dict | None = None

    def to_json(self) -> dict:
        return asdict(self)


class DataError(ValueError):
    """Bound data can't be used (missing required field, unparsable value); returned to the user as-is."""


# ------------------------------------------------------------------ value parsing
def to_dt(v: Any) -> datetime | None:
    if v is None or v == "":
        return None
    if isinstance(v, datetime):
        return v.replace(tzinfo=None)
    if isinstance(v, date):
        return datetime(v.year, v.month, v.day)
    s = str(v).strip().replace("Z", "")
    for fmt in ("%Y-%m-%dT%H:%M:%S.%f", "%Y-%m-%dT%H:%M:%S", "%Y-%m-%d %H:%M:%S.%f", "%Y-%m-%d %H:%M:%S",
                "%Y-%m-%dT%H:%M", "%Y-%m-%d %H:%M", "%Y-%m-%d", "%m/%d/%Y %H:%M:%S", "%m/%d/%Y %I:%M:%S %p", "%m/%d/%Y"):
        try:
            return datetime.strptime(s[:26] if "." in s else s, fmt)
        except ValueError:
            continue
    try:
        return datetime.fromisoformat(s).replace(tzinfo=None)
    except ValueError as e:
        raise DataError(f"'{v}' is not a date/time") from e


def to_num(v: Any) -> float | None:
    if v is None or v == "":
        return None
    if isinstance(v, bool):
        return 1.0 if v else 0.0
    try:
        f = float(v)
    except (TypeError, ValueError) as e:
        raise DataError(f"'{v}' is not a number") from e
    return None if math.isnan(f) else f


def coerce(v: Any, ftype: str) -> Any:
    if v is None:
        return None
    if ftype == "number":
        return to_num(v)
    if ftype == "integer":
        n = to_num(v)
        return None if n is None else int(round(n))
    if ftype == "datetime":
        return to_dt(v)
    if ftype == "date":
        d = to_dt(v)
        return None if d is None else d.date()
    if ftype == "boolean":
        if isinstance(v, str):
            return v.strip().lower() in ("1", "true", "yes", "y", "t")
        return bool(v)
    return str(v).strip()


DUCK_TYPES = {"string": "VARCHAR", "number": "DOUBLE", "integer": "BIGINT", "datetime": "TIMESTAMP", "date": "DATE",
              "boolean": "BOOLEAN"}


# ------------------------------------------------------------------ workspace
class Workspace:
    """The bound datasets, typed and loaded into an in-memory DuckDB, plus the data checks that ran on them."""

    def __init__(self, spec: TemplateSpec, payload: dict[str, dict]):
        self.spec = spec
        self.db = duckdb.connect(":memory:")
        # one thread: multi-threaded scans/aggregates return rows in varying order, and templates build their models
        # in row order, so a MIP stopped at its gap could pick a different (equally good) plan run to run
        self.db.execute("SET threads = 1")
        self.checks: list[dict] = []
        self.reads: list[dict] = []  # Iceberg reads done by this service's DuckDB (composable engine)
        self.present: set[str] = set()
        t0 = time.perf_counter()
        for ds in spec.datasets:
            data = payload.get(ds.name)
            if not data or not (data.get("columns") or data.get("arrow") or data.get("iceberg") or data.get("spark")):
                if ds.required:
                    raise DataError(f"Dataset '{ds.label}' is required but was not bound.")
                continue
            self._load(ds, data)
            self.present.add(ds.name)
        self._run_checks()
        self.load_ms = round((time.perf_counter() - t0) * 1000, 1)

    def _load(self, ds: DatasetSpec, data: dict):
        if data.get("spark"):
            return self._load_spark(ds, data)
        if data.get("iceberg"):
            return self._load_iceberg(ds, data)
        if data.get("arrow"):
            return self._load_arrow(ds, data)
        cols = [c.lower() for c in data["columns"]]
        rows = data.get("rows") or []
        fields = {f.name: f for f in ds.fields}
        missing = [f.label for f in ds.fields if f.required and f.name not in cols]
        if missing:
            raise DataError(f"Dataset '{ds.label}' is missing required field(s): {', '.join(missing)}.")
        use = [c for c in cols if c in fields]
        idx = [cols.index(c) for c in use]
        ddl = ", ".join(f'"{c}" {DUCK_TYPES[fields[c].type]}' for c in use)
        self.db.execute(f'CREATE TABLE "{ds.name}" ({ddl})')
        typed = []
        for r in rows:
            try:
                typed.append(tuple(coerce(r[i], fields[c].type) for c, i in zip(use, idx)))
            except DataError as e:
                raise DataError(f"{ds.label}: {e}") from e
        if typed:
            self.db.executemany(f'INSERT INTO "{ds.name}" VALUES ({", ".join("?" for _ in use)})', typed)
        # optional fields that were not bound exist as NULL columns so templates can always select them
        for f in ds.fields:
            if f.name not in use:
                self.db.execute(f'ALTER TABLE "{ds.name}" ADD COLUMN "{f.name}" {DUCK_TYPES[f.type]}')
        self.db.execute(f'CREATE OR REPLACE TABLE "{ds.name}" AS SELECT * FROM "{ds.name}" ORDER BY ALL')  # canonical order
        self.checks.append({"dataset": ds.name, "label": ds.label, "check": "rows", "status": "ok" if typed else "warning",
                            "detail": f"{len(typed):,} rows loaded" if typed else "no rows"})

    def _load_spark(self, ds: DatasetSpec, data: dict):
        """Composable engine = Apache Spark (Spark Connect): Spark reads the Iceberg table through its REST catalog."""
        import base64
        import io

        import pyarrow as pa

        import spark_reader

        sp = data["spark"]
        try:
            tbl, sql, ms = spark_reader.read(sp["remote"], sp["catalog"], sp["namespace"], sp["table"], sp.get("columns") or [],
                                             int(sp.get("limit") or 500000), sp.get("where"))
        except Exception as e:
            raise DataError(f"{ds.label}: Spark could not read Iceberg table {sp['namespace']}.{sp['table']}: {str(e)[:300]}") from e
        self.reads.append({"dataset": ds.name, "sql": sql, "ms": ms, "rows": tbl.num_rows, "bytes": tbl.nbytes})
        sink = io.BytesIO()
        with pa.ipc.new_stream(sink, tbl.schema) as w:
            w.write_table(tbl)
        return self._load_arrow(ds, {"arrow": base64.b64encode(sink.getvalue()).decode(), "mapping": data.get("mapping") or {}})

    def _load_iceberg(self, ds: DatasetSpec, data: dict):
        """Composable engine = this service's DuckDB: read the Iceberg table through its REST catalog (vended
        credentials), then load it exactly like an Arrow stream from a source."""
        import base64
        import io

        import pyarrow as pa

        import iceberg_reader

        ice = data["iceberg"]
        if not hasattr(self, "_ice_db"):
            self._ice_db = iceberg_reader.connect()
        try:
            tbl, sql, ms = iceberg_reader.read(self._ice_db, ice["catalog"], ice["namespace"], ice["table"],
                                               ice.get("columns") or [], int(ice.get("limit") or 500000), ice.get("where"))
        except Exception as e:
            raise DataError(f"{ds.label}: reading Iceberg table {ice['namespace']}.{ice['table']} failed: {str(e)[:300]}") from e
        self.reads.append({"dataset": ds.name, "sql": sql, "ms": ms, "rows": tbl.num_rows, "bytes": tbl.nbytes})
        sink = io.BytesIO()
        with pa.ipc.new_stream(sink, tbl.schema) as w:
            w.write_table(tbl)
        return self._load_arrow(ds, {"arrow": base64.b64encode(sink.getvalue()).decode(), "mapping": data.get("mapping") or {}})

    def _load_arrow(self, ds: DatasetSpec, data: dict):
        """Arrow IPC stream (base64) straight from the source engine; `mapping` = template field -> source column.
        The columns are renamed and cast to the template's types inside DuckDB (no row-by-row Python)."""
        import base64

        import pyarrow as pa

        raw = base64.b64decode(data["arrow"])
        # an empty read (a filter that matches nothing) arrives as an empty stream: say so instead of "ArrowInvalid"
        if not raw:
            raise DataError(f"No {ds.label} rows match your filters (0 rows). Widen or remove the filter under Which rows.")
        try:
            tbl = pa.ipc.open_stream(raw).read_all()
        except pa.ArrowInvalid as e:
            raise DataError(f"{ds.label}: the source returned no readable rows ({e}).") from e
        src = {name.lower(): name for name in tbl.column_names}
        mapping = {k.lower(): v for k, v in (data.get("mapping") or {}).items() if v}
        fields = {f.name: f for f in ds.fields}
        missing = [f.label for f in ds.fields if f.required and (f.name not in mapping or mapping[f.name].lower() not in src)]
        if missing:
            raise DataError(f"Dataset '{ds.label}' is missing required field(s): {', '.join(missing)}.")
        view = f"src_{ds.name}"
        self.db.register(view, tbl)
        parts = []
        for f in ds.fields:
            col = mapping.get(f.name)
            if col and col.lower() in src:
                ref = '"' + src[col.lower()].replace('"', '""') + '"'
                if f.type == "string":
                    expr = f"NULLIF(TRIM(CAST({ref} AS VARCHAR)), '')"
                elif f.type == "boolean":
                    expr = f"TRY_CAST({ref} AS BOOLEAN)"
                elif f.type == "integer":
                    expr = f"CAST(ROUND(TRY_CAST({ref} AS DOUBLE)) AS BIGINT)"
                else:
                    expr = f"TRY_CAST({ref} AS {DUCK_TYPES[f.type]})"
            else:
                expr = f"CAST(NULL AS {DUCK_TYPES[f.type]})"
            parts.append(f'{expr} AS "{f.name}"')
        # extra columns a rule condition needs (mapping keys "x_<column>"), kept as text
        for k, col in mapping.items():
            if k.startswith("x_") and col.lower() in src and k not in fields:
                parts.append(f'NULLIF(TRIM(CAST("{src[col.lower()]}" AS VARCHAR)), \'\') AS "{k}"')
        # canonical row order: engines return rows in different orders, and a MIP stopped at its gap tolerance can pick a
        # different (equally good) plan for a different variable order; sorted input = same plan from every engine
        self.db.execute(f'CREATE TABLE "{ds.name}" AS SELECT {", ".join(parts)} FROM {view} ORDER BY ALL')
        self.db.unregister(view)
        n = self.db.execute(f'SELECT count(*) FROM "{ds.name}"').fetchall()[0][0]
        # values that were present at the source but could not be read as the template type
        for f in ds.fields:
            col = mapping.get(f.name)
            if col and col.lower() in src and f.type != "string":
                bad = tbl.column(src[col.lower()]).null_count
                now = self.db.execute(f'SELECT count(*) FROM "{ds.name}" WHERE "{f.name}" IS NULL').fetchall()[0][0]
                if now > bad:
                    self.checks.append({"dataset": ds.name, "label": ds.label, "check": f"{f.label} is a {f.type}",
                                        "status": "warning", "detail": f"{now - bad:,} values of {col} could not be read as {f.type}"})
        self.checks.append({"dataset": ds.name, "label": ds.label, "check": "rows", "status": "ok" if n else "warning",
                            "detail": f"{n:,} rows loaded (Arrow, {tbl.nbytes / 1024:,.0f} KB)" if n else "no rows"})

    def _run_checks(self):
        for ds in self.spec.datasets:
            if ds.name not in self.present:
                continue
            for f in ds.fields:
                if not f.required:
                    continue
                n = self.db.execute(f'SELECT count(*) FROM "{ds.name}" WHERE "{f.name}" IS NULL').fetchall()[0][0]
                if n:
                    self.checks.append({"dataset": ds.name, "label": ds.label, "check": f"{f.label} is filled",
                                        "status": "warning", "detail": f"{n:,} rows have no {f.label}; they are skipped"})
            if ds.key:
                dup = self.db.execute(
                    f'SELECT count(*) FROM (SELECT "{ds.key}" FROM "{ds.name}" GROUP BY 1 HAVING count(*) > 1)').fetchall()[0][0]
                self.checks.append({"dataset": ds.name, "label": ds.label, "check": "identity is unique",
                                    "status": "error" if dup else "ok",
                                    "detail": f"{dup:,} {ds.key} values repeat; only the first row of each is used" if dup
                                    else f"{ds.key} is unique"})
            for fname, target in ds.refs.items():
                tds, tf = target.split(".")
                if tds not in self.present:
                    continue
                n = self.db.execute(
                    f'SELECT count(*) FROM "{ds.name}" a WHERE a."{fname}" IS NOT NULL AND NOT EXISTS '
                    f'(SELECT 1 FROM "{tds}" b WHERE b."{tf}" = a."{fname}")').fetchall()[0][0]
                tlabel = next(d.label for d in self.spec.datasets if d.name == tds)
                self.checks.append({"dataset": ds.name, "label": ds.label, "check": f"every {fname} exists in {tlabel}",
                                    "status": "warning" if n else "ok",
                                    "detail": f"{n:,} rows point at a missing {tlabel}" if n else "all links resolve"})

    def has(self, name: str) -> bool:
        return name in self.present

    def rows(self, sql: str, params: list | None = None) -> list[dict]:
        cur = self.db.execute(sql, params or [])
        names = [d[0] for d in cur.description]
        return [dict(zip(names, r)) for r in cur.fetchall()]

    def first(self, dataset: str) -> dict | None:
        if not self.has(dataset):
            return None
        r = self.rows(f'SELECT * FROM "{dataset}" LIMIT 1')
        return r[0] if r else None


# ------------------------------------------------------------------ params
def resolve_params(spec: TemplateSpec, ws: Workspace, overrides: dict[str, Any]) -> tuple[dict[str, Any], list[dict]]:
    """Parameter value precedence: the user's override, then the bound dataset value (source), then the default."""
    values: dict[str, Any] = {}
    info: list[dict] = []
    for p in spec.params:
        value, source = p.default, "default"
        if p.source:
            ds, f = p.source.split(".")
            row = ws.first(ds)
            if row and row.get(f) is not None:
                value, source = row[f], f"data:{ds}.{f}"
        if p.name in overrides and overrides[p.name] not in (None, ""):
            value, source = overrides[p.name], "user"
        if p.type in ("number", "integer") and value is not None:
            value = float(value) if p.type == "number" else int(round(float(value)))
            if p.min is not None:
                value = max(p.min, value)
            if p.max is not None:
                value = min(p.max, value)
        values[p.name] = value
        info.append({"name": p.name, "label": p.label, "value": value if not isinstance(value, (date, datetime)) else value.isoformat(),
                     "unit": p.unit, "source": source, "group": p.group})
    return values, info


# ------------------------------------------------------------------ model capture
# Every constraint remembers the template line that added it (prob += … in templates/*.py), so a run can show its
# formulation grouped by the code that made it, next to the template's source.
import base64 as _b64
import gzip as _gzip
import linecache as _linecache
import os as _os
import re as _re
import sys as _sys
import tempfile as _tempfile

_TEMPLATES_DIR = _os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "templates")
_original_add_constraint = pulp.LpProblem.addConstraint
_CORE_FILE = _os.path.abspath(__file__)


def _model_code(filename: str) -> bool:
    """A template (templates/*.py) or the objective/target code here (lexicographic steps, targets)."""
    return filename.startswith(_TEMPLATES_DIR) or _os.path.abspath(filename) == _CORE_FILE


def _add_constraint(self, constraint, name=None):
    _original_add_constraint(self, constraint, name)
    f = _sys._getframe(1)
    for _ in range(8):
        if f is None or _model_code(f.f_code.co_filename):
            break
        f = f.f_back
    if f is None or not _model_code(f.f_code.co_filename):
        return
    groups = self.__dict__.setdefault("_vp_groups", {})
    key = (f.f_code.co_filename, f.f_lineno)
    g = groups.get(key)
    if g is None:
        # the first constraint itself (PuLP doesn't name unnamed constraints on the object, so keep the object)
        groups[key] = {"count": 1, "first": constraint, "function": f.f_code.co_name}
    else:
        g["count"] += 1


pulp.LpProblem.addConstraint = _add_constraint

_MAX_MODEL_BYTES = 40_000_000


def _clip(text: str, n: int) -> str:
    text = _re.sub(r"\s+", " ", text).strip()
    return text if len(text) <= n else text[:n] + " …"


def describe_model(problem: pulp.LpProblem) -> dict:
    """The formulation as the solver received it: constraint groups (by template line), variable groups, the
    objective, and the model as .lp / .mps (gzip, base64) to download or load into another solver."""
    groups = []
    for (path, line), g in sorted(problem.__dict__.get("_vp_groups", {}).items(), key=lambda kv: (kv[0][0] == _CORE_FILE, kv[0][1])):
        c = g["first"]
        groups.append({
            "file": ("templates/" if path.startswith(_TEMPLATES_DIR) else "") + _os.path.basename(path), "line": line,
            "function": g["function"], "count": g["count"], "code": _linecache.getline(path, line).strip(),
            "sense": {1: ">=", -1: "<=", 0: "="}.get(getattr(c, "sense", None), "") if c is not None else "",
            "example": _clip(str(c), 360) if c is not None else "",
        })
    unnamed = problem.numConstraints() - sum(g["count"] for g in groups)
    variables: dict[str, dict] = {}
    for v in problem.variables():
        prefix = _re.split(r"[_(\[]", v.name, maxsplit=1)[0] or v.name
        e = variables.setdefault(prefix, {"name": prefix, "count": 0, "category": v.cat, "example": v.name,
                                          "lower": v.lowBound, "upper": v.upBound})
        e["count"] += 1
    objective = problem.objective
    out = {
        "sense": "minimize" if problem.sense == pulp.LpMinimize else "maximize",
        "objective": {"terms": len(objective) if objective is not None else 0, "text": _clip(str(objective), 900) if objective is not None else ""},
        "constraintGroups": groups, "otherConstraints": max(0, unnamed),
        "variableGroups": sorted(variables.values(), key=lambda e: -e["count"]),
    }
    # the model files (skipped when huge: the summary above still describes it)
    for fmt in ("lp", "mps"):
        try:
            with _tempfile.NamedTemporaryFile(suffix="." + fmt, delete=False) as tmp:
                path = tmp.name
            (problem.writeLP if fmt == "lp" else problem.writeMPS)(path)
            size = _os.path.getsize(path)
            if size <= _MAX_MODEL_BYTES:
                with open(path, "rb") as fh:
                    out[fmt] = _b64.b64encode(_gzip.compress(fh.read(), 6)).decode()
            out[fmt + "Bytes"] = size
            _os.unlink(path)
        except Exception as e:  # the summary is still useful without the files
            out[fmt + "Error"] = str(e)[:200]
    return out


# ------------------------------------------------------------------ solve

def _check_plan(problem: pulp.LpProblem, r: dict) -> None:
    """A solver stopped by its time limit can report "Feasible" with values that are missing or break the model
    (seen: HiGHS returning objective 0 and every flight cancelled). Such a result is not a plan: it must never be
    kept, compared as the best or published. Proven optima are trusted as reported."""
    if r.get("status") != "Feasible" or r.get("objective") is None:
        return
    values = [v.varValue for v in problem.variables()]
    usable = values and all(x is not None for x in values) and problem.valid(1e-4)
    if not usable:
        r["status"] = "Not Solved"
        r["objective"] = None
        r["optimal"] = False
        r["note"] = f"Stopped at the time limit without a usable plan ({r.get('note') or 'the values it returned break the model'}). Give it more time or a larger gap."

def solve(problem: pulp.LpProblem, time_limit: float, gap_rel: float, mip: bool) -> dict:
    """Solves with the run's solver (HiGHS by default) or, for "compare", with every available solver on the same
    model, keeping the best plan. Returns run statistics; raises nothing: the status says what happened."""
    import solvers as S
    cur = S.CURRENT.get()
    sid, config = cur.get("id") or "highs", cur.get("config") or {}
    comparison = None
    if sid == "compare":
        rows, snapshots = [], {}
        for c in S.catalog(config):
            if c["id"] == "cuopt_dbx" and c["available"]:
                # a billed serverless GPU job of a minute or more: only when picked on its own, never as part of "compare"
                rows.append({"solver": c["label"], "solverId": c["id"], "version": c.get("version", ""), "status": "Not applicable", "objective": None,
                             "seconds": 0.0, "gap": None, "bound": None, "optimal": False,
                             "note": "Not part of Compare all: it starts a billed Databricks GPU job. Pick it as the solver to run it."})
                continue
            if not c["available"]:
                rows.append({"solver": c["label"], "solverId": c["id"], "version": "", "status": "Not available", "objective": None,
                             "seconds": 0.0, "gap": None, "bound": None, "note": c["reason"], "optimal": False})
                continue
            r = S.run_one(c["id"], problem, time_limit, gap_rel, mip, config)
            _check_plan(problem, r)
            rows.append(r)
            if r["objective"] is not None:
                snapshots[c["id"]] = {v.name: v.varValue for v in problem.variables()}
        win = S.best(rows, problem.sense == pulp.LpMinimize)
        if win:
            for v in problem.variables():
                v.varValue = snapshots[win["solverId"]].get(v.name)
        for r in rows:
            r["chosen"] = bool(win) and r is win
        main = win or next((r for r in rows if r["status"] not in ("Not available", "Not applicable")), rows[0])
        comparison = rows
    else:
        main = S.run_one(sid, problem, time_limit, gap_rel, mip, config)
        _check_plan(problem, main)
    stats = {
        "solver": main["solver"],
        "solverId": main["solverId"],
        "version": main["version"],
        "modeler": f"PuLP {pulp.__version__}",
        # solver-specific outcomes (licence error, not applicable, …) are "no plan" for the objective steps
        "status": main["status"] if main["status"] in ("Optimal", "Feasible", "Infeasible", "Unbounded") else "Not Solved",
        "objective": main["objective"],
        # wall time: a remote GPU job counts its start-up, not just the seconds on the GPU
        "seconds": main.get("wall", main["seconds"]) if comparison is None else round(sum(r.get("wall", r["seconds"]) for r in comparison), 3),
        "solverSeconds": main["seconds"],
        "variables": len(problem.variables()),
        "integerVariables": sum(1 for v in problem.variables() if v.cat in ("Integer", "Binary")),
        "constraints": problem.numConstraints(),
        "timeLimit": time_limit,
        "gapTarget": gap_rel if mip else None,
        "gap": main["gap"],
        "bound": main["bound"],
        "hitTimeLimit": main["status"] == "Feasible",
        "note": main.get("note") or "",
    }
    if comparison is not None:
        stats["comparison"] = comparison
    try:
        stats["model"] = describe_model(problem)
    except Exception as e:  # never fail a run over its description
        stats["model"] = {"error": str(e)[:200]}
    stats["optimal"] = main["status"] == "Optimal" and (not mip or stats["gap"] is None or stats["gap"] <= max(gap_rel, 1e-6) + 1e-9)
    return stats


class ObjectiveError(ValueError):
    """The objective configuration can't be used (unknown KPI, bad target); returned to the user as-is."""


def optimize(prob: pulp.LpProblem, spec: TemplateSpec, terms: dict[str, Any], cfg: dict | None,
             time_limit: float, gap_rel: float, mip: bool) -> tuple[dict, dict]:
    """
    Solves `prob` (constraints only; the objective is set here) for an objective configuration:

      {"mode": "weighted"}                                   minimise the template's first objective (total cost,
                                                             whose weights are the cost parameters)
      {"mode": "single", "kpi": "cancellations"}             optimise one KPI in its better direction
      {"mode": "priority", "steps": [{"kpi": .., "tolerance": pct}, ..]}
                                                             lexicographic: optimise step 1, keep it within
                                                             `tolerance` % of its best, then step 2, …
      "targets": [{"kpi": .., "op": "<=" | ">=", "value": n}] hard bounds on any KPI, in every mode

    Single and priority runs end with the weighted objective as a tie-break (within the earlier steps' bounds), so
    among equally good plans the cheapest is returned. Returns (solver stats, objective report).
    """
    cfg = cfg or {}
    by_name = {o.name: o for o in spec.objectives}
    mode = (cfg.get("mode") or "weighted").lower()
    default = spec.objectives[0].name

    def check(k: str) -> str:
        if k not in by_name or k not in terms:
            raise ObjectiveError(f"'{k}' is not a KPI this template can optimise.")
        return k

    # targets
    targets_out = []
    for i, t in enumerate(cfg.get("targets") or []):
        k = check(t.get("kpi", ""))
        op = t.get("op", "<=")
        try:
            v = float(t.get("value"))
        except (TypeError, ValueError):
            raise ObjectiveError(f"Target for {by_name[k].label} needs a number.") from None
        if op not in ("<=", ">="):
            raise ObjectiveError(f"Target for {by_name[k].label} must use <= or >=.")
        prob += (terms[k] <= v) if op == "<=" else (terms[k] >= v), f"target_{i}"
        targets_out.append({"kpi": k, "label": by_name[k].label, "unit": by_name[k].unit, "op": op, "value": v})

    if mode == "weighted":
        steps = [{"kpi": default, "tolerance": 0}]
    elif mode == "single":
        steps = [{"kpi": check(cfg.get("kpi", "")), "tolerance": 0}]
    elif mode == "priority":
        steps = [{"kpi": check(s.get("kpi", "")), "tolerance": float(s.get("tolerance") or 0)} for s in (cfg.get("steps") or [])]
        if not steps:
            raise ObjectiveError("Add at least one priority.")
    else:
        raise ObjectiveError(f"Unknown objective mode '{mode}'.")
    tie_break = steps[-1]["kpi"] != default
    if tie_break:
        steps.append({"kpi": default, "tolerance": 0, "tieBreak": True})

    total_secs, stats, steps_out = 0.0, {}, []
    saved: dict | None = None  # variable values of the last step that produced a plan
    for i, st in enumerate(steps):
        o = by_name[st["kpi"]]
        prob.sense = pulp.LpMinimize if o.sense == "min" else pulp.LpMaximize
        prob.setObjective(terms[o.name] + 0)  # "+ 0" makes a plain variable an expression
        last = i == len(steps) - 1
        # earlier lexicographic steps get an equal share of the time; the last one keeps the gap target
        # the automatic cheapest-plan tie-break gets 15% of the time; the chosen steps share the rest
        user_steps = len(steps) - (1 if tie_break else 0)
        share = time_limit * 0.15 if st.get("tieBreak") else time_limit * (0.85 if tie_break else 1.0) / user_steps
        step_stats = solve(prob, max(1.0, share), gap_rel if last else min(gap_rel, 0.001), mip)
        total_secs += step_stats["seconds"]
        val = pulp.value(prob.objective)
        has_plan = val is not None and step_stats["status"] not in ("Infeasible", "Not Solved", "Stopped at time limit", "Undefined", "Unbounded")
        if not has_plan and saved is not None:
            # a later step found nothing in its time slice: keep the plan the previous step proved
            for v in prob.variables():
                v.varValue = saved.get(v.name)
            steps_out.append({"kpi": o.name, "label": o.label, "unit": o.unit, "sense": o.sense, "value": None,
                              "tolerance": st["tolerance"], "tieBreak": bool(st.get("tieBreak")), "status": "Skipped",
                              "note": "No better plan found in its share of the time limit; the previous step's plan is kept."})
            break
        stats = step_stats
        steps_out.append({"kpi": o.name, "label": o.label, "unit": o.unit, "sense": o.sense, "value": val if has_plan else None,
                          "tolerance": st["tolerance"], "tieBreak": bool(st.get("tieBreak")), "status": stats["status"]})
        if not has_plan:
            stats["failedStep"] = o.label
            # "stopped at Total disruption cost" named the objective although a target made the model infeasible:
            # drop one target at a time to find the one(s) that can't be met, and name them instead
            if saved is None and targets_out and step_stats["status"] == "Infeasible":
                culprits = []
                for ti, t in enumerate(targets_out):
                    name = f"target_{ti}"
                    con = prob.constraints.pop(name, None)
                    if con is None:
                        continue
                    try:
                        probe = solve(prob, max(1.0, min(5.0, share)), 0.05, mip)
                        if pulp.value(prob.objective) is not None and probe["status"] in ("Optimal", "Feasible"):
                            culprits.append(f"{t['label']} {'≤' if t['op'] == '<=' else '≥'} {t['value']:g}")
                    finally:
                        prob.constraints[name] = con
                if culprits:
                    stats["failedStep"] = "the target " + " / ".join(culprits)
                    stats["failingTargets"] = culprits
            break
        saved = {v.name: v.varValue for v in prob.variables()}
        if not last:
            slack = max(abs(val) * st["tolerance"] / 100, 1e-6 * max(1.0, abs(val)))
            prob += (terms[o.name] <= val + slack) if o.sense == "min" else (terms[o.name] >= val - slack), f"keep_{i}"
    stats["seconds"] = round(total_secs, 3)
    stats["solves"] = len(steps_out)
    for t in targets_out:
        a = None if stats.get("failedStep") else pulp.value(terms[t["kpi"]])
        t["achieved"] = a
        t["met"] = None if a is None else (a <= t["value"] + 1e-6 if t["op"] == "<=" else a >= t["value"] - 1e-6)
    report = {"mode": mode, "steps": steps_out, "targets": targets_out,
              "kpis": {} if stats.get("failedStep") else {k: pulp.value(e) for k, e in terms.items()}}
    return stats, report


def value(v) -> float:
    x = v.value() if hasattr(v, "value") else v
    return 0.0 if x is None else float(x)


def kpi(key: str, label: str, baseline: float | None, optimized: float | None, unit: str = "", better: str = "lower",
        fmt: str = "number") -> dict:
    return {"key": key, "label": label, "baseline": baseline, "optimized": optimized, "unit": unit, "better": better,
            "format": fmt}


def table(key: str, title: str, columns: list[tuple[str, str, str]], rows: list[dict], note: str = "") -> dict:
    return {"key": key, "title": title, "note": note,
            "columns": [{"key": k, "label": l, "type": t} for k, l, t in columns], "rows": rows}


Template = tuple[TemplateSpec, Callable[[Workspace, dict, dict], dict]]

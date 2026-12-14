from safe_errors import public_error
from fastapi import FastAPI, Body, HTTPException
from typing import Optional, List, Dict, Any
from pydantic import BaseModel
from service import SqlGlotService
from validators import validate_sql
from sqlglot import parse_one
from sqlglot.errors import ParseError

# --- Pydantic Models ---
class SQLRequest(BaseModel):
    sql: str
    dialect: Optional[str] = "mysql"

class TranspileRequest(BaseModel):
    sql: str
    source_dialect: str
    target_dialect: str

class ValidateRequest(BaseModel):
    sql: str
    dialect: Optional[str] = "mysql"
    schema: Dict[str, List[str]]

class LineageRequest(BaseModel):
    sql: str
    target_column: str
    dialect: Optional[str] = "mysql"

class LineageResponse(BaseModel):
    target_column: Optional[str]
    input_sql: Optional[str]
    dialect: Optional[str]
    upstream_dependencies: Optional[List[str]]
    error: Optional[str] = None

class ParseAndValidateResponse(BaseModel):
    valid: bool
    errors: List[str]
    ast: Optional[Any]
    normalized_sql: Optional[str]

class ScoreResponse(BaseModel):
    valid: bool
    score: float
    reasons: List[str]
    ast: Optional[Any]
    normalized_sql: Optional[str]

class QuerySafeResponse(BaseModel):
    is_read_only: bool
    message: str

class LintIssue(BaseModel):
    line_no: Optional[int] = None
    line_pos: Optional[int] = None
    code: Optional[str] = None
    description: Optional[str] = None
    message: Optional[str] = None

class LintResponse(BaseModel):
    violations: List[LintIssue]
    formatted_sql: str

class PaginationRequest(BaseModel):
    sql: str
    dialect: Optional[str] = "mysql"
    limit: Optional[int] = 50
    offset: Optional[int] = 0

class MetadataResponse(BaseModel):
    tables: List[str]
    columns: List[Dict[str, str]]
    error: Optional[str] = None

class OptimizeRequest(ValidateRequest): pass
class OptimizeResponse(BaseModel):
    optimized_sql: Optional[str] = None
    error: Optional[str] = None
    
class SemanticHashResponse(BaseModel):
    semantic_hash: Optional[str] = None
    error: Optional[str] = None

class ModifyRequest(BaseModel):
    sql: str
    dialect: str = "mysql"
    modifications: List[Dict[str, Any]]

class ModifyResponse(BaseModel):
    modified_sql: str
    error: Optional[str] = None

class DistinctFilterRequest(BaseModel):
    base_sql: str
    column_name: str
    dialect: Optional[str] = "mysql"

class DistinctFilterResponse(BaseModel):
    distinct_sql: Optional[str] = None
    error: Optional[str] = None

class AddFilterAndDimensionRequest(BaseModel):
    base_sql: str
    dialect: str
    filter_value: str
    dimension_table: str
    dimension_column: str
    join_on: str

class AddFilterAndDimensionResponse(BaseModel):
    modified_sql: Optional[str] = None
    error: Optional[str] = None


# --- FastAPI App ---
app = FastAPI(title="SQLGlot REST API")
service = SqlGlotService()

@app.post("/parse")
def parse_sql(request: SQLRequest):
    return service.parse(request.sql, request.dialect)

@app.post("/transpile")
def transpile_sql(request: TranspileRequest):
    return service.transpile(request.sql, request.source_dialect, request.target_dialect)

@app.post("/lineage", response_model=LineageResponse)
def lineage_sql(request: LineageRequest):
    result = service.extract_lineage(request.sql, request.target_column, request.dialect)
    if result.get("error"):
        raise HTTPException(status_code=400, detail=result["error"])
    return result

class ColumnLineageRequest(BaseModel):
    sql: str
    dialect: Optional[str] = "mysql"
    schema: Optional[Dict[str, Any]] = None

@app.post("/column-lineage")
def column_lineage_sql(request: ColumnLineageRequest):
    """For every output column of a CREATE … AS SELECT / INSERT … SELECT / SELECT: its source table columns."""
    return service.column_lineage(request.sql, request.dialect, request.schema)

@app.post("/validate")
def validate(request: ValidateRequest):
    valid, errors = validate_sql(request.sql, request.schema, request.dialect)
    return {"valid": valid, "errors": errors}

@app.post("/parse-validate", response_model=ParseAndValidateResponse)
def parse_validate(request: ValidateRequest):
    try:
        tree = parse_one(request.sql, read=request.dialect)
    except ParseError as e:
        return {"valid": False, "errors": [f"Syntax error: {public_error(e)}"], "ast": None, "normalized_sql": None}
    valid, errors = validate_sql(request.sql, request.schema, request.dialect)
    return {"valid": valid, "errors": errors, "ast": tree.dump(), "normalized_sql": tree.sql(dialect=request.dialect)}

@app.post("/score", response_model=ScoreResponse)
def score(request: ValidateRequest):
    is_valid, score_val, reasons, ast, normalized = service.score_query(request.sql, request.dialect, request.schema)
    return ScoreResponse(valid=is_valid, score=score_val, reasons=reasons, ast=ast, normalized_sql=normalized)

@app.post("/query-safe", response_model=QuerySafeResponse)
def query_safe(request: SQLRequest):
    is_safe = service.is_read_only_sql(request.sql, request.dialect)
    if is_safe:
        return QuerySafeResponse(is_read_only=True, message="SQL is read-only.")
    else:
        return QuerySafeResponse(is_read_only=False, message="SQL contains disallowed statements.")

@app.post("/lint", response_model=LintResponse)
async def lint_sql_endpoint(request: SQLRequest):
    lint_result = service.lint_sql(request.sql, request.dialect)
    return LintResponse(**lint_result)

@app.post("/paginate")
def paginate_sql(request: PaginationRequest = Body(...)):
    try:
        paged_sql = service.add_pagination(sql=request.sql, dialect=request.dialect, limit=request.limit, offset=request.offset)
        return {"paginated_sql": paged_sql}
    except Exception as e:
        raise HTTPException(status_code=400, detail=public_error(e))

# --- New Endpoints ---
@app.post("/extract-metadata", response_model=MetadataResponse)
def extract_metadata(request: SQLRequest):
    result = service.extract_metadata(request.sql, request.dialect)
    if result.get("error"):
        raise HTTPException(status_code=400, detail=result["error"])
    return result

@app.post("/optimize", response_model=OptimizeResponse)
def optimize(request: OptimizeRequest):
    result = service.optimize_sql(request.sql, request.dialect, request.schema)
    if result.get("error"):
        raise HTTPException(status_code=400, detail=result["error"])
    return result

@app.post("/semantic-hash", response_model=SemanticHashResponse)
def semantic_hash(request: SQLRequest):
    result = service.get_semantic_hash(request.sql, request.dialect)
    if result.get("error"):
        raise HTTPException(status_code=400, detail=result["error"])
    return result

@app.post("/modify", response_model=ModifyResponse)
def modify(request: ModifyRequest):
    result = service.modify_sql(request.sql, request.dialect, request.modifications)
    if result.get("error"):
        raise HTTPException(status_code=400, detail=result["error"])
    return result

@app.post("/create-distinct-filter-query", response_model=DistinctFilterResponse)
def create_distinct_filter_query_endpoint(request: DistinctFilterRequest):
    result = service.create_distinct_filter_query(request.base_sql, request.column_name, request.dialect)
    if result.get("error"):
        raise HTTPException(status_code=400, detail=result["error"])
    return result

@app.post("/add-filter-and-dimension", response_model=AddFilterAndDimensionResponse)
def add_filter_and_dimension(request: AddFilterAndDimensionRequest):
    result = service.add_filter_and_dimension(
        base_sql=request.base_sql,
        dialect=request.dialect,
        filter_value=request.filter_value,
        dimension_table=request.dimension_table,
        dimension_column=request.dimension_column,
        join_on=request.join_on  # <-- Pass the new field
    )
    if result.get("error"):
        return result
    return result

# ---------------------------------------------------------------- access control
from pydantic import BaseModel as _BM


class TablesRequest(_BM):
    sql: str
    dialect: str | None = None


_WRITE_NODES = ("Insert", "Update", "Delete", "Merge", "Create", "Drop", "Alter", "TruncateTable", "Copy")


@app.post("/tables")
def tables(request: TablesRequest):
    """Every real table a script touches (all statements), fully qualified as written, with CTE names left out and
    whether each is read or written. Used to check access on each table, not just the one a query was opened on."""
    import sqlglot
    from sqlglot import exp

    try:
        statements = [s for s in sqlglot.parse(request.sql, read=request.dialect or None) if s is not None]
    except Exception as e:  # noqa: BLE001
        raise HTTPException(status_code=400, detail=f"Could not parse the SQL: {public_error(e)}")
    out: dict[str, dict] = {}
    kinds: list[str] = []
    for st in statements:
        kinds.append(type(st).__name__.lower())
        ctes = {c.alias_or_name.lower() for c in st.find_all(exp.CTE)}
        written = set()
        if type(st).__name__ in _WRITE_NODES:
            target = st.this if isinstance(st.this, exp.Table) else st.find(exp.Table)
            if isinstance(target, exp.Schema):
                target = target.this
            if isinstance(target, exp.Table):
                written.add(id(target))
        for t in st.find_all(exp.Table):
            name = t.name
            if not name:
                continue
            if not t.args.get("db") and not t.args.get("catalog") and name.lower() in ctes:
                continue  # a CTE, not a table
            catalog, db = t.catalog, t.db
            # more than three parts (a BigQuery BigLake dataset such as `project.lake.namespace.table`): sqlglot keeps the
            # extra parts out of catalog/db, so the middle parts are the dataset, joined as BigQuery names it
            if len(t.parts) > 3:
                catalog, db = t.parts[0].name, ".".join(x.name for x in t.parts[1:-1])
            parts = [p for p in (catalog, db, name) if p]
            full = ".".join(parts)
            key = full.lower()
            row = out.setdefault(key, {"catalog": catalog or None, "db": db or None, "name": name, "full": full, "read": False, "write": False})
            if id(t) in written:
                row["write"] = True
            else:
                row["read"] = True
    return {"tables": list(out.values()), "statements": kinds}

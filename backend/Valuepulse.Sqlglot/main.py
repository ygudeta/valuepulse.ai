from fastapi import FastAPI, HTTPException, Body
from pydantic import BaseModel, Field
from typing import Optional, Dict, List, Any, Union
from sqlglot import parse_one, exp, transpile, Dialect, diff, optimize
from sqlglot.errors import ParseError, UnsupportedError
from sqlglot.schema import Schema_

# Initialize the FastAPI app
app = FastAPI(
    title="SQLGlot FastAPI Wrapper",
    description="Exposes SQLGlot functionalities as a RESTful API.",
    version="1.0.0",
)

# --- Pydantic Models for Request and Response Bodies ---

class SQLQueryBase(BaseModel):
    """Base model for SQL query requests."""
    sql_query: str = Field(..., example="SELECT a, b FROM table WHERE c > 10")
    read_dialect: Optional[str] = Field(
        None,
        example="bigquery",
        description="Source SQL dialect (e.g., 'bigquery', 'mysql', 'postgres'). If not provided, SQLGlot will attempt to infer.",
    )

class TranspileRequest(SQLQueryBase):
    """Model for SQL transpilation requests."""
    write_dialect: str = Field(
        ...,
        example="spark",
        description="Target SQL dialect for transpilation (e.g., 'spark', 'snowflake').",
    )

class ValidateRequest(SQLQueryBase):
    """Model for SQL validation requests, including schema."""
    schema: Dict[str, Dict[str, str]] = Field(
        ...,
        example={"my_table": {"column_a": "INT", "column_b": "VARCHAR"}, "other_table": {"id": "INT"}},
        description="Schema as a dictionary where keys are table names and values are dictionaries of column names to types.",
    )

class OptimizeRequest(SQLQueryBase):
    """Model for SQL optimization requests, including optional schema."""
    schema: Optional[Dict[str, Dict[str, str]]] = Field(
        None,
        example={"my_table": {"column_a": "INT", "column_b": "VARCHAR"}},
        description="Optional schema for better optimization (e.g., column pruning).",
    )

class IdentifyRequest(SQLQueryBase):
    """Model for identifying tables and columns."""
    pass # No additional fields needed beyond SQLQueryBase

class PrettyRequest(SQLQueryBase):
    """Model for pretty-printing SQL."""
    indent: int = Field(4, example=4, description="Number of spaces for indentation.")

class DiffRequest(SQLQueryBase):
    """Model for comparing two SQL queries."""
    another_sql_query: str = Field(..., example="SELECT a, b FROM table WHERE c > 10")
    source_dialect: Optional[str] = Field(
        None,
        example="bigquery",
        description="Dialect for the source SQL query. If not provided, SQLGlot will attempt to infer.",
    )
    target_dialect: Optional[str] = Field(
        None,
        example="bigquery",
        description="Dialect for the target SQL query. If not provided, SQLGlot will attempt to infer.",
    )


class APIResponse(BaseModel):
    """Base model for API responses."""
    status: str = Field("success", example="success")
    message: Optional[str] = Field(None, example="Operation completed successfully.")
    data: Optional[Any] = Field(None, example={})

# --- Helper Function to Get Dialect Instance ---

def _get_dialect_instance(dialect_name: Optional[str]) -> Optional[Dialect]:
    """
    Helper to convert a dialect name string to a sqlglot Dialect instance.
    Handles case-insensitivity.
    """
    if not dialect_name:
        return None
    try:
        return Dialect.get_or_raise(dialect_name)
    except UnsupportedError:
        raise HTTPException(
            status_code=400, detail=f"Unsupported dialect: {dialect_name}"
        )
    except Exception as e:
        raise HTTPException(
            status_code=500, detail=f"Error getting dialect: {e}"
        )


# --- API Endpoints ---

@app.post("/parse", response_model=APIResponse)
async def parse_sql(request: SQLQueryBase):
    """
    Parses a SQL query into its Abstract Syntax Tree (AST) and returns its string representation.
    """
    try:
        expression = parse_one(request.sql_query, read=_get_dialect_instance(request.read_dialect))
        return APIResponse(data={"ast": str(expression)})
    except ParseError as e:
        raise HTTPException(status_code=400, detail=f"SQL Parse Error: {e}")
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Internal Server Error: {e}")

@app.post("/validate", response_model=APIResponse)
async def validate_sql(request: ValidateRequest):
    """
    Validates a SQL query against a provided schema.
    Returns whether the query is valid and any validation errors.
    """
    try:
        schema_obj = Schema_(schema=request.schema)
        # We parse first to get the expression, then attempt to validate
        expression = parse_one(request.sql_query, read=_get_dialect_instance(request.read_dialect))
        errors = schema_obj.validate(expression)
        is_valid = not bool(errors)
        return APIResponse(
            data={"is_valid": is_valid, "validation_errors": [str(e) for e in errors]}
        )
    except ParseError as e:
        raise HTTPException(status_code=400, detail=f"SQL Parse Error: {e}")
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Internal Server Error: {e}")

@app.post("/transpile", response_model=APIResponse)
async def transpile_sql(request: TranspileRequest):
    """
    Transpiles a SQL query from one dialect to another.
    """
    try:
        transpiled_sql = transpile(
            request.sql_query,
            read=_get_dialect_instance(request.read_dialect),
            write=_get_dialect_instance(request.write_dialect),
            error_level=exp.ErrorLevel.RAISE, # Raise exceptions for unsupported features
        )[0] # transpile returns a list, we only expect one result here
        return APIResponse(data={"transpiled_sql": transpiled_sql})
    except ParseError as e:
        raise HTTPException(status_code=400, detail=f"SQL Parse Error: {e}")
    except UnsupportedError as e:
        raise HTTPException(status_code=400, detail=f"Transpilation Error: {e}. Feature not supported in target dialect.")
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Internal Server Error: {e}")

@app.post("/optimize", response_model=APIResponse)
async def optimize_sql(request: OptimizeRequest):
    """
    Optimizes a SQL query.
    Schema can be provided for more effective optimizations (e.g., column pruning).
    """
    try:
        schema_obj = Schema_(schema=request.schema) if request.schema else None
        optimized_sql = optimize(
            request.sql_query,
            schema=schema_obj,
            read=_get_dialect_instance(request.read_dialect),
            error_level=exp.ErrorLevel.RAISE,
        ).sql()
        return APIResponse(data={"optimized_sql": optimized_sql})
    except ParseError as e:
        raise HTTPException(status_code=400, detail=f"SQL Parse Error: {e}")
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Internal Server Error: {e}")

@app.post("/identify", response_model=APIResponse)
async def identify_elements(request: IdentifyRequest):
    """
    Identifies tables and columns within a SQL query.
    Returns a list of identified tables and columns.
    """
    try:
        expression = parse_one(request.sql_query, read=_get_dialect_instance(request.read_dialect))
        tables = [t.sql() for t in expression.find_all(exp.Table)]
        columns = [c.sql() for c in expression.find_all(exp.Column)]
        return APIResponse(data={"tables": tables, "columns": columns})
    except ParseError as e:
        raise HTTPException(status_code=400, detail=f"SQL Parse Error: {e}")
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Internal Server Error: {e}")

@app.post("/pretty", response_model=APIResponse)
async def pretty_print_sql(request: PrettyRequest):
    """
    Formats (pretty-prints) a SQL query.
    """
    try:
        expression = parse_one(request.sql_query, read=_get_dialect_instance(request.read_dialect))
        pretty_sql = expression.sql(pretty=True, indent=request.indent)
        return APIResponse(data={"pretty_sql": pretty_sql})
    except ParseError as e:
        raise HTTPException(status_code=400, detail=f"SQL Parse Error: {e}")
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Internal Server Error: {e}")

@app.post("/diff", response_model=APIResponse)
async def diff_sql_queries(request: DiffRequest):
    """
    Compares two SQL queries and highlights their differences.
    """
    try:
        # Parse both queries
        source_expression = parse_one(request.sql_query, read=_get_dialect_instance(request.source_dialect))
        target_expression = parse_one(request.another_sql_query, read=_get_dialect_instance(request.target_dialect))

        # Get the differences
        differences = diff(source_expression, target_expression)

        # Convert differences to a more readable format
        diff_output = []
        for d in differences:
            diff_output.append({
                "action": d.action, # 'insert', 'delete', 'update'
                "expression_type": str(type(d.expression)).split('.')[-1][:-2], # e.g., 'Select', 'Column'
                "description": str(d), # String representation of the difference
            })

        return APIResponse(data={"differences": diff_output})
    except ParseError as e:
        raise HTTPException(status_code=400, detail=f"SQL Parse Error: {e}")
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Internal Server Error: {e}")


# Optional: Add a root endpoint for health check or info
@app.get("/", response_model=APIResponse)
async def read_root():
    """
    Root endpoint for health check.
    """
    return APIResponse(message="SQLGlot FastAPI wrapper is running!")



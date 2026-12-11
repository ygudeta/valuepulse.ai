from pydantic import BaseModel
from typing import Optional, Dict, List, Any

class SQLRequest(BaseModel):
    sql: str
    dialect: Optional[str] = "mysql" # Changed from "ansi"

class TranspileRequest(BaseModel):
    sql: str
    source_dialect: str
    target_dialect: str

class ValidateRequest(SQLRequest):
    schema: Dict[str, List[str]]

class LineageRequest(BaseModel):
    sql: str
    target_column: str # Target column is required for sqlglot.lineage
    dialect: Optional[str] = "mysql" # Changed from "ansi"

class ParseAndValidateRequest(BaseModel):
    sql: str
    dialect: Optional[str] = "mysql" # Changed from "postgres"
    schema: Dict[str, List[str]]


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

class QuerySafeRequest(BaseModel):
    sql: str
    dialect: Optional[str] = "mysql" # Changed from "ansi"

class QuerySafeResponse(BaseModel):
    is_read_only: bool
    message: str

class LintIssue(BaseModel):
    line_no: Optional[int] = None
    line_pos: Optional[int] = None
    code: Optional[str] = None
    description: Optional[str] = None
    fixable: Optional[bool] = None
    message: Optional[str] = None  # for "No linting issues found" message

class LintIssue(BaseModel):
    line_no: Optional[int] = None
    line_pos: Optional[int] = None
    code: Optional[str] = None
    description: Optional[str] = None
    fixable: Optional[bool] = None
    message: Optional[str] = None

class LintResponse(BaseModel):
    issues: List[LintIssue]
    formatted_sql: str

class LintRequest(BaseModel):
    sql: str
    dialect: Optional[str] = "mysql"

class PaginationRequest(BaseModel):
    sql: str
    dialect: Optional[str] = "mysql"
    limit: Optional[int] = 50
    offset: Optional[int] = 0
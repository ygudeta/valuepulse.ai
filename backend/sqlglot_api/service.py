from safe_errors import public_error
from sqlglot.errors import UnsupportedError
import re
from sqlglot import parse, parse_one, exp, optimizer
from sqlglot.lineage import lineage
from typing import Dict, List, Any
from sqlglot.expressions import (
    Func, Group, Join, Subquery, Where, Order, Limit, Distinct, Having, Alias,
    Count, Sum, Avg, Min, Max,
    Select, With, Values, Union, Intersect, Except,
    Insert, Update, Delete, Merge,
    Create, Drop, Alter, TruncateTable,
    Grant, Transaction,
)
from sqlfluff.core import Linter, FluffConfig

AGGREGATE_CLASSES = {Count, Sum, Avg, Min, Max}
ALLOWED_TYPES = (Select, With, Values, Union, Intersect, Except)
DISALLOWED_TYPES = (
    Insert, Update, Delete, Merge,
    Create, Drop, Alter, TruncateTable,
    Grant, Transaction
)

class SqlGlotService:

    def parse(self, sql: str, dialect: str = "mysql"):
        tree = parse_one(sql, read=dialect)
        return {
            "ast": tree.dump(),
            "normalized_sql": tree.sql(dialect)
        }

    def transpile(self, sql: str, source: str, target: str):
        parsed = parse_one(sql, read=source)
        transpiled_sql = parsed.sql(dialect=target, identify=True)
        return {"transpiled_sql": transpiled_sql}

    def extract_lineage(self, sql: str, target_column: str, dialect: str = "mysql"):
        try:
            # sqlglot ≥ 30 takes schema positionally (None = resolve without a catalog)
            lineage_graph = lineage(target_column, sql, None, dialect=dialect)
            upstream_columns = []
            for node in lineage_graph.walk():
                node_info = f"{node.name}"
                if node.source and node.source.name:
                    node_info += f" (from table: {node.source.name})"
                if node.expression and node.expression.sql():
                    node_info += f" (expression: {node.expression.sql()})"
                upstream_columns.append(node_info)
            return {
                "target_column": target_column,
                "input_sql": sql,
                "dialect": dialect,
                "upstream_dependencies": upstream_columns,
                "error": None
            }
        except Exception as e:
            return {"error": f"Error extracting lineage for column '{target_column}': {public_error(e)}"}

    def column_lineage(self, sql: str, dialect: str = "mysql", schema=None):
        """
        Column-level lineage of one statement that builds a table or view (CREATE … AS SELECT, INSERT … SELECT, or a
        plain SELECT): for each output column, the source table columns it is computed from, and the expression.
        Sources are leaf nodes of sqlglot's lineage graph that sit on a physical table.
        """
        from sqlglot import exp
        try:
            parsed = parse_one(sql, read=dialect)
        except Exception as e:
            return {"columns": [], "error": f"could not parse: {public_error(e)}"}
        query = parsed.expression if isinstance(parsed, (exp.Create, exp.Insert)) and isinstance(parsed.expression, exp.Query) else parsed
        target = None
        if isinstance(parsed, (exp.Create, exp.Insert)):
            t = parsed.this.find(exp.Table) if parsed.this is not None else None
            if t is not None:
                target = ".".join(x for x in (t.catalog, t.db, t.name) if x)
        if not isinstance(query, exp.Query):
            return {"columns": [], "error": "not a query"}
        try:
            graphs = lineage(None, query, schema, dialect=dialect)
        except Exception as e:
            return {"columns": [], "error": public_error(e)}
        projections = {p.alias_or_name: p for p in query.selects}
        columns = []
        for name, node in graphs.items():
            sources, seen = [], set()
            for n in node.walk():
                if n.downstream or not isinstance(n.source, exp.Table):
                    continue
                t = n.source
                table = ".".join(x for x in (t.catalog, t.db, t.name) if x)
                column = n.name.split(".")[-1]
                if (table, column) not in seen:
                    seen.add((table, column))
                    sources.append({"table": table, "column": column})
            p = projections.get(name)
            columns.append({"column": name, "sources": sources, "expression": p.sql(dialect=dialect) if p is not None else None})
        return {"columns": columns, "target": target, "error": None}

    def parse_tree(self, sql: str, dialect: str = "mysql"):
        return parse_one(sql, read=dialect)

    def validate(self, sql: str, dialect: str, schema: Dict[str, List[str]]):
        try:
            from validators import validate_sql
            valid, errors = validate_sql(sql, schema=schema, dialect=dialect)
            return valid, errors
        except Exception as e:
            return False, [public_error(e)]

    def score_query(self, sql: str, dialect: str, schema: Dict[str, List[str]]):
        try:
            tree = self.parse_tree(sql, dialect)
            normalized = tree.sql(dialect=dialect)
            is_valid, errors = self.validate(sql, dialect, schema)

            reasons = []
            score = 0.0

            if not is_valid:
                return is_valid, 0.0, reasons, None, None

            aggregates = self.find_aggregates(tree)
            if aggregates:
                score += 0.3
                reasons.append(f"Uses aggregate(s): {', '.join([a.sql() for a in aggregates])}")
            if tree.find(Group): score += 0.2; reasons.append("Uses GROUP BY")
            if tree.find(Join): score += 0.2; reasons.append("Uses JOIN")
            if list(tree.find_all(Subquery)): score += 0.1; reasons.append("Uses subqueries")
            if tree.find(Where): score += 0.1; reasons.append("Uses WHERE clause")
            if tree.find(Order): score += 0.05; reasons.append("Uses ORDER BY clause")
            if tree.find(Limit): score += 0.05; reasons.append("Uses LIMIT clause")
            if tree.find(Distinct): score += 0.05; reasons.append("Uses DISTINCT")
            if tree.find(Having): score += 0.05; reasons.append("Uses HAVING")
            score += 0.2; reasons.append("Valid syntax and schema match")

            return is_valid, round(min(score, 1.0), 2), reasons, tree.dump(), normalized
        except Exception as e:
            return False, 0.0, [public_error(e)], None, None

    @staticmethod
    def find_aggregates(tree):
        aggregates = []
        aggregates.extend(f for f in tree.find_all() if type(f) in AGGREGATE_CLASSES)
        for alias in tree.find_all(Alias):
            expr = alias.this
            if expr and type(expr) in AGGREGATE_CLASSES:
                aggregates.append(expr)
        return aggregates;

    def is_read_only_sql(self, sql: str, dialect: str = "mysql") -> bool:
        try:
            parsed_trees = parse(sql, read=dialect)
            if not parsed_trees:
                return True
            for tree in parsed_trees:
                if not isinstance(tree, ALLOWED_TYPES):
                    return False
                for node in tree.find_all(DISALLOWED_TYPES):
                    return False
            return True
        except Exception:
            return False

    def lint_sql(self, sql: str, dialect: str = "mysql") -> Dict[str, Any]:
        config_overrides = {"dialect": dialect}
        config = FluffConfig(overrides=config_overrides)
        linter = Linter(config=config)
        result = linter.lint_string(sql)
        violations = [
            {
                "line_no": v.line_no, "line_pos": v.line_pos,
                "code": str(v.rule_code()), "description": str(v.description)
            } for v in result.get_violations()
        ]
        fixed_sql, _ = result.fix_string()
        return {
            "violations": violations or [{"message": "No linting issues found."}],
            "formatted_sql": fixed_sql
        }

    def add_pagination(self, sql: str, dialect: str = "mysql", limit: int = 50, offset: int = 0) -> str:
        """
        Safely adds pagination to a read-only SQL query.

        This method assumes the query has already passed the `is_read_only_sql` check,
        guaranteeing it is a SELECT, WITH, VALUES, UNION, or similar read-only statement.

        The method ensures a stable order by adding an 'ORDER BY' clause on the
        first column if one doesn't already exist, which is crucial for
        consistent pagination results.
        """
        try:
            tree = parse_one(sql, read=dialect)

            # A query that already bounds its own rows (LIMIT 1 for "the highest", TOP 5, FETCH FIRST 3 ROWS,
            # LIMIT 1 OFFSET 2 for "the third") IS the answer: replacing its limit with the page size would return
            # the whole ranking. Keep it, unless it asks for more rows than a page and has no offset of its own.
            own_limit = tree.args.get('limit') or tree.args.get('fetch')
            own_offset = tree.args.get('offset')
            if own_limit is not None or own_offset is not None:
                try:
                    n = int((own_limit.expression if own_limit is not None else None).name) if own_limit is not None else None
                except Exception:
                    n = None
                if own_offset is not None or offset > 0 or n is None or n <= limit:
                    return sql

            # OFFSET ... FETCH needs an ORDER BY in T-SQL (and reads best ordered in Oracle); elsewhere the query's own
            # row order is kept rather than re-sorted by its first column.
            if not tree.args.get('order') and dialect in ('tsql', 'oracle'):
                tree = tree.order_by(exp.Literal.number(1))

            paginated_tree = tree.limit(limit).offset(offset)

            return paginated_tree.sql(dialect=dialect)

        except Exception as e:
        # As a critical failsafe, if any unexpected parsing or tree
        # manipulation error occurs, return the original SQL to avoid
        # breaking the downstream application. You could add logging here.
            return sql

    # --- New Methods ---
    def extract_metadata(self, sql: str, dialect: str = "mysql"):
        try:
            tree = parse_one(sql, read=dialect)
            tables = sorted(list(set(table.name for table in tree.find_all(exp.Table))))
            columns = [{"name": column.name, "table": column.table or "unknown"} for column in tree.find_all(exp.Column)]
            return {"tables": tables, "columns": columns, "error": None}
        except Exception as e:
            return {"tables": [], "columns": [], "error": f"Failed to extract metadata: {public_error(e)}"}

    def optimize_sql(self, sql: str, dialect: str, schema: Dict[str, List[str]]):
        try:
            tree = parse_one(sql, read=dialect)
            sqlglot_schema = {table: {col: "string" for col in cols} for table, cols in schema.items()}
            optimized_tree = optimizer.optimize(tree, schema=sqlglot_schema, dialect=dialect)
            return {"optimized_sql": optimized_tree.sql(dialect=dialect, pretty=True), "error": None}
        except Exception as e:
            return {"optimized_sql": None, "error": f"Failed to optimize: {public_error(e)}"}

    def get_semantic_hash(self, sql: str, dialect: str = "mysql"):
        try:
            tree = parse_one(sql, read=dialect)
            return {"semantic_hash": tree.semantic_hash(), "error": None}
        except Exception as e:
            return {"semantic_hash": None, "error": f"Failed to generate hash: {public_error(e)}"}

    def modify_sql(self, sql: str, dialect: str, modifications: List[Dict]):
        try:
            tree = parse_one(sql, read=dialect)
            for mod in modifications:
                mod_type = mod.get("type")
                details = mod.get("details", {})
                if mod_type == "add_where":
                    tree = tree.where(details.get("expression"), copy=True)
                elif mod_type == "add_join":
                    tree = tree.join(details.get("table"), on=details.get("on"), copy=True)
                elif mod_type == "add_select":
                    tree.select(*details.get("columns", []), copy=False)
                else:
                    raise UnsupportedError(f"Unsupported modification type: {mod_type}")  # a SqlglotError: returned to the caller as-is
            return {"modified_sql": tree.sql(dialect=dialect, pretty=True), "error": None}
        except Exception as e:
            return {"modified_sql": sql, "error": f"Failed to modify SQL: {public_error(e)}"}

    def create_distinct_filter_query(self, base_sql: str, column_name: str, dialect: str = "mysql"):
        try:
            base_tree = parse_one(base_sql, read=dialect)
            subquery_alias = "base_query"
            new_query_tree = (
                exp.select(exp.column(column_name, table=subquery_alias), distinct=True)
                .from_(base_tree.subquery(alias=subquery_alias))
            )
            return {"distinct_sql": new_query_tree.sql(dialect=dialect, pretty=True), "error": None}
        except Exception as e:
            return {"distinct_sql": None, "error": f"Failed to create distinct query: {public_error(e)}"}
        
    def add_filter_and_dimension(self, base_sql: str, dialect: str, filter_value: str, dimension_table: str, dimension_column: str, join_on: str):
        """
        Transforms a base query to analyze an anomalous data point by breaking it down by a new dimension.
        """
        try:
            tree = parse_one(base_sql, read=dialect)

            metric_expr = next((e for e in tree.expressions if isinstance(e.this if isinstance(e, exp.Alias) else e, exp.AggFunc)), None)
            filter_col_expr = next((e for e in tree.expressions if not isinstance(e.this if isinstance(e, exp.Alias) else e, exp.AggFunc)), None)

            if not filter_col_expr or not metric_expr:
                return {"modified_sql": None, "error": "Could not identify the primary dimension and metric in the base query."}

            if not join_on:
                 return {"modified_sql": None, "error": "The join condition ('ON' clause) was not provided."}

            # Create the new breakdown query
            new_tree = (
                exp.select(f"{dimension_table}.{dimension_column}", metric_expr.copy().as_("contribution"))
                .from_(tree.args.get("from").copy())
                .join(dimension_table, on=join_on, copy=False)
                .where(filter_col_expr.copy().eq(exp.Literal.string(filter_value)))
                .group_by(f"{dimension_table}.{dimension_column}")
                .order_by(exp.column("contribution").desc())
                .limit(10)
            )
            return {"modified_sql": new_tree.sql(dialect=dialect, pretty=True), "error": None}

        except Exception as e:
            return {"modified_sql": None, "error": f"Failed to process SQL for breakdown analysis: {public_error(e)}"}
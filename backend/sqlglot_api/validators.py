from safe_errors import public_error
from sqlglot import parse_one, expressions as exp

def validate_sql(sql: str, schema: dict, dialect: str = "ansi"):
    errors = []

    try:
        tree = parse_one(sql, read=dialect)
    except Exception as e:
        return False, [f"Syntax error: {public_error(e)}"]

    # Map aliases (e.g., AS month) from SELECT clause
    select_aliases = set()

    for select_expr in tree.selects:
        if isinstance(select_expr, exp.Alias):
            alias_name = select_expr.alias
            if alias_name:
                select_aliases.add(alias_name)

    # Extract table aliases from FROM / JOIN
    alias_map = {}  # alias -> real table name

    for table_expr in tree.find_all(exp.Table):
        real_table = table_expr.name
        alias = table_expr.alias_or_name
        alias_map[alias] = real_table

    # Validate columns
    for col in tree.find_all(exp.Column):
        table = col.table
        column = col.name

        # Skip aliases from SELECT (e.g., GROUP BY month)
        if column in select_aliases:
            continue

        if table:  # qualified column
            if table in alias_map:
                real_table = alias_map[table]
                if real_table not in schema:
                    errors.append(f"Table '{real_table}' not found (from alias '{table}').")
                elif column not in schema[real_table]:
                    errors.append(f"Column '{column}' not found in table '{real_table}'.")
            else:
                errors.append(f"Unknown table alias or name '{table}'.")
        else:  # unqualified column
            matches = [t for t, cols in schema.items() if column in cols]
            if len(matches) == 0:
                errors.append(f"Column '{column}' not found in any table.")
            elif len(matches) > 1:
                errors.append(f"Ambiguous column '{column}' found in multiple tables: {matches}.")

    return len(errors) == 0, errors

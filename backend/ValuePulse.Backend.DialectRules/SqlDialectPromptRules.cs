namespace ValuePulse.Backend.DialectRules;

/// <summary>
/// Dialect-specific SQL prompt fragments shared by KPI generation and agent tools.
/// </summary>
public static class SqlDialectPromptRules
{
    /// <summary>
    /// Universal base rules for the given dialect key (use <see cref="DialectNormalizer.NormalizeForRules"/> first).
    /// </summary>
    public static string GetBaseRules(string dialect)
    {
        string paging = "";
        string quoting = "";
        string dateFuncs = "";
        string safeDivision = "";
        string aliasRule = "";
        string concat = "";
        string forbiddenFuncs = "";
        string booleanLogic = "";
        string timeBoundaries = "";
        string jsonHandling = "";
        string stringAgg = "";
        string matching = "";

        switch (dialect)
        {
            case "tsql":
            case "mssql":
            case "sqlserver":
                quoting = "RULE: [MUST] Quote identifiers with brackets `[]`. Case-insensitive.\n  - EXAMPLE: `SELECT [UserID] FROM [dbo].[Orders]`";
                paging = "RULE: [MUST] Use `OFFSET ... FETCH NEXT ... ROWS ONLY`. **CRITICAL**: You MUST provide an `ORDER BY` clause. If specific ordering is not required, use `ORDER BY (SELECT NULL)` to satisfy syntax requirements.";
                dateFuncs = "RULE: [MUST] Use `GETDATE()`, `DATEADD(unit, amount, date)`, `DATEDIFF(unit, start, end)`. Avoid `DATE_TRUNC`.\n" +
                            "RULE: [MUST] Dates stored as text (varchar/nvarchar, e.g. '2014-09-13 04:03:39.0'): convert with `TRY_CAST(col AS DATETIME2)` and NO style number. A style code (`TRY_CONVERT(DATETIME, col, 126)`) only matches one exact layout and silently turns every other value into NULL. Use a style only when the column's samples show that exact layout.";
                safeDivision = "RULE: [MUST] Use `NULLIF(denominator, 0)` for division.";
                booleanLogic = "RULE: [MUST] T-SQL uses `BIT` (0/1). You MUST compare explicitly: `WHERE [IsActive] = 1`. Do NOT use `WHERE [IsActive]` or `IS TRUE`.";
                aliasRule = "RULE: [MUST] Computed aliases cannot be used in `GROUP BY` or `WHERE` at the same level. Define in a CTE first.";
                concat = "RULE: [MUST] Use the `+` operator. Wrap nullable columns in `ISNULL(col, '')` to prevent NULL propagation.";
                jsonHandling = "RULE: [MUST] Use `JSON_VALUE` for scalars. `OPENJSON` is required for arrays.";
                stringAgg = "RULE: [MUST] Use `STRING_AGG(col, ', ')`.";
                matching = "RULE: [SHOULD] T-SQL is case-insensitive by default.";
                forbiddenFuncs = "RULE: [MUST NOT] Use `LIMIT`, `NOW()`, `||`, or `Boolean` literals.";
                timeBoundaries = "RULE: [SHOULD] For 'Today', use `CAST(GETDATE() AS DATE)` to strip time.";
                break;

            case "oracle":
                quoting = "RULE: [MUST] Quote identifiers with double quotes `\"\"`. Unquoted = Uppercase.\n  - EXAMPLE: `SELECT \"UserID\" FROM \"Orders\"`";
                paging = "RULE: [MUST] Use `OFFSET ... FETCH NEXT ... ROWS ONLY`.";
                dateFuncs = "RULE: [MUST] Use `SYSDATE`, `TRUNC(date)`, `ADD_MONTHS()`.";
                safeDivision = "RULE: [MUST] Use `NULLIF(denominator, 0)`.";
                booleanLogic = "RULE: [MUST] Oracle has no BOOLEAN in SQL. Use number (0/1) or char ('Y'/'N') based on schema.";
                aliasRule = "RULE: [MUST] Cannot use aliases in `GROUP BY`. Repeat the expression.";
                concat = "RULE: [MUST] Use `||`.";
                stringAgg = "RULE: [MUST] Use `LISTAGG(col, ', ') WITHIN GROUP (ORDER BY col)`.";
                matching = "RULE: [MUST] Oracle is case-sensitive when identifiers are quoted. Use `UPPER(col) = UPPER(val)` for case-insensitive comparison on unquoted names.\n" +
                           "RULE: [MUST] Text columns listed with type CLOB or NCLOB in the schema (e.g. `ATOM_ID (CLOB)`) cannot be compared, joined, grouped, sorted, used in DISTINCT, IN, UNION or set operations (ORA-22848, ORA-00932). " +
                           "Wherever a CLOB column is used in `=`, `<>`, `IN`, a JOIN condition, `GROUP BY`, `ORDER BY`, `DISTINCT`, `UNION` or `COUNT(DISTINCT ...)`, wrap it as `DBMS_LOB.SUBSTR(col, 4000, 1)` on BOTH sides of a join. " +
                           "EXAMPLE: `JOIN \"ATOM\" a ON DBMS_LOB.SUBSTR(c.\"ATOM_ID\", 4000, 1) = DBMS_LOB.SUBSTR(a.\"ATOM_ID\", 4000, 1)`; `WHERE DBMS_LOB.SUBSTR(t.\"LABEL\", 4000, 1) = '-'`.";
                forbiddenFuncs = "RULE: [MUST NOT] Use `LIMIT`, `GETDATE()`, or MySQL-style backticks around identifiers. No semicolons `;` at end.";
                timeBoundaries = "RULE: [SHOULD] For 'Today', use `TRUNC(SYSDATE)`.";
                break;

            case "snowflake":
                quoting =
                    "RULE: [MUST] Table names in the schema are already pre-quoted correctly. Copy them verbatim.\n" +
                    "  - GOOD: MY_SCHEMA.MY_TABLE  or  \"My_Schema\".\"My_Table\"  (exactly as shown in schema)\n" +
                    "  - BAD:  re-quoting or stripping quotes from the value in the schema\n" +
                    "  - Column names: do NOT quote with double-quotes unless the schema explicitly shows them quoted.\n" +
                    "  - Reason: quoting `\"Region\"` forces exact case. If the warehouse stores REGION, it fails.\n" +
                    "  - RULE: [MUST] Prefix every column with its table alias: `t.column_name`, never bare `column_name`.";

                paging = "RULE: [MUST] Use `LIMIT ... OFFSET ...`. **CRITICAL**: This clause is ONLY allowed on the final, outermost SELECT statement.";

                dateFuncs = "RULE: [MUST] Use `CURRENT_DATE()`, `DATE_TRUNC('UNIT', date)`, `DATEADD()`, `DATEDIFF(unit, start, end)`.";
                safeDivision = "RULE: [SHOULD] Use `DIV0(num, den)` or `NULLIF` logic.";
                booleanLogic = "RULE: [SHOULD] Boolean types are supported. `WHERE IsActive` is valid.";

                aliasRule = "RULE: [MUST] **Use Aliases in Order By**: Snowflake prefers sorting by the defined Alias. \n" +
                            "  - **REQUIREMENT**: Ensure the Alias is defined in the `SELECT` clause UNQUOTED. \n" +
                            "  - **BAD**: `SELECT SUM(x) ... ORDER BY SUM(x)` (Can cause compilation error)\n" +
                            "  - **GOOD**: `SELECT SUM(x) AS Total ... ORDER BY Total DESC`";

                concat = "RULE: [MUST] Use `||`.";
                jsonHandling = "RULE: [MUST] Use `Col:path.key` syntax.";
                stringAgg = "RULE: [MUST] Use `LISTAGG(col, ', ')`.";
                matching = "RULE: [SHOULD] Use `ILIKE` for case-insensitive matching.";

                forbiddenFuncs = "RULE: [MUST NOT] Use `OFFSET ... FETCH`.\n" +
                                 "- **RULE**: [MUST NOT] Use `-` operator for Date Math. You MUST use `DATEDIFF`.\n" +
                                 "- **RULE**: [MUST] Explicitly cast string literals in filters: `'2023-01-01'::DATE`.";
                timeBoundaries = "RULE: [SHOULD] For 'Today', use `CURRENT_DATE()`.";
                break;

            case "databricks":
                quoting =
                    "RULE: [MUST] Table and column references must use backtick-per-segment format: `catalog`.`schema`.`table`.\n" +
                    "  - Table names in the schema are already pre-quoted correctly. Copy them verbatim — do NOT re-quote or unwrap them.\n" +
                    "  - GOOD: `industry`.`airlines`.`booking`\n" +
                    "  - BAD:  `industry.airlines.booking`  (entire path in one backtick pair — INVALID)\n" +
                    "  - BAD:  industry.airlines.booking     (unquoted — breaks on reserved words)\n" +
                    "  - Column aliases MUST NOT contain dots.\n" +
                    "  - BAD:  `ol.product_id AS ol.product_id`\n" +
                    "  - GOOD: `ol.product_id AS order_product_id`";
                paging = "RULE: [MUST] Use `LIMIT`.\n" +
                         "- **RULE**: [MUST] `ORDER BY` and `LIMIT` are ONLY allowed in the outermost SELECT.\n" +
                         "- **RULE**: [MUST NOT] Use `ORDER BY` or `LIMIT` inside CTEs or subqueries.";
                dateFuncs = "RULE: [MUST] Use `current_date()`, `date_trunc()`.\n" +
                            "- **[CRITICAL] DATEDIFF WARNING**: `datediff(end, start)` returns **DAYS ONLY**.\n" +
                            "- To get **SECONDS**: `(unix_timestamp(end_col) - unix_timestamp(start_col))`.\n" +
                            "- To get **MINUTES**: `(unix_timestamp(end_col) - unix_timestamp(start_col)) / 60`.\n" +
                            "- **[CRITICAL] DATE MATH**:\n" +
                            "  - Days: Use `date_add(col, num_days)` (e.g. `date_add(current_date(), -365)`).\n" +
                            "  - Months / Years: Use `add_months(col, num_months)` (e.g. `add_months(col, 12)`).\n" +
                            "  - INTERVAL may ONLY be used in direct expressions:\n" +
                            "    - GOOD: `col + INTERVAL 1 YEAR`\n" +
                            "    - BAD: `date_add(col, INTERVAL 1 YEAR)`\n" +
                            "- **RULE**: [MUST NOT] Use `timestampadd()`.";
                safeDivision = "RULE: [MUST] Use `NULLIF(denominator, 0)`.";
                booleanLogic = "RULE: [SHOULD] Boolean types are supported.";
                aliasRule = "RULE: [MUST] Can reuse aliases in `GROUP BY`.";
                concat = "RULE: [MUST] Use `||`.";
                jsonHandling = "RULE: [MUST] Use dot notation `` `JsonCol`.`path` ``.";
                stringAgg = "RULE: [MUST] Use `array_join(collect_list(col), ', ')`.";
                matching = "RULE: [SHOULD] Use `ILIKE` for case-insensitive matching.";
                forbiddenFuncs = "RULE: [MUST NOT] Use `GETDATE()`, `TOP`, or `timestampadd()`.\n" +
                                 "- **[CRITICAL]**: Do NOT use `EXTRACT(EPOCH ...)` for durations.\n" +
                                 "- **RULE**: [MUST NOT] Use dots (`.`) in column aliases.\n" +
                                 "- **RULE**: [MUST NOT] Filter on window function results using subqueries.\n" +
                                 "  - **MUST** use `QUALIFY` for filtering window functions.";
                timeBoundaries = "RULE: [SHOULD] For 'Today', use `current_date()`.";
                break;

            case "bigquery":
                quoting =
                    "RULE: [MUST] Quote multi-part table names with backticks around EACH segment: `project`.`dataset`.`table`.\n" +
                    "  - GOOD: `my-project`.`my_dataset`.`my_table`\n" +
                    "  - BAD: `my-project.my_dataset.my_table` (entire path in one backtick pair — INVALID)\n" +
                    "  - Column names: do NOT backtick ordinary names. Backtick ONLY columns that contain spaces, hyphens, or are reserved words.\n" +
                    "  - RULE: [MUST] Prefix every column with its table alias: `t.column_name`, never bare `column_name`.";

                paging = "RULE: [MUST] Use `LIMIT n` only on the final, outermost SELECT. Do NOT use `LIMIT` or `ORDER BY` inside CTEs or subqueries.";

                dateFuncs = "RULE: [MUST] Use `CURRENT_DATE()`, `CURRENT_TIMESTAMP()`, `DATE_TRUNC(date, MONTH)`, `DATE_ADD(date, INTERVAL n DAY)`, `DATE_SUB(date, INTERVAL n DAY)`, `DATE_DIFF(date1, date2, DAY)`.";

                safeDivision = "RULE: [MUST] Use `SAFE_DIVIDE(numerator, denominator)` for division. If denominator is zero the result is NULL.";

                booleanLogic = "RULE: [SHOULD] Boolean types are supported. `WHERE IsActive` is valid.";

                aliasRule = "RULE: [MUST] Can reuse aliases in `GROUP BY`.";

                concat = "RULE: [MUST] Use `||` or `CONCAT(a, b, ...)`.";

                jsonHandling = "RULE: [MUST] Use `JSON_EXTRACT_SCALAR(json_col, '$.path')` for scalars and `JSON_EXTRACT(json_col, '$.path')` for JSON values.";

                stringAgg = "RULE: [MUST] Use `STRING_AGG(col, ', ')` for string aggregation and `ARRAY_AGG(col)` for arrays.";

                matching = "RULE: [SHOULD] BigQuery is case-sensitive by default. Use `UPPER(col) = UPPER(val)` or `REGEXP_CONTAINS` for case-insensitive matching.";

                forbiddenFuncs = "RULE: [MUST NOT] Use `TOP`, `GETDATE()`, square brackets `[]`, `OFFSET ... FETCH`, or `LIMIT` inside CTEs/subqueries.\n" +
                                 "- **RULE**: [MUST NOT] Use dots (`.`) in column aliases.\n" +
                                 "- **RULE**: [MUST NOT] Filter on window function results using subqueries; use `QUALIFY`.";

                timeBoundaries = "RULE: [SHOULD] For 'Today', use `CURRENT_DATE()`.";
                break;

            case "postgres":
                quoting = "RULE: [MUST] Quote identifiers with double quotes `\"\"`. Unquoted = Lowercase.";
                paging = "RULE: [MUST] Use `LIMIT ... OFFSET ...`.";
                dateFuncs = "RULE: [MUST] Use `NOW()`, `DATE_TRUNC()`. Extract epoch is valid: `EXTRACT(EPOCH FROM (end - start))`.";
                safeDivision = "RULE: [MUST] Use `NULLIF(denominator, 0)`.";
                booleanLogic = "RULE: [SHOULD] Boolean types supported. `WHERE \"IsActive\"` is valid.";
                aliasRule = "RULE: [SHOULD] Can reuse aliases in `GROUP BY`.";
                concat = "RULE: [MUST] Use `||`.";
                jsonHandling = "RULE: [MUST] Use `->` and `->>` operators.";
                stringAgg = "RULE: [MUST] Use `STRING_AGG(col, ', ')`.";
                matching = "RULE: [SHOULD] Use `ILIKE` for case-insensitive matching.";
                forbiddenFuncs = "RULE: [MUST] Explicitly cast string literals for dates: `'2023-01-01'::date`.\n- **RULE**: [MUST NOT] Use `GETDATE()`, `TOP`.";
                timeBoundaries = "RULE: [SHOULD] For 'Today', use `CURRENT_DATE` or `DATE_TRUNC('day', NOW())`.";
                break;

            case "clickhouse":
                quoting = "RULE: [MUST] Quote identifiers that have spaces or are reserved words with backticks `` ` `` or double quotes. Table names are `database`.`table`.";
                paging = "RULE: [MUST] Use `LIMIT n OFFSET m`.";
                dateFuncs = "RULE: [MUST] Use `now()`, `today()`, `toDate(x)`, `toStartOfMonth(x)`, `dateDiff('day', a, b)`, `subtractDays(x, n)`.";
                safeDivision = "RULE: [MUST] Use `if(denominator = 0, NULL, numerator / denominator)`; `/` always returns a decimal number.";
                booleanLogic = "RULE: [MUST] Booleans are `Bool` (true/false) or UInt8 0/1.";
                aliasRule = "RULE: [SHOULD] Can reuse aliases anywhere in the same query.";
                concat = "RULE: [MUST] Use `concat(a, b)`.";
                jsonHandling = "RULE: [MUST] Use `JSONExtractString(col, 'key')` and `JSONExtractFloat`.";
                stringAgg = "RULE: [MUST] Use `arrayStringConcat(groupArray(col), ', ')`.";
                matching = "RULE: [MUST] String comparison is case-sensitive: use `ilike` or `lower()` for case-insensitive matching.";
                forbiddenFuncs = "RULE: [MUST NOT] Use `GETDATE()`, `DATE_TRUNC`, `COUNT(DISTINCT x)` on very large data (use `uniq(x)` only if an estimate is fine, else `uniqExact(x)`), a trailing semicolon, or a `SETTINGS` clause. Only `SELECT` queries run.\n- **RULE**: [SHOULD] For array columns use `arrayJoin(col)` to expand, `has(col, v)` to test, `length(col)` for size.";
                timeBoundaries = "RULE: [SHOULD] For 'Today', use `today()`; for the last 30 days use `date >= today() - 30`.";
                break;

            case "mysql":
            default:
                quoting = "RULE: [MUST] Quote identifiers with backticks `` ` ``.";
                paging = "RULE: [MUST] Use `LIMIT ... OFFSET ...`.";
                dateFuncs = "RULE: [MUST] Use `NOW()`, `CURDATE()`, `DATE_SUB()`, `DATEDIFF(expr1, expr2)`.";
                safeDivision = "RULE: [MUST] Use `NULLIF(denominator, 0)`.";
                booleanLogic = "RULE: [MUST] Booleans are TINYINT(1). Use `WHERE `IsActive` = 1`.";
                aliasRule = "RULE: [SHOULD] Can reuse aliases in `GROUP BY`.";
                concat = "RULE: [MUST] Use `CONCAT(a, b)`.";
                jsonHandling = "RULE: [MUST] Use `JSON_EXTRACT` or `->>`.";
                stringAgg = "RULE: [MUST] Use `GROUP_CONCAT(col SEPARATOR ', ')`.";
                matching = "RULE: [SHOULD] MySQL is usually case-insensitive by default.";
                forbiddenFuncs = "RULE: [MUST NOT] Use `GETDATE()`, `DATE_TRUNC`.";
                timeBoundaries = "RULE: [SHOULD] For 'Today', use `CURDATE()`.";
                break;
        }

        return $@"
            --- CONTEXT: UNIVERSAL SQL RULES (Apply to ALL queries) ---
            **Correctness & Safety [MUST ADHERE]**
            - **RULE**: [MUST] **Strict Schema Adherence**: Every table, column, and relationship MUST exist in the provided schema.
            - **RULE**: [MUST] **No Hallucinations**: Do NOT invent column names. (e.g., If the schema has `R_NAME`, do NOT use `N_NAME`).
            - **RULE**: [MUST] **Qualify All Columns**: In any query involving JOINs, every column in SELECT, WHERE, and GROUP BY MUST have a table alias (e.g., `t1.ColumnName`).
            - **RULE**: [MUST] **CTE Scope**: A column referenced in a later CTE (or final SELECT) MUST be explicitly selected in the immediate predecessor CTE.
            - **RULE**: [MUST] **Prevent Integer Division**: Multiply by 1.0 (e.g., `(Count * 1.0) / Total`).
            - {quoting}
            - {booleanLogic}
            - {paging}
            - {safeDivision}
            - {concat}
            - {stringAgg}
            - {forbiddenFuncs}

            **Logic & Performance**
            - **RULE**: [SHOULD] **SARGable Predicates**: Avoid `WHERE YEAR(Date) = 2024`. Use `WHERE Date >= '2024-01-01' AND Date < '2025-01-01'`.
            - {timeBoundaries}
            - {aliasRule}
            - **RULE**: [SHOULD] **`CASE WHEN` Safety**: Always include `ELSE` to avoid NULLs.
            - {matching}
            - {dateFuncs}
            - {jsonHandling}
            ";
    }

    /// <summary>KPI-only supplement (single-table aggregates; no analytics CTE contract).</summary>
    public static string GetKpiGenerationSupplement() => @"
### KPI QUERY SCOPE (MUST FOLLOW)
- **RULE**: [MUST] Generate **single-table** aggregate queries only: one `FROM` referencing the provided fully qualified table name exactly. Do **not** add JOINs or subqueries that reference other tables.
- **RULE**: [MUST] Use the **exact** fully qualified table string given in this prompt for `FROM` — do not substitute catalog/database segments, do not wrap the whole path in one pair of quotes/backticks incorrectly, and do not invent a different schema or table name.
- **RULE**: [MUST] Because these are single-table KPIs (no JOINs), use bare column names exactly as listed in SCHEMA CONTEXT (`Name`). Table aliases are optional unless your dialect rules require them for disambiguation.
- **RULE**: [MUST] Prefer one aggregate metric per KPI (e.g. `AVG`, `SUM`, `COUNT`, `MIN`, `MAX`) with optional `WHERE` / `HAVING` filters using **only** columns from SCHEMA CONTEXT.
";

    /// <summary>Strict column naming rules for KPI JSON output.</summary>
    public static string GetKpiColumnIdentifierRules() => @"
### COLUMN AND IDENTIFIER RULES (MUST FOLLOW)
- **RULE**: [MUST] **Column whitelist**: Every identifier used as a column in `sql` and `expression` MUST be one of the `Name` values listed in SCHEMA CONTEXT. Do not use `Meaning`, labels, synonyms, or invented names.
- **RULE**: [MUST] **Exact physical names**: Copy each column `Name` **character-for-character** from SCHEMA CONTEXT (including case). Do not rename columns to Title Case or snake_case unless that exact form appears in `Name`.
- **RULE**: [MUST] **`usedColumns`**: List every column from SCHEMA CONTEXT that appears in the SQL (inside aggregates, `WHERE`, `GROUP BY`, `HAVING`). Do not list columns that are not referenced. Do not omit referenced columns.
- **RULE**: [MUST] If sample rows are present, use them only to infer **which** columns have data — still use SCHEMA CONTEXT **`Name`** strings in SQL, not display text from samples.
";
}

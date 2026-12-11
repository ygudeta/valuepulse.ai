using ValuePulse.Backend.DialectRules;

namespace Valuepulse.Backend.Agents.Tools
{
    /// <summary>
    /// Provides expert, dialect-specific SQL generation rules, formatted for optimal LLM comprehension.
    /// </summary>
    public static class SqlDialectRules
    {
        /// <summary>
        /// Rules for simple, transactional, or direct user queries.
        /// </summary>
        public static string GetTransactionalRulesForDialect(string dialect)
        {
            return GetBaseRules(dialect) + @"
                    --- CONTEXT: TRANSACTIONAL & SIMPLE QUERIES ---
                    - **RULE**: [MUST] **No `SELECT *`**: Explicitly list every column.
                    - **RULE**: [SHOULD] **Simplicity**: Prefer direct `SELECT ... JOIN ... WHERE` over CTEs for simple lookups.
                    - **RULE**: [MUST] **Limit Results**: Unless asking for an aggregation, always apply a LIMIT/TOP/FETCH clause to prevent returning millions of rows.
                    ";
        }

        /// <summary>
        /// Rules for complex analytical and dashboard queries when YAML uses a top-level
        /// <c>allowed_joins</c> block (e.g. scoped schema from <see cref="Valuepulse.Backend.Agents.Agents.Dashboard.SchemaScopingAgent"/>).
        /// </summary>
        public static string GetAnalyticsRulesForDialect(string dialect)
        {
            return BuildAnalyticsRules(dialect, JoinAuthorityAllowedJoins);
        }

        /// <summary>
        /// Rules for analytical SQL against the full semantic model YAML (per-table <c>joins</c>
        /// under <c>semantic_models</c>), e.g. product / SqlGenerationTool default path.
        /// </summary>
        public static string GetProductRunAnalyticsRulesForDialect(string dialect)
        {
            return BuildAnalyticsRules(dialect, JoinAuthoritySemanticModelJoins);
        }

        private static readonly string JoinAuthorityAllowedJoins = @"
*** JOIN AUTHORITY ***
- The YAML `allowed_joins` section is the single source of truth for join type and condition.
- `type: INNER` in the YAML → use INNER JOIN. `type: LEFT` → use LEFT JOIN.
- Do NOT override join type based on general preference. Copy the join condition verbatim.
- If a join has a `warning:` field, read it and apply the IS NOT NULL guidance it gives.

**Correctness & Safety [MUST ADHERE]**
- **RULE**: [MUST] **Strict Join Paths (No Hallucinated Keys)**: Only join tables using
  the conditions in `allowed_joins`. Never infer or invent a join key.";

        private static readonly string JoinAuthoritySemanticModelJoins = @"
*** JOIN AUTHORITY ***
- Under each `semantic_models` entry, the `joins` list is the single source of truth
  for which tables may be joined and on what condition.
- When `type:` is present on a join (`INNER` / `LEFT`), use that join type. Do NOT
  override it from general preference. Copy the `condition` verbatim.
- When `type:` is absent, prefer INNER JOIN for `many_to_one` dimension lookups unless
  the question requires keeping rows that would drop with INNER (then use LEFT JOIN).
- If a join has a `warning:` field, read it and apply the IS NOT NULL guidance it gives.

**Correctness & Safety [MUST ADHERE]**
- **RULE**: [MUST] **Strict Join Paths (No Hallucinated Keys)**: Only join tables using
  conditions listed under `joins` in the YAML. Never infer or invent a join key.";

        /// <summary>
        /// Rules for the ontology instance graph: select RAW root rows (identifier and
        /// foreign-key columns preserved) rather than aggregated chart output. Ranking or
        /// filtering by a related table's measure is done by aggregating the related table
        /// in a subquery and joining back to the root — the root row is never collapsed.
        /// Join authority comes from per-table <c>joins</c> under <c>semantic_models</c>.
        /// </summary>
        public static string GetInstanceSelectionRulesForDialect(string dialect)
        {
            return GetBaseRules(dialect) + "\n" + GetUniversalScaleRules() + $@"
--- CONTEXT: ONTOLOGY INSTANCE SELECTION (RAW ROWS, NOT AGGREGATED) ---

*** GOAL ***
Return RAW rows of the ROOT table — one row per root entity — preserving ALL of the root
table's columns, INCLUDING identifier (primary key) and foreign-key columns. Those columns
identify each graph node and link it to related nodes; dropping them breaks the graph.

*** OUTPUT SHAPE (MANDATORY) ***
- The final SELECT MUST be `SELECT <root_alias>.*` for the ROOT table. Do NOT enumerate a
  subset, do NOT drop identifier or foreign-key columns, do NOT rename root columns.
- Do NOT GROUP BY the root table and do NOT aggregate the root row. Exactly one row per
  root entity. This is the OPPOSITE of a chart query — identifier/FK columns MUST be kept.

*** RANKING / FILTERING BY A RELATED TABLE (e.g. ""top 10 routes by bookings"") ***
- When the request ranks or filters the root by a measure that lives in a RELATED table,
  aggregate the RELATED table in a subquery (or CTE) grouped by the foreign key that joins
  it to the root, then JOIN that aggregate back to the root on the declared join condition,
  and ORDER BY the aggregated metric in the outer query.
- Use the measure `expr` from the related model's `measures` verbatim when one applies;
  otherwise COUNT(*) for ""most/top by number of …"".
- Never collapse the root with `GROUP BY r.*` to achieve a ranking — always aggregate the
  related side in a subquery and join back so the root row stays intact.

*** FILTERS & LIMITS ***
- Apply direct attribute filters (e.g. ""routes from ATL"") in the outer WHERE on the root.
- Apply LIMIT/TOP/FETCH (per this dialect) only when the user asks for ""top/first/N"" or to
  bound the output, and only in the OUTERMOST query.
{JoinAuthoritySemanticModelJoins}
- **RULE**: [MUST] **Strict Schema Adherence**: Every table, column, and join MUST exist in
  the provided schema. Do not invent columns.
- **RULE**: [MUST] **Verbatim Join Conditions**: Copy each `condition` from `joins` exactly.
- **RULE**: [MUST NOT] Use CROSS JOIN.
- **RULE**: [CRITICAL] **No Sample Hallucination**: Never use metadata `samples` values in
  WHERE unless the user explicitly typed that exact value.
- **RULE**: [MUST] **Outer-query placement**: `LIMIT`/`ORDER BY` belong only in the outermost
  query (mandatory for BigQuery); never inside the aggregation subquery.
";
        }

        private static string BuildAnalyticsRules(string dialect, string joinAuthorityBlock)
        {
            return GetBaseRules(dialect) + "\n" + GetUniversalScaleRules() + $@"
--- CONTEXT: ANALYTICAL & DASHBOARD QUERIES ---

*** MANDATORY CTE STRUCTURE (All analytical queries MUST follow this exactly) ***
Use exactly three CTEs in this order. Do not merge steps or skip any.

1. **`cte_cleaning`**
   - SELECT only the raw columns this query actually needs. Do not SELECT *.
   - Apply all WHERE filters here and nowhere else.
   - CRITICAL: Do NOT filter using `samples` values from the metadata 
     (e.g. specific IDs like 'STOR-000044') unless the user explicitly 
     typed that exact value in their question.
   - Apply NULL handling (COALESCE, IS NOT NULL) at this step.
   - Do NOT aggregate here.

2. **`cte_aggregation`**
   - Perform all GROUP BY and metric computation here.
   - ANSWER GRAIN RULE: match the grain the question asks for. A plain lookup or list ('list the event names
     attended by X', 'what is the email of …', 'which diagnosis …', 'name the …') returns the matching values per
     record: pass rows through here WITHOUT GROUP BY or counts (use DISTINCT only when the question says distinct /
     unique / types of). Aggregate only when the question asks for a number, total, average, share, ranking or
     'most / least common'.
   - Put the columns the question asks for FIRST, in the order asked; add at most two supporting columns (a label or
     the measure the answer was ranked by).
   - Use measure `expr` values verbatim from the schema — do not rewrite them.
   - ID vs LABEL RULE: Never SELECT a raw ID column (role: Identifier) in the 
     final output. JOIN to the dimension table and select a descriptive label 
     (e.g. Store Name, Region, Category) so the chart is human-readable.
   - Do NOT apply window functions here. Aggregate only.

3. **`final_select`**
   - Apply ORDER BY, LIMIT, and any window functions (LAG, RANK, ROW_NUMBER) here.
   - RANKING RULE: For 'Top N' or 'Highest/Lowest N', compute the metric for 
     ALL entities first, then ORDER BY [metric] DESC and LIMIT N.
     Do NOT pre-filter to a single record before ranking.
   - FORMAT: Apply any label formatting or CASE expressions at this step.
{joinAuthorityBlock}
- **RULE**: [MUST] **Expression Qualification**: When a measure `expr` references columns 
  (e.g. `SUM(t.qty * t.price)`), verify which physical table each column belongs to 
  before applying a table alias. Do NOT blindly assign the base table alias to all columns.
- **RULE**: [MUST] **Strict Schema Adherence**: Every table, column, and join MUST exist 
  in the provided schema. Do not invent columns.
- **RULE**: [MUST] **Qualify Columns**: Every column in SELECT, WHERE, GROUP BY must carry 
  its table alias (e.g. `t1.column_name`).
- **RULE**: [MUST] **Separation of Concerns**: Never mix GROUP BY aggregations and Window 
  Functions in the same CTE. Aggregate in cte_aggregation, window in final_select.
- **RULE**: [MUST] **Window Partitioning**: ROW_NUMBER() and LAG() must always have an 
  explicit PARTITION BY to prevent cross-entity calculation.
- **RULE**: [SHOULD] **Pre-Aggregation**: Aggregate the fact table in cte_cleaning before 
  joining to large dimension tables.
- **RULE**: [MUST NOT] Use CROSS JOIN unless explicitly requested.
- **RULE**: [CRITICAL] **No Sample Hallucination**: Never use metadata sample values in 
  WHERE unless the user explicitly requested that specific value.
- **RULE**: [MUST] **Visual Dimension Rule**: Always prefer descriptive columns 
  (State, Category, Name) over raw IDs for visualization output.
- **RULE**: [MUST] **Top/Bottom N Logic**: Calculate the full metric set first, 
  ORDER BY DESC, LIMIT N. Never filter to a single record pre-ranking.
- **RULE**: [MUST] **BigQuery Outer-SELECT Constraint**: `LIMIT` and `ORDER BY` are only permitted in the outermost `final_select`. Do NOT use them inside CTEs or subqueries.
- **RULE**: [MUST] **BigQuery CTE Naming**: If a CTE name conflicts with a reserved word or contains a hyphen, backtick-quote it. Prefer simple lowercase CTE names.
";
        }

        private static string GetBaseRules(string dialect) =>
            SqlDialectPromptRules.GetBaseRules(DialectNormalizer.NormalizeForRules(dialect));

        public static string GetUniversalScaleRules()
        {
            return @"
--- PERFORMANCE & SCALE GUARDRAILS (APPLY ONLY WHEN METADATA IS PRESENT) ---
The following rules apply ONLY if the schema includes the named metadata field.
If a field is absent, skip that rule entirely — do not assume a default.

1. **SCALE AWARENESS** — applies only if a table has `scale_category: LARGE` in the schema:
   - Aggregate the LARGE table in a CTE first (GROUP BY foreign keys only).
   - Then JOIN the aggregated result to dimension tables.
   - Never join a LARGE table to other tables before aggregating it.

2. **JOIN INTEGRITY** — applies only if a join has an `integrity` field:
   - `integrity: loose` → MUST use LEFT JOIN.
   - `integrity: enforced` → MAY use INNER JOIN.
   - If `integrity` is absent, use LEFT JOIN as the safe default.

3. **FAN-OUT PROTECTION** — applies only if a join has `cardinality: many_to_many`:
   - MUST NOT join these tables directly in the final SELECT.
   - Aggregate one side to a 1:1 grain in a sub-CTE before joining.

4. **SARGABLE FILTERS** — applies only if a column has a `samples` list:
   - Match filter values to the exact casing shown in `samples`.
   - Do NOT wrap filter columns in UPPER(), TRIM(), or similar functions.

5. **CORRELATED SUBQUERIES — always forbidden:**
   - Never use `WHERE col = (SELECT ... FROM T WHERE outer.id = inner.id)`.
   - Use a standard JOIN or EXISTS instead.
";
        }
    }
}
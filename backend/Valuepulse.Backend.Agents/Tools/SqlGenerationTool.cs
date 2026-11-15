using System.Text.Json;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace Valuepulse.Backend.Agents.Tools
{
    public class SqlGenerationTool : ITool
    {
        public string Name => "sql_generation_tool";
        public string Description => "Generates a syntactically correct, read-only SQL query using a Semantic Model and Dialect Rules.";
        public string GetParametersSchema() => "{ \"user_request\": \"The user's question about their data.\" }";

        private readonly OpenAIService _openAIService;

        public SqlGenerationTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userRequest = parameters["user_request"].ToString();
            var dialect = DialectNormalizer.NormalizeForRules(
                SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName?.ToLowerInvariant() ?? "postgres")
                ?? "postgres");

            // 1–2. YAML CONTEXT — prefer SchemaScopingAgent output when present (same contract as DashboardSqlGenerationTool)
            string metadataContext;
            if (!string.IsNullOrWhiteSpace(context.ScopedYaml))
            {
                metadataContext = context.ScopedYaml;
            }
            else
            {
                var viewsWithProfiles = new List<SemanticViewWithProfilesDto>();
                if (context.SemanticViews != null && context.SemanticViews.Any())
                {
                    foreach (var view in context.SemanticViews)
                    {
                        var physicalTable = context.ScopedMetadata?.FirstOrDefault(m => global::SemanticModelMapper.IsTable(m, view.TableId));

                        // every physical column of the table, not only the ones that became semantic dimensions or
                        // measures: the prompt's `physical_columns` allow-list is built from these, and without them a
                        // name, date or id column (drivers.forename, member.first_name) is invisible to the SQL
                        if ((view.Columns == null || view.Columns.Count == 0) && physicalTable?.ColumnsWithProfiles?.Count > 0)
                            view.Columns = physicalTable.ColumnsWithProfiles.Select(c => c.Column).Where(c => c != null).ToList();

                        viewsWithProfiles.Add(new SemanticViewWithProfilesDto
                        {
                            View = view,
                            Profiles = physicalTable?.ColumnsWithProfiles.Select(c => c.Profile).Where(p => p != null).ToList()
                                       ?? new List<ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex>()
                        });
                    }
                }

                // PulseIQ SQL: lean layout and only the measures this request needs (ContextLift re-tests 2-4)
                metadataContext = SemanticModelMapper.ToSemanticModelYaml(viewsWithProfiles, context.Datasets, dialect, context.ScopedMetadata,
                    context.PrimaryConceptTableIds, SemanticModelMapper.ContextLayout.Lean, userRequest);
            }

            // 3. GET RULES — product path uses per-table `joins` in full semantic YAML; scoped path uses `allowed_joins`
            var useScopedAllowedJoins = !string.IsNullOrWhiteSpace(context.ScopedYaml);
            //var dialectRules = useScopedAllowedJoins
            //    ? SqlDialectRules.GetAnalyticsRulesForDialect(dialect)
            //    : SqlDialectRules.GetProductRunAnalyticsRulesForDialect(dialect);
            // Always use join rules that rely on semantic_models[].joins
            var dialectRules = SqlDialectRules.GetProductRunAnalyticsRulesForDialect(dialect);

            var hasRecommendedJoinPath = metadataContext.Contains("recommended_join_path:", StringComparison.OrdinalIgnoreCase);

            // 4. BUILD PROMPT
            var prompt = BuildPrompt(dialect, userRequest, metadataContext, context.FormattedHistoryForPrompt, dialectRules, useScopedAllowedJoins, hasRecommendedJoinPath);

            // 5. CALL LLM & PARSE
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = context.TenantId,
                UserId = context.UserId,
                SessionId = context.SessionId,
                ThreadId = context.ThreadId,
                ComponentId = "sql-generation-tool",
                ComponentName = "Sql Generation Tool",
                TierKey = "tier1"
            });
            var parsed = ParseSqlGenerationOutput(rawResponse);
            // a repair round may omit the basis: keep the one from the first round then
            if (parsed.AnswerBasis != null && !string.IsNullOrWhiteSpace(parsed.AnswerBasis.Metric))
                context.AnswerBasis = parsed.AnswerBasis;

            return parsed.Sql;
        }

        private string BuildPrompt(
            string dialect,
            string userRequest,
            string metadataContext,
            string formattedHistory,
            string dialectRules,
            bool scopedYamlUsesAllowedJoins,
            bool hasRecommendedJoinPath)
        {
            var executionJoinHint = scopedYamlUsesAllowedJoins
                ? @"The top-level `allowed_joins` section lists authorized join paths. When `type:` is present on an entry, use it (INNER / LEFT). Copy each `condition` verbatim — do not paraphrase join predicates.
If `allowed_joins` is empty or absent, this is a single-table query — do not add joins."
                : @"When a `joins` entry under `semantic_models` includes `type:` (INNER / LEFT), that value is authoritative.
If `type` is omitted, choose INNER vs LEFT from `cardinality` and the query (see dialect rules).";

            var tableJoinRules = scopedYamlUsesAllowedJoins
                ? @"- The `allowed_joins` section lists every join you are permitted to use.
  Copy join conditions verbatim — do not paraphrase or reconstruct them.
- If `allowed_joins` is empty, this is a single-table query. Do not add joins."
                : @"- Under each `semantic_models` item, the `joins` list (if present) is the only
  permitted join path from that table. Copy each `condition` verbatim — do not
  paraphrase or reconstruct join predicates.
- If every relevant semantic model has no `joins` (or empty `joins`), do not add
  JOINs; answer from a single table (or from tables already connected only via listed conditions).";

            var recommendedJoinPathRule = hasRecommendedJoinPath
                ? @"
*** 2b. RECOMMENDED JOIN PATH (MANDATORY) ***
- A `recommended_join_path` section appears ABOVE `semantic_models`.
- It lists the verified, SQL-tested join predicates that connect the tables needed to answer this query.
- You MUST use exactly those predicates, verbatim. Do NOT invent, paraphrase, or substitute alternative join conditions.
- Do NOT add JOINs between tables that are not linked by either `recommended_join_path` or a `joins` entry.
- If the user's request cannot be answered with the provided join path, return an explanation instead of guessing a join."
                : @"
*** 2b. JOIN UNCERTAINTY ***
- No `recommended_join_path` was provided for this multi-table request.
- Only use joins explicitly declared under `semantic_models[].joins`. Do NOT invent predicates between tables that have no listed join.
- If you cannot connect the needed tables with declared joins, return a brief explanation noting which tables cannot be joined instead of guessing.";

            return $@"You are a Principal Data Engineer. You generate read-only SQL for the '{dialect}' dialect.

*** GOAL ***
Generate a robust, aggregated SQL query for BI visualization using the provided Semantic Model.

*** 1. SEMANTIC PRIORITY (CRITICAL) ***
- **Measures**: Use the `expr` field from `measures`. If `measures` has {{ id: 'TotalSales', expr: 'SUM(t1.qty * t1.price)' }}, select that exact expression.
- **Dimensions**: Use the `logic` or `column` defined in `dimensions`.
*** 2. EXECUTION STRATEGY ***
The mandatory CTE structure, step responsibilities, and sample-filter rules are 
defined in *** 5. DIALECT RULES *** below. Follow those exactly.
{executionJoinHint}
{recommendedJoinPathRule}
  
*** 3. METADATA CONTEXT (YAML) ***
{metadataContext}

*** 4. TABLE & ALIAS RULES (CRITICAL) ***
- Use table names EXACTLY as they appear in the `table_name` field above.
  They are already correctly quoted for the '{dialect}' dialect.
  Do NOT re-quote, strip quotes from, or alter them in any way.
- When a dimension includes `column_in_sql`, use that exact token after the table alias (e.g. alias.column_in_sql). Otherwise use `column` with the alias.
{tableJoinRules}

*** 5. DIALECT RULES (Strict Adherence) ***
{dialectRules} 
 

*** 6. SEMANTIC ROLE MAPPING (Guidance) ***
- `role: Identifier`: Only use for JOINing. Never return in the final SELECT for a chart.
- `role: SliceKey` or `RichDimension`: Use for GROUP BY and X-Axis/Categories.
- `role: TimeIndex`: Use for time-series charts.

*** 6b. MAPS ***
- If the user asks for a map, geo view or locations, the final SELECT MUST include the latitude and longitude
  columns of the entity being mapped (aliased `latitude` and `longitude`) whenever such columns exist in the metadata,
  joining the reference table that holds them if needed. Without them, include the most specific place name
  (city, state/province, country).
- ROUTES, PATHS AND FLOWS (where we fly, routes, connections, origin to destination, movements between places): return
  ONE ROW PER ORIGIN-DESTINATION PAIR with the coordinates of BOTH ends, aliased exactly `origin_latitude`,
  `origin_longitude`, `destination_latitude`, `destination_longitude`, plus `origin` and `destination` codes or names,
  and one measure for the pair that VARIES between pairs and fits the question: flights operated, weekly frequency,
  seats, passengers or revenue (never a count that is 1 for every pair, such as the number of routes per route). Join the
  location reference table twice (once per end) to get the coordinates. Leave out pairs where either end has no
  coordinates.

*** 6b2. PRECISION ***
- Rates, shares and ratios: keep at least 4 decimal places (ROUND(x, 4)) or leave them unrounded; never ROUND(x, 2) a
  0..1 share (0.0476 and 0.0524 must stay distinguishable).

*** 6b3. RANKING RATES FAIRLY ***
- When ranking or comparing a rate or share across groups (routes, airports, customers), leave out groups too small
  for the rate to mean much: HAVING the denominator >= a sensible minimum (e.g. 100 flights / events; lower it when
  most groups are smaller). Name the minimum in `answer_basis.assumptions`.

*** 6c. CHOOSING BETWEEN SIMILAR MEASURES ***
- When the same measure (e.g. revenue, cost, count of passengers) exists on several tables, use the table whose grain
  is the business event the question is about (bookings, orders, transactions, flights) over reference or summary
  tables (routes, directories), and name your choice in `answer_basis.assumptions`.
- Name the metric specifically in `answer_basis.metric` (""Booking revenue"", not ""Revenue""), WITHOUT its grouping
  (""Flights operated"", not ""Flights operated per route""): the grouping goes in `answer_basis.entity`.

*** 7. USER REQUEST ***
{userRequest}

--- HISTORY ---
{formattedHistory}

--- OUTPUT FORMAT ---
Return JSON ONLY. Ensure the ""sql"" field is valid and executable.
{{
  ""sql"": ""WITH cte_cleaning AS (...)..."",
  ""explanation"": ""Explain how you applied semantic measures and ranking/filtering logic."",
  ""answer_basis"": {{
    ""metric"": ""Specific business name of the main measure, e.g. Booking revenue"",
    ""measure"": ""How it is computed, in business words with its source, e.g. Sum of revenue on each booking"",
    ""entity"": ""What one result row is, singular (e.g. airport); empty when the answer is a single number"",
    ""assumptions"": [""Short statements a business reader should know: how values are attributed (e.g. to the departure airport), filters, exclusions, which of several similar fields was used. Never mention the row limit, aliases, CTEs or joins on coordinates""],
    ""appears_when"": ""What one entity needs to appear in the result, in business words, plural (e.g. airports with departing flights that have bookings). Empty when there is no row entity."",
    ""coverage_sql"": ""One read-only query returning ONE number: how many of the row entity exist in total in its own reference table, e.g. SELECT COUNT(DISTINCT airport_code) AS total FROM <airport table>. Empty when there is no row entity.""
  }}
}}";
        }

        private SqlGenerationResult ParseSqlGenerationOutput(string llmOutput)
        {
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(llmOutput);
                return JsonSerializer.Deserialize<SqlGenerationResult>(jsonContent, options);
            }
            catch (Exception ex)
            {
                // the model sometimes writes an answer, then "Correction:" and a second one: use the last valid object
                foreach (var block in Enumerable.Reverse(LlmJsonHelper.JsonObjects(llmOutput)))
                {
                    try
                    {
                        var parsed = JsonSerializer.Deserialize<SqlGenerationResult>(block, options);
                        if (!string.IsNullOrWhiteSpace(parsed?.Sql)) return parsed!;
                    }
                    catch (JsonException) { }
                }
                throw new InvalidOperationException("The query could not be written (the model's answer was not valid JSON).", ex);
            }
        }

//        private string BuildPrompt(string dialect, string userRequest, string metadataContext, string formattedHistory, string dialectRules)
//        {
//            return $@"You are a Principal Data Engineer. You generate read-only SQL for the '{dialect}' dialect.

//*** GOAL ***
//Generate a robust, high-performance SQL query that answers the user's request using the Semantic Model.

//*** 1. SEMANTIC PRIORITY (CRITICAL) ***
//- **Measures**: You MUST use the `expr` field defined in `measures` if available.
//  - IF `measures` has {{ id: 'TotalSales', expr: 'SUM(t1.qty * t1.price)' }} 
//  - THEN select `SUM(t1.qty * t1.price)` exactly. Do NOT invent new formulas.
//- **Dimensions**: You MUST use the `logic` or `column` defined in `dimensions`.

//*** 2. EXECUTION STRATEGY ***
//Use this CTE structure to ensure logical correctness:
//1. **`cte_cleaning`**: 
//   - Select raw columns. 
//   - Apply `WHERE` filters immediately. 
//   - **Matching**: Follow the Dialect Rules strictly for Case-Sensitivity.
//2. **`cte_aggregation`** (If needed):
//   - Perform `GROUP BY` and Metrics.
//3. **`final_select`**:
//   - Join to dimensions, Format, Sort, and Limit.

//*** 3. METADATA CONTEXT (YAML) ***
//{metadataContext}

//*** 4. TABLE NAMES (CRITICAL) ***
//Use table names EXACTLY as they appear in the `table_name` field above. They are already properly quoted for {dialect}. Do NOT re-quote or alter them.

//*** 5. DIALECT RULES (Strict Adherence) ***
//{dialectRules}

//*** 6. USER REQUEST ***
//{userRequest}

//--- HISTORY ---
//{formattedHistory}

//--- OUTPUT FORMAT ---
//Return JSON ONLY.
//{{
//  ""sql"": ""WITH cte_cleaning AS (...)..."",
//  ""explanation"": ""Explain how you applied semantic measures and dialect rules.""
//}}";
//        }
   
    }
}
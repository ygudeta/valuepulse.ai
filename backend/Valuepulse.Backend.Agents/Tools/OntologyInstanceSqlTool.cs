using System.Text.Json;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.DialectRules;

namespace Valuepulse.Backend.Agents.Tools
{
    /// <summary>
    /// Generates read-only SQL that returns RAW root-entity instance rows (one row per
    /// entity, with identifier and foreign-key columns preserved) for the ontology
    /// instance graph.
    ///
    /// This exists because <see cref="SqlGenerationTool"/> is a BI/chart generator: it
    /// mandates a 3-CTE aggregated shape and deliberately drops identifier columns
    /// ("role: Identifier … Never return in the final output"). Feeding that output into
    /// the instance-graph builder breaks it, because node keys are derived from the root
    /// PK and edges are linked on the root's foreign-key column values — both of which the
    /// aggregated query omits, leaving disconnected nodes.
    ///
    /// This tool instead keeps the physical PK/FK columns intact (final SELECT is
    /// `root_alias.*`). Ranking/filtering by a related table's measure (e.g. "top 10
    /// routes by bookings") is expressed by aggregating the RELATED table in a subquery
    /// (grouped by its FK to the root) and joining it back to the root, then ORDER BY the
    /// aggregated metric — the root row itself is never collapsed by GROUP BY.
    /// </summary>
    public class OntologyInstanceSqlTool : ITool
    {
        public string Name => "ontology_instance_sql_tool";

        public string Description =>
            "Generates read-only SQL that returns raw root-entity instance rows (PK/FK preserved), optionally ranked or filtered via related tables, for the ontology instance graph.";

        public string GetParametersSchema() =>
            "{ \"user_request\": \"The user's question about the data.\", \"root_table\": \"The root entity's physical table name exactly as it appears (and is quoted) in the YAML.\" }";

        private readonly OpenAIService _openAIService;

        public OntologyInstanceSqlTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userRequest = parameters["user_request"].ToString();
            parameters.TryGetValue("root_table", out var rootTableObj);
            var rootTable = rootTableObj?.ToString() ?? "";

            var dialect = DialectNormalizer.NormalizeForRules(
                SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName?.ToLowerInvariant() ?? "postgres")
                ?? "postgres");

            // Same scoped semantic-model YAML the caller already builds (root + neighbors),
            // so the model knows every table and its declared joins.
            var metadataContext = context.ScopedYaml ?? "";
            var dialectRules = SqlDialectRules.GetInstanceSelectionRulesForDialect(dialect);

            var prompt = BuildPrompt(dialect, userRequest, rootTable, metadataContext, context.FormattedHistoryForPrompt, dialectRules);

            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = context.TenantId,
                UserId = context.UserId,
                SessionId = context.SessionId,
                ThreadId = context.ThreadId,
                ComponentId = "ontology-instance-sql-tool",
                ComponentName = "Ontology Instance SQL Tool",
                TierKey = "tier1"
            });

            var parsed = ParseSqlGenerationOutput(rawResponse);
            return parsed.Sql;
        }

        private string BuildPrompt(
            string dialect,
            string userRequest,
            string rootTable,
            string metadataContext,
            string formattedHistory,
            string dialectRules)
        {
            var rootHint = string.IsNullOrWhiteSpace(rootTable)
                ? "The ROOT table is the first `semantic_models` entry in the YAML."
                : $"The ROOT table is `{rootTable}` (match it exactly to a `table_name` in the YAML).";

            return $@"You are a Principal Data Engineer. You generate read-only SQL for the '{dialect}' dialect.

*** GOAL ***
Return RAW instance rows of the ROOT entity for a knowledge-graph view — NOT a chart.
{rootHint}

*** OUTPUT SHAPE (MANDATORY — this is the OPPOSITE of a chart query) ***
- The final SELECT MUST be `SELECT <root_alias>.*` for the ROOT table.
- You MUST preserve EVERY root column, INCLUDING identifier (primary key) and
  foreign-key columns. They are required to identify each node and to link nodes.
- Do NOT GROUP BY the root and do NOT aggregate the root row. Exactly ONE row per root
  entity. Do NOT rename, alias-away, or drop columns from the root.

*** RANKING / FILTERING BY A RELATED TABLE (e.g. ""top 10 routes by bookings"") ***
- ""bookings"" is a DIFFERENT table than ""routes"". To rank routes by their bookings you
  MUST join them using the relationship declared in the YAML `joins`.
- Aggregate the RELATED table in a subquery/CTE grouped by the foreign key that joins it
  to the root, then JOIN that aggregate back to the root and ORDER BY the metric:
    SELECT r.*
    FROM <root_table> r
    JOIN (
        SELECT <fk_to_root>, COUNT(*) AS metric   -- or SUM(...)/AVG(...) from the measure expr
        FROM <related_table>
        GROUP BY <fk_to_root>
    ) agg ON agg.<fk_to_root> = r.<root_key>     -- use the declared join condition
    ORDER BY agg.metric DESC
    -- apply the dialect's row limit for the requested N
- NEVER collapse the root with `GROUP BY r.*` to achieve a ranking. Always aggregate the
  related side and join back, so the root row stays intact.

*** PLAIN LISTING ***
- If the request is a simple listing with no related-table measure, just
  `SELECT <root_alias>.* FROM <root_table> <root_alias>` with any direct WHERE filter on
  the root, plus the requested row limit.

*** TABLE & JOIN RULES (CRITICAL) ***
- Use table names EXACTLY as they appear in the `table_name` field below. They are already
  correctly quoted for '{dialect}'. Do NOT re-quote or alter them.
- Under each `semantic_models` entry, the `joins` list is the ONLY permitted join path.
  Copy each `condition` verbatim — never invent or paraphrase a join key.
- If no `joins` connect the needed tables, answer from the root table alone (do not guess).

*** METADATA CONTEXT (YAML) ***
{metadataContext}

*** DIALECT RULES (Strict Adherence) ***
{dialectRules}

*** USER REQUEST ***
{userRequest}

--- HISTORY ---
{formattedHistory}

--- OUTPUT FORMAT ---
Return JSON ONLY. The ""sql"" field must be valid, executable, and end with the raw root
rows (root_alias.*).
{{
  ""sql"": ""SELECT r.* FROM ..."",
  ""explanation"": ""How you preserved root identifier/FK columns and applied any ranking via a related-table subquery.""
}}";
        }

        private SqlGenerationResult ParseSqlGenerationOutput(string llmOutput)
        {
            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(llmOutput);
                return JsonSerializer.Deserialize<SqlGenerationResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to parse the ontology instance SQL output. Content: {llmOutput}", ex);
            }
        }
    }
}

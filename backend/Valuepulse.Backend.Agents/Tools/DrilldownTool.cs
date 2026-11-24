using System.Text.Json;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Graph.DTO;

namespace Valuepulse.Backend.Agents.Tools
{
    public class DrilldownTool : ITool
    {
        public string Name => "drilldown_tool";
        public string Description => "Generates a syntactically correct SQL query to drill down into a specific data segment based on user request.";
        public string GetParametersSchema() => "{ \"user_request\": \"The user's specific drill-down request (e.g. 'Show East region').\", \"original_sql\": \"The SQL query currently being viewed.\" }";

        private readonly OpenAIService _openAIService;

        public DrilldownTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userRequest = parameters["user_request"].ToString();
            var originalSql = parameters["original_sql"].ToString();
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName?.ToLowerInvariant() ?? "postgres");

            string drilldownField = parameters.TryGetValue("drilldown_field", out var f) && f != null ? f.ToString() : null;
            string drilldownValue = parameters.TryGetValue("drilldown_value", out var v) && v != null ? v.ToString() : null;
            string chartTitle = parameters.TryGetValue("chart_title", out var t) && t != null ? t.ToString() : null;

            // 1. PREPARE SEMANTIC CONTEXT (Using the Rich YAML pattern)
            var viewsWithProfiles = new List<SemanticViewWithProfilesDto>();
            if (context.SemanticViews != null && context.SemanticViews.Any())
            {
                foreach (var view in context.SemanticViews)
                {
                    var physicalTable = context.ScopedMetadata?
                        .FirstOrDefault(m => m.TableVertex.Id == view.TableId || m.TableVertex.Name == view.TableId);

                    viewsWithProfiles.Add(new SemanticViewWithProfilesDto
                    {
                        View = view,
                        Profiles = physicalTable?.ColumnsWithProfiles.Select(c => c.Profile).Where(p => p != null).ToList()
                                   ?? new List<ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex>()
                    });
                }
            }
            var metadataContext = SemanticModelMapper.ToSemanticModelYaml(viewsWithProfiles, context.Datasets, dialect, context.ScopedMetadata, context.PrimaryConceptTableIds);

            // 2. GET DIALECT RULES
            var dialectRules = SqlDialectRules.GetTransactionalRulesForDialect(dialect);

            // 3. BUILD PROMPT
            var prompt = BuildDrilldownPrompt(dialect, userRequest, originalSql, metadataContext, dialectRules, drilldownField, drilldownValue, chartTitle);

            // 4. CALL LLM
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("drilldown-tool", "Drilldown Tool", "tier2"));

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                // RETURN TYPE: Explicitly SqlGenerationResult
                return JsonSerializer.Deserialize<SqlGenerationResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                       ?? new SqlGenerationResult { Sql = "", Explanation = "Empty response" };
            }
            catch
            {
                return new SqlGenerationResult { Sql = "", Explanation = "Parsing failed" };
            } 
        }

        private SqlGenerationResult ParseOutput(string llmOutput)
        {
            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(llmOutput);
                return JsonSerializer.Deserialize<SqlGenerationResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception)
            {
                // Fallback if JSON fails but text is SQL
                if (llmOutput.Trim().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
                    return new SqlGenerationResult { Sql = llmOutput, Explanation = "Generated via fallback." };
                throw;
            }
        }

        private string BuildDrilldownPrompt(string dialect, string userRequest, string originalSql, string metadataContext, string dialectRules,
            string drilldownField = null, string drilldownValue = null, string chartTitle = null)
        {
            var structuredHint = (!string.IsNullOrWhiteSpace(drilldownField) || !string.IsNullOrWhiteSpace(drilldownValue))
                ? $@"
                    *** STRUCTURED DRILL-DOWN CONTEXT (AUTHORITATIVE) ***
                    - Drilldown Field: {drilldownField ?? "(unspecified)"}
                    - Drilldown Value: {drilldownValue ?? "(unspecified)"}
                    - Source Chart: {chartTitle ?? "(unspecified)"}
                    Use these values verbatim. Apply WHERE <field> = '<value>' (or equivalent for the column's data type) instead of inferring the segment from the natural-language request."
                : "";

            return $@"You are a Principal SQL Expert specializing in Data Drill-Downs. 
                    Target Dialect: **{dialect}**

                    *** GOAL ***
                    Write a NEW SQL query that drills down into the data based on the User Request.
                    1. **Filter**: Identify the specific segment the user wants (e.g., 'East' -> `WHERE Region = 'East'`).
                    2. **Grain**: Identify the NEXT logical dimension in the hierarchy (e.g., Region -> City, Year -> Month) from the Semantic Model.
                    3. **Structure**: Keep the metrics consistent with the Original Query but broken down by the new dimension.
                    {structuredHint}
                    *** SEMANTIC MODEL (Use for Column Names & Hierarchies) ***
                    {metadataContext}

                    *** TABLE NAMES ***
                    Use table names EXACTLY as they appear in the `table_name` field above. They are already properly quoted for {dialect}.

                    *** ORIGINAL QUERY (Context) ***
                    ```sql
                    {originalSql}
                    *** DIALECT RULES (Strict Adherence) ***
                    {dialectRules}
                    *** USER REQUEST ***
                    ""{userRequest}""
                    *** OUTPUT FORMAT ***
                    Return JSON ONLY.
                    {{
                    ""sql"": ""SELECT City, SUM(Sales) ..."",
                    ""explanation"": ""I filtered by Region 'East' and grouped by 'City' as it is the next level in hierarchy.""
                    }}";
        }
    }
}
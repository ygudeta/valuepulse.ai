using System.Text.Json;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Graph.DTO; 

namespace Valuepulse.Backend.Agents.Tools
{
    public class RootCauseAnalysisTool : ITool
    {
        public string Name => "root_cause_analysis_tool";
        public string Description => "Generates a SQL query to investigate the root cause of an anomaly by breaking data down by the most relevant dimensions.";
        public string GetParametersSchema() => @"{ ""anomaly_finding"": ""The finding object/text from the anomaly tool."", ""original_sql"": ""The SQL that produced the anomaly."" }";

        private readonly OpenAIService _openAIService;

        public RootCauseAnalysisTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            // Inputs
            if (!parameters.TryGetValue("anomaly_finding", out var anomalyObj)) return null;
            var anomalyStr = JsonSerializer.Serialize(anomalyObj);
            var originalSql = parameters["original_sql"]?.ToString();
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName?.ToLowerInvariant() ?? "postgres");

            // 1. SEMANTIC CONTEXT
            var viewsWithProfiles = new List<SemanticViewWithProfilesDto>();
            if (context.SemanticViews != null)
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
            var metadataContext = SemanticModelMapper.ToSemanticModelYaml(viewsWithProfiles, context.Datasets, dialect, context.ScopedMetadata);

            // 2. DIALECT RULES
            var dialectRules = SqlDialectRules.GetTransactionalRulesForDialect(dialect);

            // 3. BUILD PROMPT
            var prompt = BuildRootCausePrompt(dialect, anomalyStr, originalSql, metadataContext, dialectRules);

            // 4. CALL LLM
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("root-cause-analysis-tool", "Root Cause Analysis Tool", "tier1"));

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

            // 5. PARSE OUTPUT
            return ParseOutput(rawResponse);
        }

        private SqlGenerationResult ParseOutput(string llmOutput)
        {
            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(llmOutput);
                return JsonSerializer.Deserialize<SqlGenerationResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch
            {
                return new SqlGenerationResult { Sql = "", Explanation = "Failed to generate root cause query." };
            }
        }

        private string BuildRootCausePrompt(string dialect, string anomaly, string originalSql, string metadataContext, string dialectRules)
        {
            return $@"You are a Senior Data Detective. 
                    Target Dialect: **{dialect}**

                    *** GOAL ***
                    The user has detected an Anomaly in their data. Your job is to write a SQL query that investigates the *drivers* of this anomaly.
                    1. Look at the `anomaly_finding`.
                    2. Look at the `semantic_models` to find `dimensions` that are likely contributors (e.g., 'SliceKey', 'Category', 'Status').
                    3. Write a query that filters to the anomalous context (if applicable) and breaks the metric down by the **top 1 or 2 most relevant dimensions** to reveal the root cause.

                    *** SEMANTIC MODEL ***
                    {metadataContext}

                    *** TABLE NAMES ***
                    Use table names EXACTLY as they appear in the `table_name` field above. They are already properly quoted for {dialect}.

                    *** ANOMALY FINDING ***
                    {anomaly}

                    *** ORIGINAL QUERY ***
                    ```sql
                    {originalSql}
                    *** DIALECT RULES (Strict Adherence) ***
                    {dialectRules}
                    *** OUTPUT FORMAT ***
                    Return JSON ONLY.
                    {{
                    ""sql"": ""SELECT Product_Category, SUM(Revenue) ... GROUP BY Product_Category ORDER BY 2 DESC"",
                    ""explanation"": ""I am breaking down the anomalous period by 'Product_Category' to see if a specific segment caused the drop.""
                    }}";
        }
    }
}
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Profile;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Agents.Suggestion;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.API.Threads;

namespace Valuepulse.Backend.Agents.Tools
{
    public class OutputTool : ITool
    {
        public string Name => "output_tool";
        public string Description => "Processes the final rich agent result and transforms it into a list of UI components (modalities) for frontend rendering.";
        public string GetParametersSchema() => @"{ ""agent_result"": ""A RichAgentResult object from a terminating agent."" }";

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            if (!parameters.TryGetValue("agent_result", out var resultObj))
            {
                throw new ArgumentException("The 'agent_result' parameter is missing.");
            }

            RichAgentResult result;

            // Handle different ways the result might be passed (e.g., direct object vs. JSON element from a planner)
            if (resultObj is RichAgentResult directResult)
            {
                result = directResult;
            }
            else if (resultObj is JsonElement resultJson)
            {
                try
                {
                    // Note: Deserialization requires proper setup for polymorphic types if not already handled.
                    // This is a simplified example assuming direct property mapping works.
                    result = JsonSerializer.Deserialize<RichAgentResult>(resultJson.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                }
                catch (JsonException ex)
                {
                    throw new ArgumentException("The 'agent_result' parameter is not a valid JSON representation of RichAgentResult.", ex);
                }
            }
            else
            {
                throw new ArgumentException($"The 'agent_result' parameter has an unexpected type: {resultObj.GetType().Name}.");
            }


            var modalities = new List<Modality>();

            if (result == null)
            {
                modalities.Add(new Modality { Type = "html", Data = "No output available." });
                return Task.FromResult<object>(modalities);
            }

            // The summary can be added as a general text/html modality if it exists and is different from MainOutput.
            // This is useful for LLM-generated summaries.
            if (!string.IsNullOrWhiteSpace(result.Summary) && (result.MainOutput as string) != result.Summary)
            {
                modalities.Add(new Modality { Type = "html", Data = result.Summary });
            }

            switch (result.MainOutput)
            {
                case ExplorationSummaryComponent summaryComponent:
                    // Handle this specific output type for metadata exploration.
                    if (!string.IsNullOrWhiteSpace(summaryComponent.Summary))
                    {
                        modalities.Add(new Modality { Type = "html", Data = summaryComponent.Summary });
                    }
                    if (summaryComponent.Suggestions != null && summaryComponent.Suggestions.Any())
                    {
                        modalities.Add(new Modality { Type = "list", Title = "Suggested Next Steps", Data = summaryComponent.Suggestions });
                    }
                    break;

                case DatabaseOverviewComponent overview:
                    modalities.Add(new Modality { Type = "database_overview", Data = overview });
                    break;

                case TableListComponent tableList:
                    modalities.Add(new Modality { Type = "table_list", Data = tableList });
                    break;

                case TableSchemaComponent schema:
                    modalities.Add(new Modality { Type = "table_schema", Data = schema });
                    break;

                case SqlGenerationResult sqlResult:
                    HandleSqlResult(sqlResult, modalities, result.Summary);
                    break;

                case TableProfilingResult profilingResult:
                    modalities.Add(new Modality { Type = "profile_summary", Data = profilingResult });
                    break;

                // Keep string as a fallback for simple text responses
                case string textResult:
                    if (string.IsNullOrWhiteSpace(result.Summary) || result.Summary != textResult)
                    {
                        modalities.Add(new Modality { Type = "html", Data = textResult });
                    }
                    break;
            }

            // Add suggestions if they exist and weren't already handled by the ExplorationSummaryComponent
            if (result.MainOutput is not ExplorationSummaryComponent && result.Suggestions != null && result.Suggestions.Any())
            {
                modalities.Add(new Modality { Type = "list", Title = "Suggested Next Steps", Data = result.Suggestions });
            }

            if (result.FollowUpAction != null)
            {
                modalities.Add(new Modality { Type = "follow_up_action", Data = result.FollowUpAction });
            }

            return Task.FromResult<object>(modalities);
        }

        private void HandleSqlResult(SqlGenerationResult sqlResult, List<Modality> modalities, string summary)
        {
            if (sqlResult.QueryResult == null) return;

            // Handle KPI card case (single row, single column result)
            if (sqlResult.QueryResult.Output?.Rows?.Data?.Count == 1 &&
                sqlResult.QueryResult.Output.Rows.Data[0].Count == 1)
            {
                var kpiValue = sqlResult.QueryResult.Output.Rows.Data[0][0]?.ToString() ?? "N/A";
                var kpiTitle = sqlResult.QueryResult.Output.Columns?.Data?.FirstOrDefault()?.Name ?? "Result";

                modalities.Add(new Modality
                {
                    Type = "kpi_card",
                    Data = new KpiCardData { Title = kpiTitle, Value = kpiValue, Description = summary }
                });
            }
            else // Handle table data case
            {
                var tableData = new TableData
                {
                    Columns = sqlResult.QueryResult.Output?.Columns?.Data.Select(c => c.Name).ToList() ?? new(),
                    Rows = sqlResult.QueryResult.Output?.Rows?.Data?.Select(row => row.Select(cell => cell?.ToString() ?? "").ToList()).ToList() ?? new()
                };
                modalities.Add(new Modality { Type = "table", Title = "Tabular Data", Data = tableData });
            }

            // Always add SQL details
            modalities.Add(new Modality
            {
                Type = "sql_details",
                Data = new SqlDetailsData
                {
                    Sql = sqlResult.Sql,
                    ExecutionTimeMs = sqlResult.QueryResult.ExecutionTimeMs
                }
            });
        }
    }
}
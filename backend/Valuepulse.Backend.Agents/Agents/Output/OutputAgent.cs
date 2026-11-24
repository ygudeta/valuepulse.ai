using Valuepulse.Backend.Agents.Agents.Profile;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Agents.Suggestion;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.Threads;  

namespace Valuepulse.Backend.Agents.Agents.Output
{
    
    public class OutputSelectorInput
    {
        public TableData Table { get; set; }
        public string Intent { get; set; } // e.g., "visualize", "summarize", "list", "table"
    }

    public class OutputSelectorResult
    {
        public List<Modality> Modalities { get; set; }
    }

    public class OutputSelectorAgent
    {
        /// <summary>
        /// This is the central method for converting any agent result into a final Conversation for the UI.
        /// It now supports rich, semantic components for metadata exploration.
        /// </summary>
        /// <param name="result">The complete, rich result from a terminating agent.</param>
        /// <returns>A Conversation object containing all necessary modalities for the UI.</returns>
        public Conversation GenerateConversationFromResult(RichAgentResult result)
        {
            var conversation = new Conversation { Type = "response", Modalities = new List<Modality>() };

            if (result == null)
            {
                conversation.Modalities.Add(new Modality { Type = "html", Data = "No output available." });
                return conversation;
            }

            // The summary can still be added as a general text/html modality if it exists and is different from MainOutput.
            // This is useful for LLM-generated summaries.
            if (!string.IsNullOrWhiteSpace(result.Summary) && (result.MainOutput as string) != result.Summary)
            {
                conversation.Modalities.Add(new Modality { Type = "html", Data = result.Summary });
            }

            switch (result.MainOutput)
            {
                case ExplorationSummaryComponent summaryComponent:
                    // Now you can handle this specific output type.
                    // Add the summary as the main text.
                    if (!string.IsNullOrWhiteSpace(summaryComponent.Summary))
                    {
                        conversation.Modalities.Add(new Modality { Type = "html", Data = summaryComponent.Summary });
                    }
                    // Add the suggestions as a separate list modality.
                    if (summaryComponent.Suggestions != null && summaryComponent.Suggestions.Any())
                    {
                        conversation.Modalities.Add(new Modality { Type = "list", Title = "Suggested Next Steps", Data = summaryComponent.Suggestions });
                    }
                    break;

                case DatabaseOverviewComponent overview:
                    conversation.Modalities.Add(new Modality { Type = "database_overview", Data = overview });
                    break;

                case TableListComponent tableList:
                    conversation.Modalities.Add(new Modality { Type = "table_list", Data = tableList });
                    break;

                case TableSchemaComponent schema:
                    // For the schema, we can also generate a simple HTML table as a fallback or for clients that don't have the custom component.
                    // But the primary modality is the structured one.
                    conversation.Modalities.Add(new Modality { Type = "table_schema", Data = schema });
                    break;

                // --- Existing Handlers ---
                case SqlGenerationResult sqlResult:
                    HandleSqlResult(sqlResult, conversation, result.Summary);
                    break;

                case TableProfilingResult profilingResult:
                    conversation.Modalities.Add(new Modality { Type = "profile_summary", Data = profilingResult });
                    break;

                // Keep string as a fallback for simple text or LLM summary-only responses
                case string textResult:
                    // Only add the textResult if it hasn't already been added as the summary.
                    if (string.IsNullOrWhiteSpace(result.Summary) || result.Summary != textResult)
                    {
                        conversation.Modalities.Add(new Modality { Type = "html", Data = textResult });
                    }
                    break;
            }

            if (result.MainOutput is not ExplorationSummaryComponent && result.Suggestions != null && result.Suggestions.Any())
            {
                conversation.Modalities.Add(new Modality { Type = "list", Title = "Suggested Next Steps", Data = result.Suggestions });
            }

            if (result.FollowUpAction != null)
            {
                conversation.Modalities.Add(new Modality { Type = "follow_up_action", Data = result.FollowUpAction });
            }

            return conversation;
        }

        private void HandleSqlResult(SqlGenerationResult sqlResult, Conversation conversation, string summary)
        {
            if (sqlResult.QueryResult == null) return;

            if (sqlResult.QueryResult.Output?.Rows?.Data?.Count == 1 &&
                sqlResult.QueryResult.Output.Rows.Data[0].Count == 1)
            {
                var kpiValue = sqlResult.QueryResult.Output.Rows.Data[0][0]?.ToString() ?? "N/A";
                var kpiTitle = sqlResult.QueryResult.Output.Columns?.Data?.FirstOrDefault()?.Name ?? "Result";

                conversation.Modalities.Add(new Modality
                {
                    Type = "kpi_card",
                    Data = new KpiCardData { Title = kpiTitle, Value = kpiValue, Description = summary }
                });
            }
            else
            {
                var tableData = new TableData
                {
                    Columns = sqlResult.QueryResult.Output?.Columns?.Data.Select(c => c.Name).ToList() ?? new(),
                    Rows = sqlResult.QueryResult.Output?.Rows?.Data?.Select(row => row.Select(cell => cell?.ToString() ?? "").ToList()).ToList() ?? new()
                };
                conversation.Modalities.Add(new Modality { Type = "table", Title = "Tabular Data", Data = tableData });
            }

            conversation.Modalities.Add(new Modality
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
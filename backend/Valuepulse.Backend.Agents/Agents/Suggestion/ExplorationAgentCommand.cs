using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.AI;
using System.Text.Json.Serialization;

namespace Valuepulse.Backend.Agents.Agents.Suggestion
{
    #region Exploration Components for Rich UI

    public class DatabaseOverviewComponent
    {
        public string Title { get; set; } = "Exploring Your Database";
        public int TableCount { get; set; }
        public List<string> SampleTableNames { get; set; } = new List<string>();
    }

    public class TableListComponent
    {
        public string Title { get; set; } = "Here are the tables I found:";
        public List<TableCard> Tables { get; set; } = new List<TableCard>();
    }

    public class TableCard
    {
        public string FriendlyName { get; set; }
        public string ActualName { get; set; }
        public string Description { get; set; }
        public int ColumnCount { get; set; }
    }

    public class TableSchemaComponent
    {
        public string FriendlyTableName { get; set; }
        public string ActualTableName { get; set; }
        public string Description { get; set; }
        public List<ColumnDetail> Columns { get; set; } = new List<ColumnDetail>();
    }

    public class ColumnDetail
    {
        public string FriendlyName { get; set; }
        public string ActualName { get; set; }
        public string DataType { get; set; }
        public string Description { get; set; }
    }

    public class ExplorationSummaryComponent
    {
        public string Summary { get; set; }
        public List<string> Suggestions { get; set; } = new List<string>();
    }

    #endregion

    #region Tool Calling Models

    
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "tool_name")]
    [JsonDerivedType(typeof(TableListToolChoice), typeDiscriminator: "display_table_list")]
    [JsonDerivedType(typeof(GeneralSummaryToolChoice), typeDiscriminator: "display_general_summary")]
    [JsonDerivedType(typeof(SchemaToolChoice), typeDiscriminator: "display_schema_details")]
    public abstract class BaseToolChoice
    {
        [JsonPropertyName("tool_name")]
        public string ToolName { get; set; }
    }

    public class TableListToolChoice : BaseToolChoice { }

    public class GeneralSummaryToolChoice : BaseToolChoice { }

    public class SchemaToolChoice : BaseToolChoice
    {
        [JsonPropertyName("table_name")]
        public string TableName { get; set; }
    }
    // --- FIX END ---

    internal class SuggestionResult
    {
        public List<string> Suggestions { get; set; }
    }

    internal class FollowUpResult
    {
        public string Question { get; set; }
    }

    #endregion

    public class ExplorationAgentCommand : IAgentCommand
    {
        private readonly OpenAIService _openAIService;

        public ExplorationAgentCommand(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            var detailedSchemaForLLM = BuildDetailedSchemaForLLM(context.ScopedMetadata);
            var historyContext = BuildHistoryContext(context.ConversationHistory);
            var tables = context.ScopedMetadata ?? new List<TableEmbeddingDto>();

            var masterPrompt = $@"
                You are an expert data analyst assistant acting as a tool router. Based on the user's query, conversation history, and the provided database schema, you must choose one of the following tools to respond.
                You must respond with a single, well-formed JSON object that matches the schema of your chosen tool, with no other text.

                # Conversation History
                {historyContext}

                # User Query
                ""{context.Message}""

                # Database Schema
                {detailedSchemaForLLM}

                # Tools Available

                1. `display_table_list`: Use this tool when the user asks to see, list, or show all available tables.
                   - JSON Schema: {{ ""tool_name"": ""display_table_list"" }}

                2. `display_schema_details`: Use this tool when the user wants to describe, see the columns of, or understand a SINGLE, SPECIFIC table.
                   - JSON Schema: {{ ""tool_name"": ""display_schema_details"", ""table_name"": ""<name of the table>"" }}

                3. `display_general_summary`: Use this as a fallback for general, open-ended queries about exploration (e.g., ""what can I do?"", ""explore the data""). Do NOT use this if the query matches another tool.
                   - JSON Schema: {{ ""tool_name"": ""display_general_summary"" }}
                ";

            var rawResponse = await _openAIService.GetChatCompletionAsync(masterPrompt, context.AiFor("exploration-agent", "Exploration Agent", "tier2"));
            var toolChoiceJson = LlmJsonHelper.ExtractJsonBlock(rawResponse);

            var toolChoice = JsonSerializer.Deserialize<BaseToolChoice>(toolChoiceJson);
            RichAgentResult richResult = null;

            // --- FIX: Use a type-safe pattern-matching switch ---
            switch (toolChoice)
            {
                case TableListToolChoice:
                    var tableListComponent = new TableListComponent();
                    foreach (var table in tables)
                    {
                        tableListComponent.Tables.Add(new TableCard
                        {
                            FriendlyName = table.TableVertex.Comment ?? table.TableVertex.Name,
                            ActualName = table.TableVertex.FullName,
                            Description = table.TableVertex.Comment ?? "No description available.",
                            ColumnCount = table.ColumnVertices.Count
                        });
                    }

                    var tableNames = tables.Select(t => t.TableVertex.Comment ?? t.TableVertex.Name);
                    var suggestionPrompt = $"The user is viewing this list of tables: {string.Join(", ", tableNames)}. Suggest 3 interesting tables they should investigate further by asking to 'describe' them. Return a JSON object with a single key 'suggestions' which is a list of strings. Example: {{ \"suggestions\": [\"Describe the 'fact_sales' table\"] }}";
                    var suggestionJson = LlmJsonHelper.ExtractJsonBlock(await _openAIService.GetChatCompletionAsync(suggestionPrompt, context.AiFor("exploration-agent", "Exploration Agent", "tier2")));
                    var suggestions = JsonSerializer.Deserialize<SuggestionResult>(suggestionJson)?.Suggestions;

                    richResult = new RichAgentResult { MainOutput = tableListComponent, Suggestions = suggestions ?? new List<string>() };
                    break;

                case SchemaToolChoice schemaToolChoice:
                    var targetTable = tables.FirstOrDefault(t => (t.TableVertex.Comment?.ToLowerInvariant() == schemaToolChoice.TableName.ToLowerInvariant()) || (t.TableVertex.FullName?.ToLowerInvariant() == schemaToolChoice.TableName.ToLowerInvariant()) || (t.TableVertex.Name?.ToLowerInvariant() == schemaToolChoice.TableName.ToLowerInvariant()));

                    if (targetTable != null)
                    {
                        var schemaComponent = new TableSchemaComponent
                        {
                            FriendlyTableName = targetTable.TableVertex.Comment ?? targetTable.TableVertex.Name,
                            ActualTableName = targetTable.TableVertex.FullName,
                            Description = targetTable.TableVertex.Comment ?? "No specific description available.",
                            Columns = targetTable.ColumnVertices.Select(col => new ColumnDetail
                            {
                                FriendlyName = col.Comment ?? col.Name,
                                ActualName = col.Name,
                                DataType = col.DataType,
                                Description = col.Comment ?? "No description."
                            }).ToList()
                        };

                        var columnNames = targetTable.ColumnVertices.Select(c => c.Name);
                        var followupPrompt = $"The user is viewing the schema for the '{targetTable.TableVertex.Name}' table, which has these columns: {string.Join(", ", columnNames)}. Suggest ONE single, powerful, clickable action to take next. Examples: 'Profile this table for statistical insights', 'Show total sales by region'. Return a JSON object with a single key 'question'. Example: {{ \"question\": \"Profile the '{targetTable.TableVertex.Name}' table\" }}";
                        var followupJson = LlmJsonHelper.ExtractJsonBlock(await _openAIService.GetChatCompletionAsync(followupPrompt, context.AiFor("exploration-agent", "Exploration Agent", "tier2")));
                        var followupQuestion = JsonSerializer.Deserialize<FollowUpResult>(followupJson)?.Question;

                        richResult = new RichAgentResult
                        {
                            MainOutput = schemaComponent,
                            FollowUpAction = !string.IsNullOrEmpty(followupQuestion) ? new PendingAction
                            {
                                ActionType = "ANALYZE_TABLE",
                                Question = followupQuestion,
                                ContextData = new Dictionary<string, object> { { "tableName", targetTable.TableVertex.FullName } }
                            } : null
                        };
                    }
                    else
                    {
                        richResult = new RichAgentResult { MainOutput = $"I couldn't find a table named '{schemaToolChoice.TableName}'. Please check the name and try again.", Suggestions = new List<string> { "List all tables" } };
                    }
                    break;

                case GeneralSummaryToolChoice:
                default:
                    var summaryPrompt = $@"The user has asked a general question about exploring the data. Based on the schema provided, write a brief, engaging summary of what this data contains and what it could be used for. Then, suggest 2-3 foundational next steps. Return a single JSON object with two keys: `summary` and `suggestions`.
                        Schema: {detailedSchemaForLLM}";
                    var summaryJson = LlmJsonHelper.ExtractJsonBlock(await _openAIService.GetChatCompletionAsync(summaryPrompt, context.AiFor("exploration-agent", "Exploration Agent", "tier2")));
                    var summaryResult = JsonSerializer.Deserialize<ExplorationSummaryComponent>(summaryJson,
                                                                                                 new JsonSerializerOptions
                                                                                                 {
                                                                                                     PropertyNameCaseInsensitive = true
                                                                                                 });

                    richResult = new RichAgentResult { MainOutput = summaryResult };
                    break;
            }

            return new OrchestrationResult { Output = richResult, ShouldTerminate = true };
        }

        private string BuildDetailedSchemaForLLM(List<TableEmbeddingDto> metadata)
        {
            if (metadata == null || !metadata.Any()) return "No schema metadata available.";
            var builder = new StringBuilder();
            builder.AppendLine("Here are the available tables and their columns:");
            foreach (var table in metadata)
            {
                var friendlyTableName = table.TableVertex.Comment ?? table.TableVertex.FullName;
                builder.AppendLine($"- Table: `{friendlyTableName}` (Actual Name: `{table.TableVertex.FullName}`)");
                builder.AppendLine($"  Description: {table.TableVertex.Comment ?? "N/A"}");
                builder.AppendLine("  Columns: " + string.Join(", ", table.ColumnVertices.Select(c => $"`{c.Name}` ({c.DataType})")));
            }
            return builder.ToString();
        }

        private string BuildHistoryContext(List<ChatMessage> history)
        {
            if (history == null || !history.Any()) return "No previous conversation history.";
            var builder = new StringBuilder();
            foreach (var message in history.TakeLast(3))
            {
                builder.AppendLine($"- {message.Role}: {message.Content}");
            }
            return builder.ToString();
        }

        private static class LlmJsonHelper
        {
            public static string ExtractJsonBlock(string text)
            {
                var startIndex = text.IndexOf("```json");
                if (startIndex != -1)
                {
                    startIndex += 7;
                    var endIndex = text.LastIndexOf("```");
                    if (endIndex > startIndex)
                    {
                        return text.Substring(startIndex, endIndex - startIndex).Trim();
                    }
                }
                var firstBrace = text.IndexOf('{');
                var lastBrace = text.LastIndexOf('}');
                if (firstBrace != -1 && lastBrace > firstBrace)
                {
                    return text.Substring(firstBrace, lastBrace - firstBrace + 1).Trim();
                }
                return text;
            }
        }
    }
}
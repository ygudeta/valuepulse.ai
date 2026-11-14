using System.Text;
using System.Text.Json;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;
using Valuepulse.Backend.Agents.Agents.Sql;

namespace Valuepulse.Backend.Agents.Tools
{
    public class SqlAssistantTool : ITool
    {
        public string Name => "sql_assistant_tool";
        public string Description => "Refactors or generates SQL with history support.";
        public string GetParametersSchema() => "{ \"user_request\": \"User instructions.\", \"current_sql\": \"Optional: Existing SQL.\" }";

        private readonly OpenAIService _openAIService;

        public SqlAssistantTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userRequest = parameters.ContainsKey("user_request") ? parameters["user_request"].ToString() : "";

            // 1. Get SQL (Params > Context)
            string currentSql = null;
            if (parameters.ContainsKey("current_sql") && parameters["current_sql"] != null)
            {
                currentSql = parameters["current_sql"].ToString();
            }
            else if (context.SqlState != null && !string.IsNullOrEmpty(context.SqlState.LastExecutedSql))
            {
                currentSql = context.SqlState.LastExecutedSql;
            }

            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection?.PlatformName?.ToLowerInvariant() ?? "postgres");

            // 2. Prepare Schema (Standard)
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
                        Profiles = physicalTable?.ColumnsWithProfiles.Select(c => c.Profile).Where(p => p != null).ToList() ?? new List<ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex>()
                    });
                }
            }

            var metadataContext = SemanticModelMapper.ToSemanticModelYamlForQueryAssistant(viewsWithProfiles, context.Datasets, dialect, context.ScopedMetadata);
            var dialectRules = SqlDialectRules.GetTransactionalRulesForDialect(dialect);

            // 3. FORMAT HISTORY
            var historyText = FormatHistory(context.ConversationHistory);

            // 4. Build Prompt
            string prompt = BuildPromptSimple(dialect, userRequest, currentSql, metadataContext, dialectRules, historyText);

            // 5. Call AI
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("sql-assistant-tool", "Sql Assistant Tool", "tier1"));
            return ParseOutput(rawResponse);
        }

        // --- Helper to Format History ---
        private string FormatHistory(List<ChatMessage> history)
        {
            if (history == null || !history.Any()) return "No previous history.";
            var sb = new StringBuilder();
            foreach (var msg in history)
            {
                // We truncate very long history if needed, but for SQL editing, usually full context is good.
                sb.AppendLine($"{msg.Role.ToUpper()}: {msg.Content}");
            }
            return sb.ToString();
        }

        private SqlGenerationResult ParseOutput(string llmOutput)
        {
            try
            {
                // 1. Attempt standard JSON extraction
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(llmOutput);

                // 2. If extraction returns empty (common if LLM just chats), throw to trigger fallback
                if (string.IsNullOrWhiteSpace(jsonContent))
                    throw new JsonException("No JSON block found.");

                var result = JsonSerializer.Deserialize<SqlGenerationResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (result == null) throw new JsonException("Result was null.");

                return result;
            }
            catch
            {
                // 3. FALLBACK: The LLM likely replied with plain text (e.g. "I cannot do that because...").
                // We capture that text and return it as the explanation so the user knows what happened.

                var cleanExplanation = llmOutput
                    .Replace("```json", "")
                    .Replace("```", "")
                    .Trim();

                return new SqlGenerationResult
                {
                    Sql = "-- Query generation skipped",
                    Explanation = cleanExplanation
                };
            }
        }

        private string BuildPromptSimple(string dialect, string userRequest, string currentSql, string metadataContext, string dialectRules, string history)
        {
            var sb = new StringBuilder(2048);

            // ---- ROLE (neutral, non-authoritative) ----
            sb.AppendLine($"Generate valid {dialect} SQL and explain the logic.");
            sb.AppendLine();

            // ---- SCHEMA (already deduped + trimmed by mapper) ----
            if (!string.IsNullOrWhiteSpace(metadataContext))
            {
                sb.AppendLine("Schema:");
                sb.AppendLine(metadataContext);
                sb.AppendLine();
                sb.AppendLine("TABLE NAMES: Use table names EXACTLY as shown in the `table_name` fields. They are already properly quoted.");
                sb.AppendLine();
            }

            // ---- DIALECT RULES (softened language expected) ----
            if (!string.IsNullOrWhiteSpace(dialectRules))
            {
                sb.AppendLine("SQL rules:");
                sb.AppendLine(dialectRules);
                sb.AppendLine();
            }

            // ---- TASK CONTEXT ----
            if (!string.IsNullOrWhiteSpace(currentSql))
            {
                sb.AppendLine("Current SQL:");
                sb.AppendLine(currentSql.Trim());
                sb.AppendLine();
            }

            // ---- HISTORY (only if meaningful) ----
            if (!string.IsNullOrWhiteSpace(history) &&
                !history.Contains("No previous history", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine("Recent context:");
                sb.AppendLine(history);
                sb.AppendLine();
            }

            // ---- USER REQUEST (normalized) ----
            sb.AppendLine("Request:");
            sb.AppendLine(NormalizeUserRequest(userRequest));
            sb.AppendLine();

            // ---- OUTPUT FORMAT (Enforcing JSON) ----
            sb.AppendLine("Return the response as JSON using this structure:");
            sb.AppendLine("{");
            sb.AppendLine("  \"sql\": \"...\",");
            sb.AppendLine("  \"explanation\": \"...\"");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("CRITICAL: If the request is impossible or ambiguous, do NOT output conversational text.");
            sb.AppendLine("Return the JSON structure above. Put a SQL comment in 'sql' and your reasoning in 'explanation'.");

            return sb.ToString();
        }

        private static string NormalizeUserRequest(string request)
        {
            if (string.IsNullOrWhiteSpace(request))
                return string.Empty;

            var r = request.Trim();

            // Common SQL-safe rewrites
            r = r.Replace("maximum amount", "maximum value", StringComparison.OrdinalIgnoreCase)
                 .Replace("max amount", "maximum value", StringComparison.OrdinalIgnoreCase)
                 .Replace("usd", "AMOUNT_USD", StringComparison.OrdinalIgnoreCase);

            return r;
        }
    }
}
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

            // 4. Build Prompt (with the business definitions: glossary terms, KPI formulas, ontology, rules)
            var businessContext = parameters.TryGetValue("business_context", out var bc) ? bc?.ToString() : null;
            var definitions = parameters.TryGetValue("definitions", out var df) ? df?.ToString() : null;
            string prompt = BuildPromptSimple(dialect, userRequest, currentSql, metadataContext, dialectRules, historyText, businessContext, definitions);

            // 5. Call AI
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("sql-assistant-tool", "Sql Assistant Tool", "tier1"));
            return ParseOutput(rawResponse);
        }

        /// <summary>
        /// "What stands out" in a query result, for a business reader. Only facts computed over the whole result
        /// (totals, min/max with the row they occur in) and a sample of rows are given, and every number in the answer
        /// must come from them.
        /// </summary>
        public async Task<ResultInsight> ExplainResultAsync(string question, string sql, string factsJson, string sampleJson, OrchestrationContext context)
        {
            var sb = new StringBuilder(4096);
            sb.AppendLine("You are reading the result of a SQL query for a business user.");
            sb.AppendLine($"Their question: {question}");
            sb.AppendLine("SQL that produced the result:");
            sb.AppendLine(sql);
            sb.AppendLine();
            sb.AppendLine("Facts computed over the WHOLE result (exact):");
            sb.AppendLine(factsJson);
            sb.AppendLine();
            sb.AppendLine("First rows of the result (sample):");
            sb.AppendLine(sampleJson);
            sb.AppendLine();
            sb.AppendLine("Write what stands out. Rules: use ONLY numbers that appear in the facts or rows above (round sensibly, keep units; rates between 0 and 1 are percentages);");
            sb.AppendLine("do not invent totals, trends or causes that the data does not show; name the actual categories/rows; plain business language, no SQL.");
            sb.AppendLine("Return JSON: {\"headline\": \"the single most important finding, max 14 words\", \"highlights\": [\"3-5 short findings, each with a concrete number\"], \"caveat\": \"one limitation of this result if there is a real one (e.g. only the first rows were shown, a small sample), else empty\"}");
            var raw = await _openAIService.GetChatCompletionAsync(sb.ToString(), context.AiFor("sql-result-insight", "SQL Result Insight", "tier1"));
            try
            {
                var json = LlmJsonHelper.ExtractJsonBlock(raw);
                return JsonSerializer.Deserialize<ResultInsight>(json ?? "{}", new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new ResultInsight();
            }
            catch { return new ResultInsight { Headline = raw?.Trim() }; }
        }

        /// <summary>
        /// Changes the Pivot tab's layout from a request in words ("sales by region down, years across, sum of revenue").
        /// Only the result's column names and types and the current layout are given; the answer is a layout that is
        /// then kept to those columns, so a made-up field never reaches the screen.
        /// </summary>
        public async Task<PivotLayoutAnswer> PivotLayoutAsync(string request, List<PivotColumnInfo> columns, string currentLayoutJson, OrchestrationContext context)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("You arrange a pivot table over a query result for a business user.");
            sb.AppendLine("Columns of the result (name: type):");
            foreach (var c in columns) sb.AppendLine($"- {c.Name}: {c.Type}");
            sb.AppendLine();
            sb.AppendLine("Current layout (JSON):");
            sb.AppendLine(string.IsNullOrWhiteSpace(currentLayoutJson) ? "{}" : currentLayoutJson);
            sb.AppendLine();
            sb.AppendLine($"Request: {request}");
            sb.AppendLine();
            sb.AppendLine("Return JSON only: {\"summary\": \"one plain sentence: what the pivot now shows\", \"rows\": [{\"name\": \"column\", \"by\": \"year|quarter|month (only for date columns, else omit)\"}], \"cols\": [same shape], \"values\": [{\"field\": \"column, or empty string for the row count\", \"agg\": \"sum|count|countDistinct|avg|min|max\"}]}");
            sb.AppendLine("Rules: use ONLY the column names above, exactly as written; sum and avg only for numeric columns; keep what the current layout has unless the request changes it; at most 3 row fields, 2 column fields and 4 values; if the request cannot be met, return the current layout and say why in summary.");
            var raw = await _openAIService.GetChatCompletionAsync(sb.ToString(), context.AiFor("pivot-layout", "Pivot Layout", "tier1"));
            var answer = new PivotLayoutAnswer();
            try
            {
                var json = LlmJsonHelper.ExtractJsonBlock(raw);
                var parsed = JsonSerializer.Deserialize<PivotLayoutAnswer>(json ?? "{}", new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? answer;
                var names = columns.Select(c => c.Name).ToHashSet();
                var aggs = new HashSet<string> { "sum", "count", "countDistinct", "avg", "min", "max" };
                var parts = new HashSet<string> { "year", "quarter", "month" };
                List<PivotFieldInfo> Dims(List<PivotFieldInfo>? l, int max) =>
                    (l ?? new()).Where(f => f.Name != null && names.Contains(f.Name))
                        .Select(f => new PivotFieldInfo { Name = f.Name, By = f.By != null && parts.Contains(f.By) ? f.By : null }).Take(max).ToList();
                answer.Summary = parsed.Summary;
                answer.Rows = Dims(parsed.Rows, 3);
                answer.Cols = Dims(parsed.Cols, 2);
                answer.Values = (parsed.Values ?? new())
                    .Where(v => v.Agg != null && aggs.Contains(v.Agg) && (v.Field == "" || (v.Field != null && names.Contains(v.Field))))
                    .Take(4).ToList();
            }
            catch { answer.Summary = null; }
            return answer;
        }

        public class PivotColumnInfo
        {
            public string Name { get; set; } = "";
            public string Type { get; set; } = "";
        }

        public class PivotFieldInfo
        {
            public string? Name { get; set; }
            public string? By { get; set; }
        }

        public class PivotValueInfo
        {
            public string? Field { get; set; }
            public string? Agg { get; set; }
        }

        public class PivotLayoutAnswer
        {
            public string? Summary { get; set; }
            public List<PivotFieldInfo>? Rows { get; set; }
            public List<PivotFieldInfo>? Cols { get; set; }
            public List<PivotValueInfo>? Values { get; set; }
        }

        public class ResultInsight
        {
            public string? Headline { get; set; }
            public List<string>? Highlights { get; set; }
            public string? Caveat { get; set; }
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

                var result = JsonSerializer.Deserialize<SqlGenerationResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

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

        private string BuildPromptSimple(string dialect, string userRequest, string currentSql, string metadataContext, string dialectRules, string history, string? businessContext = null, string? definitions = null)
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

            // ---- BUSINESS CONTEXT (glossary, KPI formulas, ontology, rules): the company's own definitions ----
            if (!string.IsNullOrWhiteSpace(businessContext))
            {
                sb.AppendLine("Business context (the company's definitions; when the request uses one of these terms or KPIs, follow its formula and rules, and mention it in 'assumptions'):");
                sb.AppendLine(businessContext.Length > 7000 ? businessContext[..7000] : businessContext);
                sb.AppendLine();
            }

            // ---- DEFINITIONS MATCHED TO THIS REQUEST: binding when the request asks for that measure ----
            if (!string.IsNullOrWhiteSpace(definitions))
            {
                sb.AppendLine("Company definitions that may match this request (certified/tested KPIs first):");
                sb.AppendLine(definitions);
                sb.AppendLine("If the request asks for one of these measures (by name or meaning, e.g. 'on-time rate' = On-Time Performance), you MUST compute it with exactly that formula (only adapt table aliases and dialect) instead of inventing another definition, and put its name in business_terms. Ignore the ones the request does not ask for.");
                sb.AppendLine();
            }

            // standard metrics computed from columns are answerable: a missing flag column is never a reason to refuse
            // (the chat said "can't say" while the Work brief computed on-time 80.5% = 338 of 420 operated flights)
            sb.AppendLine("Standard metrics derived from columns ARE answerable: compute them instead of saying the data has no such field. Use the company's definition above when there is one; otherwise the standard one, and state it in 'assumptions': on-time rate = share of operated (not cancelled) flights with arrival delay <= 15 minutes; cancellation rate = cancelled flights / all scheduled flights; delay rate = operated flights with arrival delay > 15 minutes / operated flights; load factor = passengers / seats. A benchmark that isn't in the data (an industry or national average) is simply not part of the SQL: answer the company's own figure.");
            sb.AppendLine();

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
            // The explanation is shown to business users as a card, so it is structured and written for them:
            // what the result answers, how the query gets there, what data it uses and what it assumed.
            sb.AppendLine("Return the response as JSON using this structure:");
            sb.AppendLine("{");
            sb.AppendLine("  \"sql\": \"...\",");
            sb.AppendLine("  \"headline\": \"what the query returns, max 8 words, e.g. Top 3 brands per region in 1997\",");
            sb.AppendLine("  \"summary\": \"one or two plain sentences for a business user: the question the result answers and how to read it\",");
            sb.AppendLine("  \"steps\": [\"how the query works, in order, one short sentence each (filter, join, aggregate, rank...), 2-5 items\"],");
            sb.AppendLine("  \"tables\": [{\"name\": \"table name as written in the SQL, without quotes\", \"why\": \"what it contributes, few words\"}],");
            sb.AppendLine("  \"assumptions\": [\"how you interpreted anything ambiguous in the request (definitions, date ranges, which status counts); empty if none\"],");
            sb.AppendLine("  \"fixes\": [\"ONLY when the request asks to fix, correct or change the current SQL: what was wrong and what you changed. A new question is not a fix: leave this empty and do not mention the current SQL anywhere\"],");
            sb.AppendLine("  \"business_terms\": [\"exact names of the KPIs or glossary terms from the Business context that this SQL follows; empty if none\"],");
            sb.AppendLine("  \"followups\": [\"2-3 natural next questions the user could ask about this data, phrased as requests\"],");
            sb.AppendLine("  \"explanation\": \"the summary again, one sentence\"");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("Write the text fields for a business reader: no SQL keywords, no mention of these instructions or of the schema format.");
            sb.AppendLine("If the request asks for a map or is about places (airports, stores, cities): when the result has one row per place (\"per airport\", \"by store\") and that place's table has latitude and longitude columns, you MUST select them (as latitude and longitude, and group by them), so each place is drawn as its own point; a state or country column alone would shade whole regions instead. Only when there are no coordinates, or the request is per state/country, select the state/country column.");
            sb.AppendLine("CRITICAL: If the request is impossible or ambiguous, do NOT output conversational text.");
            sb.AppendLine("Return the JSON structure above. Put a SQL comment in 'sql' and say what is missing in 'summary'.");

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
using Microsoft.Extensions.Configuration;
using ValuePulse.Backend.Connectors.AI;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.AI;

namespace ValuePulse.Backend.API.Service
{
    public class AiOrchestratorService
    {
        private readonly IAiChatCompletionClient _chat;
        private readonly AiModelRequestContext _routerContext;
        private readonly ILogger<AiOrchestratorService> _logger;
        private readonly IAiModelSelectionResolver? _resolver;
        private readonly IAiUsageLogger? _usage;
        private readonly ValuePulse.Backend.API.Services.Auth.ICurrentUserContext? _user;

        // OPTIMIZED PROMPT FOR PHI-4-MINI
        private const string SystemPrompt = @"
You are a Query Router. Extract structured JSON from the USER QUERY below.

Return ONLY valid JSON. No markdown. No explanations.

JSON schema:
{
  ""intent"": ""ContextualSearch"" | ""DirectSearch"" ,
  ""searchQuery"": string,
  ""focusEntities"": string[],
  ""contextEntityName"": string | null,
  ""filters"": {
    ""owner""?: string,
    ""type""?: string,
    ""certification""?: string
  }
}

RULES:

1. Intent Classification:
- ""ContextualSearch"": Use if query relates to specific internal entities (tables, dashboards, products).
- ""DirectSearch"": General internal search.

2. Context detection:
Only for a NAMED catalog entity (a specific table, dashboard or data product), never for a topic.
Detect contextEntityName if the query implies a relationship using phrases such as:
""in"", ""inside"", ""for"", ""of"", ""related to"", ""about"", ""associated with"",
""linked to"", ""belonging to"", or possessive forms.

If patterns like ""[entity] table"", ""[entity] tables"", ""[entity] column"", or ""[entity] columns"" appear,
extract only the entity name and ignore the structural word.

3. searchQuery:
- The TOPIC the person wants assets about, in their words (e.g. ""booking revenue"", ""flight delays"", ""churn"").
- NEVER the asset-type words (document, file, report, dashboard, table, deck, spreadsheet...): those go to focusEntities.
  ""do I have any document about booking revenue?"" → searchQuery ""booking revenue"", focusEntities [""Document""].
- REMOVE a named catalog entity (a specific table, dashboard or product name) from searchQuery and put it in
  contextEntityName. A topic such as ""booking revenue"" is NOT a context entity.



4. focusEntities:
Infer from searchQuery and map to these exact Types:
- ""tables"" → [""Table""]
- ""columns"" → [""Column""]
- ""dashboards"" → [""Dashboard""]
- ""widgets"", ""charts"", ""graphs"", ""plots"" → [""Widget""]
- ""kpis"", ""metrics"" → [""Metric""]
- ""queries"", ""sql"" → [""Query""]
- ""products"", ""assets"" → [""Product""]
- ""documents"", ""docs"", ""reports"", ""word files"", ""memos"" → [""Document""]
- ""spreadsheets"", ""excel"", ""workbooks"", ""sheets"" → [""Spreadsheet""]
- ""presentations"", ""slides"", ""decks"", ""powerpoint"" → [""Presentation""]
- ""pdfs"" → [""PDF""]
- ""wiki"", ""wiki pages"", ""knowledge base"", ""runbooks"", ""how-to"", ""policies"" → [""Wiki""]
- ""files"" → [""Document"", ""Spreadsheet"", ""Presentation"", ""PDF"", ""Wiki""]

If unclear or mixed, return an empty array.

5. filters:
Extract ONLY categorical filters:
- owner
- type
- certification
DO NOT put entity names in filters.

6. If no context entity is detected:
- Set contextEntityName to null.

--- USER QUERY ---
{{USER_QUERY}}
";

        private const string SearchSummarizerSystemPrompt = """
You are a concise business analyst assistant for Valuepulse.ai search.
Write a short summary (2–4 sentences) that a business stakeholder can read in a few seconds.
Use a warm, professional tone: clear, confident, and plain language—no jargon unless the user used it first.
Explain what the results cover in relation to the user's question and why that matters for decisions or next steps.
Do not start with phrases like "Here is", "This summary", or "In conclusion".
Do not mention vector scores, embeddings, or internal system mechanics.
You may use **bold** for at most one or two key phrases (markdown). Avoid bullet lists unless the question clearly asks for a list.
""";

        public AiOrchestratorService(
            IAiChatCompletionClient chat,
            IConfiguration configuration,
            ILogger<AiOrchestratorService> logger,
            IAiModelSelectionResolver? resolver = null,
            IAiUsageLogger? usage = null,
            ValuePulse.Backend.API.Services.Auth.ICurrentUserContext? user = null)
        {
            _resolver = resolver;
            _usage = usage;
            _user = user;
            _logger = logger;
            _chat = chat;
            // High-volume, latency-sensitive routing + summaries run on a small Claude model (Haiku by default).
            _routerContext = new AiModelRequestContext
            {
                ProviderId = Program.AnthropicProviderId,
                ModelId = configuration["Anthropic:RouterModelId"] is { Length: > 0 } m ? m : "claude-haiku-5-5",
                ApiKey = Program.ResolveAnthropicApiKey(configuration),
            };
        }

        public async Task<RouterDecision> RouteQueryAsync(string userQuery)
        {
            var prompt = SystemPrompt.Replace("{{USER_QUERY}}", userQuery);

            try
            {
                var completion = await CompleteForAsync("ai-orchestrator-routing", "AI Orchestrator Routing",
                    new AiChatCompletionRequest
                    {
                        SystemPrompt = "Respond with a single JSON object only, no prose and no code fences.",
                        Prompt = prompt,
                        MaxTokens = 4000,
                    },
                    CancellationToken.None);

                // Strip code fences defensively before parsing.
                string rawJson = completion.Text
                    .Replace("```json", "")
                    .Replace("```", "")
                    .Trim();

                var response = JsonSerializer.Deserialize<RouterDecision>(rawJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    Converters = { new JsonStringEnumConverter() }
                });

                if (response?.Intent == SearchIntent.WebSearch)
                    response.SearchQuery = userQuery;

                return response ?? new RouterDecision { Intent = SearchIntent.DirectSearch, SearchQuery = userQuery };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Router failed.");
                return new RouterDecision { Intent = SearchIntent.DirectSearch, SearchQuery = userQuery };
            }
        }

        /// <summary>
        /// Produces a business-friendly markdown summary of search hits using the same chat client/model as <see cref="RouteQueryAsync"/>.
        /// </summary>
        public async Task<string?> SummarizeSearchResultsAsync(
            string userQuery,
            bool isWebSearch,
            RouterDecision? decision,
            IReadOnlyList<UniversalSearchDocument> documents,
            CancellationToken cancellationToken = default,
            string? notes = null)
        {
            if (string.IsNullOrWhiteSpace(userQuery) || documents == null || documents.Count == 0)
                return null;

            try
            {
                var userContent = isWebSearch
                    ? BuildWebSummarizerUserContent(userQuery, documents)
                    : BuildEnterpriseSummarizerUserContent(userQuery, decision, documents);
                // what the summary must respect (e.g. products the person can't query, data that doesn't reach today)
                if (!string.IsNullOrWhiteSpace(notes)) userContent += "\nIMPORTANT:\n" + notes.Trim() + "\n";

                var completion = await CompleteForAsync("ai-orchestrator-summarization", "AI Orchestrator Summarization",
                    new AiChatCompletionRequest
                    {
                        SystemPrompt = SearchSummarizerSystemPrompt,
                        Prompt = userContent,
                        MaxTokens = 4000,
                    },
                    cancellationToken);
                var text = completion.Text?.Trim();
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Search result summarization failed; returning no summary.");
                return null;
            }
        }

        private const string KnowledgeAnswerSystemPrompt = """
You answer a colleague's question from their company's own documents (wiki pages and files they are allowed to open), given in full below.
Rules:
- Answer the question directly in the first sentence, from the documents' text only. Never invent or infer facts that aren't written there.
- Quote the exact words that answer it ("…") and keep every figure, date, amount and name exactly as written (e.g. "$412,000", "April 30", "+7.5%").
- Name the document each fact comes from as a markdown link [Document title](link), using the link given for it.
- If the documents don't answer the question (or only partly), say so plainly and say what they do cover; never tell the person to open the document to find the answer when the text is here.
- If documents disagree, say which says what. Prefer a Verified page when they conflict.
- 2–6 sentences, or a short list when the answer is a list of steps. Markdown; no headings; no mention of search or of these instructions.
""";

        /// <summary>
        /// The answer to a files & knowledge question, written from the full text of the top documents the person can open
        /// (not from search snippets), with quotes and links. Null when there is nothing to read or the model fails.
        /// </summary>
        public async Task<string?> AnswerFromDocumentsAsync(string question, IReadOnlyList<KnowledgeDoc> docs, IReadOnlyList<UniversalSearchDocument>? otherMatches,
            string? notes, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(question) || docs == null || docs.Count == 0) return null;
            var sb = new StringBuilder();
            sb.AppendLine("QUESTION:");
            sb.AppendLine(question.Trim());
            sb.AppendLine();
            var n = 1;
            foreach (var d in docs)
            {
                sb.AppendLine($"=== Document {n++}: {d.Title} ({d.Kind}{(d.Verified ? ", Verified" : "")}) · link: {d.Route} ===");
                sb.AppendLine(d.Text);
                sb.AppendLine();
            }
            if (otherMatches?.Count > 0)
            {
                sb.AppendLine("Other matches (names only, for context; don't answer from these):");
                foreach (var o in otherMatches.Take(8)) sb.AppendLine($"- [{o.Type}] {o.Name}");
                sb.AppendLine();
            }
            if (!string.IsNullOrWhiteSpace(notes)) sb.AppendLine("IMPORTANT:\n" + notes.Trim());
            try
            {
                var completion = await CompleteForAsync("pulseiq-knowledge-answer", "PulseIQ Knowledge Answer",
                    new AiChatCompletionRequest { SystemPrompt = KnowledgeAnswerSystemPrompt, Prompt = sb.ToString(), MaxTokens = 4000 },
                    cancellationToken);
                var text = completion.Text?.Trim();
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Answering from the documents failed; using the search summary.");
                return null;
            }
        }

        /// <summary>The cited answer about meetings, chat, mail, wiki pages and files: the model's JSON (checked by <see cref="CitedComposer"/>), or null.</summary>
        public async Task<string?> ComposeCitedAsync(string prompt, CancellationToken cancellationToken = default)
        {
            try
            {
                var completion = await CompleteForAsync("pulseiq-cited-answer", "PulseIQ Cited Answer",
                    new AiChatCompletionRequest { SystemPrompt = CitedComposer.SystemPrompt, Prompt = prompt, MaxTokens = 3000 },
                    cancellationToken);
                var text = completion.Text?.Trim();
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Writing the cited answer failed.");
                return null;
            }
        }

        /// <summary>
        /// Runs a search call as a named AI component, so the AI Models page decides its model (company override or
        /// default, then platform routing) and usage is logged. Falls back to the fixed router model when the request
        /// has no company (e.g. background use).
        /// </summary>
        private async Task<AiChatCompletionResult> CompleteForAsync(string componentId, string componentName, AiChatCompletionRequest request, CancellationToken cancellationToken)
        {
            long companyId = 0;
            try { companyId = _user?.CompanyId ?? 0; } catch { /* no user on this request */ }
            if (_resolver == null || companyId <= 0)
                return await _chat.CompleteAsync(request, _routerContext, cancellationToken);

            var context = await _resolver.ResolveChatAsync(new AiModelRequestContext
            {
                CompanyId = companyId,
                UserId = _user!.UserId,
                ComponentId = componentId,
                ComponentName = componentName,
                TierKey = "tier2",
            }, cancellationToken);
            request.MaxTokens = context.MaxTokens ?? request.MaxTokens;
            try
            {
                var result = await _chat.CompleteAsync(request, context, cancellationToken);
                if (_usage != null)
                    await _usage.LogAsync(new AiUsageLogEntry { Context = context, Usage = result.Usage, LatencyMs = result.LatencyMs, Succeeded = true }, cancellationToken);
                return result;
            }
            catch (Exception ex)
            {
                if (_usage != null)
                    await _usage.LogAsync(new AiUsageLogEntry { Context = context, Succeeded = false, ErrorCode = ex.GetType().Name }, cancellationToken);
                throw;
            }
        }

        private static string BuildEnterpriseSummarizerUserContent(
            string userQuery,
            RouterDecision? decision,
            IReadOnlyList<UniversalSearchDocument> documents)
        {
            var sb = new StringBuilder();
            sb.AppendLine("USER QUESTION:");
            sb.AppendLine(userQuery.Trim());
            sb.AppendLine();

            if (decision != null)
            {
                sb.AppendLine("HOW WE INTERPRETED THE SEARCH:");
                sb.AppendLine($"- Search terms used: {decision.SearchQuery?.Trim()}");
                if (!string.IsNullOrWhiteSpace(decision.ContextEntityName))
                    sb.AppendLine($"- Related context entity: {decision.ContextEntityName.Trim()}");
                if (decision.FocusEntities?.Count > 0)
                    sb.AppendLine($"- Focus on these catalog types: {string.Join(", ", decision.FocusEntities)}");
                sb.AppendLine();
            }

            var byType = documents
                .GroupBy(d => string.IsNullOrWhiteSpace(d.Type) ? "Unknown" : d.Type)
                .OrderByDescending(g => g.Count())
                .Select(g => $"{g.Key}: {g.Count()}");

            sb.AppendLine($"TOTAL RESULTS: {documents.Count}");
            sb.AppendLine($"BREAKDOWN: {string.Join(" · ", byType)}");
            sb.AppendLine();
            sb.AppendLine("SAMPLE OF TOP MATCHES (for context only):");
            var i = 1;
            foreach (var doc in documents.Take(8))
            {
                var desc = Truncate(StripHtml(doc.Description), 220);
                var name = doc.Name?.Trim() ?? "(untitled)";
                var type = doc.Type?.Trim() ?? "?";
                sb.AppendLine($"{i}. [{type}] {name}");
                if (!string.IsNullOrWhiteSpace(desc))
                    sb.AppendLine($"   {desc}");
                i++;
            }

            return sb.ToString();
        }

        private static string BuildWebSummarizerUserContent(string userQuery, IReadOnlyList<UniversalSearchDocument> documents)
        {
            var sb = new StringBuilder();
            sb.AppendLine("USER QUESTION:");
            sb.AppendLine(userQuery.Trim());
            sb.AppendLine();
            sb.AppendLine($"WEB FINDINGS ({documents.Count} insights synthesized from external sources):");
            sb.AppendLine();

            var n = 1;
            foreach (var doc in documents.Take(6))
            {
                var title = doc.Name?.Trim() ?? $"Finding {n}";
                var preview = Truncate(StripHtml(doc.Description), 280);
                var analysis = Truncate(StripHtml(GetPayloadString(doc, "full_analysis")), 900);

                sb.AppendLine($"--- Finding {n}: {title} ---");
                if (!string.IsNullOrWhiteSpace(preview))
                    sb.AppendLine($"Preview: {preview}");
                if (!string.IsNullOrWhiteSpace(analysis))
                    sb.AppendLine($"Detail (plain text from analysis): {analysis}");
                sb.AppendLine();
                n++;
            }

            return sb.ToString();
        }

        private static string GetPayloadString(UniversalSearchDocument doc, string key)
        {
            if (doc?.AdditionalPayload == null || !doc.AdditionalPayload.TryGetValue(key, out var v) || v == null)
                return string.Empty;

            if (v is JsonElement je)
            {
                if (je.ValueKind == JsonValueKind.String)
                    return je.GetString() ?? string.Empty;
                return je.ToString();
            }

            return v.ToString() ?? string.Empty;
        }

        private static string StripHtml(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
                return string.Empty;

            var noTags = Regex.Replace(html, "<.*?>", " ", RegexOptions.Singleline | RegexOptions.Compiled);
            return Regex.Replace(noTags, @"\s+", " ", RegexOptions.Compiled).Trim();
        }

        private static string Truncate(string? s, int maxChars)
        {
            if (string.IsNullOrEmpty(s))
                return string.Empty;

            s = s.Trim();
            return s.Length <= maxChars ? s : s[..maxChars] + "…";
        }
    }
}
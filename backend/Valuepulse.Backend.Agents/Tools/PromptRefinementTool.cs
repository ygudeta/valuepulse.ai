using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.Graph.DTO;

namespace Valuepulse.Backend.Agents.Tools
{
    // --- RESPONSE DTO ---
    public class RefinedAnalyticBrief
    {
        [JsonPropertyName("title")]
        public string Title { get; set; }

        private List<string> _notes = new List<string>();

        /// <summary>Short notes shown to the user ("notes"; older prompts returned "thinking_process").</summary>
        [JsonPropertyName("notes")]
        public List<string> ThinkingProcess
        {
            get => _notes.Count > 0 ? _notes : (LegacyNotes ?? _notes);
            set => _notes = value ?? new List<string>();
        }

        [JsonPropertyName("thinking_process")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? LegacyNotes { get; set; }

        [JsonPropertyName("intent")]
        public string Intent { get; set; }

        [JsonPropertyName("primary_metric")]
        public string PrimaryMetric { get; set; }

        [JsonPropertyName("dimensions")]
        public List<string> Dimensions { get; set; } = new List<string>();

        [JsonPropertyName("time_horizon")]
        public string TimeHorizon { get; set; }

        [JsonPropertyName("filters")]
        public List<string> Filters { get; set; } = new List<string>();

        [JsonPropertyName("strategic_narrative")]
        public string StrategicNarrative { get; set; }

        /// <summary>One plain sentence: what the dashboard helps the reader decide or watch.</summary>
        [JsonPropertyName("goal")]
        public string Goal { get; set; }

        /// <summary>Who it is for, when the request says or implies it (e.g. "Flight Ops Manager").</summary>
        [JsonPropertyName("audience")]
        public string Audience { get; set; }

        /// <summary>Choices the model made that the user did not state, in plain language.</summary>
        [JsonPropertyName("assumptions")]
        public List<string> Assumptions { get; set; } = new List<string>();
    }

    public class PromptRefinementTool : ITool
    {
        public string Name => "prompt_refinement_tool";
        public string Description => "Translates user requests into a structured Analytic Brief JSON, strictly mapped to available metadata.";
        public string GetParametersSchema() => @"{ ""user_request"": ""The raw user input."" }";

        private readonly OpenAIService _openAIService;
        private readonly ILogger<PromptRefinementTool> _logger;

        public PromptRefinementTool(OpenAIService openAIService, ILogger<PromptRefinementTool> logger)
        {
            _openAIService = openAIService;
            _logger = logger;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userRequest = parameters.ContainsKey("user_request") ? parameters["user_request"]?.ToString() ?? "" : "";

            // 1. Prepare Schema (Safe Construction)
            // We handle mixed pipelines where some views have profiles (Physical) and some don't (Virtual).
            var viewsWithProfiles = context.SemanticViews.Select(view => new SemanticViewWithProfilesDto
            {
                View = view,
                Profiles = context.ScopedMetadata?
                    .FirstOrDefault(t => t.TableVertex.Key == view.TableId)?
                    .ColumnsWithProfiles?.Where(c => c?.Profile != null).Select(c => c.Profile).ToList()
                    ?? new List<ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex>()
            }).ToList();

            // 2. Generate Yaml using Dataset Registry for Friendly Names
            var richSchemaYaml = SemanticModelMapper.ToSemanticModelYaml(viewsWithProfiles, context.Datasets);

            // 3. The "Strict Mapper" Prompt (Updated for Mixed Pipelines)
            var prompt = $@"
                You are a Semantic Validator & Strategist. 
                Your goal is to map the User Request to the Schema strictly.

                # DATASETS & SEMANTICS
                {richSchemaYaml}

                {context.BusinessVocabulary ?? context.BusinessContext ?? ""}

                # RAW USER REQUEST
                ""{userRequest}""

                # CRITICAL: HALLUCINATION PREVENTION RULES
                1. **Strict ID Matching:** The `primary_metric` and `dimensions` in your output MUST MATCH the `id` of a Measure or Dimension in the schema above.
                2. **Dataset Awareness:** 
                   - The schema may contain multiple datasets (Physical Tables or Virtual Queries).
                   - If the user refers to ""Q3 Analysis"" (a Virtual Query), prefer dimensions/metrics from that dataset.
                   - If no specific dataset is implied, choose the most relevant one based on available metrics.
                3. **Virtual Queries:** If mapping to a 'Virtual Query', treat its dimensions as pre-calculated columns.
                4. **No Invention:** If a metric is not found, do not invent it. Look for component parts or proxies and explain in `strategic_narrative`.
                5. **Business Language First:** If the request matches a business metric (a measure with `business_metric: true`, or one listed under BUSINESS CONTEXT), set `primary_metric` to that measure id and use the business name in the title and narrative. Apply the business rules when you read the request (e.g. what ""on time"" or ""disrupted"" means).

                # NEVER INVENT SCOPE
                - `time_horizon`: only a period the user stated. If none was stated, return null (the dashboard then uses all available data). Never default to ""last 30 days"" or similar.
                - `filters`: only restrictions the user asked for in their own words. Business rules describe meanings and units; they never become filters (do not exclude test, synthetic or any other records because a rule mentions them).
                - Put every choice the user did not state in `assumptions`, in plain business language (e.g. ""No metric was named, so On-Time Performance leads as the core reliability KPI"").

                # INSTRUCTIONS
                0. **Goal & audience:** `goal` is one plain sentence a business reader would agree with (no column names, no ids). `audience` is the role if the request names or implies one, else null.
                1. **Title:** Generate a short, concise Dashboard Title (Max 6 words).
                2. **Mapping notes:** 2-5 short notes for the user on how their words map to the data (e.g. ""'Sales' = Revenue in the Global Sales dataset""). These are shown in the app; state decisions, not your reasoning.
                3. **Intent Extraction:** Trend, Comparison, Distribution, or Relationship?
                4. **Time Horizon:** Extract explicit dates or relative time (e.g., ""Last 12 Months"").
                5. **Filter Scope:** Extract specific filters (e.g., ""Region = 'North'"").

                # OUTPUT FORMAT (JSON ONLY)
                {{
                   ""title"": ""Revenue Performance Trends"",
                   ""notes"": [
                      ""Intent: trend analysis."",
                      ""'Sales' = Revenue in the Global Sales dataset."",
                      ""Time window: last year.""
                   ],
                   ""intent"": ""Trend Analysis"", 
                   ""primary_metric"": ""Revenue"",  <-- MUST exist in Schema Measures
                   ""dimensions"": [ ""Region"", ""Order Date"" ], <-- MUST exist in Schema Dimensions
                   ""time_horizon"": ""Last 12 Months"", 
                   ""filters"": [],
                   ""strategic_narrative"": ""User asked for Profit. 'Profit' metric not found, so analyzing 'Revenue' and 'Cost' separately."",
                   ""goal"": ""See where revenue is growing or slipping by region over the last year"",
                   ""audience"": ""Regional sales leads"",
                   ""assumptions"": [ ""Profit isn't defined in your business metrics, so revenue and cost are shown side by side"" ]
                }}
            ";

            _logger.LogInformation("Refining user request with strict semantic mapping...");

            // 4. Execute
            var response = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = context.TenantId,
                UserId = context.UserId,
                SessionId = context.SessionId,
                ThreadId = context.ThreadId,
                ComponentId = "prompt-refinement-tool",
                ComponentName = "Prompt Refinement Tool",
                TierKey = "tier2"
            });
            return ExtractJsonBlock(response);
        }

        // Helper to handle markdown blocks safely
        private RefinedAnalyticBrief ExtractJsonBlock(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new RefinedAnalyticBrief();
            var clean = raw.Trim();
            if (clean.StartsWith("```json")) clean = clean.Substring(7);
            else if (clean.StartsWith("```")) clean = clean.Substring(3);

            if (clean.EndsWith("```")) clean = clean.Substring(0, clean.Length - 3);

            // Extra safety: find brackets
            int start = clean.IndexOf('{');
            int end = clean.LastIndexOf('}');
            if (start >= 0 && end > start) clean = clean.Substring(start, end - start + 1);

            clean = clean.Trim();

            try
            {
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip
                };
                return JsonSerializer.Deserialize<RefinedAnalyticBrief>(clean, options) ?? new RefinedAnalyticBrief();
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Failed to deserialize RefinedAnalyticBrief");
                return new RefinedAnalyticBrief { Intent = "Parsing Error", StrategicNarrative = ex.Message };
            }
        }
    }
}
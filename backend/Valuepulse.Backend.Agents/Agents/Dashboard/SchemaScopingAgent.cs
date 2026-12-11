using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace Valuepulse.Backend.Agents.Agents.Dashboard
{
    // =========================================================================
    // OUTPUT CONTRACTS
    // =========================================================================

    /// <summary>
    /// Semantically enriched signals extracted from the user's analytic brief.
    /// Produced by the LLM — richer than anything keyword lists can provide.
    /// </summary>
    public class IntentSignals
    {
        /// <summary>
        /// Canonical business concept tokens, synonym-expanded by the LLM.
        /// e.g. "burn rate" → ["expense", "cost", "burn_rate"]
        /// These drive keyword scoring against measure/dimension names.
        /// </summary>
        public List<string> KeyTokens { get; set; } = new();

        /// <summary>Raw intent text — used for dense vector embedding in Qdrant search.</summary>
        public string RawIntentText { get; set; }

        public bool RequiresTimeDimension { get; set; }
        public bool RequiresAggregation { get; set; }

        /// <summary>
        /// True when the user wants a geographic map or coordinate-based plot (lat/long, GPS, pins on a map).
        /// Drives column pruning so latitude/longitude survive token-based pruning.
        /// </summary>
        public bool RequiresGeoMap { get; set; }

        /// <summary>"day" | "week" | "month" | "quarter" | "year" | null</summary>
        public string TimeGranularity { get; set; }

        public long TenantId { get; set; }

        /// <summary>True = LLM extraction succeeded. False = basic tokenization fallback used.</summary>
        public bool IsModelExtracted { get; set; }
    }

    /// <summary>
    /// A single table selected by the scoping agent, columns already pruned
    /// to only what the intent needs.
    /// </summary>
    public class ScopedTable
    {
        public string TableId { get; set; }

        /// <summary>Physical SQL name from Provenance.SourceTable.</summary>
        public string PhysicalName { get; set; }

        public string Label { get; set; }

        /// <summary>
        /// "One row per Sales Order Line Item" — injected verbatim into the LLM prompt
        /// to prevent fan-trap aggregation errors.
        /// </summary>
        public string RowGranularity { get; set; }

        /// <summary>Composite key columns — ensures correct GROUP BY grains.</summary>
        public List<string> UniqueKey { get; set; } = new();

        /// <summary>Valid measures relevant to the intent. Never empty after safety fallback.</summary>
        public List<Measure> PrunedMeasures { get; set; } = new();

        /// <summary>Dimensions relevant to the intent + UniqueKey dims always included.</summary>
        public List<Dimension> PrunedDimensions { get; set; } = new();

        /// <summary>All column names of the table, used to repair column names written as single-quoted text.</summary>
        public List<string> ColumnNames { get; set; } = new();
    }

    /// <summary>
    /// A pre-validated join path. JoinExpression is copied verbatim from the
    /// relationship graph — the LLM must never invent or modify it.
    /// </summary>
    public class ValidatedJoinPath
    {
        public string FromTableId { get; set; }
        public string ToTableId { get; set; }

        /// <summary>Copied verbatim from Relationship.JoinExpression.</summary>
        public string JoinExpression { get; set; }

        public string Cardinality { get; set; }
        public double OverlapScore { get; set; }

        /// <summary>INNER for verified FK joins, LEFT for inferred joins.</summary>
        public string JoinType { get; set; }
    }

    /// <summary>
    /// The complete output of the Schema Scoping Agent.
    /// Everything downstream operates exclusively within this envelope.
    /// </summary>
    public class ScopedContext
    {
        /// <summary>Max 4 tables, already column-pruned.</summary>
        public List<ScopedTable> SelectedTables { get; set; } = new();

        /// <summary>Only joins sourced from the relationship graph — no LLM inference.</summary>
        public List<ValidatedJoinPath> ValidJoinPaths { get; set; } = new();

        public bool IsFeasible { get; set; } = true;

        /// <summary>Surfaced to the user when IsFeasible = false.</summary>
        public string FeasibilityReason { get; set; }

        /// <summary>Why specific tables were excluded — for debugging and telemetry.</summary>
        public List<string> ExclusionReasons { get; set; } = new();

        public ScopingStrategy StrategyUsed { get; set; }

        /// <summary>Enriched intent — passed downstream for telemetry and prompt building.</summary>
        public IntentSignals Intent { get; set; }
    }

    public enum ScopingStrategy
    {
        KeywordOnly,
        KeywordThenVector,
        HybridTiebreak,
        /// <summary>LLM chose table_id + measure/dimension ids from grouped catalog (see <see cref="SchemaScopingAgent.ExecuteWithLlmCatalogSelectionAsync"/>).</summary>
        LlmCatalogSelection,
        Failed
    }

    // =========================================================================
    // INTERNAL: LLM RESPONSE SCHEMA
    // =========================================================================

    internal class IntentExtractionResult
    {
        [JsonPropertyName("keyTokens")]
        public List<string> KeyTokens { get; set; } = new();

        [JsonPropertyName("requiresTime")]
        public bool RequiresTime { get; set; }

        [JsonPropertyName("requiresAggregation")]
        public bool RequiresAggregation { get; set; }

        [JsonPropertyName("timeGranularity")]
        public string TimeGranularity { get; set; }

        [JsonPropertyName("requiresGeoMap")]
        public bool RequiresGeoMap { get; set; }
    }

    // LLM catalog selection (grouped by table) — single response: selections + intent (no second LLM call)
    internal class LlmCatalogSelectionResult
    {
        [JsonPropertyName("selections")]
        public List<LlmTableSelection> Selections { get; set; } = new();

        [JsonPropertyName("requiresTime")]
        public bool RequiresTime { get; set; }

        [JsonPropertyName("requiresAggregation")]
        public bool RequiresAggregation { get; set; }

        [JsonPropertyName("requiresGeoMap")]
        public bool RequiresGeoMap { get; set; }

        [JsonPropertyName("timeGranularity")]
        public string TimeGranularity { get; set; }

        /// <summary>Optional; used for telemetry. May be empty.</summary>
        [JsonPropertyName("keyTokens")]
        public List<string> KeyTokens { get; set; }
    }

    internal class LlmTableSelection
    {
        [JsonPropertyName("tableId")]
        public string TableId { get; set; }

        [JsonPropertyName("measures")]
        public List<string> Measures { get; set; } = new();

        [JsonPropertyName("dimensions")]
        public List<string> Dimensions { get; set; } = new();
    }

    // =========================================================================
    // SCHEMA SCOPING AGENT
    // =========================================================================

    /// <summary>
    /// Single-responsibility agent that narrows the full semantic schema to the
    /// minimal set of tables, columns, and joins the LLM is allowed to see.
    ///
    /// Pipeline (all within one ExecuteAsync call):
    ///
    ///   1. LLM intent extraction  — uses OpenAIService (same as DashboardSuggestionTool)
    ///      Produces synonym-expanded KeyTokens from the refined analytic brief.
    ///      Falls back to basic tokenization if the model call fails.
    ///
    ///   2. Keyword scoring  — deterministic, free, fast
    ///      Scores every SemanticViewVertex against the enriched tokens.
    ///      Matches on measure names/labels/synonyms and dimension names/labels/synonyms.
    ///
    ///   3. Qdrant vector fallback  — only fires when keyword scoring finds nothing
    ///      Searches Table-type documents, matches results back to SemanticViews by TableId.
    ///      Uses AzureOpenAIEmbeddingService (same instance already in DI).
    ///
    ///   4. Graph walk  — BFS from anchors through the relationship graph
    ///      Only expands on Verified or high-overlap (>=0.80) joins, never ManyToMany.
    ///      Hard cap at 4 tables. All join expressions are verbatim from the graph.
    ///
    ///   5. Capability gate  — fails fast before the LLM sees anything
    ///      Blocks structurally impossible queries (time needed but no date dim, etc.)
    ///
    ///   6. Column pruning  — only relevant measures and dimensions survive
    ///      Safety fallback: if pruning leaves zero measures, all valid measures are restored.
    ///
    ///   7. ScopedSchemaYaml  — built by BuildScopedYaml(ctx)
    ///      Replaces SemanticModelMapper.ToSemanticModelYaml in downstream prompts.
    ///
    /// The LLM is called exactly once (step 1). Everything else is deterministic.
    ///
    /// DashboardAgent integration:
    ///   After PromptRefinementTool, before DashboardSuggestionTool:
    ///
    ///     var scopedCtx = await _schemaScopingAgent.ExecuteAsync(
    ///         refinedJsonForNextStep, context.TenantId, context.SemanticViews);
    ///
    ///     if (!scopedCtx.IsFeasible) { ... return error ... }
    ///
    ///     var scopedYaml = SchemaScopingAgent.BuildScopedYaml(scopedCtx);
    ///     // pass scopedYaml into GenerateStrategyPrompt instead of the full schema
    /// </summary>
    public class SchemaScopingAgent
    {
        // ── Thresholds ───────────────────────────────────────────────────────
        private const int MaxSelectedTables = 4;
        private const int MaxAnchors = 2;
        private const double MinOverlapScore = 0.80;
        private const float MinVectorScore = 0.60f;
        private const ulong VectorSearchLimit = 6;
        private const string MetadataCollection = "metadata_collection";

        // ── Keyword score weights ────────────────────────────────────────────
        private const int W_LabelDesc = 3;
        private const int W_Measure = 2;
        private const int W_Dimension = 2;
        private const int W_Synonym = 1;
        private const int W_Relationship = 1;
        private const int W_TimeBonus = 2;

        // ── Dependencies — same services already registered in DI ────────────
        private readonly OpenAIService _openAIService;
        private readonly QdrantVectorService _qdrant;
        private readonly AzureOpenAIEmbeddingService _embeddingService;
        private readonly ILogger<SchemaScopingAgent> _logger;

        // ── Intent extraction prompt ─────────────────────────────────────────
        // Kept here alongside the agent that uses it — no separate service needed.
        private const string IntentPrompt = @"
You are an Intent Analyzer for a business analytics platform.
Analyze the USER QUERY and return ONLY valid JSON. No markdown. No explanations.

JSON schema:
{
  ""keyTokens"": string[],
  ""requiresTime"": boolean,
  ""requiresAggregation"": boolean,
  ""timeGranularity"": ""day"" | ""week"" | ""month"" | ""quarter"" | ""year"" | null,
  ""requiresGeoMap"": boolean
}

RULES:

1. keyTokens:
   - Extract core business concepts the user wants to analyze.
   - Normalize synonyms to canonical forms:
     ""burn rate""   → [""expense"", ""cost"", ""burn_rate""]
     ""headcount""   → [""employee"", ""headcount"", ""staff""]
     ""churn""       → [""churn"", ""cancellation"", ""attrition""]
     ""revenue""     → [""revenue"", ""sales"", ""amount""]
     ""conversion""  → [""conversion"", ""conversion_rate"", ""lead""]
   - Include dimension concepts the user wants to slice by: region, product, category, team, channel.
   - Exclude stop words and structural words: show, give, chart, display, list, create, build.
   - When requiresGeoMap is true, also include geo-related tokens among your 3–8 tokens: geo, map, geographic, location, coordinates, latitude, longitude (only those that fit the user wording).
   - Return 3 to 8 tokens. Never return an empty array.

2. requiresTime:
   - true if the query mentions trends, periods, dates, or time comparisons.
   - Trigger words: over time, monthly, last quarter, YTD, MTD, trend, since, between, daily, weekly.

3. requiresAggregation:
   - true if the query asks for totals, averages, counts, rankings, or ratios.

4. timeGranularity:
   - Set only when requiresTime is true.
   - daily → day | weekly → week | monthly → month | quarterly / Q1 / Q2 → quarter | yearly / annual → year.
   - null if time is required but granularity is not specified.

5. requiresGeoMap:
   - true if the user wants a geographic map, map visualization, pins on a map, lat/long or GPS plot, globe, choropleth of points, ""where things are on a map"", or similar.
   - Trigger phrases: geo map, on a map, geographic visualization, latitude and longitude, coordinates, plot locations, pin on map.
   - false for generic ""chart"" or ""bar"" requests with no geographic meaning.

--- USER QUERY ---
{{USER_QUERY}}
";

        private const string LlmCatalogSelectionPrompt = @"
You are a semantic schema selector for business analytics.
You MUST choose only tables, measures, and dimensions that appear in the CATALOG below.
Join conditions are authoritative in the catalog — you do not invent joins.

Return ONLY valid JSON. No markdown. No explanations.

JSON schema:
{
  ""selections"": [
    {
      ""tableId"": ""<exact table_id from catalog>"",
      ""measures"": [""<exact measure id from that table>"", ""...""],
      ""dimensions"": [""<exact dimension id from that table>"", ""...""]
    }
  ],
  ""requiresTime"": boolean,
  ""requiresAggregation"": boolean,
  ""requiresGeoMap"": boolean,
  ""timeGranularity"": ""day"" | ""week"" | ""month"" | ""quarter"" | ""year"" | null,
  ""keyTokens"": string[]
}

SELECTION RULES:
1. Include 1 to 4 tables in ""selections"" (inclusion order is the user's priority).
2. Every ""tableId"", measure string, and dimension string MUST be copied EXACTLY from the catalog (same spelling/casing as listed under that table).
3. Include all dimensions needed to slice/filter/group and all measures needed for metrics.
4. If requiresGeoMap is true OR the user asks for a map / geographic plot / pins / coordinates, you MUST include latitude and longitude (or equivalent) dimension ids from the catalog for each relevant table that lists them.
5. If a table has no suitable measure for the question, you may list an empty ""measures"" array — the system may still expose default measures.
6. Ignore tables that are irrelevant to the user query.
7. ""keyTokens"": 3–8 short business tokens from the query (optional, for logging). Exclude filler words like show, give, chart.

INTENT FLAGS (same response — required booleans):
- requiresTime: true if trends, periods, dates, time comparisons (monthly, YTD, trend, over time, etc.).
- requiresAggregation: true if totals, averages, counts, rankings, revenue, amounts, ratios.
- requiresGeoMap: true for map, geo map, geographic visualization, plot on map, lat/long, GPS, coordinates, choropleth.
- timeGranularity: set only when requiresTime is true (day/week/month/quarter/year), else null.

--- CATALOG (grouped by table; relationships show how tables connect) ---
{{CATALOG}}

--- USER QUERY ---
{{USER_QUERY}}
";

        public SchemaScopingAgent(
            OpenAIService openAIService,
            QdrantVectorService qdrant,
            AzureOpenAIEmbeddingService embeddingService,
            ILogger<SchemaScopingAgent> logger)
        {
            _openAIService = openAIService;
            _qdrant = qdrant;
            _embeddingService = embeddingService;
            _logger = logger;
        }

        // =========================================================================
        // ENTRY POINT
        // =========================================================================

        public async Task<ScopedContext> ExecuteAsync(
     string refinedBriefText,
     long tenantId,
     IReadOnlyList<SemanticViewVertex> views,
     List<TableEmbeddingDto> scopedMetadata = null)  
        {
            if (string.IsNullOrWhiteSpace(refinedBriefText))
                return Infeasible("No intent text provided to the scoping agent.", ScopingStrategy.Failed);

            if (views == null || !views.Any())
                return Infeasible("No semantic views are loaded in the current context.", ScopingStrategy.Failed);

            // ── Step 1: LLM intent extraction ────────────────────────────────
            var intent = await ExtractIntentAsync(refinedBriefText, tenantId);

            // ── Step 2: Keyword scoring ──────────────────────────────────────
            var scored = views
                .Select(v => (View: v, Score: ScoreView(v, intent)))
                .OrderByDescending(x => x.Score)
                .ToList();

            var topScore = scored.FirstOrDefault().Score;
            var anchors = scored
                .Where(x => x.Score > 0)
                .Take(MaxAnchors)
                .Select(x => x.View)
                .ToList();

            var strategy = ScopingStrategy.KeywordOnly;

            // ── Step 3a: Vector fallback — keyword found nothing ──────────────
            if (!anchors.Any())
            {
                _logger.LogWarning(
                    "SchemaScopingAgent: keyword scoring found no anchors. Falling back to vector search. Intent: [{Intent}]",
                    intent.RawIntentText);

                strategy = ScopingStrategy.KeywordThenVector;
                var vectorIds = await VectorSearchAsync(intent);

                if (!vectorIds.Any())
                    return Infeasible(
                        "No data tables matched your query. Try using specific metric or dimension names from your schema.",
                        ScopingStrategy.Failed, intent);

                anchors = views
                    .Where(v => vectorIds.Any(id =>
                        string.Equals(v.TableId, id, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(v.Label, id, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(v.Provenance?.SourceTable, id, StringComparison.OrdinalIgnoreCase)))
                    .Take(MaxAnchors)
                    .ToList();

                if (!anchors.Any())
                    return Infeasible(
                        "Vector search identified candidate tables but they are not present in the loaded semantic views.",
                        ScopingStrategy.Failed, intent);
            }
            // ── Step 3b: Vector tiebreak — multiple tables share the top score ─
            else if (scored.Count(x => x.Score == topScore) > 1)
            {
                strategy = ScopingStrategy.HybridTiebreak;
                anchors = await TiebreakWithVectorAsync(anchors, intent);
            }

            // ── Step 4: Graph walk ────────────────────────────────────────────
            var (selectedViews, joinPaths, exclusions) = ExpandViaGraph(anchors, views);

            // ── Step 5: Capability gate ───────────────────────────────────────
            var (passed, gateReason) = CheckCapabilityGates(intent, selectedViews);
            if (!passed)
                return Infeasible(gateReason, strategy, intent, exclusions);


            // ── Step 6: Column pruning ────────────────────────────────────────────────
            var scopedTables = selectedViews
                                         .Select(v => PruneColumns(v, intent, scopedMetadata, joinPaths))
                                         .ToList();

            // Safety: if pruning left a table with zero measures, restore all valid ones
            foreach (var st in scopedTables)
            {
                if (!st.PrunedMeasures.Any())
                {
                    var view = views.First(v => v.TableId == st.TableId);
                    st.PrunedMeasures = view.Measures.Where(m => m.IsValid).ToList();
                }
            }

            _logger.LogInformation(
                "SchemaScopingAgent: scoped to {Count} tables via {Strategy}. Tables: [{Tables}]",
                scopedTables.Count, strategy,
                string.Join(", ", scopedTables.Select(t => t.Label)));

            return new ScopedContext
            {
                SelectedTables = scopedTables,
                ValidJoinPaths = joinPaths,
                ExclusionReasons = exclusions,
                IsFeasible = true,
                StrategyUsed = strategy,
                Intent = intent
            };
        }

        /// <summary>
        /// Schema scoping via a <b>single</b> LLM call: catalog (tables/measures/dimensions + relationships) and
        /// intent flags (<c>requiresTime</c>, <c>requiresGeoMap</c>, etc.) in one JSON response — no separate intent LLM.
        /// Deterministic heuristics on the user text OR with model flags for geo/time/aggregation.
        /// On parse/validation failure, falls back to <see cref="ExecuteAsync"/>.
        /// </summary>
        public async Task<ScopedContext> ExecuteWithLlmCatalogSelectionAsync(
            string refinedBriefText,
            long tenantId,
            IReadOnlyList<SemanticViewVertex> views,
            List<TableEmbeddingDto> scopedMetadata = null)
        {
            if (string.IsNullOrWhiteSpace(refinedBriefText))
                return Infeasible("No intent text provided to the scoping agent.", ScopingStrategy.Failed);

            if (views == null || !views.Any())
                return Infeasible("No semantic views are loaded in the current context.", ScopingStrategy.Failed);

            try
            {
                var catalog = BuildSemanticCatalogText(views);
                var prompt = LlmCatalogSelectionPrompt
                    .Replace("{{CATALOG}}", catalog)
                    .Replace("{{USER_QUERY}}", refinedBriefText);

                var raw = await _openAIService.GetChatCompletionForComponentAsync(prompt, "schema-scoping-agent");
                var clean = raw
                    .Replace("```json", "", StringComparison.OrdinalIgnoreCase)
                    .Replace("```", "")
                    .Trim();

                var start = clean.IndexOf('{');
                if (start > 0) clean = clean[start..];

                var selection = JsonSerializer.Deserialize<LlmCatalogSelectionResult>(
                    clean,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (selection?.Selections == null || !selection.Selections.Any())
                {
                    _logger.LogWarning("SchemaScopingAgent LlmCatalogSelection: empty selections — falling back to keyword scoping.");
                    return await ExecuteAsync(refinedBriefText, tenantId, views, scopedMetadata);
                }

                var intent = BuildIntentSignalsFromCatalogResult(selection, refinedBriefText, tenantId);

                var ctx = TryBuildScopedContextFromLlmSelection(selection, intent, views, scopedMetadata);
                if (ctx == null)
                {
                    _logger.LogWarning("SchemaScopingAgent LlmCatalogSelection: validation failed — falling back to keyword scoping.");
                    return await ExecuteAsync(refinedBriefText, tenantId, views, scopedMetadata);
                }

                if (!ctx.IsFeasible)
                    return ctx;

                _logger.LogInformation(
                    "SchemaScopingAgent: LLM catalog selection — {Count} tables: [{Tables}]",
                    ctx.SelectedTables.Count,
                    string.Join(", ", ctx.SelectedTables.Select(t => t.TableId)));

                return ctx;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SchemaScopingAgent LlmCatalogSelection failed — falling back to keyword scoping.");
                return await ExecuteAsync(refinedBriefText, tenantId, views, scopedMetadata);
            }
        }

        /// <summary>
        /// Builds <see cref="IntentSignals"/> from the combined catalog JSON (no separate intent LLM).
        /// ORs model flags with the same deterministic heuristics used by <see cref="FallbackExtract"/> so
        /// geo map / time / aggregation are not missed when the model omits flags.
        /// </summary>
        private static IntentSignals BuildIntentSignalsFromCatalogResult(
            LlmCatalogSelectionResult catalog,
            string rawBrief,
            long tenantId)
        {
            var lower = rawBrief.ToLowerInvariant();

            var requiresTime = catalog.RequiresTime || DetectTimeIntent(lower);
            var requiresAgg = catalog.RequiresAggregation || DetectAggregationIntent(lower);
            var requiresGeo = catalog.RequiresGeoMap || DetectGeoMapIntent(lower);

            var keyTokens = catalog.KeyTokens?
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.ToLowerInvariant().Trim())
                .Where(t => t.Length > 1)
                .Distinct()
                .ToList() ?? new List<string>();

            return new IntentSignals
            {
                RawIntentText = rawBrief,
                TenantId = tenantId,
                IsModelExtracted = true,
                KeyTokens = keyTokens,
                RequiresTimeDimension = requiresTime,
                RequiresAggregation = requiresAgg,
                RequiresGeoMap = requiresGeo,
                TimeGranularity = catalog.TimeGranularity
            };
        }

        private static bool DetectTimeIntent(string lower)
        {
            if (string.IsNullOrEmpty(lower)) return false;
            return new[]
            {
                "date", "time", "month", "year", "quarter", "week", "day",
                "daily", "monthly", "trend", "ytd", "mtd", "last", "since", "between"
            }.Any(lower.Contains);
        }

        private static bool DetectAggregationIntent(string lower)
        {
            if (string.IsNullOrEmpty(lower)) return false;
            return new[]
            {
                "total", "sum", "count", "average", "avg", "revenue",
                "amount", "volume", "rate", "ratio", "top", "rank"
            }.Any(lower.Contains);
        }

        private string BuildSemanticCatalogText(IReadOnlyList<SemanticViewVertex> views)
        {
            var sb = new StringBuilder(8192);

            foreach (var v in views.OrderBy(x => x.TableId, StringComparer.OrdinalIgnoreCase))
            {
                sb.AppendLine($"table_id: {v.TableId}");
                if (!string.IsNullOrWhiteSpace(v.Label))
                    sb.AppendLine($"  label: \"{Sanitize(v.Label, 120)}\"");
                if (!string.IsNullOrWhiteSpace(v.RowGranularity))
                    sb.AppendLine($"  grain: \"{Sanitize(v.RowGranularity, 120)}\"");
                if (v.UniqueKey?.Any() == true)
                    sb.AppendLine($"  unique_key: [{string.Join(", ", v.UniqueKey)}]");

                sb.AppendLine("  measures (id):");
                foreach (var m in v.Measures.Where(x => x.IsValid).OrderBy(x => x.Name))
                    sb.AppendLine($"    - {m.Name}");

                sb.AppendLine("  dimensions (id):");
                foreach (var d in v.Dimensions.Where(x => x.IsValid).OrderBy(x => x.Name))
                    sb.AppendLine($"    - {d.Name}");

                sb.AppendLine("  relationships:");
                if (v.Relationships == null || !v.Relationships.Any())
                {
                    sb.AppendLine("    []");
                }
                else
                {
                    foreach (var r in v.Relationships)
                    {
                        sb.AppendLine($"    - name: \"{Sanitize(r.Name ?? "", 80)}\"");
                        sb.AppendLine($"      target_table_id: {r.TargetTableId}");
                        sb.AppendLine($"      cardinality: {r.Cardinality ?? "Unknown"}");
                        if (!string.IsNullOrWhiteSpace(r.Description))
                            sb.AppendLine($"      description: \"{Sanitize(r.Description, 120)}\"");
                        if (!string.IsNullOrWhiteSpace(r.JoinExpression))
                            sb.AppendLine($"      join_condition: \"{SqlValue(r.JoinExpression)}\"");
                    }
                }

                sb.AppendLine();
            }

            return sb.ToString();
        }

        private ScopedContext TryBuildScopedContextFromLlmSelection(
            LlmCatalogSelectionResult selection,
            IntentSignals intent,
            IReadOnlyList<SemanticViewVertex> allViews,
            List<TableEmbeddingDto> scopedMetadata)
        {
            var viewIndex = allViews.ToDictionary(v => v.TableId, StringComparer.OrdinalIgnoreCase);

            var orderedSelections = selection.Selections
                .Where(s => s != null && !string.IsNullOrWhiteSpace(s.TableId))
                .Take(MaxSelectedTables)
                .ToList();

            if (!orderedSelections.Any())
                return null;

            var tableIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in orderedSelections)
            {
                if (!viewIndex.ContainsKey(row.TableId))
                {
                    _logger.LogWarning("LlmCatalogSelection: unknown table_id {TableId} — aborting.", row.TableId);
                    return null;
                }

                if (!tableIds.Add(row.TableId))
                {
                    _logger.LogWarning("LlmCatalogSelection: duplicate table_id {TableId} — aborting.", row.TableId);
                    return null;
                }
            }

            var selectedViews = tableIds.Select(id => viewIndex[id]).ToList();
            var joinPaths = CollectJoinPathsForTableSubset(tableIds, allViews);

            var (passed, gateReason) = CheckCapabilityGates(intent, selectedViews);
            if (!passed)
                return new ScopedContext
                {
                    IsFeasible = false,
                    FeasibilityReason = gateReason,
                    StrategyUsed = ScopingStrategy.Failed,
                    Intent = intent
                };

            var scopedTables = selectedViews
                .Select(v =>
                {
                    var row = orderedSelections.First(r =>
                        string.Equals(r.TableId, v.TableId, StringComparison.OrdinalIgnoreCase));
                    return BuildScopedTableFromLlmRow(v, row, intent, scopedMetadata, joinPaths);
                })
                .ToList();

            foreach (var st in scopedTables)
            {
                if (!st.PrunedMeasures.Any())
                {
                    var view = viewIndex[st.TableId];
                    st.PrunedMeasures = view.Measures.Where(m => m.IsValid).ToList();
                }
            }

            return new ScopedContext
            {
                SelectedTables = scopedTables,
                ValidJoinPaths = joinPaths,
                ExclusionReasons = new List<string>(),
                IsFeasible = true,
                StrategyUsed = ScopingStrategy.LlmCatalogSelection,
                Intent = intent
            };
        }

        private ScopedTable BuildScopedTableFromLlmRow(
            SemanticViewVertex view,
            LlmTableSelection row,
            IntentSignals intent,
            List<TableEmbeddingDto> scopedMetadata,
            List<ValidatedJoinPath> joinPaths)
        {
            var measureWant = new HashSet<string>(
                row.Measures ?? new List<string>(),
                StringComparer.OrdinalIgnoreCase);
            var dimensionWant = new HashSet<string>(
                row.Dimensions ?? new List<string>(),
                StringComparer.OrdinalIgnoreCase);

            var uniqueKeySet = new HashSet<string>(
                view.UniqueKey ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            var requiredJoinColumns = ExtractJoinColumnsForTable(view.TableId, joinPaths);

            var profileLookup = scopedMetadata?
                .FirstOrDefault(t => string.Equals(t.TableVertex.Key, view.TableId, StringComparison.OrdinalIgnoreCase))?
                .ColumnsWithProfiles?
                .Where(c => c?.Profile != null)
                .ToDictionary(c => c.Column.Name, c => c.Profile, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, ColumnProfileSnapshotVertex>();

            var prunedMeasures = view.Measures
                .Where(m => m.IsValid && measureWant.Contains(m.Name))
                .ToList();

            var prunedDimensions = view.Dimensions
                .Where(d =>
                    uniqueKeySet.Contains(d.Name) ||
                    requiredJoinColumns.Contains(d.Name) ||
                    (intent.RequiresTimeDimension && d.IsTimeHierarchy) ||
                    (intent.RequiresGeoMap && IsGeoDimensionKeptForMap(d)) ||
                    dimensionWant.Contains(d.Name))
                .Select(d =>
                {
                    profileLookup.TryGetValue(d.Name, out var profile);
                    d.DerivationType = InferRole(d, profile);
                    return d;
                })
                .ToList();

            return new ScopedTable
            {
                TableId = view.TableId,
                PhysicalName = view.Provenance?.SourceTable ?? view.TableId,
                Label = view.Label,
                RowGranularity = view.RowGranularity,
                UniqueKey = view.UniqueKey ?? new List<string>(),
                PrunedMeasures = prunedMeasures,
                PrunedDimensions = prunedDimensions,
                ColumnNames = global::SemanticModelMapper.ColumnNamesOf(view)
            };
        }

        /// <summary>
        /// Join paths between tables in <paramref name="tableIds"/> using edges present on loaded views
        /// (same eligibility as graph walk: skip ManyToMany, require expression; verified or high-overlap).
        /// </summary>
        private List<ValidatedJoinPath> CollectJoinPathsForTableSubset(
            HashSet<string> tableIds,
            IReadOnlyList<SemanticViewVertex> allViews)
        {
            var joins = new List<ValidatedJoinPath>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var view in allViews.Where(v => tableIds.Contains(v.TableId)))
            {
                foreach (var rel in view.Relationships ?? Enumerable.Empty<Relationship>())
                {
                    if (!tableIds.Contains(rel.TargetTableId)) continue;
                    if (string.IsNullOrWhiteSpace(rel.JoinExpression)) continue;
                    if (string.Equals(rel.Cardinality, "ManyToMany", StringComparison.OrdinalIgnoreCase)) continue;

                    bool isVerified = string.Equals(rel.Confidence, "Verified", StringComparison.OrdinalIgnoreCase);
                    bool isHighQuality = rel.OverlapScore >= MinOverlapScore;
                    if (!isVerified && !isHighQuality) continue;

                    var a = view.TableId;
                    var b = rel.TargetTableId;
                    var edgeKey = string.CompareOrdinal(a, b) < 0 ? $"{a}|{b}" : $"{b}|{a}";
                    if (!seen.Add(edgeKey)) continue;

                    joins.Add(new ValidatedJoinPath
                    {
                        FromTableId = view.TableId,
                        ToTableId = rel.TargetTableId,
                        JoinExpression = rel.JoinExpression,
                        Cardinality = rel.Cardinality,
                        OverlapScore = rel.OverlapScore,
                        JoinType = isVerified ? "INNER" : "LEFT"
                    });
                }
            }

            return joins;
        }

        // =========================================================================
        // STEP 1 — LLM INTENT EXTRACTION
        // Uses OpenAIService.GetChatCompletionAsync — identical pattern to
        // DashboardSuggestionTool. Falls back to basic tokenization on failure.
        // =========================================================================

        private async Task<IntentSignals> ExtractIntentAsync(string text, long tenantId)
        {
            var signals = new IntentSignals { RawIntentText = text, TenantId = tenantId };

            try
            {
                var prompt = IntentPrompt.Replace("{{USER_QUERY}}", text);
                var raw = await _openAIService.GetChatCompletionForComponentAsync(prompt, "schema-scoping-agent");

                var clean = raw
                    .Replace("```json", "")
                    .Replace("```", "")
                    .Trim();

                // Isolate the JSON object in case the model adds preamble
                var start = clean.IndexOf('{');
                if (start > 0) clean = clean[start..];

                var result = JsonSerializer.Deserialize<IntentExtractionResult>(
                    clean,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (result?.KeyTokens?.Any() == true)
                {
                    signals.KeyTokens = result.KeyTokens
                        .Select(t => t.ToLowerInvariant().Trim())
                        .Where(t => t.Length > 1)
                        .Distinct()
                        .ToList();
                    signals.RequiresTimeDimension = result.RequiresTime;
                    signals.RequiresAggregation = result.RequiresAggregation;
                    signals.TimeGranularity = result.TimeGranularity;
                    signals.RequiresGeoMap = result.RequiresGeoMap;
                    signals.IsModelExtracted = true;

                    if (signals.RequiresGeoMap)
                        MergeGeoScoringTokens(signals);

                    _logger.LogInformation(
                        "SchemaScopingAgent intent extracted — tokens: [{Tokens}] | time={Time} | agg={Agg} | geoMap={Geo}",
                        string.Join(", ", signals.KeyTokens),
                        signals.RequiresTimeDimension,
                        signals.RequiresAggregation,
                        signals.RequiresGeoMap);

                    return signals;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "SchemaScopingAgent: LLM intent extraction failed — using basic tokenization fallback.");
            }

            return FallbackExtract(text, tenantId);
        }

        /// <summary>
        /// Last-resort fallback. Only reached when the LLM call throws entirely.
        /// Tokens are capped at 12 to prevent a long refined brief from flooding keyword
        /// scoring with noise and promoting irrelevant tables.
        /// </summary>
        private static IntentSignals FallbackExtract(string text, long tenantId)
        {
            var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "a","an","the","and","or","of","in","on","at","to","for",
        "with","by","from","show","me","give","what","is","are",
        "how","many","get","display","list","find","my","our","per",
        "want","need","please","would","like","create","build","make",
        "using","based","across","between","over","where","when","that"
    };

            // Tokenize, remove stop words, deduplicate
            var allTokens = text.ToLowerInvariant()
                .Split(new[] { ' ', ',', '.', ':', ';', '(', ')', '"', '\'', '\n', '\r' },
                       StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length > 2 && !stopWords.Contains(t))
                .Distinct()
                .ToList();

            // Score tokens by frequency in the original text to surface the most important ones.
            // A token appearing 3 times in the brief is more meaningful than one appearing once.
            var lowerText = text.ToLowerInvariant();
            var scored = allTokens
                .Select(t => (Token: t, Count: CountOccurrences(lowerText, t)))
                .OrderByDescending(x => x.Count)
                .ThenByDescending(x => x.Token.Length) // prefer longer, more specific tokens on tie
                .Take(12)                               // hard cap — prevents noise from long briefs
                .Select(x => x.Token)
                .ToList();

            var lower = text.ToLowerInvariant();

            var geoMap = DetectGeoMapIntent(lower);
            var fallback = new IntentSignals
            {
                KeyTokens = scored,
                RawIntentText = text,
                RequiresTimeDimension = new[]
                {
            "date","time","month","year","quarter","week","day",
            "daily","monthly","trend","ytd","mtd","last","since","between"
        }.Any(lower.Contains),
                RequiresAggregation = new[]
                {
            "total","sum","count","average","avg","revenue",
            "amount","volume","rate","ratio","top","rank"
        }.Any(lower.Contains),
                RequiresGeoMap = geoMap,
                TenantId = tenantId,
                IsModelExtracted = false
            };

            if (fallback.RequiresGeoMap)
                MergeGeoScoringTokens(fallback);

            return fallback;
        }

        /// <summary>Keyword heuristic when LLM intent extraction is unavailable.</summary>
        private static bool DetectGeoMapIntent(string lower)
        {
            if (string.IsNullOrEmpty(lower)) return false;

            if (lower.Contains("geo map") || lower.Contains("geographic map") || lower.Contains("geographical map"))
                return true;
            if (lower.Contains(" on a map") || lower.Contains("on the map") || lower.Contains("world map"))
                return true;
            if (lower.Contains("choropleth")) return true;
            if (lower.Contains("latitude") || lower.Contains("longitude")) return true;
            if (lower.Contains(" coordinates") || lower.Contains("coordinate ") || lower.Contains("gps "))
                return true;
            if (lower.Contains("plot") && (lower.Contains(" map") || lower.Contains("map ")))
                return true;
            // "geo" near visualization / map intent
            if ((lower.Contains("geo") || lower.Contains("geographic")) &&
                (lower.Contains("map") || lower.Contains("plot") || lower.Contains("visual")))
                return true;

            return false;
        }

        /// <summary>
        /// Extra tokens for table keyword scoring when the user wants a map (anchors tables whose labels mention location/geo).
        /// </summary>
        private static void MergeGeoScoringTokens(IntentSignals signals)
        {
            if (signals?.KeyTokens == null) return;

            var set = new HashSet<string>(signals.KeyTokens, StringComparer.OrdinalIgnoreCase);
            foreach (var t in new[] { "geo", "map", "geographic", "location", "coordinates" })
            {
                if (set.Add(t))
                    signals.KeyTokens.Add(t);
            }
        }

        private static int CountOccurrences(string text, string token)
        {
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(token, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += token.Length;
            }
            return count;
        }
        // =========================================================================
        // STEP 2 — KEYWORD SCORING
        // =========================================================================

        private int ScoreView(SemanticViewVertex view, IntentSignals intent)
        {
            int score = 0;

            foreach (var token in intent.KeyTokens)
            {
                if (Contains(view.Label, token) || Contains(view.Description, token))
                    score += W_LabelDesc;

                foreach (var m in view.Measures)
                {
                    if (Contains(m.Name, token) || Contains(m.Label, token))
                        score += W_Measure;
                    if (m.Synonyms?.Any(s => Contains(s, token)) == true)
                        score += W_Synonym;
                }

                foreach (var d in view.Dimensions)
                {
                    if (Contains(d.Name, token) || Contains(d.Label, token))
                        score += W_Dimension;
                    if (d.Synonyms?.Any(s => Contains(s, token)) == true)
                        score += W_Synonym;
                }

                // Relationship names — helps when user says "customer" but the anchor
                // is the orders table that joins to customers
                foreach (var r in view.Relationships)
                {
                    if (Contains(r.TargetTableId, token) || Contains(r.Name, token))
                        score += W_Relationship;
                }
            }

            // Bonus: time dimension present and intent needs time
            if (intent.RequiresTimeDimension &&
                view.Dimensions.Any(d =>
                    d.IsTimeHierarchy ||
                    d.DataType?.Contains("date", StringComparison.OrdinalIgnoreCase) == true ||
                    d.DataType?.Contains("time", StringComparison.OrdinalIgnoreCase) == true))
                score += W_TimeBonus;

            // Bonus: geo/map intent and this view has coordinate or geo-classified dimensions
            if (intent.RequiresGeoMap &&
                view.Dimensions.Any(d =>
                    ColumnClassifier.IsGeoCoordinateDimensionName(d.Name) ||
                    IsGeoCoordinateClassification(d.Classification)))
                score += W_TimeBonus;

            return score;
        }

        // =========================================================================
        // STEP 3 — QDRANT VECTOR SEARCH
        // Searches Table-type documents. Returns TableIds / table names.
        // Only fires when keyword scoring finds no anchors, or as tiebreaker.
        // =========================================================================

        private async Task<List<string>> VectorSearchAsync(IntentSignals intent)
        {
            try
            {
                var denseVector = await _embeddingService.GetEmbeddingAsync(intent.RawIntentText);

                // Filter: tenant isolation + Table type only
                // Column and Metric docs must not pollute table selection
                var filter = new Filter
                {
                    Must =
                    {
                        new Condition
                        {
                            Field = new FieldCondition
                            {
                                Key   = "tenantId",
                                Match = new Match { Integer = intent.TenantId }
                            }
                        },
                        new Condition
                        {
                            Field = new FieldCondition
                            {
                                Key   = "type",
                                Match = new Match { Keyword = "Table" }
                            }
                        }
                    }
                };

                var results = await _qdrant.SearchUniversalAsync(
                    MetadataCollection,
                    denseVector.ToArray(),
                    filter,
                    VectorSearchLimit);

                return results
                    .Where(r => r.Score >= MinVectorScore)
                    .Select(r =>
                    {
                        // table_id set by SemanticViewIndexer during ingestion
                        if (r.Payload.TryGetValue("table_id", out var tid) && tid != null)
                            return UnwrapPayloadString(tid);

                        // fallback: match by table_name against view labels
                        if (r.Payload.TryGetValue("table_name", out var name) && name != null)
                            return UnwrapPayloadString(name);

                        return null;
                    })
                    .Where(id => !string.IsNullOrEmpty(id))
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "SchemaScopingAgent: Qdrant vector search failed.");
                return new List<string>();
            }
        }

        /// <summary>
        /// Reorders tied keyword anchors using vector rank as a tiebreaker.
        /// Never adds new tables — only re-ranks existing candidates.
        /// Fails safely back to keyword order if vector search throws.
        /// </summary>
        private async Task<List<SemanticViewVertex>> TiebreakWithVectorAsync(
            List<SemanticViewVertex> tiedAnchors,
            IntentSignals intent)
        {
            try
            {
                var vectorIds = await VectorSearchAsync(intent);
                if (!vectorIds.Any()) return tiedAnchors;

                return tiedAnchors
                    .OrderByDescending(v =>
                    {
                        var idx = vectorIds.FindIndex(id =>
                            string.Equals(id, v.TableId, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(id, v.Label, StringComparison.OrdinalIgnoreCase));
                        return idx >= 0 ? vectorIds.Count - idx : -1;
                    })
                    .Take(MaxAnchors)
                    .ToList();
            }
            catch
            {
                return tiedAnchors;
            }
        }

        // =========================================================================
        // STEP 4 — GRAPH WALK
        // BFS from anchors. Verbatim join expressions. Never ManyToMany.
        // =========================================================================

        private (List<SemanticViewVertex> Tables,
                 List<ValidatedJoinPath> Joins,
                 List<string> Exclusions)
            ExpandViaGraph(
                List<SemanticViewVertex> anchors,
                IReadOnlyList<SemanticViewVertex> allViews)
        {
            var viewIndex = allViews.ToDictionary(v => v.TableId, StringComparer.OrdinalIgnoreCase);
            var selected = new Dictionary<string, SemanticViewVertex>(StringComparer.OrdinalIgnoreCase);
            var joins = new List<ValidatedJoinPath>();
            var exclusions = new List<string>();
            var queue = new Queue<SemanticViewVertex>(anchors);

            foreach (var a in anchors)
                selected[a.TableId] = a;

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();

                foreach (var rel in current.Relationships)
                {
                    if (selected.ContainsKey(rel.TargetTableId)) continue;

                    if (selected.Count >= MaxSelectedTables)
                    {
                        exclusions.Add($"{rel.TargetTableId}: table cap ({MaxSelectedTables}) reached.");
                        continue;
                    }

                    bool isVerified = string.Equals(rel.Confidence, "Verified", StringComparison.OrdinalIgnoreCase);
                    bool isHighQuality = rel.OverlapScore >= MinOverlapScore;
                    bool isManyToMany = string.Equals(rel.Cardinality, "ManyToMany", StringComparison.OrdinalIgnoreCase);

                    if (isManyToMany)
                    {
                        exclusions.Add($"{rel.TargetTableId}: skipped — ManyToMany join risks incorrect aggregation.");
                        continue;
                    }
                    if (!isVerified && !isHighQuality)
                    {
                        exclusions.Add($"{rel.TargetTableId}: skipped — overlap {rel.OverlapScore:F2} < {MinOverlapScore} and not a verified FK.");
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(rel.JoinExpression))
                    {
                        exclusions.Add($"{rel.TargetTableId}: skipped — no join expression defined.");
                        continue;
                    }
                    if (!viewIndex.TryGetValue(rel.TargetTableId, out var neighbor))
                    {
                        exclusions.Add($"{rel.TargetTableId}: referenced in graph but not in loaded views.");
                        continue;
                    }

                    selected[rel.TargetTableId] = neighbor;

                    joins.Add(new ValidatedJoinPath
                    {
                        FromTableId = current.TableId,
                        ToTableId = rel.TargetTableId,
                        JoinExpression = rel.JoinExpression,   // verbatim — never modified
                        Cardinality = rel.Cardinality,
                        OverlapScore = rel.OverlapScore,
                        JoinType = isVerified ? "INNER" : "LEFT"
                    });

                    queue.Enqueue(neighbor);
                }
            }

            return (selected.Values.ToList(), joins, exclusions);
        }

        // =========================================================================
        // STEP 5 — CAPABILITY GATE
        // =========================================================================

        private (bool Passed, string Reason) CheckCapabilityGates(
            IntentSignals intent,
            List<SemanticViewVertex> selectedViews)
        {
            if (intent.RequiresTimeDimension)
            {
                bool hasTime = selectedViews.Any(v =>
                    v.Dimensions.Any(d =>
                        d.IsTimeHierarchy ||
                        d.DataType?.Contains("date", StringComparison.OrdinalIgnoreCase) == true ||
                        d.DataType?.Contains("time", StringComparison.OrdinalIgnoreCase) == true));

                if (!hasTime)
                    return (false,
                        "This query requires a time or date dimension (e.g. trend, monthly breakdown) " +
                        "but none of the matched tables contain one. " +
                        "Try rephrasing or check that your semantic layer has date dimensions defined.");
            }

            if (intent.RequiresAggregation)
            {
                bool hasMeasures = selectedViews.Any(v => v.Measures.Any(m => m.IsValid));
                if (!hasMeasures)
                    return (false,
                        "This query requires numeric measures (totals, averages, counts) " +
                        "but none were found in the matched tables. " +
                        "Verify that your semantic layer has valid measures defined.");
            }

            return (true, null);
        }

        /// <summary>
        /// When the user asked for a map, keep coordinate columns and taxonomy-tagged geographic coordinates
        /// even if intent tokens did not substring-match latitude/longitude.
        /// </summary>
        private static bool IsGeoDimensionKeptForMap(Dimension d)
        {
            if (d == null) return false;
            if (ColumnClassifier.IsGeoCoordinateDimensionName(d.Name)) return true;
            return IsGeoCoordinateClassification(d.Classification);
        }

        private static bool IsGeoCoordinateClassification(DataClassification c)
        {
            if (c == null) return false;
            var ak = (c.AttributeKey ?? "").Trim();
            if (string.IsNullOrEmpty(ak)) return false;
            return ak.Equals("class.location", StringComparison.OrdinalIgnoreCase)
                || ak.Equals("class.precise_location", StringComparison.OrdinalIgnoreCase)
                || ak.Equals("class.coarse_location", StringComparison.OrdinalIgnoreCase)
                || ak.Equals("class.geo_hash", StringComparison.OrdinalIgnoreCase);
        }

        // =========================================================================
        // STEP 6 — COLUMN PRUNING
        // =========================================================================

        private ScopedTable PruneColumns(
    SemanticViewVertex view,
    IntentSignals intent,
    List<TableEmbeddingDto> scopedMetadata,
    List<ValidatedJoinPath> joinPaths)  // ← new
        {
            var uniqueKeySet = new HashSet<string>(
                view.UniqueKey ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            // Build the set of columns this table MUST expose for joins to work.
            // Parse every join condition that touches this table and extract
            // the column names referenced on this table's side.
            var requiredJoinColumns = ExtractJoinColumnsForTable(view.TableId, joinPaths);

            // Build profile lookup for this table
            var profileLookup = scopedMetadata?
                .FirstOrDefault(t => string.Equals(t.TableVertex.Key, view.TableId, StringComparison.OrdinalIgnoreCase))?
                .ColumnsWithProfiles?
                .Where(c => c?.Profile != null)
                .ToDictionary(c => c.Column.Name, c => c.Profile, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, ColumnProfileSnapshotVertex>();

            var prunedMeasures = view.Measures
                .Where(m => m.IsValid && TokenMatches(m.Name, m.Label, m.Synonyms, intent))
                .ToList();

            var prunedDimensions = view.Dimensions
                .Where(d =>
                    uniqueKeySet.Contains(d.Name) ||
                    requiredJoinColumns.Contains(d.Name) ||          // ← force-include join columns
                    (intent.RequiresTimeDimension && d.IsTimeHierarchy) ||
                    (intent.RequiresGeoMap && IsGeoDimensionKeptForMap(d)) ||
                    TokenMatches(d.Name, d.Label, d.Synonyms, intent))
                .Select(d =>
                {
                    profileLookup.TryGetValue(d.Name, out var profile);
                    d.DerivationType = InferRole(d, profile);
                    return d;
                })
                .ToList();

            return new ScopedTable
            {
                TableId = view.TableId,
                PhysicalName = view.Provenance?.SourceTable ?? view.TableId,
                Label = view.Label,
                RowGranularity = view.RowGranularity,
                UniqueKey = view.UniqueKey ?? new List<string>(),
                PrunedMeasures = prunedMeasures,
                PrunedDimensions = prunedDimensions,
                ColumnNames = global::SemanticModelMapper.ColumnNamesOf(view)
            };
        }


        /// <summary>
        /// Parses all join expressions that involve the given tableId and extracts
        /// the column names that belong to that table's side of each condition.
        /// These columns MUST survive pruning regardless of intent matching —
        /// without them the LLM cannot construct valid join SQL.
        /// </summary>
        private static HashSet<string> ExtractJoinColumnsForTable(
            string tableId,
            List<ValidatedJoinPath> joinPaths)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (joinPaths == null || !joinPaths.Any()) return result;

            // Collect every join that touches this table (as from or to)
            var relevantJoins = joinPaths
                .Where(j =>
                    string.Equals(j.FromTableId, tableId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(j.ToTableId, tableId, StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var join in relevantJoins)
            {
                // Split on AND/OR to handle compound join conditions
                // e.g. "t1.store_id = t2.id AND t1.region_id = t2.region_id"
                var conditions = join.JoinExpression
                    .Split(new[] { " AND ", " OR ", " and ", " or " },
                           StringSplitOptions.RemoveEmptyEntries);

                foreach (var condition in conditions)
                {
                    // Each condition is: left_side = right_side
                    var sides = condition.Split('=');
                    if (sides.Length != 2) continue;

                    var left = sides[0].Trim();
                    var right = sides[1].Trim();

                    // Try to extract column from each side.
                    // A side is either "alias.column" or "tablename.column" or just "column"
                    TryExtractColumn(left, tableId, join.FromTableId, join.ToTableId, result);
                    TryExtractColumn(right, tableId, join.FromTableId, join.ToTableId, result);
                }
            }

            return result;
        }

        /// <summary>
        /// Given one side of a join condition (e.g. "t1.store_id" or "orders.customer_id"),
        /// determines if it belongs to the target table and if so adds the column name.
        /// </summary>
        private static void TryExtractColumn(
            string expression,
            string targetTableId,
            string fromTableId,
            string toTableId,
            HashSet<string> result)
        {
            expression = expression.Trim().Trim('(', ')');

            if (expression.Contains('.'))
            {
                var dotIdx = expression.LastIndexOf('.');
                var prefix = expression[..dotIdx].Trim();
                var colName = expression[(dotIdx + 1)..].Trim();

                // Strip any quoting from the prefix to compare cleanly
                prefix = prefix.Trim('`', '"', '[', ']');
                colName = colName.Trim('`', '"', '[', ']');

                // Match if prefix is the tableId itself or looks like a short alias
                // (t1, t2 etc.) — we can't know alias assignment here so we include
                // columns from BOTH sides when prefix is a short alias.
                // The cost is one extra column in the YAML — far cheaper than missing it.
                bool prefixMatchesTarget =
                    string.Equals(prefix, targetTableId, StringComparison.OrdinalIgnoreCase);

                bool prefixIsShortAlias =
                    prefix.Length <= 3 &&
                    prefix.All(c => char.IsLetterOrDigit(c) || c == '_');

                if (prefixMatchesTarget || prefixIsShortAlias)
                    result.Add(colName);
            }
            else
            {
                // No prefix — bare column name, include it for both sides
                // since we can't tell which table it belongs to without full schema resolution
                var colName = expression.Trim('`', '"', '[', ']');
                if (!string.IsNullOrWhiteSpace(colName))
                    result.Add(colName);
            }
        }

        private static string InferRole(Dimension d, ColumnProfileSnapshotVertex profile)
        {
            if (d.IsTimeHierarchy ||
                d.DataType?.Contains("date", StringComparison.OrdinalIgnoreCase) == true ||
                d.DataType?.Contains("time", StringComparison.OrdinalIgnoreCase) == true)
                return "TimeIndex";

            if (profile != null)
            {
                if (profile.Cardinality > 0.95 && profile.DistinctCount > 1000) return "Identifier";
                if (profile.DistinctCount > 50) return "RichDimension";
                return "SliceKey";
            }

            // No profile — infer from data type
            var dt = d.DataType?.ToLowerInvariant() ?? "";
            if (dt.Contains("string") || dt.Contains("char") || dt.Contains("text")) return "SliceKey";
            if (dt.Contains("int") || dt.Contains("id")) return "Identifier";
            return "Dimension";
        }
        // =========================================================================
        // SCOPED SCHEMA YAML BUILDER
        // Call this after ExecuteAsync to get the YAML string for downstream prompts.
        // Replaces SemanticModelMapper.ToSemanticModelYaml entirely.
        // The constraint header is the most important part — it tells the LLM
        // exactly what it is and is not allowed to do before it sees any schema.
        // =========================================================================

        public static string BuildScopedYaml(ScopedContext ctx, string dialect)
        {
            var sb = new StringBuilder(2048);

            sb.AppendLine("# ============================================================");
            sb.AppendLine("# SCHEMA CONSTRAINTS — READ BEFORE GENERATING SQL OR WIDGETS");
            sb.AppendLine("# You MUST only use tables, columns, and joins listed below.");
            sb.AppendLine("# Do NOT invent table names, column names, or join conditions.");
            sb.AppendLine("# grain: tells you what one row represents.");
            sb.AppendLine("# Use grain + unique_key to choose correct GROUP BY columns.");
            sb.AppendLine("# ============================================================");
            sb.AppendLine();

            // ── Allowed joins ────────────────────────────────────────────────
            if (ctx.ValidJoinPaths.Any())
            {
                sb.AppendLine("allowed_joins:");
                foreach (var j in ctx.ValidJoinPaths)
                {
                    sb.AppendLine($"  - from:        {j.FromTableId}");
                    sb.AppendLine($"    to:          {j.ToTableId}");
                    sb.AppendLine($"    type:        {j.JoinType}");
                    sb.AppendLine($"    condition:   \"{SqlValue(j.JoinExpression)}\"");
                    sb.AppendLine($"    cardinality: {j.Cardinality}");
                    if (j.JoinType == "LEFT")
                        sb.AppendLine(
                            $"    warning: \"Inferred join (overlap={j.OverlapScore:F2}). " +
                            $"Filters on {j.ToTableId} will exclude nulls — apply IS NOT NULL carefully.\"");
                }
                sb.AppendLine();
            }
            else
            {
                sb.AppendLine("allowed_joins: []  # Single-table query — do not add joins.");
                sb.AppendLine();
            }

            // ── Tables ───────────────────────────────────────────────────────
            sb.AppendLine("semantic_models:");
            foreach (var t in ctx.SelectedTables)
            {
                sb.AppendLine($"  - table_id:   {t.TableId}");
                var quotedName = TableNameQuoter.Quote(t.PhysicalName, dialect);
                sb.AppendLine($"    table_name: {quotedName}");
                sb.AppendLine($"    label:      \"{Sanitize(t.Label)}\"");

                if (!string.IsNullOrWhiteSpace(t.RowGranularity))
                    sb.AppendLine($"    grain:      \"{Sanitize(t.RowGranularity)}\"");

                if (t.UniqueKey.Any())
                    sb.AppendLine($"    unique_key: [{string.Join(", ", t.UniqueKey)}]");

                if (t.PrunedMeasures.Any())
                {
                    sb.AppendLine("    measures:");
                    foreach (var m in t.PrunedMeasures.OrderBy(x => x.Name))
                    {
                        sb.AppendLine($"      - id:   {m.Name}");
                        sb.AppendLine($"        expr: \"{SqlValue(ValuePulse.Backend.DialectRules.QuotedColumnFixer.Fix(m.Expression, t.ColumnNames, dialect))}\"");
                        if (!string.IsNullOrWhiteSpace(m.Description))
                            sb.AppendLine($"        desc: \"{Sanitize(m.Description, 80)}\"");
                        if (m.Synonyms?.Any() == true)
                            sb.AppendLine($"        synonyms: [{string.Join(", ", m.Synonyms)}]");
                    }
                }

                if (t.PrunedDimensions.Any())
                {
                    sb.AppendLine("    dimensions:");
                    foreach (var d in t.PrunedDimensions.OrderBy(x => x.Name))
                    {
                        sb.AppendLine($"      - id:   {d.Name}");

                        bool isDerived = !string.IsNullOrWhiteSpace(d.Expression) &&
                                         !string.Equals(d.Expression, d.Name,
                                             StringComparison.OrdinalIgnoreCase);
                        if (isDerived)
                        {
                            sb.AppendLine("        type:  derived");
                            sb.AppendLine($"        logic: \"{SqlValue(ValuePulse.Backend.DialectRules.QuotedColumnFixer.Fix(d.Expression, t.ColumnNames, dialect))}\"");
                        }
                        else
                        {
                            sb.AppendLine("        type:  physical");
                            sb.AppendLine($"        column: \"{d.Name}\"");  // <-- was missing
                        }

                        // Role — distilled from profile data during pruning
                        // Carries the cardinality signal without raw numbers
                        var role = !string.IsNullOrWhiteSpace(d.DerivationType)
                            ? d.DerivationType   // set by InferRole in PruneColumns
                            : d.IsTimeHierarchy ? "TimeIndex" : "Dimension";
                        sb.AppendLine($"        role: {role}");

                        if (d.Synonyms?.Any() == true)
                            sb.AppendLine($"        synonyms: [{string.Join(", ", d.Synonyms)}]");
                    }
                }

                sb.AppendLine();
            }

            return sb.ToString();
        }

        // =========================================================================
        // HELPERS
        // =========================================================================

        private static bool TokenMatches(
            string name, string label, List<string> synonyms, IntentSignals intent) =>
            intent.KeyTokens.Any(t =>
                Contains(name, t) ||
                Contains(label, t) ||
                synonyms?.Any(s => Contains(s, t)) == true);

        private static bool Contains(string source, string token) =>
            !string.IsNullOrEmpty(source) &&
            source.Contains(token, StringComparison.OrdinalIgnoreCase);

        /// <summary>Safely unwraps a Qdrant payload value that may be a JsonElement.</summary>
        private static string UnwrapPayloadString(object val) =>
            val is JsonElement je ? je.GetString() : val?.ToString();

        /// <summary>SQL text inside a double-quoted YAML value: escaped, never quote-swapped or truncated.</summary>
        private static string SqlValue(string? sql) =>
            string.IsNullOrWhiteSpace(sql) ? "" : sql.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ").Trim();

        private static string Sanitize(string s, int maxLength = 200)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            s = s.Replace("\"", "'").Replace("\n", " ").Replace("\r", "");
            return s.Length > maxLength ? s[..maxLength] : s;
        }

        private static ScopedContext Infeasible(
            string reason,
            ScopingStrategy strategy,
            IntentSignals intent = null,
            List<string> exclusions = null) =>
            new()
            {
                IsFeasible = false,
                FeasibilityReason = reason,
                StrategyUsed = strategy,
                Intent = intent,
                ExclusionReasons = exclusions ?? new List<string>()
            };
    }
}
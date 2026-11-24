using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.API.BI;

namespace Valuepulse.Backend.Agents.Tools
{
    // --- WRAPPER CLASS FOR THINKING + WIDGETS ---
    public class DashboardStrategyPlan
    {
        private List<string> _notes = new List<string>();

        /// <summary>Short design notes shown to the user ("notes"; older prompts returned "thinking_process").</summary>
        [JsonPropertyName("notes")]
        public List<string> ThinkingProcess
        {
            get => _notes.Count > 0 ? _notes : (LegacyNotes ?? _notes);
            set => _notes = value ?? new List<string>();
        }

        [JsonPropertyName("thinking_process")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? LegacyNotes { get; set; }

        [JsonPropertyName("globalFilterCandidates")]
        public List<GlobalFilterDefinition> GlobalFilterCandidates { get; set; } = new List<GlobalFilterDefinition>();


        [JsonPropertyName("widgets")]
        public List<DashboardSuggestion> Widgets { get; set; } = new List<DashboardSuggestion>();
    }

    public class DashboardSuggestionTool : ITool
    {
        public string Name => "dashboard_suggestion_tool";
        public string Description => "Generates a strategic dashboard plan including thinking steps and widget layout.";
        public string GetParametersSchema() => @"{ ""user_request"": ""The structured Analytic Brief JSON string."" }";

        private readonly OpenAIService _openAIService;
        private readonly ILogger<DashboardSuggestionTool> _logger;

        public DashboardSuggestionTool(OpenAIService openAIService, ILogger<DashboardSuggestionTool> logger)
        {
            _openAIService = openAIService;
            _logger = logger;
        }

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        => ExecuteAsync(parameters, context, null, null);

        // The real implementation — called directly by DashboardAgent which holds
        // a concrete DashboardSuggestionTool reference, not an ITool reference
        public async Task<object> ExecuteAsync(
            Dictionary<string, object> parameters,
            OrchestrationContext context,
            string scopedYaml,
            string existingWidgetsSummary = null)
        {
            var analyticBriefJson = parameters.ContainsKey("user_request")
                ? parameters["user_request"]?.ToString() ?? "{}"
                : "{}";

            // 1. Prepare views with profiles (still needed for capability analysis)
            var viewsWithProfiles = context.SemanticViews.Select(view => new SemanticViewWithProfilesDto
            {
                View = view,
                Profiles = context.ScopedMetadata?
                    .FirstOrDefault(t => t.TableVertex.Key == view.TableId)?
                    .ColumnsWithProfiles?.Where(c => c?.Profile != null).Select(c => c.Profile).ToList()
                    ?? new List<ColumnProfileSnapshotVertex>()
            }).ToList();

            // 2. Analyze capabilities (still needed to build the visualization menu)
            var caps = AnalyzeCapabilities(viewsWithProfiles);

            // 3. Use scoped YAML if provided and non-empty — otherwise fall back to full schema
            string semanticModelYaml;
            if (!string.IsNullOrWhiteSpace(scopedYaml))
            {
                semanticModelYaml = scopedYaml;
                _logger.LogInformation("DashboardSuggestionTool: using scoped YAML from SchemaScopingAgent.");
            }
            else
            {
                _logger.LogWarning("DashboardSuggestionTool: no scoped YAML provided — falling back to full schema.");
                var dialect = context.Connection != null
                    ? SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName ?? "databricks")
                    : null;
                semanticModelYaml = SemanticModelMapper.ToSemanticModelYaml(
                    viewsWithProfiles, context.Datasets, dialect, context.ScopedMetadata);
            }

            // a dashboard to rebuild (Power BI, Tableau, a picture) goes with the brief: it overrides count and layout
            if (context.References?.Count > 0)
                analyticBriefJson += "\n\n" + global::Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.PlannerBlock(context.References);

            // 4. Build prompt & execute
            var prompt = GenerateStrategyPrompt(semanticModelYaml, analyticBriefJson, caps, existingWidgetsSummary, context.BusinessContext, PagesBlock(context, !string.IsNullOrWhiteSpace(existingWidgetsSummary)) + "\n" + Helpers.MetricViews.PlannerBlock(context) + "\n" + Helpers.AnalysisOpportunities.PlannerBlock(context) + "\n" + Helpers.MetricViewService.EmptyBlock(context));
            string rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = context.TenantId,
                UserId = context.UserId,
                SessionId = context.SessionId,
                ThreadId = context.ThreadId,
                ComponentId = "dashboard-suggestion-tool",
                ComponentName = "Dashboard Suggestion Tool",
                TierKey = "tier1",
                // a multi-page plan (6 tabs x 6 widgets with their fields) runs past the 16k default and is cut off
                MaxTokens = 32000
            });
            var plan = ExtractAndParseJson(rawResponse);

            // 5. Post-processing: enrich with slugs (unchanged)
            if (plan?.Widgets != null)
            {
                foreach (var widget in plan.Widgets)
                {
                    foreach (var m in widget.Metrics)
                        m.SqlAlias = CreateSlug(m.Name, m.Id, m.Expression);

                    foreach (var d in widget.Dimensions)
                        d.SqlAlias = CreateSlug(d.Name, d.Id, d.Expression);

                    if (widget.DataContract != null)
                    {
                        var dc = widget.DataContract;
                        void SetAlias(MetricInfo m) { if (m != null) m.SqlAlias = CreateSlug(m.Name, m.Id, m.Expression); }
                        void SetDimAlias(DimensionInfo d) { if (d != null) d.SqlAlias = CreateSlug(d.Name, d.Id, d.Expression); }

                        SetAlias(dc.XAxisMetric);
                        SetAlias(dc.YAxisMetric);
                        SetAlias(dc.SizeMetric);
                        SetAlias(dc.WeightMetric);
                        SetDimAlias(dc.EntityDimension);
                        SetDimAlias(dc.SourceDimension);
                        SetDimAlias(dc.TargetDimension);

                        if (dc.HierarchyDimensions != null)
                            foreach (var h in dc.HierarchyDimensions)
                                SetDimAlias(h);
                    }
                }
            }

            return plan;
        }

        //public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        //{
        //    // Input is now the serialized RefinedAnalyticBrief
        //    var analyticBriefJson = parameters.ContainsKey("user_request") ? parameters["user_request"]?.ToString() ?? "{}" : "{}";

        //    // 1. Prepare Schema Safely (Handle Mixed Pipelines)
        //    // We must explicitly handle cases where 'ScopedMetadata' is null (e.g., Pure Virtual Queries)
        //    // or where a specific view has no profile data (e.g., a specific CTE).
        //    var viewsWithProfiles = context.SemanticViews.Select(view => new SemanticViewWithProfilesDto
        //    {
        //        View = view,
        //        Profiles = context.ScopedMetadata?
        //            .FirstOrDefault(t => t.TableVertex.Key == view.TableId)?
        //            .ColumnsWithProfiles?.Where(c => c?.Profile != null).Select(c => c.Profile).ToList()
        //            ?? new List<ColumnProfileSnapshotVertex>() // Fallback to empty list prevents crashes
        //    }).ToList();

        //    // 2. Analyze Capabilities (Data Physics)
        //    var caps = AnalyzeCapabilities(viewsWithProfiles);

        //    // 3. Generate Rich YAML
        //    // CRITICAL: Pass 'context.Datasets' so the mapper uses Friendly Names (e.g. "Q3 Analysis") 
        //    // instead of technical IDs (e.g. "cte_source_1").
        //    var dialect = context.Connection != null
        //        ? SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName ?? "databricks")
        //        : null;
        //    var semanticModelYaml = SemanticModelMapper.ToSemanticModelYaml(viewsWithProfiles, context.Datasets, dialect, context.ScopedMetadata);


        //    // _logger.LogCritical("Semantic YAML : {semanticModelYaml}", semanticModelYaml);

        //    // 4. Build Prompt & Execute
        //    var prompt = GenerateStrategyPrompt(semanticModelYaml, analyticBriefJson, caps);

        //    string rawResponse = await _openAIService.GetChatCompletionAsync(prompt);
        //    var plan = ExtractAndParseJson(rawResponse);

        //    // 5. Post-Processing: Enrich Output with Slugs
        //    // 5. Post-Processing: Enrich Output with Slugs
        //    if (plan?.Widgets != null)
        //    {
        //        foreach (var widget in plan.Widgets)
        //        {
        //            // Enrich Standard Lists with Fallbacks
        //            foreach (var m in widget.Metrics)
        //                m.SqlAlias = CreateSlug(m.Name, m.Id, m.Expression);

        //            foreach (var d in widget.Dimensions)
        //                d.SqlAlias = CreateSlug(d.Name, d.Id, d.Expression);

        //            // Enrich Data Contracts
        //            if (widget.DataContract != null)
        //            {
        //                var dc = widget.DataContract;
        //                // Helper Action to reduce repetition
        //                void SetAlias(MetricInfo m) { if (m != null) m.SqlAlias = CreateSlug(m.Name, m.Id, m.Expression); }
        //                void SetDimAlias(DimensionInfo d) { if (d != null) d.SqlAlias = CreateSlug(d.Name, d.Id, d.Expression); }

        //                SetAlias(dc.XAxisMetric);
        //                SetAlias(dc.YAxisMetric);
        //                SetAlias(dc.SizeMetric);
        //                SetAlias(dc.WeightMetric);

        //                SetDimAlias(dc.EntityDimension);
        //                SetDimAlias(dc.SourceDimension);
        //                SetDimAlias(dc.TargetDimension);

        //                if (dc.HierarchyDimensions != null)
        //                {
        //                    foreach (var h in dc.HierarchyDimensions)
        //                        SetDimAlias(h);
        //                }
        //            }
        //        }
        //    }

        //    return plan;
        //}

        private DataCapabilities AnalyzeCapabilities(List<SemanticViewWithProfilesDto> views)
        {
            var allDims = views.SelectMany(v => v.View.Dimensions).ToList();
            var allMeasures = views.SelectMany(v => v.View.Measures).ToList();
            var allRels = views.SelectMany(v => v.View.Relationships).ToList();

            var geoKeywords = new[] { "lat", "lon", "city", "country", "state", "region", "province", "location", "address" };
            bool hasGeoPotential = allDims.Any(d => geoKeywords.Any(k => d.Name.Contains(k, StringComparison.OrdinalIgnoreCase)));

            // Strict check: Flow requires strong joins to avoid Cartesian explosions
            bool strongJoinsExist = allRels.Any(r => r.OverlapScore > 0.8);

            return new DataCapabilities
            {
                HasTime = allDims.Any(d => d.IsTimeHierarchy || (d.DataType != null && d.DataType.ToLower().Contains("date"))),
                SupportsCorrelation = allMeasures.Count >= 2 && allDims.Count >= 1,
                SupportsFlow = allDims.Count >= 2 && allMeasures.Count >= 1 && strongJoinsExist,
                SupportsHierarchy = allDims.Count >= 2 && allMeasures.Count >= 1,
                SupportsGeospatial = hasGeoPotential,
                SupportsFinancial = allMeasures.Count >= 4,
                SupportsDistribution = allMeasures.Count >= 1
            };
        }

        //     private string GenerateStrategyPrompt(string schema, string briefJson, DataCapabilities caps)
        //     {
        //         var menu = new List<string> { "Ranking (Bar/Column)", "Composition (Pie/Treemap)", "Scalar (KPI)" };

        //         if (caps.HasTime) menu.Insert(0, "Trend (Line/Area)");
        //         if (caps.SupportsCorrelation) menu.Add("Correlation (Scatter/Bubble) [Requires 2 Metrics]");
        //         if (caps.SupportsGeospatial) menu.Add("Geospatial (Map) [Requires Location Dims]");
        //         if (caps.SupportsFlow) menu.Add("Flow (Sankey) [Requires Strong Joins]");
        //         if (caps.SupportsHierarchy) menu.Add("Hierarchy (Sunburst) [Requires Parent/Child]");
        //         if (caps.SupportsFinancial) menu.Add("Financial (Candlestick) [Requires 4 Metrics: Open,High,Low,Close]");
        //         if (caps.SupportsDistribution) menu.Add("Distribution (Histogram/Boxplot) [Analysis of Spread]");

        //         return $@"
        // You are an Elite Dashboard Architect. Design a **Sophisticated, High-Density** 'Cockpit-Style' dashboard plan.
        // Do not be boring. Do not be timid.

        // # ANALYTIC BRIEF (User Strategy)
        // {briefJson}

        // # DATA REALITY (Schema & Semantics)
        // {schema}

        // # APPROVED VISUALIZATION MENU
        // {string.Join("\n", menu.Select(m => $"- {m}"))}

        // # SYSTEM CONSTRAINTS (CRITICAL)
        // 1. **Target Count:** You MUST generate **9 to 12 widgets**.
        // 2. **HERO SECTION (Top Row):** 
        //    - **Constraint:** STRICTLY Single-Metric per widget. 
        //    - **Pattern:** Use 'Scalar' or 'KPI' pattern.
        // 3. **Density:** Avoid single-metric charts where possible (EXCEPT Hero). Use Multi-Series/Stacked charts.
        // 4. **Diversity:** Max 3 Bar Charts allowed. Rotate through the Approved Menu.
        // 5. **Thinking Process:** List 3-5 specific thinking steps first.

        // # LAYOUT STRATEGY (30-30-40 Rule)
        // 1. **HERO (Level 1):** 3-4 Widgets. Focus on 'primary_metric'. **Single Value KPIs only.**
        // 2. **TRENDS (Level 2):** 3-4 Widgets. Breakdown performance over time by 'SliceKey'.
        // 3. **DRIVERS (Level 3):** 3-4 Widgets. Deep dives into 'RichDimension' columns (Ranking, Correlation, Flow).

        // # CRITICAL: RESTORE RICHNESS (The ""SQL Math"" Rule)
        // 1. **CALCULATE BOLDLY:** If user wants ""Efficiency"" but you only have `Distance` and `Fuel`:
        //    - Write SQL: `{{ ""id"": ""Efficiency"", ""name"": ""Fuel Efficiency"", ""expression"": ""SUM(Distance) / NULLIF(SUM(Fuel),0)"" }}`
        //    - Do **NOT** skip metrics. **Derive them.**
        // 2. **RICH DIMENSIONS:** Use 'RichDimension' roles for **""Top 10"" Rankings**.
        // 3. **CONTEXT:** Use **Stacked Area** or **Multi-Line** to show composition changes.

        // # SCHEMA GUARDRAILS (THE COMPILER RULE)
        // 1. **Physical Check:** Check `physical_columns`. If metric missing, use `logic` or write SQL math.
        // 2. **Expression Logic:** NEVER output raw column name in `expression` if not in `physical_columns` or `source_col`.
        // 3. **Exact ID:** `id` MUST match Schema ID exactly.
        // 4. **Source Table ID:** You MUST populate `sourceTableId` for every metric/dimension from the YAML.

        // # DATA CONTRACT REQUIREMENTS
        // Populate `dataContract` keys for complex charts:
        // - **Correlation:** `xAxisMetric`, `yAxisMetric`, `entityDimension`
        // - **Flow:** `sourceDimension`, `targetDimension`, `weightMetric`
        // - **Hierarchy:** `hierarchyDimensions` (Ordered list)
        // - **Geospatial:** `dimensions` (Lat, Lon), `metrics` (Value).

        //# OUTPUT FORMAT (JSON OBJECT)
        // {{
        //   ""thinking_process"": [
        //       ""Step 1: Analyzed user intent for Revenue. Identified 'Revenue' measure in FactTable."",
        //       ""Step 2: User requested 'Last Year', filtering date range to 2023."",
        //       ""Step 3: Selected 'Scalar' pattern for Hero section (Single Metric)."",
        //       ""Step 4: Added Regional breakdown to explain outliers.""
        //   ],
        //   ""widgets"": [
        //       {{
        //         ""title"": ""Revenue Efficiency"",
        //         ""description"": ""Revenue per Seat Mile (Scalar)."",
        //         ""layoutRole"": ""Hero"",
        //         ""visualPattern"": ""Scalar"", 
        //         ""metrics"": [ 
        //             {{ 
        //                 ""id"": ""RASM"", 
        //                 ""name"": ""Rev Per Seat Mile"", 
        //                 ""expression"": ""SUM(revenue) / NULLIF(SUM(distance*seats),0)"", 
        //                 ""sourceTableId"": ""flights_fact"",
        //                 ""format"": ""currency""
        //             }} 
        //         ],
        //         ""dimensions"": []
        //       }},
        //       {{
        //         ""title"": ""Regional Sales Flow"",
        //         ""layoutRole"": ""Driver"",
        //         ""visualPattern"": ""Flow"",
        //         ""dataContract"": {{
        //            ""sourceDimension"": {{ ""id"": ""Region"", ""name"": ""Region"", ""expression"": ""region_name"", ""sourceTableId"": ""geo_dim"" }},
        //            ""targetDimension"": {{ ""id"": ""Category"", ""name"": ""Category"", ""expression"": ""prod_cat"", ""sourceTableId"": ""prod_dim"" }},
        //            ""weightMetric"": {{ ""id"": ""Revenue"", ""name"": ""Revenue"", ""expression"": ""SUM(amount)"", ""sourceTableId"": ""sales_fact"" }}
        //         }}
        //       }}
        //   ]
        // }}
        // ";
        //     }

        /// <summary>
        /// Pages (tabs): a brief that spans several business areas becomes one page per area; when changing a board,
        /// new widgets stay on the page the user is looking at unless they ask for another or a new one.
        /// </summary>
        internal static string PagesBlock(OrchestrationContext context, bool extending)
        {
            var pages = context.Board?.Pages?.Where(p => !string.IsNullOrWhiteSpace(p?.Name)).ToList() ?? new();
            if (extending)
            {
                var active = pages.FirstOrDefault(p => p.Id == context.ActivePage)?.Name ?? pages.FirstOrDefault()?.Name;
                return $@"
# PAGES (TABS)
{(pages.Count > 0 ? $"- Existing pages: {string.Join(", ", pages.Select(p => $"\"{p.Name}\""))}. The user is looking at \"{active}\"." : "- The board has a single page.")}
- Omit `page` on new widgets: they go on the page the user is looking at.
- Set `page` only when the user asks for a new page/tab or names a page: an existing page name exactly, or a new short business name (2-4 words, e.g. ""Crew & Disruptions"") for a new page. All widgets for a new page share that name.
- New `globalFilterCandidates` belong to the page the user is looking at: set the filter's `page` to that page's name, unless the user asks for a filter on all pages (then omit `page`).
";
            }
            return @"
# PAGES (TABS)
- A dashboard can have pages (tabs), each covering one business area, e.g. ""Flight Operations"" and ""Crew & Disruptions"".
- If the user names the pages/tabs, use EXACTLY those pages, all of them, in the user's order, named as the user named them (kept short, e.g. ""Commercial · Revenue Mgmt""). Never merge or drop a named page.
- Otherwise, if the brief covers two or more distinct business areas (different processes or entities, e.g. flights vs. crew vs. maintenance) or asks for tabs/pages, split the dashboard into 2-4 pages, one per area.
- Set `page` on EVERY widget to its page's name. Each page has its own 2-4 Hero KPIs and 3-6 charts; at most 6 widgets per page (8 pages, 48 widgets at most). This replaces the single-page widget count.
- Every page has at least 2 Hero KPIs and at least 3 charts. When the brief lists breakdowns for a page (""by month, departure city, route and delay reason""), give each listed breakdown its own chart on that page. Order widgets page by page.
- Filters: one that matters everywhere (date, airport, region) has no `page`. One that only matters to one page's widgets (e.g. ""Crew Base"" on a crew page, ""Severity"" on a disruptions page) sets `page` on the filter (inside `globalFilterCandidates`) to that page's name.
- A single-area brief is one page: omit `page`.
";
        }

        private string GenerateStrategyPrompt(
            string schema,
            string briefJson,
            DataCapabilities caps,
            string existingWidgetsSummary,
            string businessContext = null,
            string pagesBlock = "")
        {
            var businessBlock = string.IsNullOrWhiteSpace(businessContext)
                ? ""
                : businessContext + @"
# BUSINESS-FIRST RULES (NON-NEGOTIABLE WHEN BUSINESS CONTEXT IS PRESENT)
1. Hero KPIs and headline metrics come from business metrics (`business_metric: true` measures) whenever they fit the brief. Use the measure `id` and copy its `expr` exactly; never rewrite a business metric's formula.
2. Title widgets with the business metric name (e.g. ""On-Time Performance"", not ""on_time_rate"").
3. Prefer breakdowns along the business model's entities and relationships (e.g. by airport, by route, by disruption cause) over technical columns.
4. Apply the business rules to definitions and `description` (what counts as on time or disrupted, null meanings, units such as 0-1 ratios shown as percent, grain). Do not add exclusion filters from the rules unless the brief asks for them.
5. A business metric without a schema measure may be composed only from schema columns, and only if its meaning makes the formula unambiguous; otherwise leave it out and say so in notes.
6. In notes, name the business metrics and rules you used.
";

            // what the board can draw, and what an expert in this industry would put on it
            var catalogue = global::Valuepulse.Backend.Agents.Tools.Helpers.VisualCatalog.Block(caps.HasTime);
            var expertise = global::Valuepulse.Backend.Agents.Tools.Helpers.IndustryPlaybooks.Block(briefJson, businessContext, schema);

            var extendExisting = !string.IsNullOrWhiteSpace(existingWidgetsSummary);

            var existingBlock = extendExisting
                ? $@"
# EXISTING WIDGETS ON THE BOARD (AUTHORITATIVE COVERAGE)
The lines below describe widgets already on the board — dimensions, measures, types, and semantic table ids.

{existingWidgetsSummary.Trim()}

# MERGE RULES (EXTENSION MODE — NON-NEGOTIABLE)
- Your JSON `widgets` array MUST list **only net-new widgets** to add. Do not recreate, rename, or lightly rephrase widgets that duplicate the coverage above.
- **No duplicate intent:** Do not propose another chart that answers the same question as an existing row (same primary measures + same breakdown dimensions + same visual role), unless the analytic brief explicitly demands a deliberate variant.
- **Different angles:** Prefer new time grains, new segments, comparisons, or metrics **not** already listed in the existing lines.
- **Global filters:** You may still output `globalFilterCandidates` when they support the *new* widgets; avoid suggesting redundant slicers for physical columns already used as global filters elsewhere in the session when avoidable.

"
                : "";

            var countAndLayoutConstraints = extendExisting
                ? @"1. **Target Count (extension):** Propose **3 to 8** new widgets only (fewer is fine if the brief is narrow). Do **not** output a full 9–12 widget cockpit.
2. **Hero section (extension):** At most **2** new Hero/Scalar/KPI widgets, and **only** for metrics **not** already covered by an existing widget's measures list above.
3. **Density:** Each new non-Hero widget should use at least 2 data series or dimensions where the schema supports it.
4. **Diversity (new widgets only):** Among the widgets you output, at most **2** bar/column (Ranking) charts; prioritize non-overlap with existing chart types and measures."
                : @"1. **Count:** 6 to 12 widgets - as many as the questions need, no filler. Fewer, sharper widgets beat a full cockpit.
2. **Headline numbers:** 2-4 'Scalar' widgets, one measure each, the numbers this audience checks first.
3. **Every other widget answers one named business question** - write that question as the first sentence of its `description`.
4. **Diversity:** Max 3 bar/column charts in the entire dashboard. Use the specific visuals from the catalogue (maps, seat map, correlation, heatmap) wherever the data and the question fit them. When ANALYSIS OPPORTUNITIES are listed, use them where they fit the brief.";

            var layoutStrategy = extendExisting
                ? @"# LAYOUT STRATEGY (EXTENSION)
- Add widgets that **fill gaps** versus EXISTING WIDGETS: new questions, new dimensions, or new metrics from the schema.
- Do **not** mirror the existing hero row unless the brief requires a missing KPI.
- Mix Trend / Driver / Ranking patterns that are **underrepresented** above."
                : @"# DESIGN THINKING (do this first; summarise it in `notes`)
1. **Audience:** who reads this board and which decisions they make with it (use the SUBJECT-MATTER EXPERTISE when present).
2. **Must-answer:** list every metric, question or view the user literally asked for (e.g. ""average price per seat"", ""distinct flight paths""). Each gets its own widget using the MOST DIRECT visual from the catalogue - ""per seat"" -> SeatMap, ""flight paths / routes / lanes"" -> PathMap, ""by state / by country / by market"" -> Choropleth, ""where / which stations"" -> PointMap - plus a Scalar when a single number is asked for. Must-answers come before any generic widget. Never replace an asked-for view with a generic chart.
3. **Context:** add only what helps the audience act on the must-answers: a Trend for direction (by month or week, never daily points across months), a Ranking for where, a Composition for mix, a Correlation for why. Use the industry's standard KPI names and definitions when the data supports them; say in notes which standard KPIs the data cannot support.
4. **Notes must include:** 'Audience: ...', 'Asked -> widget: ...' for every must-answer, and any asked-for view the data cannot support (and why).";

            // This is the revised prompt template
            return $@"
You are a an exacting and precise Dashboard Architect AI. Your primary function is to create a 'Cockpit-Style' dashboard plan by strictly adhering to the provided schema.

# ANALYTIC BRIEF (User Strategy)
{briefJson}

# DATA REALITY (The EXACT Schema You MUST Adhere To)
{schema}

{businessBlock}
{expertise}
{catalogue}
{existingBlock}
# SYSTEM CONSTRAINTS (NON-NEGOTIABLE)
{countAndLayoutConstraints}
5. **Identifier integrity:** 
   - `table_name` values in the schema are already dialect-quoted. Copy them exactly — do not re-quote, strip quotes, or modify them in any way.
   - `columnName` in `globalFilterCandidates` must be the exact value from the `column` field of a `type: physical` dimension. Never a derived expression.

6. # GLOBAL FILTERS (STRICT PHYSICAL COLUMN POLICY � NON-NEGOTIABLE)

You must identify 1�3 Dimensions to act as Global Filters (dashboard slicers).

MANDATORY RULES:

1. You MUST select filters ONLY from dimensions whose `type` is `physical`.
2. The `columnName` MUST be copied EXACTLY from the schema�s `column` field.
3. The `columnName` MUST represent a direct physical column � no transformations.

STRICTLY FORBIDDEN in Global Filters:
- Any `derived` dimension
- Any expression containing CASE
- Any expression containing EXTRACT
- Any expression containing functions (e.g., LENGTH, TRIM, COALESCE)
- Any aggregate functions (SUM, AVG, COUNT, MIN, MAX, etc.)
- Any window functions (OVER, NTILE, ROW_NUMBER, RANK, etc.)
- Any calculated or computed expressions of any kind

Global Filters must be simple, row-level, physical columns that are safe to use directly inside a SQL WHERE clause.

If no suitable physical dimensions exist, return an empty `globalFilterCandidates` array.

{layoutStrategy}
{pagesBlock}

# FIELD EXPRESSION RULES (COMPILER-STRICT — READ CAREFULLY)

There are exactly two types of fields in the schema:

**Type A — `type: physical`**
These are raw columns. The `column` field holds the physical column name.
- Set `expression` to the physical column name exactly as it appears in `column`.
- Example: schema has `column: order_total_usd` → `""expression"": ""order_total_usd""`

**Type B — `type: derived`**
These are pre-authored SQL expressions. The `logic` or `expr` field holds the full expression.
- Set `expression` to the EXACT string from `logic`/`expr`. Copy it character-for-character.
- The semantic `id` is a logical name only. NEVER use it as the expression.
- Example: schema has `logic: CAST(transaction_ts AS DATE)` → `""expression"": ""CAST(transaction_ts AS DATE)""`

**Derived metrics you can CALCULATE (when no schema field exists)**
If the user's intent clearly requires a ratio or combination that is NOT in the schema,
you MAY compose an expression from physical columns that DO exist in the schema.
Rules for composed expressions:
- Only reference column names you can see under `column` fields in the schema.
- Use NULLIF for any division: `SUM(a) / NULLIF(SUM(b), 0)`
- Assign a clear `id` and `name`. Set `sourceTableId` to the table the columns come from.
- Do NOT invent column names. If you are unsure a column exists, do not use it.

**Always required on every metric and dimension:**
- `id` — copied exactly from the schema id, or a new camelCase id for composed fields
- `expression` — physical column name OR derived logic OR composed SQL (per rules above)
- `sourceTableId` — the `table_id` value from the schema. Never omit this.

    # DATA CONTRACT REQUIREMENTS
    Populate `dataContract` keys for complex charts:
    - **Correlation:** `xAxisMetric`, `yAxisMetric`, `entityDimension`
    - **Flow:** `sourceDimension`, `targetDimension`, `weightMetric`
    - **Hierarchy:** `hierarchyDimensions` (Ordered list)
    - **Geospatial / PointMap:** `dimensions` (the place; coordinates are added), `metrics` (Value).
    - **Choropleth:** `dimensions` (one region field), `metrics` (Value).
    - **PathMap:** `dimensions` (origin location, then destination location), `metrics` (Value).
    - **SeatMap:** `dimensions` (fare class or cabin), `metrics` (additive values: revenue, bookings).

# OUTPUT FORMAT (EXACT JSON OBJECT REQUIRED)
{{
  ""notes"": [
      ""Focus: sales and customer behaviour."",
      ""Filters: `channel` and `payment_type` from `order_header` (few values, used across the board).""
  ],
  ""globalFilterCandidates"": [
      {{ 
         ""id"": ""GF_Channel"", 
         ""label"": ""Channel"", 
         ""semanticTarget"": {{
            ""tableId"": ""SzIwg1APAkiQmfbWj7ykO4D4FdlcK8ozGpe-a-jESro"", 
            ""tableName"": ""`dbname`.`schemaname`.`tablename`"", 
            ""columnName"": ""channel"", 
            ""dataType"": ""string"" 
         }} 
      }}
  ],
  ""widgets"": [
      {{
        ""title"": ""Total Order Value"",
        ""layoutRole"": ""Hero"",
        ""visualPattern"": ""Scalar"", 
        ""metrics"": [ 
            {{ 
                ""id"": ""order_total_usd"", 
                ""name"": ""Total Order Value"", 
                ""expression"": ""SUM(order_total_usd)"", 
                ""sourceTableId"": ""SzIwg1APAkiQmfbWj7ykO4D4FdlcK8ozGpe-a-jESro"",
                ""format"": ""currency""
            }} 
        ],
        ""dimensions"": []
      }}
  ]
}}
";
        }

        //private string CreateSlug(string name)
        //{
        //    if (string.IsNullOrWhiteSpace(name)) return "col_" + Guid.NewGuid().ToString().Substring(0, 8);
        //    var slug = System.Text.RegularExpressions.Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_');
        //    return string.IsNullOrEmpty(slug) ? "col_" + Guid.NewGuid().ToString().Substring(0, 8) : slug;
        //}

        private string CreateSlug(string name, string id, string expression)
        {
            // Priority: name → id → stripped expression
            string candidate = name;
            if (string.IsNullOrWhiteSpace(candidate)) candidate = id;

            if (string.IsNullOrWhiteSpace(candidate) && !string.IsNullOrWhiteSpace(expression))
            {
                // Strip the outermost aggregate function to get a readable name.
                // e.g. "SUM(order_total_usd)" → "order_total_usd"
                // e.g. "CAST(timestamp AS DATE)" → "timestamp"
                var exprClean = System.Text.RegularExpressions.Regex.Replace(
                    expression, @"^\w+\((.+)\)$", "$1",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                candidate = exprClean;
            }

            if (string.IsNullOrWhiteSpace(candidate))
                return "col_" + Guid.NewGuid().ToString("N")[..8];

            // Normalise to lowercase alphanumeric + underscore only.
            // This guarantees the alias is a valid unquoted identifier in every SQL dialect.
            var slug = System.Text.RegularExpressions.Regex.Replace(
                candidate.ToLowerInvariant(),
                @"[^a-z0-9]+",
                "_")
                .Trim('_');

            // Ensure slug does not start with a digit (invalid identifier in all dialects).
            if (slug.Length > 0 && char.IsDigit(slug[0]))
                slug = "col_" + slug;

            // Hard cap: some dialects have a 128-char identifier limit.
            if (slug.Length > 60)
                slug = slug[..60].TrimEnd('_');

            return string.IsNullOrEmpty(slug)
                ? "col_" + Guid.NewGuid().ToString("N")[..8]
                : slug;
        }
        private class DataCapabilities
        {
            public bool HasTime { get; set; }
            public bool SupportsCorrelation { get; set; }
            public bool SupportsFlow { get; set; }
            public bool SupportsHierarchy { get; set; }
            public bool SupportsGeospatial { get; set; }
            public bool SupportsFinancial { get; set; }
            public bool SupportsDistribution { get; set; }
        }

        private DashboardStrategyPlan ExtractAndParseJson(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new DashboardStrategyPlan();

            string cleanJson = null;
            int start = raw.IndexOf('{');

            // 1. Isolate JSON Object from potential Markdown/Text
            if (start >= 0)
            {
                int balance = 0;
                bool inString = false;

                for (int i = start; i < raw.Length; i++)
                {
                    char c = raw[i];
                    if (c == '"' && (i == 0 || raw[i - 1] != '\\')) inString = !inString;
                    if (!inString)
                    {
                        if (c == '{') balance++;
                        else if (c == '}')
                        {
                            balance--;
                            if (balance == 0)
                            {
                                cleanJson = raw.Substring(start, i - start + 1);
                                break;
                            }
                        }
                    }
                }
            }

            if (string.IsNullOrEmpty(cleanJson))
            {
                _logger.LogWarning("DashboardSuggestionTool: Could not isolate a valid JSON object.");
                return new DashboardStrategyPlan();
            }

            try
            {
                // 2. Configure Options with Tolerant Converters
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                    NumberHandling = JsonNumberHandling.AllowReadingFromString
                };

                // Add the strict converters that handle "String vs Object" hallucinations
                options.Converters.Add(new TolerantDataContractConverter());
                options.Converters.Add(new TolerantMetricConverter());
                options.Converters.Add(new TolerantDimensionConverter());

                return JsonSerializer.Deserialize<DashboardStrategyPlan>(cleanJson, options) ?? new DashboardStrategyPlan();
            }
            catch (JsonException ex)
            {
                string snippet = cleanJson.Length > 200 ? cleanJson.Substring(0, 200) + "..." : cleanJson;
                _logger.LogError(ex, "DashboardSuggestionTool: JSON Parsing failed. Input snippet: {Snippet}", snippet);
                return new DashboardStrategyPlan();
            }
        }

        // ==================================================================================
        // ROBUST CONVERTERS (Fixes LLM Hallucinations: String "Revenue" vs Object {..})
        // ==================================================================================

        public class TolerantDataContractConverter : JsonConverter<VisualDataContract>
        {
            public override VisualDataContract Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                // Safety Checks
                if (reader.TokenType == JsonTokenType.StartArray) { reader.Skip(); return null; }
                if (reader.TokenType == JsonTokenType.Null) return null;
                if (reader.TokenType == JsonTokenType.String) return null; // A Contract cannot be a string

                using (var doc = JsonDocument.ParseValue(ref reader))
                {
                    // Create NEW options to ensure nested properties (xAxisMetric, etc.) use the tolerant converters
                    var safeOptions = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        NumberHandling = JsonNumberHandling.AllowReadingFromString
                    };
                    safeOptions.Converters.Add(new TolerantMetricConverter());
                    safeOptions.Converters.Add(new TolerantDimensionConverter());

                    return JsonSerializer.Deserialize<VisualDataContract>(doc.RootElement.GetRawText(), safeOptions);
                }
            }
            public override void Write(Utf8JsonWriter writer, VisualDataContract value, JsonSerializerOptions options)
            {
                JsonSerializer.Serialize(writer, value, options);
            }
        }

        public class TolerantMetricConverter : JsonConverter<MetricInfo>
        {
            public override MetricInfo Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                // Case 1: LLM returned a String (e.g., "Revenue") instead of an Object
                // We autocorrect this to a valid MetricInfo object.
                if (reader.TokenType == JsonTokenType.String)
                {
                    var val = reader.GetString();
                    return new MetricInfo { Id = val, Name = val, Expression = val };
                }

                // Case 2: LLM returned the correct Object structure
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    using (var doc = JsonDocument.ParseValue(ref reader))
                    {
                        var root = doc.RootElement;
                        // Manual mapping required to prevent recursion stack overflow if we just called Deserialize again
                        return new MetricInfo
                        {
                            Id = GetStr(root, "id"),
                            Name = GetStr(root, "name"),
                            SqlAlias = GetStr(root, "sqlAlias"),
                            Expression = GetStr(root, "expression"),
                            SourceTableId = GetStr(root, "sourceTableId"),
                            Format = GetStr(root, "format")
                        };
                    }
                }

                reader.Skip();
                return null;
            }

            public override void Write(Utf8JsonWriter writer, MetricInfo value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);

            // Helper to get string property safely (Case-Insensitive)
            private string GetStr(JsonElement e, string propName)
            {
                foreach (var p in e.EnumerateObject())
                {
                    if (p.Name.Equals(propName, StringComparison.OrdinalIgnoreCase))
                        return p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString();
                }
                return null;
            }
        }

        public class TolerantDimensionConverter : JsonConverter<DimensionInfo>
        {
            public override DimensionInfo Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                // Case 1: Handle String Hallucination
                if (reader.TokenType == JsonTokenType.String)
                {
                    var val = reader.GetString();
                    return new DimensionInfo { Id = val, Name = val, Expression = val };
                }

                // Case 2: Handle Correct Object
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    using (var doc = JsonDocument.ParseValue(ref reader))
                    {
                        var root = doc.RootElement;
                        return new DimensionInfo
                        {
                            Id = GetStr(root, "id"),
                            Name = GetStr(root, "name"),
                            SqlAlias = GetStr(root, "sqlAlias"),
                            Expression = GetStr(root, "expression"),
                            Type = GetStr(root, "type"),
                            SourceTableId = GetStr(root, "sourceTableId")
                        };
                    }
                }

                reader.Skip();
                return null;
            }

            public override void Write(Utf8JsonWriter writer, DimensionInfo value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);

            private string GetStr(JsonElement e, string propName)
            {
                foreach (var p in e.EnumerateObject())
                {
                    if (p.Name.Equals(propName, StringComparison.OrdinalIgnoreCase))
                        return p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString();
                }
                return null;
            }
        }

        private static readonly string[] ForbiddenWhereTokens =
        {
            " over(",        // window functions
            " row_number(",
            " rank(",
            " dense_rank(",
            " lag(",
            " lead(",
            " sum(",
            " avg(",
            " min(",
            " max(",
            " count(",
            " select "
        };

        private bool IsSafeForWhereClause(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression))
                return false;

            var normalized = expression.ToLowerInvariant();

            return !ForbiddenWhereTokens.Any(t => normalized.Contains(t));
        }


    }
}
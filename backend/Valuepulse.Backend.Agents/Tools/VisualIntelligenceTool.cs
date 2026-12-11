using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools
{
    public class VisualIntelligenceTool : ITool
    {
        public string Name => "visual_intelligence_tool";
        public string Description => "Analyzes data physics to issue final visualization directives (Chart Type, Axes, Formats, Icons).";
        public string GetParametersSchema() => @"{ ""query_contexts"": ""List of ExecutedQueryContext objects."" }";

        private readonly OpenAIService _openAIService;
        private readonly ILogger<VisualIntelligenceTool> _logger;

        public VisualIntelligenceTool(OpenAIService openAIService, ILogger<VisualIntelligenceTool> logger)
        {
            _openAIService = openAIService;
            _logger = logger;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            if (!parameters.TryGetValue("query_contexts", out var ctxObj))
                return new List<ExecutedQueryContext>();

            var contexts = DeserializeContexts(ctxObj);
            if (!contexts.Any()) return contexts;

            var scopedMetadata = context.ScopedMetadata;

            // 1. Calculate Data Profiles using new Physics Engine
            var batchPayload = new Dictionary<string, object>();
            for (int i = 0; i < contexts.Count; i++)
            {
                var ctx = contexts[i];
                var columns = scopedMetadata.SelectMany(m => m.ColumnsWithProfiles).ToList();



                var ctxColumns = ctx.QueryResult.Output.Columns.Data;

                // Build lookup dictionary from your metadata source
                var classificationLookup = columns
                    .GroupBy(
                        c => c.Column.Name.Trim(),
                        StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        g => g.Key,
                        g => g
                            .Select(x => x.Column.Classification)
                            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.AttributeLabel)),
                             StringComparer.OrdinalIgnoreCase);

                // Map classification into ctx
                foreach (var col in ctxColumns)
                {
                    if (classificationLookup.TryGetValue(col.Name, out var classification))
                    {
                        col.Classification = classification.CategoryLabel;
                    }
                }

                var profile = BuildDataPhysicsProfile(ctx.QueryResult);

                // Keep the semantic samples for the LLM context
                var samples = ctx.QueryResult.Output?.Rows?.Data?.Take(3).ToList() ?? new List<List<object>>();

                batchPayload[$"Q_{i}"] = new
                {
                    Title = ctx.QueryResult.Title,
                    UserIntent = ctx.VisualPattern ?? "General",
                    LayoutRole = ctx.LayoutRole ?? "Driver",
                    DataPhysics = profile, // Feed the entire rich profile
                    Samples = samples
                };
            }

            // 2. Batch AI Inference
            var prompt = GenerateBatchPrompt(JsonSerializer.Serialize(batchPayload));
            var response = await _openAIService.GetChatCompletionForComponentAsync(prompt, "intelligent-dash-chart-selection-tool");
            var decisions = ParseDecisions(response);

            // 3. Map Decisions Back to Contexts
            for (int i = 0; i < contexts.Count; i++)
            {
                string key = $"Q_{i}";
                if (decisions.TryGetValue(key, out var directive))
                {
                    AssignIcon(directive);
                    contexts[i].Directive = directive;
                    if (contexts[i].Directive.AxisMapping == null)
                        contexts[i].Directive.AxisMapping = new AxisMapping();
                }
                else
                {
                    contexts[i].Directive = new VisualDirective
                    {
                        ChartType = "table",
                        HeadlineInsight = "Data processed successfully.",
                        AxisMapping = new AxisMapping()
                    };
                }
            }

            return contexts;
        }

        /// <summary>
        /// NEW AI-DRIVEN METHOD for single widget regeneration.
        /// Guides the AI to honor the user's chart preference, allowing overrides only for critical data mismatches.
        /// It requires the AI to justify any changes, providing intelligent feedback to the user.
        /// </summary>
        public async Task<ExecutedQueryContext> GenerateDirectiveWithIntentAsync(ExecutedQueryContext context)
        {
            // 1. Get the User's Explicit Request
            string userPreference = context.QueryResult.RecommendedChartType?.ToLowerInvariant() ?? "table";

            // 2. Profile the Data (The New "Data Physics")
            var profile = BuildDataPhysicsProfile(context.QueryResult);

            if (profile.Columns == null || !profile.Columns.Any())
            {
                context.Directive = new VisualDirective { ChartType = "empty", HeadlineInsight = "Query returned no data." };
                return context;
            }

            // Retain 3-row sample for semantic context
            var samples = context.QueryResult.Output?.Rows?.Data?.Take(3).ToList() ?? new List<List<object>>();

            // 3. Construct the Payload for the AI
            var payload = new
            {
                Title = context.QueryResult.Title,
                UserIntent = context.VisualPattern ?? "General",
                UserChartPreference = userPreference,
                DataPhysics = profile,
                Samples = samples
            };

            // 4. Generate a new, highly-specific prompt
            var prompt = GenerateIntentDrivenPrompt(JsonSerializer.Serialize(payload));
            var response = await _openAIService.GetChatCompletionForComponentAsync(prompt, "intelligent-dash-chart-selection-tool");

            // 5. Parse the single decision from the AI
            var directive = ParseSingleDecision(response);

            // 6. Resolve Icon based on AI category
            AssignIcon(directive);

            // 7. Attach the final, intelligent directive to the context
            context.Directive = directive;
            return context;
        }


        /// <summary>
        /// Analyzes the "Data Physics" (schema, cardinality, values) to autonomously determine 
        /// the optimal visualization strategy without relying on user preferences.
        /// </summary>
        public async Task<ExecutedQueryContext> GenerateAutonomousDirectiveAsync(QueryModel query)
        {
            // 1. Initialize the Context
            var context = new ExecutedQueryContext
            {
                QueryResult = query,
                VisualPattern = "Autonomous",
                LayoutRole = "Driver"
            };

            // 2. Profile the Data
            var profile = BuildDataPhysicsProfile(query);

            if (profile.Columns == null || !profile.Columns.Any())
            {
                context.Directive = new VisualDirective
                {
                    ChartType = "empty",
                    HeadlineInsight = "No data available for analysis."
                };
                return context;
            }

            var samples = query.Output?.Rows?.Data?.Take(3).ToList() ?? new List<List<object>>();

            // 3. Construct the Pure Data Payload
            var payload = new
            {
                Title = query.Title,
                DataPhysics = profile,
                Samples = samples
            };

            // 4. Generate the Inference-First Prompt
            var prompt = GenerateInferencePrompt(JsonSerializer.Serialize(payload));

            // 5. Execute AI
            var response = await _openAIService.GetChatCompletionForComponentAsync(prompt, "intelligent-dash-chart-selection-tool");

            // 6. Parse Decision
            var directive = ParseSingleDecision(response);

            // 7. Post-Processing
            AssignIcon(directive);
            context.Directive = directive;

            return context;
        }

        public async Task<ExecutedQueryContext> GenerateDirectiveFromPhysicsAsync(QueryModel query)
        {
            var context = new ExecutedQueryContext
            {
                QueryResult = query,
                VisualPattern = "Physics-Driven",
                LayoutRole = "Driver"
            };

            // ================================
            // STEP 1: BUILD DETERMINISTIC PHYSICS
            // ================================
            var physics = BuildDataPhysicsProfile(query);

            if (physics.RowCount == 0 || physics.ColumnCount == 0)
            {
                context.Directive = new VisualDirective
                {
                    ChartType = "empty",
                    HeadlineInsight = "Query returned no data."
                };
                return context;
            }

            // ================================
            // STEP 2: CREATE AI-READY PAYLOAD
            // ================================
            var aiPayload = new
            {
                Title = query.Title,
                RowCount = physics.RowCount,
                ColumnCount = physics.ColumnCount,

                Shape = physics.Shape,

                Signals = physics.Signals,

                Columns = physics.Columns.Select(c => new
                {
                    c.Name,
                    c.Classification,
                    c.Samples,
                    c.IsMetric,
                    c.IsDimension,
                    c.IsTime,
                    c.IsCurrency,
                    c.IsPercent,
                    c.CardinalityClass,
                    c.DistinctCount,
                    c.Min,
                    c.Max,
                    c.Mean,
                    c.StdDev
                }),

                CorrelationMatrix = physics.CorrelationMatrix
            };

            string payloadJson = JsonSerializer.Serialize(aiPayload,
                new JsonSerializerOptions { WriteIndented = false });

            // ================================
            // STEP 3: BUILD STRICT PROMPT
            // ================================
            string prompt = $@"
You are a Senior Data Visualization Architect.

Your task is to choose the BEST visualization strictly based on structured Data Physics.

# STRICT ALLOWED CHART TYPES
You MUST ONLY select a `chartType` from this exact list:[{AllowedChartsString}]

# DECISION LOGIC PRIORITY

1) If Signals.IsScalarDataset = true → MUST return 'kpi' or 'gauge'
2) If Signals.HasGeoCoordinates = true → MUST return 'map'
3) If Signals.HasTimeSeries = true AND MetricCount >=1 → prefer 'line' or 'area'
4) If Financial Data (Open/Close) → prefer 'candle'
5) If Flow Data (Source/Target) → prefer 'sankey' or 'chord'
6) If Signals.HasCorrelationCandidate = true AND strong correlation (>0.7) → prefer 'scatter'
7) If Signals.HasHierarchy = true → prefer 'treemap' or 'sunburst'
8) If Signals.HasHighCardinalityDimension = true → use 'bar' with featureFlags:['dataZoom']
9) If Statistical/Distribution → prefer 'boxplot'
10) If 1 dimension + 1 metric:
   - Low cardinality → 'pie', 'donut', or 'funnel'
   - Medium/High → 'bar'

# INSIGHT RULE
- headlineInsight: the rows are the COMPLETE result of a query that already applied the question's filters, ranking and limit (a single row answering ""which X has the most"" IS the top one). State what it shows; never say the data is a sample, a single row or cannot confirm the answer.

# FORMAT RULES
- If column IsCurrency = true → ""$#,##0""
- If column IsPercent = true → ""0.0%""

# AXIS RULES
- xAxisColumn MUST be a Dimension or Time column
- yAxisColumns MUST be Metric columns

*** MAP CHART RULES (CRITICAL) ***
When recommending a 'map' chart type or generating an AxisMapping for geographical data, you MUST strictly follow this mapping:
- `yAxisColumns`: Must contain ONLY the Latitude column name.
- `xAxisColumn`: Must contain ONLY the Longitude column name.
- `seriesColumn`: Must contain the location name (e.g., City, Airport Code, Dimension).
Never mix these up. Latitude is always Y, Longitude is always X.

# INPUT DATA PHYSICS
{payloadJson}

# OUTPUT (STRICT JSON ONLY)
{{
  ""chartType"": ""string"",
  ""headlineInsight"": ""string"",
  ""axisMapping"": {{
      ""xAxisColumn"": ""string"",
      ""yAxisColumns"": [""string""],
      ""seriesColumn"": ""string""
  }},
  ""formatRules"": {{ ""columnName"": ""format"" }},
  ""featureFlags"": [""optional""]
}}
";
            // ================================
            // STEP 4: CALL AI
            // ================================
            var response = await _openAIService.GetChatCompletionForComponentAsync(prompt, "intelligent-dash-chart-selection-tool");

            var directive = ParseSingleDecision(response);

            // ================================
            // STEP 5: SAFETY VALIDATION
            // ================================

            if (directive.AxisMapping == null)
                directive.AxisMapping = new AxisMapping();

            // Validate KPI correctness
            if (physics.Signals.IsScalarDataset && directive.ChartType != "kpi")
                directive.ChartType = "kpi";

            // Validate Map correctness
            if (physics.Signals.HasGeoCoordinates && directive.ChartType != "map")
                directive.ChartType = "map";

            // Ensure xAxis exists
            if (string.IsNullOrWhiteSpace(directive.AxisMapping.XAxisColumn))
            {
                var firstDim = physics.Columns.FirstOrDefault(c => c.IsDimension || c.IsTime);
                if (firstDim != null)
                    directive.AxisMapping.XAxisColumn = firstDim.Name;
            }

            AssignIcon(directive);

            context.Directive = directive;

            return context;
        }

        /// <summary>
        /// Performs heavy-lifting AI analysis on limited data to fully map Dimensions, Measures, and Axes
        /// for the optimal visualization strategy.
        /// </summary>
        /// <param name="query">The raw query model containing schema and limited rows.</param>
        /// <returns>A rich context object with AI-generated Axis mappings and Chart configuration.</returns>
        public async Task<ExecutedQueryContext> AnalyzeAndMapDataAsync(QueryModel query)
        {
            return await AnalyzeAndMapDataCoreAsync(query, forSqlExecutionFlow: false, userQuestion: null);
        }

        /// <summary>
        /// Same as <see cref="AnalyzeAndMapDataAsync"/> but asks the model for a human-facing <c>widgetTitle</c>
        /// (used for KPI/chart labels) and optionally includes the user question for intent.
        /// Used by the SQL chat execution pipeline only.
        /// </summary>
        public async Task<ExecutedQueryContext> AnalyzeAndMapDataForSqlExecutionAsync(QueryModel query, string userQuestion = null)
        {
            return await AnalyzeAndMapDataCoreAsync(query, forSqlExecutionFlow: true, userQuestion);
        }

        private async Task<ExecutedQueryContext> AnalyzeAndMapDataCoreAsync(QueryModel query, bool forSqlExecutionFlow, string userQuestion)
        {
            // 1. Initialize Context
            var context = new ExecutedQueryContext
            {
                QueryResult = query,
                VisualPattern = "Autonomous Analysis",
                LayoutRole = "Driver"
            };

            // 2. Profile Data 
            var profile = BuildDataPhysicsProfile(query);

            if (profile.Columns == null || !profile.Columns.Any())
            {
                context.Directive = new VisualDirective
                {
                    ChartType = "empty",
                    HeadlineInsight = "No data available to map."
                };
                return context;
            }

            var samples = query.Output?.Rows?.Data?.Take(3).ToList() ?? new List<List<object>>();

            string preSelectedChart = query.RecommendedChartType;
            bool hasPreSelection = !string.IsNullOrWhiteSpace(preSelectedChart)
                                   && !preSelectedChart.Equals("table", StringComparison.OrdinalIgnoreCase);

            object payload = forSqlExecutionFlow
                ? new
                {
                    Title = query.Title,
                    UserQuestion = string.IsNullOrWhiteSpace(userQuestion) ? null : userQuestion.Trim(),
                    PreSelectedChartType = hasPreSelection ? preSelectedChart : (string)null,
                    DataPhysics = profile,
                    DataSamples = samples
                }
                : new
                {
                    Title = query.Title,
                    PreSelectedChartType = hasPreSelection ? preSelectedChart : (string)null,
                    DataPhysics = profile,
                    DataSamples = samples
                };

            string chartTypeInstruction = hasPreSelection
                ? $@"# CHART TYPE CONSTRAINT
    The chart type has already been determined as `{preSelectedChart}` by a deterministic classifier.
    You MUST use `{preSelectedChart}` as your `chartType`. Focus on providing the correct axis mapping and formatting for this chart type."
                : $@"# CHART TYPE SELECTION
    Select the best chart type from this list: [{AllowedChartsString}]";

            string widgetTitleBlock = forSqlExecutionFlow
                ? $@"
    # WIDGET TITLE (required)
    - Provide a concise ``widgetTitle`` (2-6 words) in plain business language for the visualization header.
    - For KPI or gauge, describe the metric in human terms (never raw SQL identifiers or snake_case column names).
    - If ``UserQuestion`` is present in the input profile, align phrasing with that intent when it fits.
"
                : "";

            string outputJson = forSqlExecutionFlow
                ? $@"
    # OUTPUT (Strict JSON)
    {{
      ""chartType"": ""string"",
      ""category"": ""string"",
      ""headlineInsight"": ""string"",
      ""widgetTitle"": ""string"",
      ""axisMapping"": {{
        ""xAxisColumn"": ""string"",
        ""yAxisColumns"": [""string""],
        ""seriesColumn"": ""string""
      }},
      ""formatRules"": {{ ""columnName"": ""formatString"" }}
    }}
    "
                : $@"
    # OUTPUT (Strict JSON)
    {{
      ""chartType"": ""string"",
      ""category"": ""string"",
      ""headlineInsight"": ""string"",
      ""axisMapping"": {{
        ""xAxisColumn"": ""string"",
        ""yAxisColumns"": [""string""],
        ""seriesColumn"": ""string""
      }},
      ""formatRules"": {{ ""columnName"": ""formatString"" }}
    }}
    ";

            string prompt = $@"
    You are a Data Visualization Architect. Perform a deep structural analysis of the provided dataset profile.

    # STRICT ALLOWED CHART TYPES
    You MUST ONLY select a `chartType` from this exact string list: [{AllowedChartsString}]

    {chartTypeInstruction}

    # YOUR MISSION
    1. **Classify Columns:** Review the `DataPhysics` to confirm Dimensions vs Measures.
    2. **Map Axes:** Assign the identified columns to the visualization axes.
    3. **Provide formatting rules** for currency, percentage, or date columns.

    # AXIS MAPPING LOGIC
    - **xAxisColumn:** Must be the primary Dimension (Time, Category, Region, Source node).
    - **yAxisColumns:** Must be the primary Measures (Revenue, Count, %. etc).
    - **seriesColumn:** (Optional) Use for segmentation/grouping or Target nodes.

    *** MAP CHART RULES (CRITICAL) ***
    When mapping geographical data (map chart), you MUST strictly follow this mapping:
    - `yAxisColumns`: Must contain ONLY the Latitude column name.
    - `xAxisColumn`: Must contain ONLY the Longitude column name.
    - `seriesColumn`: Must contain the location name (e.g., City, Airport Code, Dimension).
    Never mix these up. Latitude is always Y, Longitude is always X.
{widgetTitleBlock}
    # INPUT PROFILE
    {JsonSerializer.Serialize(payload)}

{outputJson}
    ";

            // 5. Execute AI
            var response = await _openAIService.GetChatCompletionForComponentAsync(prompt, "intelligent-dash-chart-selection-tool");

            // 6. Parse and Validate
            var directive = ParseSingleDecision(response);

            if (directive.AxisMapping == null) directive.AxisMapping = new AxisMapping();

            if (hasPreSelection)
            {
                directive.ChartType = SanitizeChartType(preSelectedChart);
            }

            // the model may still pick a radar on its own: only a few items on one scale; a ranking is a sorted bar
            if (string.Equals(directive.ChartType, "radar", StringComparison.OrdinalIgnoreCase)
                && query.Output?.Columns?.Data != null && query.Output.Rows?.Data != null
                && !Helpers.ChartShapeHeuristics.RadarFits(Helpers.ColumnClassifier.Classify(query.Output.Columns.Data, query.Output.Rows.Data), query.Output.Rows.Data))
                directive.ChartType = "bar";

            if (string.IsNullOrEmpty(directive.AxisMapping.XAxisColumn))
            {
                var firstDim = profile.Columns.FirstOrDefault(s => s.IsDimension || s.IsTime);
                if (firstDim != null) directive.AxisMapping.XAxisColumn = firstDim.Name;
            }

            if (forSqlExecutionFlow && !string.IsNullOrWhiteSpace(directive.WidgetTitle))
                directive.WidgetTitle = directive.WidgetTitle.Trim();

            KeepRateOnly(directive, profile, userQuestion);
            OneAxis(directive, profile, userQuestion);
            FocusMainMeasure(directive, profile, userQuestion);
            ChooseEmphasis(directive, profile, userQuestion);

            AssignIcon(directive);
            context.Directive = directive;

            return context;
        }

        /// <summary>
        /// Three or more measures on one bar or line chart (flights, minutes, revenue) share no scale: plot the one the
        /// question is about (else the first); the others stay in the table and tooltip.
        /// </summary>
        private static void FocusMainMeasure(VisualDirective directive, DataPhysicsProfile profile, string? userQuestion)
        {
            if (directive.PlotOnly != null) return;
            var type = (directive.ChartType ?? "").ToLowerInvariant();
            if (type is not ("bar" or "line" or "area" or "column")) return;
            static bool Numeric(object? v) => v != null && double.TryParse(v.ToString()!.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
            var values = profile.Columns
                .Where(p => p.IsMetric || (!p.IsTime && !p.IsGeoLatitude && !p.IsGeoLongitude && p.Samples?.Count > 0 && p.Samples.All(Numeric)
                                           && !System.Text.RegularExpressions.Regex.IsMatch(p.Name ?? "", @"(^|_)(id|code|year|month)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                .Select(p => p.Name).ToList();
            if (values.Count < 3) return;
            var words = System.Text.RegularExpressions.Regex.Split((userQuestion ?? "").ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 3).ToHashSet();
            static string Norm(string w) => w switch { "avg" => "average", "pct" => "percent", "cnt" => "count", "num" => "number", _ => w };
            // groups of different sizes compare fairly on averages and rates, not on totals
            double Score(string n)
            {
                var parts = System.Text.RegularExpressions.Regex.Split(n.ToLowerInvariant(), "[^a-z0-9]+").Select(Norm).ToList();
                double score = parts.Count(words.Contains);
                if (parts.Any(x => x is "average" or "mean" or "median" or "rate" or "share" or "percent" or "ratio")) score += 0.5;
                if (parts.Any(x => x is "total" or "sum" or "count")) score -= 0.5;
                return score;
            }
            var main = values.OrderByDescending(Score).ThenBy(values.IndexOf).First();
            if (directive.AxisMapping == null) directive.AxisMapping = new AxisMapping();
            directive.AxisMapping.YAxisColumns = new List<string> { main };
            directive.PlotOnly = new List<string> { main };
        }

        private static readonly System.Text.RegularExpressions.Regex MoneyWords =
            new(@"(revenue|sales|amount|cost|price|fare|spend|profit|income|usd|dollar)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// One value axis per chart (a second y-scale invents a correlation): the measures are grouped by unit (money,
        /// percent, anything else) and only the group of the measure the question is about is plotted, at most three
        /// series of a similar size. A combo left with one unit is drawn as lines over time, else bars. The other
        /// measures stay in the table and the tooltip.
        /// </summary>
        private static void OneAxis(VisualDirective directive, DataPhysicsProfile profile, string? userQuestion)
        {
            if (directive.PlotOnly != null) return;
            var type = (directive.ChartType ?? "").ToLowerInvariant();
            if (type is not ("bar" or "line" or "area" or "column" or "combo")) return;
            static bool Numeric(object? v) => v != null && double.TryParse(v.ToString()!.Replace(",", "").Replace("$", "").Replace("%", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
            static double Size(ColumnPhysics p) => p.Samples?.Select(v => double.TryParse(v?.ToString()!.Replace(",", "").Replace("$", "").Replace("%", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? Math.Abs(d) : 0).DefaultIfEmpty(0).Max() ?? 0;
            var values = profile.Columns
                .Where(p => p.IsMetric || (!p.IsTime && !p.IsGeoLatitude && !p.IsGeoLongitude && p.Samples?.Count > 0 && p.Samples.All(Numeric)
                                           && !System.Text.RegularExpressions.Regex.IsMatch(p.Name ?? "", @"(^|_)(id|code|year|month)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                .Where(p => !string.Equals(p.Name, directive.AxisMapping?.XAxisColumn, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(p.Name, directive.AxisMapping?.SeriesColumn, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (values.Count < 2) return;
            // long data (month x cabin x measures): one measure, one series per category; several measures would repeat
            // every month once per category as unlabelled bars
            var x0 = profile.Columns.FirstOrDefault(p => string.Equals(p.Name, directive.AxisMapping?.XAxisColumn, StringComparison.OrdinalIgnoreCase))
                     ?? profile.Columns.FirstOrDefault(p => p.IsTime);
            var seriesColumn = directive.AxisMapping?.SeriesColumn;
            if (string.IsNullOrWhiteSpace(seriesColumn) && x0?.IsTime == true)
                seriesColumn = profile.Columns.FirstOrDefault(p => p != x0 && p.IsDimension && !p.IsTime && !p.IsIdentifier
                                                                   && !p.IsGeoLatitude && !p.IsGeoLongitude
                                                                   && !values.Any(v => v.Name == p.Name))?.Name;
            var isLong = !string.IsNullOrWhiteSpace(seriesColumn);
            string Unit(ColumnPhysics p) =>
                p.IsPercent || RateWords.IsMatch((p.Name ?? "").Replace('_', ' ')) ? "percent"
                : p.IsCurrency || MoneyWords.IsMatch(p.Name ?? "") ? "money"
                : "other:" + (p.Name ?? "");
            var units = values.Select(Unit).Distinct().ToList();
            // one unit and a plain chart: nothing to split (FocusMainMeasure still trims three or more)
            if (units.Count == 1 && type != "combo" && !isLong) return;
            // "other" measures (flights, minutes, age) each have their own scale: they only share an axis with themselves
            var words = System.Text.RegularExpressions.Regex.Split((userQuestion ?? "").ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 3).ToHashSet();
            double Score(ColumnPhysics p)
            {
                var parts = System.Text.RegularExpressions.Regex.Split((p.Name ?? "").ToLowerInvariant(), "[^a-z0-9]+").ToList();
                double score = parts.Count(words.Contains);
                var ys = directive.AxisMapping?.YAxisColumns ?? new List<string>();
                if (ys.Count > 0 && string.Equals(ys[0], p.Name, StringComparison.OrdinalIgnoreCase)) score += 0.75;
                if (parts.Any(x => x is "pct" or "percent" or "gap" or "diff" or "difference" or "delta")) score -= 0.5;
                return score;
            }
            var main = values.OrderByDescending(Score).ThenBy(values.IndexOf).First();
            var size = Math.Max(Size(main), 1e-9);
            // a signed change (deviation, gap) and a level (share, rate) are different questions: never side by side
            static bool Signed(ColumnPhysics p) => p.Samples?.Any(v => double.TryParse(v?.ToString()!.Replace(",", "").Replace("$", "").Replace("%", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d < 0) == true
                                                   || System.Text.RegularExpressions.Regex.IsMatch(p.Name ?? "", @"(deviation|gap|diff|delta|change|variance|shortfall)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var keep = values
                .Where(v => Unit(v) == Unit(main))
                .Where(v => Signed(v) == Signed(main))
                .Where(v => v == main || (Size(v) <= size * 20 && Size(v) >= size / 20))
                .OrderBy(v => v == main ? 0 : 1).ThenBy(values.IndexOf)
                .Take(isLong ? 1 : 3)
                .Select(v => v.Name)
                .ToList();
            if (keep.Count == values.Count && type != "combo" && !isLong) return;
            directive.AxisMapping ??= new AxisMapping();
            if (isLong) directive.AxisMapping.SeriesColumn = seriesColumn;
            // a change (deviation, gap) per period and category reads as a grid centred on zero, not as grouped bars
            if (isLong && Signed(main) && x0?.IsTime == true && type is "bar" or "column" or "combo") directive.ChartType = "heatmap";
            directive.AxisMapping.YAxisColumns = keep;
            directive.PlotOnly = keep;
            if (type == "combo")
            {
                var x = profile.Columns.FirstOrDefault(p => string.Equals(p.Name, directive.AxisMapping.XAxisColumn, StringComparison.OrdinalIgnoreCase));
                directive.ChartType = x?.IsTime == true || profile.Columns.Any(p => p.IsTime) ? "line" : "bar";
            }
        }

        private static readonly System.Text.RegularExpressions.Regex Superlative =
            new(@"\b(worst|best|lowest|highest|top|bottom|most|least|biggest|smallest|largest|fewest|leading|lagging)\b(?:\s+(\d{1,2}))?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// "Which route is worst?": the answer is the first row(s) of a ranked bar chart. Those are drawn in colour (with
        /// their value) and the rest in grey, so the point of the chart is visible at a glance. Not for signed values
        /// (they diverge around zero) or several series (colour is identity there).
        /// </summary>
        private static void ChooseEmphasis(VisualDirective directive, DataPhysicsProfile profile, string? userQuestion)
        {
            var type = (directive.ChartType ?? "").ToLowerInvariant();
            if (type is not ("bar" or "column")) return;
            var m = Superlative.Match(userQuestion ?? "");
            if (!m.Success) return;
            if (!string.IsNullOrWhiteSpace(directive.AxisMapping?.SeriesColumn)) return;
            var plotted = directive.PlotOnly ?? directive.AxisMapping?.YAxisColumns ?? new List<string>();
            if (plotted.Count != 1) return;
            var x = profile.Columns.FirstOrDefault(p => string.Equals(p.Name, directive.AxisMapping?.XAxisColumn, StringComparison.OrdinalIgnoreCase));
            if (x?.IsTime == true) return;
            var measure = profile.Columns.FirstOrDefault(p => string.Equals(p.Name, plotted[0], StringComparison.OrdinalIgnoreCase));
            if (measure?.Samples?.Any(v => double.TryParse(v?.ToString()!.Replace(",", "").Replace("$", "").Replace("%", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d < 0) == true) return;
            // "top 5 routes" → 5; "which route is worst" → 1; "worst routes" → 3
            var count = System.Text.RegularExpressions.Regex.Match(userQuestion ?? "", @"\b(?:top|bottom|which|what|the|worst|best|lowest|highest)\s+(\d{1,2})\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var n = m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out var k) ? k
                : count.Success && int.TryParse(count.Groups[1].Value, out var c) ? c
                : System.Text.RegularExpressions.Regex.IsMatch(userQuestion ?? "", @"\b(which|what)\s+\w+\s+(is|has)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? 1
                : 3;
            directive.Emphasis = Math.Clamp(n, 1, 5);
        }

        private static readonly System.Text.RegularExpressions.Regex RateWords =
            new(@"\b(rate|share|ratio|pct|percent|percentage|factor)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// A rate plotted next to its own counts (cancellation rate with cancelled and total flights) hides the rate
        /// and needs a second axis. Plot the rate alone; the counts stay in the table and tooltip.
        /// </summary>
        private static void KeepRateOnly(VisualDirective directive, DataPhysicsProfile profile, string? userQuestion)
        {
            var type = (directive.ChartType ?? "").ToLowerInvariant();
            if (type is not ("bar" or "line" or "area" or "column")) return;
            bool IsRate(string c) =>
                RateWords.IsMatch((c ?? "").Replace('_', ' '))
                || profile.Columns.Any(p => string.Equals(p.Name, c, StringComparison.OrdinalIgnoreCase) && p.IsPercent);
            // the value columns of the result (the model's y list may leave the rate out)
            static bool Numeric(object? v) => v != null && double.TryParse(v.ToString()!.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
            var values = profile.Columns
                .Where(p => p.IsMetric || (!p.IsTime && !p.IsGeoLatitude && !p.IsGeoLongitude && p.Samples?.Count > 0 && p.Samples.All(Numeric)
                                           && !System.Text.RegularExpressions.Regex.IsMatch(p.Name ?? "", @"(^|_)(id|code|year|month)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                .Select(p => p.Name).ToList();
            var ys = directive.AxisMapping?.YAxisColumns ?? new List<string>();
            var rates = values.Where(IsRate).ToList();
            var askedForRate = ys.Any(IsRate) || RateWords.IsMatch(userQuestion ?? "")
                               || System.Text.RegularExpressions.Regex.IsMatch(userQuestion ?? "", @"\b(what|which)\s+(share|percentage|proportion|fraction)\b|%", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            // only the rate's own counts (cancelled / total flights) give way to it; an average delay or a revenue does not
            var countLike = new System.Text.RegularExpressions.Regex(@"(^|_)(count|total|number|num|flights|events|bookings|passengers|cancelled|disrupted|records|rows)($|_)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var others = values.Where(v => !IsRate(v)).ToList();
            var onlyCounts = others.All(o => countLike.IsMatch(o) && !o.StartsWith("avg", StringComparison.OrdinalIgnoreCase));
            if (askedForRate && rates.Count > 0 && rates.Count < values.Count && onlyCounts)
            {
                if (directive.AxisMapping == null) directive.AxisMapping = new AxisMapping();
                directive.AxisMapping!.YAxisColumns = rates;
                directive.PlotOnly = rates;
            }
        }
        /// <summary>
        /// A specialized prompt that forces the AI to act as a Data Visualization Architect,
        /// deriving chart types solely from the structural properties of the data.
        /// </summary>
        private string GenerateInferencePrompt(string payloadJson)
        {
            var categoryList = IconLibrary.GetCategoryListString();

            return $@"
    You are a Visual Intelligence Architect. 
    Your task is to analyze the 'Data Physics' to determine the ABSOLUTE BEST visualization format.

    # STRICT ALLOWED CHART TYPES
    You MUST ONLY select a `chartType` from this exact list:[{AllowedChartsString}]
    NEVER use 'doughnut', 'histogram', 'waterfall', or 'candlestick'. Use the exact strings provided above.

    # DECISION LOGIC (Follow this physics-based decision tree)

    0. **SEMANTIC TYPE VERIFICATION (Crucial Overrides)**
       - **TIME:** If `Classification` contains 'Date', 'Year', 'Month', 'Quarter' OR `Samples` look like dates -> **Treat as TIME**.
       - **GEO:** If `Classification` contains 'City', 'Country', 'Region', 'Lat', 'Lon' -> **Treat as GEO**.

    1. **GEOSPATIAL (Highest Priority)**
       - IF columns are **Treated as GEO** -> MUST return 'map'.

    2. **TIME-SERIES & FINANCIAL**
       - IF Financial OHLC (Open, High, Low, Close) -> 'candle'
       - IF primary dimension is **Treated as TIME** -> 'line' or 'area'.

    3. **RELATIONSHIPS & FLOW**
       - IF Source/Target/Value structure (Flow) -> 'sankey' or 'chord'.
       - IF Network Data (Nodes/Links) -> 'graph'.

    4. **COMPOSITION & HIERARCHY**
       - IF Process Stages (e.g., Views -> Clicks -> Sales) -> 'funnel'.
       - IF 2+ Categorical Dimensions (e.g., Region > Country) -> 'sunburst' or 'treemap'.
       - IF 1 Dimension (low cardinality < 6) -> 'pie' or 'donut'.

    5. **DISTRIBUTION & MULTIVARIATE**
       - IF Comparing 3+ metrics of the SAME scale for at most 8 items -> 'radar'. A ranking of more items, or counts of different sizes -> 'bar' (sorted, largest first).
       - IF Statistical distribution -> 'boxplot'.
       - IF High Cardinality (> 15 rows) -> 'bar' with `featureFlags`: [""dataZoom""].
       - IF Matrix (2 Dims + 1 Metric) -> 'heatmap'.

    6. **SCALAR**
       - IF 1 Row and 1 Numeric Column -> 'kpi' or 'gauge'.

    # OUTPUT REQUIREMENTS
    - **Category:** specific industry category from: [{categoryList}].
    - **HeadlineInsight:** A data-driven summary. The rows are the complete result of the user's query (filters, ranking and limit already applied): never call it a sample or say it cannot confirm the answer.
    - **FormatRules:** Detect Currency -> ""$#,##0"" or Percent -> ""0.0%"".
    - **AxisMapping:** STRICTLY map `xAxisColumn` (Dimension) and `yAxisColumns` (Metrics).

    *** MAP CHART RULES (CRITICAL) ***
    When recommending a 'map' chart type, you MUST strictly follow this mapping:
    - `yAxisColumns`: Must contain ONLY the Latitude column name.
    - `xAxisColumn`: Must contain ONLY the Longitude column name.
    - `seriesColumn`: Must contain the location name (e.g., City).
    Never mix these up. Latitude is always Y, Longitude is always X.

    # INPUT DATA
    {payloadJson}

    # OUTPUT (Return a Single JSON Object)
    ";
        }

        private void AssignIcon(VisualDirective directive)
        {
            if (directive == null) return;

            // Only attempt icon assignment if we have a category from the AI
            // or if it's a KPI/Card type where an icon is expected.
            if (!string.IsNullOrWhiteSpace(directive.Category))
            {
                directive.Icon = IconLibrary.GetRandomIconForCategory(directive.Category);
            }
            else if (directive.ChartType?.ToLower().Contains("kpi") == true || directive.ChartType?.ToLower().Contains("card") == true)
            {
                // Fallback: If it's a KPI but AI forgot category, use General/Data Analytics
                directive.Icon = IconLibrary.GetRandomIconForCategory("Analytics & Visualization");
            }
        }

        /// <summary>
        /// A new prompt engineered to prioritize user intent, now with complete examples and Categorization.
        /// </summary>
        private string GenerateIntentDrivenPrompt(string payloadJson)
        {
            var categoryList = IconLibrary.GetCategoryListString();

            return $@"
    You are a Visual Intelligence Engine. Your task is to analyze the provided data profile and the user's chart preference to generate the final visualization directive.

    # STRICT ALLOWED CHART TYPES
    You MUST ONLY use a `chartType` from this exact list: [{AllowedChartsString}]
    Do NOT output any chart type outside this list.

    # SEMANTIC DATA ANALYSIS (Crucial Pre-computation)
    - **TIME:** If `Classification` or `Samples` look like dates -> **Treat as TIME**.
    - **GEO:** If `Classification` or `Samples` look like locations -> **Treat as GEO**.

    # PRIMARY RULE: HONOR THE USER'S PREFERENCE
    You MUST use the `userChartPreference` as the final `chartType` unless the data makes that choice IMPOSSIBLE. 
    If you MUST OVERRIDE, you MUST choose a valid chart from the ALLOWED CHART TYPES list.

    # CATEGORIZATION (Mandatory)
    Analyze the `Title` and `Columns` to select the BEST semantic category: [{categoryList}]

    # VALID REASONS FOR OVERRIDING:
    1. Geospatial Mismatch: User wants 'map' but there is no GEO data.
    2. Metric Mismatch: User wants 'scatter' but there is < 2 numeric metrics.
    3. Scalar Mismatch: User wants 'kpi' but data has multiple rows.
    4. Invalid Request: User requested a chart not in the Allowed list.

    # OUTPUT REQUIREMENTS
    - If you HONOR preference: `headlineInsight` = meaningful summary.
    - If you OVERRIDE: `headlineInsight` MUST start with: ""Switched to[NewChart] because...""
    - Always provide `axisMapping`.
    - Check for formatting (Currency -> ""$#,##0"").

    *** MAP CHART RULES (CRITICAL) ***
    When generating an AxisMapping for geographical data ('map' chart), you MUST strictly follow this mapping:
    - `yAxisColumns`: Must contain ONLY the Latitude column name.
    - `xAxisColumn`: Must contain ONLY the Longitude column name.
    - `seriesColumn`: Must contain the location name (e.g., City).
    Never mix these up. Latitude is always Y, Longitude is always X.

    # INPUT DATA
    {payloadJson}

    # OUTPUT (SINGLE JSON OBJECT ONLY)
    ";
        }

        /// <summary>
        /// Parses a single JSON directive object from the AI response.
        /// </summary>
        private VisualDirective ParseSingleDecision(string raw)
        {
            try
            {
                var clean = raw.Replace("```json", "").Replace("```", "").Trim();
                int start = clean.IndexOf('{');
                int end = clean.LastIndexOf('}');
                if (start >= 0 && end > start) clean = clean.Substring(start, end - start + 1);

                var directive = JsonSerializer.Deserialize<VisualDirective>(clean,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (directive == null) return new VisualDirective { ChartType = "table" };

                // Apply Deterministic Safety Net
                directive.ChartType = SanitizeChartType(directive.ChartType);

                // Safety check for nulls
                if (directive.AxisMapping == null) directive.AxisMapping = new AxisMapping();
                return directive;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to parse single Visual Intelligence directive. Raw: {raw}", raw);
                return new VisualDirective { ChartType = "table", HeadlineInsight = "An error occurred during AI analysis.", AxisMapping = new AxisMapping() };
            }
        }

        private Dictionary<string, VisualDirective> ParseDecisions(string raw)
        {
            try
            {
                var clean = raw.Replace("```json", "").Replace("```", "").Trim();
                int start = clean.IndexOf('{');
                int end = clean.LastIndexOf('}');
                if (start >= 0 && end > start) clean = clean.Substring(start, end - start + 1);

                var decisions = JsonSerializer.Deserialize<Dictionary<string, VisualDirective>>(clean,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? new Dictionary<string, VisualDirective>();

                // Apply Deterministic Safety Net to all batch decisions
                foreach (var kvp in decisions)
                {
                    if (kvp.Value != null)
                    {
                        kvp.Value.ChartType = SanitizeChartType(kvp.Value.ChartType);
                        if (kvp.Value.AxisMapping == null) kvp.Value.AxisMapping = new AxisMapping();
                    }
                }

                return decisions;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to parse batch Visual Intelligence directives.");
                return new Dictionary<string, VisualDirective>();
            }
        }
        // --- 1. DATA PROFILING (Physics Engine) ---

        private (List<ColumnDataProfile> Stats, List<List<object>> Samples) ProfileData(QueryModel query)
        {
            if (query?.Output?.Rows?.Data == null || !query.Output.Rows.Data.Any())
                return (new List<ColumnDataProfile>(), new List<List<object>>());

            var cols = query.Output.Columns.Data;
            var rows = query.Output.Rows.Data;
            var stats = new List<ColumnDataProfile>();

            for (int c = 0; c < cols.Count; c++)
            {
                var colVals = rows.Select(r => r.Count > c ? r[c] : null).ToList();
                var nonNulls = colVals.Where(v => v != null && v.ToString() != "").ToList();

                var profile = new ColumnDataProfile
                {
                    Name = cols[c].Name,
                    Type = cols[c].Kind,
                    NullCount = rows.Count - nonNulls.Count,
                    DistinctCount = nonNulls.Select(v => v.ToString()).Distinct().Count()
                };

                // Detect Coordinate Types via Naming Convention
                string nameLower = profile.Name.ToLower();
                bool isLat = Helpers.ColumnClassifier.IsGeoLatitude(nameLower);
                bool isLon = Helpers.ColumnClassifier.IsGeoLongitude(nameLower);

                if (isLat) profile.Type = "Latitude";
                else if (isLon) profile.Type = "Longitude";

                if (cols[c].Kind == "Metric" || isLat || isLon)
                {
                    var numbers = nonNulls.Select(v => VizDataHelper.ExtractDouble(v)).ToList();
                    if (numbers.Any())
                    {
                        profile.Min = numbers.Min();
                        profile.Max = numbers.Max();

                        // Check Monotonicity (Simple check for time-series-like behavior)
                        bool increasing = true;
                        for (int k = 1; k < numbers.Count; k++) { if (numbers[k] < numbers[k - 1]) { increasing = false; break; } }
                        profile.IsMonotonic = increasing;
                    }
                }
                else if (nonNulls.Any())
                {
                    profile.AvgStringLength = nonNulls.Average(v => v.ToString().Length);
                }

                stats.Add(profile);
            }

            return (stats, rows.Take(3).ToList());
        }

        public DataPhysicsProfile BuildDataPhysicsProfile(QueryModel query)
        {
            var profile = new DataPhysicsProfile();

            if (query?.Output?.Rows?.Data == null ||
                query.Output.Rows.Data.Count == 0 ||
                query.Output.Columns?.Data == null)
                return profile;

            var rows = query.Output.Rows.Data;
            var columns = query.Output.Columns.Data;

            profile.RowCount = rows.Count;
            profile.ColumnCount = columns.Count;

            var columnProfiles = new List<ColumnPhysics>();

            for (int c = 0; c < columns.Count; c++)
            {
                var col = columns[c];
                var values = rows.Select(r => r.Count > c ? r[c] : null).ToList();

                var nonNullValues = values.Where(v => v != null && !string.IsNullOrWhiteSpace(v.ToString())).ToList();
                int nullCount = values.Count - nonNullValues.Count;

                var distinct = nonNullValues.Select(v => v.ToString()).Distinct().Count();
                double uniqueRatio = profile.RowCount == 0 ? 0 : (double)distinct / profile.RowCount;

                var physics = new ColumnPhysics
                {
                    Name = col.Name,
                    OriginalKind = col.Kind,
                    Classification = col.Classification,
                    Samples = nonNullValues.Take(3).ToList(),
                    NullCount = nullCount,
                    DistinctCount = distinct,
                    UniqueRatio = uniqueRatio
                };

                string classification = (col.Classification ?? "").ToLower();
                string kind = (col.Kind ?? "").ToLower();
                string format = (col.Format ?? "").ToLower();
                string name = col.Name.ToLower();

                // a numeric key (id, hero_id) is an identifier, not a measure: "Spectre, id 637, 49 powers" is one KPI, not two
                physics.IsMetric = kind == "metric" && !System.Text.RegularExpressions.Regex.IsMatch(name, @"^(id|.*_id|id_.*)$");
                physics.IsTime = kind == "time" || classification.Contains("timestamp") || format == "date";
                physics.IsDimension = kind == "dimension" && !physics.IsTime;
                physics.IsCurrency = format == "currency";
                physics.IsPercent = format == "percent";

                physics.IsGeoLatitude = classification.Contains("latitude") || Helpers.ColumnClassifier.IsGeoLatitude(name.ToLowerInvariant());
                physics.IsGeoLongitude = classification.Contains("longitude") || Helpers.ColumnClassifier.IsGeoLongitude(name.ToLowerInvariant());

                physics.IsIdentifier =
                    !physics.IsMetric &&
                    (uniqueRatio >= 0.95 && (name.Contains("id") || name.Contains("code"))
                     || kind == "metric" && System.Text.RegularExpressions.Regex.IsMatch(name, @"^(id|.*_id|id_.*)$"));

                // Cardinality class
                physics.CardinalityClass = distinct switch
                {
                    <= 5 => "Low",
                    <= 20 => "Medium",
                    <= 100 => "High",
                    _ => "VeryHigh"
                };

                // Numeric statistics
                if (physics.IsMetric)
                {
                    var numbers = nonNullValues
                        .Select(v => double.TryParse(v.ToString(), out var d) ? (double?)d : null)
                        .Where(d => d.HasValue)
                        .Select(d => d.Value)
                        .ToList();

                    if (numbers.Any())
                    {
                        physics.Min = numbers.Min();
                        physics.Max = numbers.Max();
                        physics.Mean = numbers.Average();

                        var variance = numbers.Sum(x => Math.Pow(x - physics.Mean.Value, 2)) / numbers.Count;
                        physics.StdDev = Math.Sqrt(variance);
                        physics.IsConstant = physics.Min == physics.Max;
                    }
                }

                columnProfiles.Add(physics);
            }

            profile.Columns = columnProfiles;

            // ======================
            // SHAPE SUMMARY
            // ======================

            profile.Shape.DimensionCount = columnProfiles.Count(c => c.IsDimension);
            profile.Shape.MetricCount = columnProfiles.Count(c => c.IsMetric);
            profile.Shape.TimeCount = columnProfiles.Count(c => c.IsTime);
            profile.Shape.GeoCount =
                (columnProfiles.Any(c => c.IsGeoLatitude) &&
                 columnProfiles.Any(c => c.IsGeoLongitude)) ? 1 : 0;
            profile.Shape.IdentifierCount = columnProfiles.Count(c => c.IsIdentifier);

            // ======================
            // DATASET SIGNALS
            // ======================

            profile.Signals.HasSingleMetric = profile.Shape.MetricCount == 1;
            profile.Signals.HasMultipleMetrics = profile.Shape.MetricCount > 1;
            profile.Signals.HasSingleDimension = profile.Shape.DimensionCount == 1;
            profile.Signals.HasTimeSeries = profile.Shape.TimeCount == 1 && profile.RowCount > 1;
            profile.Signals.HasGeoCoordinates = profile.Shape.GeoCount == 1;
            profile.Signals.HasHierarchy = profile.Shape.DimensionCount > 1;
            profile.Signals.HasHighCardinalityDimension =
                columnProfiles.Any(c => c.IsDimension && (c.CardinalityClass == "High" || c.CardinalityClass == "VeryHigh"));
            profile.Signals.IsScalarDataset =
                profile.RowCount == 1 && profile.Shape.MetricCount == 1;

            // ======================
            // CORRELATION MATRIX
            // ======================

            var metricColumns = columnProfiles.Where(c => c.IsMetric).ToList();

            if (metricColumns.Count >= 2)
            {
                profile.Signals.HasCorrelationCandidate = true;

                foreach (var colA in metricColumns)
                {
                    profile.CorrelationMatrix[colA.Name] = new Dictionary<string, double>();

                    foreach (var colB in metricColumns)
                    {
                        if (colA.Name == colB.Name) continue;

                        var valuesA = GetNumericColumn(rows, columns, colA.Name);
                        var valuesB = GetNumericColumn(rows, columns, colB.Name);

                        if (valuesA.Count == valuesB.Count && valuesA.Count > 2)
                        {
                            double corr = CalculatePearson(valuesA, valuesB);
                            profile.CorrelationMatrix[colA.Name][colB.Name] = corr;
                        }
                    }
                }
            }

            return profile;
        }

        private List<double> GetNumericColumn(List<List<object>> rows, List<ColumnInfo> columns, string columnName)
        {
            int index = columns.FindIndex(c => c.Name == columnName);
            if (index < 0) return new List<double>();

            return rows
                .Where(r => r.Count > index)
                .Select(r => double.TryParse(r[index]?.ToString(), out var d) ? (double?)d : null)
                .Where(d => d.HasValue)
                .Select(d => d.Value)
                .ToList();
        }

        private double CalculatePearson(List<double> xs, List<double> ys)
        {
            double avgX = xs.Average();
            double avgY = ys.Average();

            double sumXY = 0;
            double sumX2 = 0;
            double sumY2 = 0;

            for (int i = 0; i < xs.Count; i++)
            {
                double dx = xs[i] - avgX;
                double dy = ys[i] - avgY;

                sumXY += dx * dy;
                sumX2 += dx * dx;
                sumY2 += dy * dy;
            }

            return sumX2 == 0 || sumY2 == 0
                ? 0
                : sumXY / Math.Sqrt(sumX2 * sumY2);
        }


        /// <summary>
        /// Generates a rich, Databricks Genie-style narrative using token-efficient Data Physics 
        /// and a random semantic sample, ensuring absolute accuracy without large data payloads.
        /// </summary>
        public async Task<string> GenerateDataNarrativeFromPhysicsAsync(QueryModel query, string userQuestion = null)
        {
            if (query?.Output?.Rows?.Data == null || !query.Output.Rows.Data.Any())
            {
                return "**No Data Available:** The query returned an empty dataset.";
            }

            // 1. Build the Global Truth (Exact math for the entire dataset)
            var physicsProfile = BuildDataPhysicsProfile(query);

            // We can extract a simplified physics payload to save even more tokens
            var aiPhysicsPayload = new
            {
                TotalRows = physicsProfile.RowCount,
                TotalColumns = physicsProfile.ColumnCount,
                Correlations = physicsProfile.CorrelationMatrix,
                Columns = physicsProfile.Columns.Select(c => new
                {
                    c.Name,
                    c.Classification,
                    c.CardinalityClass,
                    c.DistinctCount,
                    c.NullCount,
                    c.Min,
                    c.Max,
                    c.Mean
                })
            };
            string physicsJson = JsonSerializer.Serialize(aiPhysicsPayload);

            // 2. Extract the Semantic Flavor (Random 50 rows for context)
            string sampleCsv = GetRandomSampleCsv(query.Output.Columns.Data, query.Output.Rows.Data, 50);

            // 3. Build the specialized prompt
            string title = query.Title ?? "Data Analysis";
            string prompt = GeneratePhysicsNarrativePrompt(title, userQuestion, physicsJson, sampleCsv);

            try
            {
                // 4. Execute AI call
                var response = await _openAIService.GetChatCompletionForComponentAsync(prompt, "intelligent-dash-chart-selection-tool");

                // Clean up any markdown artifacts
                return response.Replace("```markdown", "").Replace("```", "").Trim();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to generate narrative from Data Physics.");
                return "**Insight Generation Failed:** Unable to analyze the data at this time.";
            }
        }

        /// <summary>
        /// Extracts a random selection of rows and formats them as a compact CSV.
        /// </summary>
        private string GetRandomSampleCsv(List<ColumnInfo> columns, List<List<object>> rows, int sampleSize)
        {
            var random = new Random();
            var sampledRows = rows.OrderBy(x => random.Next()).Take(sampleSize).ToList();

            var sb = new System.Text.StringBuilder();

            // Build Header
            sb.AppendLine(string.Join(",", columns.Select(c => c.Name.Replace(",", " "))));

            // Build Rows
            foreach (var row in sampledRows)
            {
                var stringValues = row.Select(val =>
                {
                    if (val == null) return "";
                    string s = val.ToString();
                    if (s.Contains(",") || s.Contains("\n") || s.Contains("\""))
                        return $"\"{s.Replace("\"", "\"\"")}\"";
                    return s;
                });
                sb.AppendLine(string.Join(",", stringValues));
            }

            return sb.ToString();
        }


        private string GeneratePhysicsNarrativePrompt(string title, string userQuestion, string physicsJson, string sampleCsv)
        {
            string intentContext = string.IsNullOrWhiteSpace(userQuestion)
                ? $"Topic: {title}"
                : $"User's Question: '{userQuestion}' (Ensure your summary directly answers this)";

            return $@"
You are a world-class Executive Data Analyst. Your job is to write a rich, highly analytical business narrative based on the provided inputs.

# THE SCENARIO
{intentContext}

# YOUR TWO DATA SOURCES (CRITICAL UNDERSTANDING)
You are provided with two inputs. You MUST combine them intelligently:
1. **GLOBAL DATA PHYSICS (The Absolute Truth):** This JSON contains the exact statistical math (Min, Max, Mean, Total Rows, Unique Counts) for the ENTIRE dataset. **You MUST use these numbers for any aggregations or metrics.**
2. **50-ROW RANDOM SAMPLE (The Semantic Flavor):** This CSV provides a random subset of the actual data. Use this to understand the *context* (e.g., actual names of regions, types of products, formatting of dates). 

# NARRATIVE STRUCTURE (Answer-First Markdown)
1. **The BLUF (Bottom Line Up Front):** 1-2 bold sentences summarizing the ultimate takeaway.
2. **Key Drivers & Insights:** A bulleted list (3-4 points) of findings. 
   - Highlight the total scale (using Total Rows from Physics).
   - Point out extremes (using Min/Max/Mean from Physics).
   - Give real-world examples (using names/categories from the Sample CSV).
   - If correlations exist in the Physics, explain them in plain English.
3. **Closing Synthesis:** A single, forward-looking sentence summarizing the state of the business based on this data.

# STRICT RULES (NO META-LANGUAGE)
- NEVER say ""Based on the data physics"", ""Looking at the sample"", ""The provided dataset shows"", or ""From the 50 rows"".
- Speak with absolute authority about the business. Treat the data as reality. 
- *Bad Example:* ""The sample shows cities like Paris and London, and the global mean is $500.""
- *Good Example:* ""Operations across key European markets (including Paris and London) maintain an average transaction value of $500.""

# 1. GLOBAL DATA PHYSICS (Math for the Entire Dataset)
{physicsJson}

# 2. RANDOM SAMPLE (50 Rows for Context)
{sampleCsv}

Write the definitive business narrative now:
";
        }

        // --- 2. PROMPT ENGINEERING (Context-Aware Rules) ---

        private string GenerateBatchPrompt(string payloadJson)
        {
            var categoryList = IconLibrary.GetCategoryListString();

            return $@"
                You are a Visual Intelligence Engine.
                Analyze the 'DataPhysics' and 'User Intent' to select the BEST visualization.

                # STRICT ALLOWED CHART TYPES
                You MUST ONLY select `chartType` values from this exact string list:
                [{AllowedChartsString}]
                Any other value is a critical system failure. Do NOT use 'doughnut', 'histogram', or 'waterfall'.

                # CATEGORIZATION
                Select the BEST semantic category for the data: [{categoryList}]

                # GUIDING PRINCIPLES (Priority Order)

                1. **GEOSPATIAL:** IF columns contain City/Country/Lat/Lon -> **'map'**.
                2. **TIME-SERIES / FINANCIAL:** IF Date/Time -> **'line'**, **'area'**. IF Open/Close/High/Low -> **'candle'**.
                3. **FLOW & STAGES:** IF Source/Target -> **'sankey'** or **'chord'**. IF Pipeline stages -> **'funnel'**.
                4. **HIERARCHY:** IF 2+ Dimensions -> **'sunburst'** or **'treemap'**.
                5. **MULTIVARIATE:** IF 3+ Metrics of the same scale for at most 8 items -> **'radar'**; a ranking of more items -> **'bar'** (largest first).
                6. **DENSITY & PHYSICS:** 
                   - Ranking (>20 Rows) -> **'bar'** with `featureFlags`:[""dataZoom""].
                   - Matrix (2 Dims + 1 Metric) -> **'heatmap'**.
                   - Statistical -> **'boxplot'**.
                7. **SCALAR:** 1 Row / 1 Metric -> **'kpi'** or **'gauge'**.

                # FEW-SHOT EXAMPLES (Follow this JSON Structure)

                **Example 1: Batch Output**
                _Output:_
                {{
                  ""Q_0"": {{
                    ""chartType"": ""sunburst"",
                    ""category"": ""Sales"",
                    ""headlineInsight"": ""Sales are distributed across 5 regions."",
                    ""axisMapping"": {{ ""xAxisColumn"": ""Region"", ""seriesColumn"": ""Country"", ""yAxisColumns"": [""Sales""] }}
                  }},
                  ""Q_1"": {{
                    ""chartType"": ""map"",
                    ""category"": ""Operations"",
                    ""headlineInsight"": ""High revenue clusters found in coastal areas."",
                    ""axisMapping"": {{ ""xAxisColumn"": ""Store_Lon"", ""yAxisColumns"": [""Store_Lat""], ""sizeColumn"": ""Revenue"" }},
                    ""formatRules"": {{ ""Revenue"": ""$#,##0"" }}
                  }}
                }}

                # INPUT BATCH
                {payloadJson}

                # OUTPUT (JSON DICTIONARY ONLY - Keys MUST match Input Keys like ""Q_0"")
                ";
        }

        //private Dictionary<string, VisualDirective> ParseDecisions(string raw)
        //{
        //    try
        //    {
        //        var clean = raw.Replace("```json", "").Replace("```", "").Trim();
        //        int start = clean.IndexOf('{');
        //        int end = clean.LastIndexOf('}');
        //        if (start >= 0 && end > start) clean = clean.Substring(start, end - start + 1);

        //        return JsonSerializer.Deserialize<Dictionary<string, VisualDirective>>(clean,
        //            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        //            ?? new Dictionary<string, VisualDirective>();
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, "Failed to parse Visual Intelligence directives.");
        //        return new Dictionary<string, VisualDirective>();
        //    }
        //}

        private List<ExecutedQueryContext> DeserializeContexts(object obj)
        {
            if (obj is List<ExecutedQueryContext> list) return list;
            if (obj is JsonElement json) return JsonSerializer.Deserialize<List<ExecutedQueryContext>>(json.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new List<ExecutedQueryContext>();
        }

        // 1. Single Source of Truth for Supported Charts
        private static readonly HashSet<string> ValidChartTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "bar", "line", "area", "combo", "pie", "donut", "gauge",
            "scatter", "bubble", "radar", "funnel", "boxplot", "candle",
            "sankey", "chord", "heatmap", "treemap", "sunburst", "tree",
            "graph", "map", "table", "kpi"
        };

        private static readonly string AllowedChartsString = string.Join(", ", ValidChartTypes);

        // 2. Deterministic Safety Net
        private string SanitizeChartType(string rawType)
        {
            if (string.IsNullOrWhiteSpace(rawType)) return "table";

            string normalized = rawType.Trim().ToLowerInvariant();

            // Intercept common AI hallucinations and map to supported types
            switch (normalized)
            {
                case "doughnut": return "donut";
                case "candlestick": return "candle";
                case "waterfall": return "bar";
                case "histogram": return "bar";
                case "network": return "graph";
                case "box and whisker": return "boxplot";
                case "card": return "kpi";
                case "bar_horizontal": return "bar"; // ECharts handles orientation via axis mapping
                case "empty": return "table";
            }

            // If it's perfectly valid, return it
            if (ValidChartTypes.Contains(normalized))
                return normalized;

            // Ultimate fallback if the AI completely hallucinates
            _logger.LogWarning($"AI suggested invalid chart type: {rawType}. Falling back to table.");
            return "table";
        }
    }

    public class DataPhysicsProfile
    {
        public int RowCount { get; set; }
        public int ColumnCount { get; set; }

        public ShapeSummary Shape { get; set; } = new();
        public List<ColumnPhysics> Columns { get; set; } = new();

        public DatasetSignals Signals { get; set; } = new();

        public Dictionary<string, Dictionary<string, double>> CorrelationMatrix { get; set; } = new();
    }

    public class ShapeSummary
    {
        public int DimensionCount { get; set; }
        public int MetricCount { get; set; }
        public int TimeCount { get; set; }
        public int GeoCount { get; set; }
        public int IdentifierCount { get; set; }
    }

    public class DatasetSignals
    {
        public bool HasSingleMetric { get; set; }
        public bool HasMultipleMetrics { get; set; }
        public bool HasSingleDimension { get; set; }
        public bool HasTimeSeries { get; set; }
        public bool HasGeoCoordinates { get; set; }
        public bool HasHierarchy { get; set; }
        public bool HasHighCardinalityDimension { get; set; }
        public bool HasCorrelationCandidate { get; set; }
        public bool IsScalarDataset { get; set; }
    }

    public class ColumnPhysics
    {
        public string Name { get; set; }
        public string OriginalKind { get; set; }
        public string Classification { get; set; }
        public List<object> Samples { get; set; }

        public bool IsMetric { get; set; }
        public bool IsDimension { get; set; }
        public bool IsTime { get; set; }
        public bool IsGeoLatitude { get; set; }
        public bool IsGeoLongitude { get; set; }
        public bool IsCurrency { get; set; }
        public bool IsPercent { get; set; }
        public bool IsIdentifier { get; set; }

        public int NullCount { get; set; }
        public int DistinctCount { get; set; }
        public double UniqueRatio { get; set; }

        public string CardinalityClass { get; set; }

        public double? Min { get; set; }
        public double? Max { get; set; }
        public double? Mean { get; set; }
        public double? StdDev { get; set; }
        public bool IsConstant { get; set; }
    }
}
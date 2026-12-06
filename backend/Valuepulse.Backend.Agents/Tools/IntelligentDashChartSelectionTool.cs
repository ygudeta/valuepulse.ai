using System;
using System.Collections.Generic;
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
    public class IntelligentDashChartSelectionTool : ITool
    {
        private readonly ILogger _logger;
        private readonly VisualDirectiveLlmRefinementHelper _directiveRefinement;

        public IntelligentDashChartSelectionTool(
            OpenAIService openAIService,
            ILogger<IntelligentDashChartSelectionTool> logger,
            ILoggerFactory loggerFactory)
        {
            _logger = logger;
            _directiveRefinement = new VisualDirectiveLlmRefinementHelper(
                openAIService,
                loggerFactory.CreateLogger<VisualDirectiveLlmRefinementHelper>());
        }

        public string Name => "intelligent_dash_chart_selection_tool";
        public string Description => "Resolves the final visualization type by comparing Strategic Intent against physical Data Reality using deterministic classification.";
        public string GetParametersSchema() => @"{ ""query_contexts"": ""A JSON array of ExecutedQueryContext objects."" }";

        private static readonly HashSet<string> ValidChartTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "bar", "line", "area", "combo", "pie", "donut", "gauge",
            "scatter", "bubble", "radar", "funnel", "boxplot", "candle",
            "sankey", "chord", "heatmap", "treemap", "sunburst", "tree",
            "graph", "map", "table", "kpi", "seatmap"
        };

        private static readonly Dictionary<string, string> CategoryKeywords = new(StringComparer.OrdinalIgnoreCase)
        {
            { "sales", "Sales" }, { "order", "Sales" }, { "purchase", "Sales" },
            { "revenue", "Finance" }, { "cost", "Finance" }, { "profit", "Finance" },
            { "price", "Finance" }, { "budget", "Finance" }, { "expense", "Finance" },
            { "employee", "HR" }, { "staff", "HR" }, { "headcount", "HR" },
            { "customer", "Customer Service" }, { "satisfaction", "Customer Service" },
            { "product", "Production" }, { "inventory", "Supply Chain" },
            { "ship", "Supply Chain" }, { "delivery", "Supply Chain" },
            { "marketing", "Marketing" }, { "campaign", "Marketing" },
        };

        /// <summary>
        /// Pre-computed plotting context to eliminate redundant LINQ enumeration and guarantee consistent state.
        /// </summary>
        private record PlottingContext(
            List<ClassifiedColumn> All,
            List<ClassifiedColumn> Metrics,
            List<ClassifiedColumn> Dimensions,
            ClassifiedColumn? TimeColumn,
            ClassifiedColumn? FirstDimension,
            ClassifiedColumn? FirstMetric,
            bool HasGeoPair,
            int MetricCount,
            int DimCount,
            int TimeCount,
            int RowCount);

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            if (parameters.TryGetValue("query_contexts", out var contextsObj))
            {
                var queryContexts = DeserializeContexts(contextsObj);
                return await ExecuteWithContextAsync(queryContexts, context).ConfigureAwait(false);
            }
            return new List<ExecutedQueryContext>();
        }

        public async Task<object> ExecuteWithContextAsync(List<ExecutedQueryContext> queryContexts, OrchestrationContext context)
        {
            if (queryContexts == null || !queryContexts.Any())
                return queryContexts ?? new List<ExecutedQueryContext>();

            foreach (var ctx in queryContexts)
                ResolveDirective(ctx);

            try
            {
                await _directiveRefinement.RefineNonKpiDirectivesAsync(queryContexts, new AiModelRequestContext
                {
                    CompanyId = context?.TenantId,
                    UserId = context?.UserId,
                    SessionId = context?.SessionId,
                    ComponentId = "chart-directive-refinement",
                    ComponentName = "Chart Directive Refinement",
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "LLM visual directive refinement failed; using deterministic directives only.");
            }

            return queryContexts;
        }

        private void ResolveDirective(ExecutedQueryContext ctx)
        {
            var query = ctx.QueryResult;
            // the planner named a specific visual (point / choropleth / path map, seat map): that is the chart
            if (query != null && Helpers.GeoWidgets.Visual(ctx.VisualPattern) is { } named)
                query.RecommendedChartType = named.chartType;

            // --- Early exit: failed or empty query ---
            // a map the user asked for stays a map when the query ran but found nothing (an empty source, or
            // filters that exclude every row): an empty map with a message, not a table of headers
            if (query != null && query.Success && query.Output?.Rows?.Data != null && !query.Output.Rows.Data.Any()
                && (string.Equals(query.RecommendedChartType, "map", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(query.RecommendedChartType, "seatmap", StringComparison.OrdinalIgnoreCase)))
            {
                ctx.Directive = BuildDirective(query.RecommendedChartType.ToLowerInvariant(), "No rows for this selection: the source has no records to place on the map.", ctx,
                    new PlottingContext(new(), new(), new(), null, null, null, false, 0, 0, 0, 0));
                return;
            }
            if (query == null || !query.Success || query.Output?.Rows?.Data == null || !query.Output.Rows.Data.Any())
            {
                ctx.Directive = BuildDirective("table", "No data available.", ctx, new PlottingContext(new(), new(), new(), null, null, null, false, 0, 0, 0, 0));
                return;
            }

            // --- A seat map the user asked for: values per aircraft type and fare class ---
            if (string.Equals(query.RecommendedChartType, "seatmap", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Directive = BuildDirective("seatmap", null, ctx, new PlottingContext(new(), new(), new(), null, null, null, false, 0, 0, 0, 0));
                return;
            }

            // --- A map the user asked for, drawn as flows (two coordinate pairs) or regions (state/country) ---
            if (string.Equals(query.RecommendedChartType, "map", StringComparison.OrdinalIgnoreCase)
                && ViewBuilderHelper.MapShape(query.Output.Columns.Data)?.Kind is "flows" or "regions")
            {
                ctx.Directive = BuildDirective("map", null, ctx, new PlottingContext(new(), new(), new(), null, null, null, false, 0, 0, 0, 0));
                return;
            }

            // --- Preserve existing map/gauge directives (set by upstream tools) ---
            if (ctx.Directive != null &&
                (string.Equals(ctx.Directive.ChartType, "map", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(ctx.Directive.ChartType, "seatmap", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(ctx.Directive.ChartType, "gauge", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            var cols = query.Output.Columns.Data;
            var rows = query.Output.Rows.Data;
            int rowCount = rows.Count;

            // --- Classify columns using the unified classifier ---
            var classified = ColumnClassifier.Classify(cols, rows);

            // Build plotting context ONCE to avoid redundant enumeration
            var pc = BuildPlottingContext(classified, rowCount);

            // --- A chart type chosen by a person (widget editor) or stored on the widget (refresh, filters) is kept:
            //     the decision tree below only decides for widgets nobody has chosen a type for ---
            var asked = query.RecommendedChartType?.ToLowerInvariant();
            if (!string.IsNullOrEmpty(asked) && asked != "map" && asked != "seatmap" && ValidChartTypes.Contains(asked))
            {
                ctx.Directive = BuildDirective(asked, null, ctx, pc);
                return;
            }

            string intent = ctx.VisualPattern ?? "Ranking";
            var dc = ctx.DataContract;

            // ==========================================================
            // DECISION TREE
            // ==========================================================

            // 1. Hero -> always KPI
            if (string.Equals(ctx.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Directive = BuildDirective("kpi", null, ctx, pc);
                return;
            }

            // 2. Scalar dataset -> KPI or Gauge (gauge only when metric is percent semantics, aligned with IntelligentChartSelectionTool)
            if (pc.RowCount == 1 && pc.MetricCount >= 1 && pc.DimCount == 0 && pc.TimeCount == 0)
            {
                if (pc.MetricCount == 1 && pc.FirstMetric != null)
                {
                    int metricIdx = pc.All.IndexOf(pc.FirstMetric);
                    double val = VizDataHelper.ExtractDouble(rows[0][metricIdx]);
                    if (pc.FirstMetric.IsPercent && val >= 0 && val <= 100)
                    {
                        ctx.Directive = BuildDirective("gauge", null, ctx, pc);
                        return;
                    }
                }
                ctx.Directive = BuildDirective("kpi", null, ctx, pc);
                return;
            }

            // 3. Geo pair detected -> map
            if (pc.HasGeoPair)
            {
                var lonCol = pc.All.First(c => c.Classification == ColumnClass.GeoLongitude);
                var latCol = pc.All.First(c => c.Classification == ColumnClass.GeoLatitude);

                var directive = BuildDirective("map", null, ctx, pc);
                directive.AxisMapping = new AxisMapping
                {
                    XAxisColumn = lonCol.Name,
                    YAxisColumns = new List<string> { latCol.Name }
                };
                ctx.Directive = directive;
                return;
            }

            // 4. Intent-based resolution
            string chartType;

            switch (intent)
            {
                case "Scalar":
                case "KPI":
                    chartType = "kpi";
                    break;

                case "Trend":
                    chartType = pc.TimeCount >= 1 && pc.MetricCount >= 1
                        ? (pc.MetricCount >= 4 ? "combo" : pc.MetricCount >= 2 ? "area" : "line")
                        : "bar";
                    break;

                case "Correlation":
                    if (pc.MetricCount >= 3 || (pc.MetricCount >= 2 && dc?.SizeMetric != null))
                        chartType = "bubble";
                    else if (pc.MetricCount >= 2)
                        chartType = "scatter";
                    else
                        chartType = "bar";
                    break;

                case "Flow":
                    if (dc?.SourceDimension != null && dc?.TargetDimension != null && dc?.WeightMetric != null)
                    {
                        int srcIdx = cols.FindIndex(c => c.Name.Equals(dc.SourceDimension.SqlAlias ?? dc.SourceDimension.Name, StringComparison.OrdinalIgnoreCase));
                        int tgtIdx = cols.FindIndex(c => c.Name.Equals(dc.TargetDimension.SqlAlias ?? dc.TargetDimension.Name, StringComparison.OrdinalIgnoreCase));
                        chartType = (srcIdx != -1 && tgtIdx != -1 && HasBidirectionalLinks(rows, srcIdx, tgtIdx))
                            ? "chord" : "sankey";
                    }
                    else
                        chartType = "bar";
                    break;

                case "Hierarchy":
                    if (dc?.HierarchyDimensions != null && dc.HierarchyDimensions.Count >= 2)
                        chartType = dc.HierarchyDimensions.Count >= 4 ? "tree"
                                   : dc.HierarchyDimensions.Count >= 3 ? "treemap"
                                   : "sunburst";
                    else
                        chartType = "bar";
                    break;

                case "Distribution":
                    chartType = (pc.MetricCount == 1 && pc.DimCount == 1 && ChartShapeHeuristics.ShouldRecommendBoxplot(classified, rows))
                        ? "boxplot"
                        : "bar";
                    break;

                case "Financial":
                    if (pc.MetricCount >= 4 && pc.TimeCount >= 1)
                        chartType = "candle";
                    else if (pc.TimeCount >= 1 && pc.MetricCount >= 1)
                        chartType = pc.MetricCount >= 4 ? "combo" : pc.MetricCount >= 2 ? "area" : "line";
                    else
                        chartType = "bar";
                    break;

                case "Composition":
                    if (pc.DimCount == 2 && pc.MetricCount >= 1)
                    {
                        bool bothManageable = pc.Dimensions.All(d => d.CardinalityClass is "Low" or "Medium" && d.DistinctCount >= 3); // a 2-value column is a split, not a grid axis
                        // weekday x hour (7 x 24) is the classic heatmap, whatever the hour's cardinality class
                        bool weekHour = pc.Dimensions.Any(d => System.Text.RegularExpressions.Regex.IsMatch(d.Name ?? "", "hour", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                                        && pc.Dimensions.Any(d => System.Text.RegularExpressions.Regex.IsMatch(d.Name ?? "", "weekday|day_of_week|dow", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                        chartType = bothManageable || weekHour ? "heatmap" : "bar";
                    }
                    else if (pc.DimCount == 1 && pc.MetricCount >= 1)
                    {
                        var primaryDim = pc.FirstDimension!;
                        int distinct = primaryDim.DistinctCount > 0 ? primaryDim.DistinctCount : int.MaxValue;
                        chartType = distinct <= 6 ? "pie"
                            : distinct <= 10 ? "donut"
                            : "bar";
                    }
                    else
                        chartType = "bar";
                    break;

                case "Funnel":
                    if (pc.DimCount == 1 && pc.MetricCount == 1 && pc.RowCount >= 3 && pc.RowCount <= 8)
                    {
                        int metricIdx = pc.All.FindIndex(c => c.Classification == ColumnClass.Metric);
                        var values = rows
                            .Select(r => VizDataHelper.ExtractDouble(r[metricIdx]))
                            .Where(v => !double.IsNaN(v))
                            .ToList();
                        chartType = values.Count >= 3 && ChartShapeHeuristics.IsFunnelPattern(values)
                            ? "funnel"
                            : "bar";
                    }
                    else
                        chartType = "bar";
                    break;

                case "Ranking":
                default:
                    chartType = ResolveDefaultChart(pc);
                    break;
            }

            ctx.Directive = BuildDirective(chartType, null, ctx, pc);
        }

        private static PlottingContext BuildPlottingContext(List<ClassifiedColumn> classified, int rowCount)
        {
            var metrics = classified.Where(c => c.Classification == ColumnClass.Metric).ToList();
            var dims = classified.Where(c => c.Classification == ColumnClass.Dimension).ToList();
            var time = classified.FirstOrDefault(c => c.Classification == ColumnClass.Time);
            var firstDim = dims.FirstOrDefault();
            var firstMetric = metrics.FirstOrDefault();
            bool hasGeoPair = classified.Any(c => c.Classification == ColumnClass.GeoLatitude)
                           && classified.Any(c => c.Classification == ColumnClass.GeoLongitude);

            return new PlottingContext(
                classified, metrics, dims, time, firstDim, firstMetric, hasGeoPair,
                metrics.Count, dims.Count, time != null ? 1 : 0, rowCount);
        }

        private static string ResolveDefaultChart(PlottingContext pc)
        {
            // Time series that was mislabeled as Ranking
            if (pc.TimeCount >= 1 && pc.MetricCount >= 1)
                return pc.MetricCount >= 4 ? "combo" : pc.MetricCount >= 2 ? "area" : "line";

            // 3+ metrics with 0-1 dims -> radar only for a few items (a ranking of many categories is a sorted bar)
            if (pc.MetricCount >= 3 && pc.DimCount <= 1 && pc.RowCount >= 3 && pc.RowCount <= ChartShapeHeuristics.MaxRadarCategories)
                return "radar";
            if (pc.MetricCount >= 3 && pc.DimCount == 1)
                return "bar";

            // 2 dims + 1 metric -> heatmap or series bar
            if (pc.DimCount == 2 && pc.MetricCount >= 1)
            {
                bool bothMedium = pc.Dimensions.All(d => d.CardinalityClass is "Low" or "Medium" && d.DistinctCount >= 3);
                return bothMedium ? "heatmap" : "bar";
            }

            // 1 dim + metrics
            if (pc.DimCount == 1 && pc.MetricCount >= 1 && pc.FirstDimension != null)
            {
                int distinct = pc.FirstDimension.DistinctCount > 0 ? pc.FirstDimension.DistinctCount : int.MaxValue;
                return distinct <= 6 ? "pie" : "bar";
            }

            // No dims, just metrics, multiple rows
            if (pc.DimCount == 0 && pc.MetricCount >= 1 && pc.RowCount > 1)
                return "table";

            // Large row count fallback
            if (pc.RowCount > 50)
                return "table";

            return "bar";
        }

        /// <summary>
        /// When no <see cref="PlottingContext.FirstDimension"/> / time column exists, use the first
        /// non-metric column (dimension, time, identifier, etc.) so bar/pie axis mapping stays populated.
        /// Skips geo columns for non-map charts.
        /// </summary>
        private static string ResolveFallbackCategoryAxisName(PlottingContext pc, string chartType)
        {
            if (pc?.All == null || pc.All.Count == 0) return null;
            bool isMap = string.Equals(chartType, "map", StringComparison.OrdinalIgnoreCase);
            foreach (var c in pc.All)
            {
                if (!isMap && (c.Classification == ColumnClass.GeoLatitude || c.Classification == ColumnClass.GeoLongitude))
                    continue;
                if (c.Classification == ColumnClass.Metric)
                    continue;
                return c.Name;
            }
            return null;
        }

        private static bool IsPieFamilyChart(string chartType) =>
            chartType is "pie" or "donut" or "funnel";

        private static bool IsCartesianBarFamily(string chartType) =>
            chartType is "bar" or "line" or "area" or "combo" or "radar" or "boxplot";

        private static readonly System.Text.RegularExpressions.Regex NonAdditiveName = new(
            @"avg|average|mean|median|rate|ratio|share|pct|percent|per_|_per|performance|factor|utili[sz]ation|compliance",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// Slices of a pie must add up to a whole. Averages, rates and shares don't, and a pie can show only one
        /// measure; those become a bar chart (same category axis) instead.
        /// </summary>
        private static bool PieIsMisleading(ExecutedQueryContext ctx, PlottingContext pc)
        {
            if (pc.MetricCount > 1) return true;
            // more than 8 slices can't be compared by eye
            if ((pc.FirstDimension?.DistinctCount ?? 0) > 8) return true;
            var name = pc.Metrics?.FirstOrDefault()?.Name ?? "";
            if (NonAdditiveName.IsMatch(name)) return true;
            var expr = ctx.Metrics?.FirstOrDefault()?.Expression ?? "";
            return expr.Contains("AVG(", StringComparison.OrdinalIgnoreCase) || expr.Contains('/');
        }

        private static VisualDirective BuildDirective(string chartType, string insight, ExecutedQueryContext ctx, PlottingContext pc)
        {
            if (chartType is "pie" or "donut" && PieIsMisleading(ctx, pc)) chartType = "bar";
            // two categories (weekday x hour, type x severity) are a grid: never dots on a value plane
            if (chartType is "scatter" or "bubble" && pc.DimCount >= 2) chartType = "heatmap";
            // a heatmap needs two real grid axes: with a 1-2 value "dimension" (Evening / Not evening) it drew measure values as rows
            if (chartType == "heatmap" && pc.Dimensions.Count(d => d.DistinctCount >= 3) < 2) chartType = "bar";
            if (pc.Dimensions.Any(d => System.Text.RegularExpressions.Regex.IsMatch(d.Name ?? "", "hour", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                && pc.Dimensions.Any(d => System.Text.RegularExpressions.Regex.IsMatch(d.Name ?? "", "weekday|day_of_week|dow", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                && pc.MetricCount >= 1) chartType = "heatmap";
            // a handful of named points (cities, hub types) is compared, not correlated: bars read it at a glance
            if (chartType is "scatter" or "bubble" && pc.RowCount <= 12 && pc.FirstDimension != null) chartType = "bar";
            // measures by hour / month / weekday are a sequence of columns, not a correlation
            if (chartType is "scatter" or "bubble" && pc.DimCount == 1 && IntelligentChartSelectionTool.TimePartName.IsMatch(pc.FirstDimension?.Name ?? "")) chartType = "bar";
            // a funnel reads as ordered stages that narrow; categories that aren't stages (hub type, region) are a bar
            if (chartType == "funnel" && !System.Text.RegularExpressions.Regex.IsMatch(
                    $"{pc.FirstDimension?.Name} {ctx.QueryResult?.Title}", "stage|step|funnel|phase|pipeline|journey|conversion",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                chartType = "bar";
            var directive = new VisualDirective
            {
                ChartType = chartType,
                HeadlineInsight = insight,
                AxisMapping = new AxisMapping(),
                FeatureFlags = new List<string>(),
                FormatRules = new Dictionary<string, string>()
            };

            if (pc.All.Count == 0)
            {
                AssignCategory(directive, ctx.QueryResult?.Title);
                AssignIcon(directive);
                return directive;
            }

            // --- Axis mapping ---
            switch (chartType)
            {
                case "kpi":
                case "gauge":
                    if (pc.MetricCount > 0)
                        directive.AxisMapping.YAxisColumns = pc.Metrics.Select(m => m.Name).ToList();
                    break;

                case "map":
                    // Already set by caller
                    break;

                case "scatter":
                case "bubble":
                    if (pc.MetricCount >= 1) directive.AxisMapping.XAxisColumn = pc.Metrics[0].Name;
                    if (pc.MetricCount >= 2) directive.AxisMapping.YAxisColumns = new List<string> { pc.Metrics[1].Name };
                    if (pc.MetricCount >= 3) directive.AxisMapping.SizeColumn = pc.Metrics[2].Name;
                    if (pc.FirstDimension != null) directive.AxisMapping.SeriesColumn = pc.FirstDimension.Name;
                    break;

                case "pie":
                case "donut":
                case "funnel":
                {
                    string cat = pc.FirstDimension?.Name ?? ResolveFallbackCategoryAxisName(pc, chartType);
                    if (cat != null)
                        directive.AxisMapping.XAxisColumn = cat;
                    if (pc.MetricCount >= 1)
                        directive.AxisMapping.YAxisColumns = new List<string> { pc.Metrics[0].Name };
                    break;
                }

                case "sankey":
                case "chord":
                    var dc = ctx.DataContract;
                    if (dc?.SourceDimension != null)
                        directive.AxisMapping.XAxisColumn = dc.SourceDimension.SqlAlias ?? dc.SourceDimension.Name;
                    if (dc?.TargetDimension != null)
                        directive.AxisMapping.SeriesColumn = dc.TargetDimension.SqlAlias ?? dc.TargetDimension.Name;
                    if (dc?.WeightMetric != null)
                        directive.AxisMapping.YAxisColumns = new List<string> { dc.WeightMetric.SqlAlias ?? dc.WeightMetric.Name };
                    break;

                case "heatmap":
                    if (pc.DimCount >= 1) directive.AxisMapping.XAxisColumn = pc.Dimensions[0].Name;
                    if (pc.DimCount >= 2) directive.AxisMapping.SeriesColumn = pc.Dimensions[1].Name;
                    if (pc.MetricCount >= 1) directive.AxisMapping.YAxisColumns = new List<string> { pc.Metrics[0].Name };
                    break;

                default:
                    // line, area, bar, combo, radar, boxplot, candle, treemap, sunburst, table
                    bool isTimeBased = chartType is "line" or "area" or "combo" or "candle";
                    string xAxis = isTimeBased && pc.TimeColumn != null
                        ? pc.TimeColumn.Name
                        : pc.FirstDimension?.Name ?? pc.TimeColumn?.Name;

                    if (xAxis == null && !string.Equals(chartType, "table", StringComparison.OrdinalIgnoreCase))
                        xAxis = ResolveFallbackCategoryAxisName(pc, chartType);

                    if (xAxis != null)
                        directive.AxisMapping.XAxisColumn = xAxis;

                    if (pc.MetricCount > 0)
                        directive.AxisMapping.YAxisColumns = pc.Metrics.Select(m => m.Name).ToList();

                    if (pc.DimCount >= 2)
                        directive.AxisMapping.SeriesColumn = pc.Dimensions[1].Name;
                    break;
            }

            // Require a category axis for bar-like and pie-family charts; otherwise the UI loses X / slice labels.
            if (IsCartesianBarFamily(directive.ChartType) &&
                string.IsNullOrEmpty(directive.AxisMapping.XAxisColumn) &&
                pc.MetricCount > 0)
            {
                directive.ChartType = "table";
            }
            else if (IsPieFamilyChart(directive.ChartType) &&
                     string.IsNullOrEmpty(directive.AxisMapping.XAxisColumn) &&
                     pc.MetricCount >= 1)
            {
                directive.ChartType = "table";
            }

            // --- Feature flags ---
            if (string.Equals(directive.ChartType, "bar", StringComparison.OrdinalIgnoreCase) &&
                pc.DimCount > 0 && pc.FirstDimension != null && pc.FirstDimension.DistinctCount > 20)
                directive.FeatureFlags.Add("dataZoom");

            // --- Format rules ---
            foreach (var col in pc.All)
            {
                if (col.IsCurrency)
                    directive.FormatRules[col.Name] = "$#,##0";
                else if (col.IsPercent)
                    directive.FormatRules[col.Name] = "0.0%";
            }

            AssignCategory(directive, ctx.QueryResult?.Title);
            AssignIcon(directive);
            return directive;
        }

        private static void AssignCategory(VisualDirective directive, string title)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                directive.Category = "Analytics & Visualization";
                return;
            }

            var titleLower = title.ToLowerInvariant();
            foreach (var kvp in CategoryKeywords)
            {
                if (titleLower.Contains(kvp.Key))
                {
                    directive.Category = kvp.Value;
                    return;
                }
            }
            directive.Category = "Analytics & Visualization";
        }

        private static void AssignIcon(VisualDirective directive)
        {
            if (directive == null) return;
            if (!string.IsNullOrWhiteSpace(directive.Category))
                directive.Icon = IconLibrary.GetRandomIconForCategory(directive.Category);
            else
                directive.Icon = IconLibrary.GetRandomIconForCategory("Analytics & Visualization");
        }

        private static bool HasBidirectionalLinks(List<List<object>> rows, int srcIdx, int tgtIdx)
        {
            var pairs = new HashSet<(string, string)>();
            foreach (var r in rows)
            {
                if (r == null || r.Count <= Math.Max(srcIdx, tgtIdx)) continue;
                string s = r[srcIdx]?.ToString();
                string t = r[tgtIdx]?.ToString();
                if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(t)) continue;
                if (pairs.Contains((t, s))) return true;
                pairs.Add((s, t));
            }
            return false;
        }

        private List<ExecutedQueryContext> DeserializeContexts(object obj)
        {
            if (obj is List<ExecutedQueryContext> list) return list;
            if (obj is JsonElement json)
                return JsonSerializer.Deserialize<List<ExecutedQueryContext>>(json.GetRawText(),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new List<ExecutedQueryContext>();
        }
    }
}
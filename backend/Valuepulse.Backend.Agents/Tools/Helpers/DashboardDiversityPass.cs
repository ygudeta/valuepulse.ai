using System;
using System.Collections.Generic;
using System.Linq;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// Post-processing pass that enforces chart type diversity across a dashboard.
    /// Prevents "all bar charts" dashboards by promoting alternatives when
    /// the data shape supports them.
    /// </summary>
    public static class DashboardDiversityPass
    {
        private const int MAX_SAME_TYPE = 2;

        private static readonly Dictionary<string, string[]> PromotionCandidates = new(StringComparer.OrdinalIgnoreCase)
        {
            { "bar",     new[] { "heatmap", "radar", "donut", "funnel", "treemap", "scatter", "bubble", "sunburst" } },
            { "line",    new[] { "area", "combo", "scatter" } },
            { "area",    new[] { "line", "combo" } },
            { "pie",     new[] { "donut", "funnel", "bar" } },
            { "donut",   new[] { "pie", "funnel", "bar" } },
            { "heatmap", new[] { "bar", "treemap" } },
            { "scatter", new[] { "bubble", "bar" } },
        };

        /// <summary>
        /// Scans the dashboard contexts and re-assigns chart types on excess duplicates,
        /// only when the data shape actually supports the alternative.
        /// </summary>
        public static void Apply(List<ExecutedQueryContext> contexts)
        {
            if (contexts == null || contexts.Count < 4) return;

            var typeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var ctx in contexts)
            {
                var type = ctx.Directive?.ChartType ?? "table";
                typeCounts.TryGetValue(type, out int count);
                typeCounts[type] = count + 1;
            }

            int distinctTypes = typeCounts.Keys.Count;
            int totalWidgets = contexts.Count;

            // If we already have decent diversity (at least 40% distinct), skip
            if ((double)distinctTypes / totalWidgets >= 0.4) return;

            var usedTypes = new HashSet<string>(typeCounts.Keys, StringComparer.OrdinalIgnoreCase);

            foreach (var ctx in contexts)
            {
                if (ctx.Directive == null) continue;
                var currentType = ctx.Directive.ChartType;

                // Skip protected types that shouldn't be changed
                if (IsProtectedType(currentType)) continue;

                // Only act on types that exceed the threshold
                if (!typeCounts.TryGetValue(currentType, out int count) || count <= MAX_SAME_TYPE)
                    continue;

                var classified = ClassifyData(ctx);
                string promotion = FindBestPromotion(currentType, classified, usedTypes);

                if (promotion != null)
                {
                    ctx.Directive.ChartType = promotion;

                    typeCounts[currentType]--;
                    typeCounts.TryGetValue(promotion, out int promoCount);
                    typeCounts[promotion] = promoCount + 1;
                    usedTypes.Add(promotion);
                }
            }
        }

        private static bool IsProtectedType(string type)
        {
            return type switch
            {
                "kpi" or "map" or "table" or "gauge" or "sankey" or "candle" or "boxplot" => true,
                _ => false
            };
        }

        private static DataShape ClassifyData(ExecutedQueryContext ctx)
        {
            var query = ctx.QueryResult;
            if (query?.Output?.Rows?.Data == null || query.Output.Columns?.Data == null)
                return new DataShape();

            var cols = query.Output.Columns.Data;
            var rows = query.Output.Rows.Data;
            var classified = ColumnClassifier.Classify(cols, rows);
            var metricText = string.Join(" ", (ctx.Metrics ?? new List<MetricInfo>()).Select(m => $"{m?.Name} {m?.SqlAlias} {m?.Expression}")
                .Concat(classified.Where(c => c.Classification == ColumnClass.Metric).Select(c => c.Name)));

            return new DataShape
            {
                NonAdditive = NonAdditive.IsMatch(metricText) || metricText.Contains("AVG(", StringComparison.OrdinalIgnoreCase) || metricText.Contains('/'),
                IsStages = Stages.IsMatch($"{query.Title} {string.Join(" ", classified.Where(c => c.Classification == ColumnClass.Dimension).Select(c => c.Name))}"),
                MetricCount = classified.Count(c => c.Classification == ColumnClass.Metric),
                DimCount = classified.Count(c => c.Classification == ColumnClass.Dimension),
                TimeCount = classified.Count(c => c.Classification == ColumnClass.Time),
                RowCount = rows.Count,
                MaxDimCardinality = classified
                    .Where(c => c.Classification == ColumnClass.Dimension)
                    .Select(c => c.DistinctCount)
                    .DefaultIfEmpty(0)
                    .Max(),
                HasLowCardDim = classified.Any(c => c.Classification == ColumnClass.Dimension && c.DistinctCount <= 6),
                HasMediumCardDims = classified.Count(c => c.Classification == ColumnClass.Dimension && c.CardinalityClass is "Low" or "Medium") >= 2
            };
        }

        private static string FindBestPromotion(string currentType, DataShape shape, HashSet<string> usedTypes)
        {
            if (!PromotionCandidates.TryGetValue(currentType, out var candidates))
                return null;

            foreach (var candidate in candidates)
            {
                // Prefer types not yet used in the dashboard
                bool alreadyUsed = usedTypes.Contains(candidate);

                if (IsShapeCompatible(candidate, shape))
                {
                    if (!alreadyUsed) return candidate;
                }
            }

            // Second pass: allow already-used types if under threshold
            foreach (var candidate in candidates)
            {
                if (IsShapeCompatible(candidate, shape)) return candidate;
            }

            return null;
        }

        /// <summary>Rates and averages don't add up to a whole: no slices or areas for them.</summary>
        private static readonly System.Text.RegularExpressions.Regex NonAdditive = new(
            @"avg|average|mean|median|rate|ratio|share|pct|percent|per_|_per|performance|factor|utili[sz]ation|compliance",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>A funnel reads as ordered stages that narrow; a ranking sorted high to low is not one.</summary>
        private static readonly System.Text.RegularExpressions.Regex Stages = new(
            "stage|step|funnel|phase|pipeline|journey|conversion", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static bool IsShapeCompatible(string chartType, DataShape shape)
        {
            // variety never at the cost of a misleading chart (same rules as the chart selection)
            if (chartType == "funnel" && !shape.IsStages) return false;
            if (chartType is "donut" or "pie" or "treemap" or "sunburst" && (shape.NonAdditive || shape.MetricCount > 1)) return false;
            // a scatter needs enough points to show a relationship; a few named ones are a comparison (bars)
            if (chartType is "scatter" or "bubble" && shape.RowCount <= 12) return false;
            return chartType switch
            {
                "heatmap"  => shape.HasMediumCardDims && shape.MetricCount >= 1,
                "radar"    => shape.MetricCount >= 3 && shape.RowCount >= 3 && shape.RowCount <= ChartShapeHeuristics.MaxRadarCategories,
                "donut"    => shape.HasLowCardDim && shape.MetricCount >= 1,
                "funnel"   => shape.DimCount >= 1 && shape.MetricCount >= 1 && shape.MaxDimCardinality <= 10,
                "treemap"  => shape.DimCount >= 1 && shape.MetricCount >= 1,
                "sunburst" => shape.DimCount >= 2 && shape.MetricCount >= 1,
                "area"     => shape.TimeCount >= 1 && shape.MetricCount >= 1,
                "line"     => shape.TimeCount >= 1 && shape.MetricCount >= 1,
                "combo"    => shape.MetricCount >= 2 && (shape.TimeCount >= 1 || shape.DimCount >= 1),
                "scatter"  => shape.DimCount <= 1 && shape.MetricCount >= 2,
                "bubble"   => shape.DimCount <= 1 && shape.MetricCount >= 3,
                "pie"      => shape.HasLowCardDim && shape.MetricCount >= 1,
                "bar"      => shape.DimCount >= 1 && shape.MetricCount >= 1,
                _ => false
            };
        }

        private class DataShape
        {
            public int MetricCount { get; set; }
            public int DimCount { get; set; }
            public int TimeCount { get; set; }
            public int RowCount { get; set; }
            public int MaxDimCardinality { get; set; }
            public bool HasLowCardDim { get; set; }
            public bool HasMediumCardDims { get; set; }
            public bool NonAdditive { get; set; }
            public bool IsStages { get; set; }
        }
    }
}

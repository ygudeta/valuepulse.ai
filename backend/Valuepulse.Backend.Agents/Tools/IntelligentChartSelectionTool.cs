using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools
{
    /// <summary>
    /// Analyzes query results to recommend the most effective chart type.
    /// Uses the unified ColumnClassifier for dialect-agnostic data-driven decisions.
    /// Supports both standalone QueryModel and rich ExecutedQueryContext flows.
    /// </summary>
    public class IntelligentChartSelectionTool : ITool
    {
        public string Name => "intelligent_chart_selection_tool";
        public string Description => "Analyzes query results to recommend the most effective chart type. Supports both simple query models and rich query contexts.";
        public string GetParametersSchema() => @"{ ""query_results"": ""(Legacy) A JSON array of QueryModel objects."", ""query_contexts"": ""(New Flow) A JSON array of ExecutedQueryContext objects."" }";

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            if (parameters.TryGetValue("query_contexts", out var contextsObj))
            {
                var queryContexts = DeserializeContexts(contextsObj);
                return ExecuteWithContextAsync(queryContexts, context);
            }

            if (parameters.TryGetValue("query_results", out var resultsObj))
            {
                var queryResults = DeserializeQueryModels(resultsObj);
                foreach (var queryModel in queryResults)
                {
                    if (queryModel?.Success == false || queryModel?.Output?.Rows?.Data == null || !queryModel.Output.Rows.Data.Any())
                    {
                        queryModel.RecommendedChartType = "kpi";
                        continue;
                    }
                    queryModel.RecommendedChartType = RecommendChartType(queryModel);
                }
                return Task.FromResult<object>(queryResults);
            }

            throw new ArgumentException("Required parameter 'query_contexts' or 'query_results' is missing.");
        }

        public Task<object> ExecuteWithContextAsync(List<ExecutedQueryContext> queryContexts, OrchestrationContext context)
        {
            foreach (var ctx in queryContexts)
            {
                var q = ctx.QueryResult;
                if (q?.Success == false || q?.Output?.Rows?.Data == null || !q.Output.Rows.Data.Any())
                {
                    if (q != null) q.RecommendedChartType = "kpi";
                    continue;
                }
                q.RecommendedChartType = RecommendChartType(q);
            }
            return Task.FromResult<object>(queryContexts);
        }

        private static readonly System.Text.RegularExpressions.Regex RateName =
            new(@"\b(rate|share|ratio|pct|percent|percentage|factor)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        internal static readonly System.Text.RegularExpressions.Regex TimePartName =
            new(@"(^|_)(hour|hr|month|mon|weekday|day_of_week|dow|day|week|quarter|qtr|year|yr)(_|$|s$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private string RecommendChartType(QueryModel query)
        {
            var cols = query.Output.Columns.Data;
            var rows = query.Output.Rows.Data;
            int rowCount = rows.Count;

            var classified = ColumnClassifier.Classify(cols, rows);

            int metricCount = classified.Count(c => c.Classification == ColumnClass.Metric);
            int timeCount = classified.Count(c => c.Classification == ColumnClass.Time);
            int dimCount = classified.Count(c => c.Classification == ColumnClass.Dimension);
            bool hasGeoPair = classified.Any(c => c.Classification == ColumnClass.GeoLatitude)
                           && classified.Any(c => c.Classification == ColumnClass.GeoLongitude);

            var dims = classified.Where(c => c.Classification == ColumnClass.Dimension).ToList();
            var metrics = classified.Where(c => c.Classification == ColumnClass.Metric).ToList();
            // rows told apart only by a key (customer_id, total) are labelled by that key
            if (dimCount == 0 && rowCount > 1 && classified.FirstOrDefault(c => c.Classification == ColumnClass.Identifier) is { } key)
            {
                dims = new List<ClassifiedColumn> { key };
                dimCount = 1;
            }

            // a code and its name (DTW / Detroit Metropolitan) are one category: both unique on every row
            if (dimCount == 2 && rowCount > 1)
            {
                bool UniquePerRow(ClassifiedColumn d)
                {
                    var i = classified.IndexOf(d);
                    return rows.Select(r => i < r.Count ? r[i]?.ToString() : null).Distinct().Count() == rowCount;
                }
                if (dims.All(UniquePerRow)) dimCount = 1;
            }

            // 1. Scalar KPI / gauge (gauge only when classified as percent and value fits 0–100 dial). One row with one
            // measure and its labels ("Spectre, id 637, 49 powers": the answer to "which hero has the most") is a KPI too.
            if (rowCount == 1 && timeCount == 0 && (metricCount >= 1 && dimCount == 0 || metricCount == 1 && dimCount <= 2))
            {
                if (metricCount == 1)
                {
                    int metricIdx = classified.FindIndex(c => c.Classification == ColumnClass.Metric);
                    var metricCol = metricIdx >= 0 ? classified[metricIdx] : null;
                    double val = TryParseDouble(rows[0][metricIdx]);
                    if (metricCol != null && metricCol.IsPercent && val >= 0 && val <= 100)
                        return "gauge";
                }
                return "kpi";
            }

            // 2. Map
            if (hasGeoPair) return "map";

            // 3. Candlestick (OHLC)
            if (timeCount == 1 && metricCount == 4)
            {
                var names = metrics.Select(m => m.Name.ToLowerInvariant()).ToHashSet();
                if (names.Contains("open") && names.Contains("high") && names.Contains("low") && names.Contains("close"))
                    return "candle";
            }

            // 4. Flow (Sankey / Chord)
            if (dimCount == 2 && metricCount == 1)
            {
                var dimNames = dims.Select(d => d.Name.ToLowerInvariant()).ToList();
                if (dimNames.Any(n => n.Contains("source")) && dimNames.Any(n => n.Contains("target")))
                {
                    int srcIdx = dims.FindIndex(d => d.Name.ToLowerInvariant().Contains("source"));
                    int tgtIdx = dims.FindIndex(d => d.Name.ToLowerInvariant().Contains("target"));
                    int srcColIdx = classified.IndexOf(dims[srcIdx]);
                    int tgtColIdx = classified.IndexOf(dims[tgtIdx]);
                    return HasBidirectionalLinks(rows, srcColIdx, tgtColIdx) ? "chord" : "sankey";
                }
            }

            // 5. Time series (line / area / combo)
            if (timeCount >= 1 && metricCount >= 1)
                return metricCount >= 4 ? "combo" : metricCount >= 2 ? "area" : "line";

            // 5b. A rate or share by category (cancellation rate by airport): rank the rate; its numerator and
            // denominator are supporting columns, not axes of a scatter
            if (dimCount == 1 && metricCount >= 2 && metrics.Any(m => m.IsPercent || RateName.IsMatch((m.Name ?? "").Replace('_', ' '))))
                return "bar";

            // 5c. One row per measure ("metric | disrupted | undisrupted"): the rows carry different units (minutes, a ratio,
            // passengers), so no single axis or radar fits them: a comparison table reads best
            if (dims.Count >= 1 && System.Text.RegularExpressions.Regex.IsMatch(dims[0].Name ?? "", @"^(metric|measure|kpi|indicator|statistic|stat)(_name)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return "table";

            // 5d. Measures by an ordered time part (hour of day, month, weekday): a column per step, never dots on a
            // value plane (delay vs flight count labelled with hours reads as noise)
            if (dimCount == 1 && metricCount >= 1 && TimePartName.IsMatch(dims[0].Name ?? ""))
                return "bar";

            // 6. Multi-metric radar: only a few items on measures of one scale (before scatter/bubble so it's reachable).
            // A ranking of many categories across measures ("20 airports by cancelled, diverted, disruptions") is a
            // sorted bar, never a radar or a bubble of counts with different sizes.
            if (metricCount >= 3 && dimCount <= 1 && ChartShapeHeuristics.RadarFits(classified, rows))
                return "radar";
            if (dimCount == 1 && metricCount >= 3)
                return "bar";
            // two counts per category (cancelled and diverted by airport) are a comparison of the same unit: bars
            if (dimCount == 1 && metricCount == 2 && rowCount <= 40 && SameScale(classified, rows, 20))
                return "bar";

            // 7. Correlation / Scatter / Bubble
            if (dimCount <= 1 && metricCount >= 2)
                return metricCount >= 3 ? "bubble" : "scatter";

            // 8. Two dimensions + metric -> heatmap or bar
            if (dimCount == 2 && metricCount >= 1)
            {
                bool bothManageable = dims.All(d => d.CardinalityClass is "Low" or "Medium" && d.DistinctCount >= 3); // a 2-value column is a split, not a grid axis
                return bothManageable ? "heatmap" : "bar";
            }

            // 9. Distribution (before 1-dim catch-all so boxplot is reachable)
            if (dimCount == 1 && metricCount == 1 && ChartShapeHeuristics.ShouldRecommendBoxplot(classified, rows))
                return "boxplot";

            // 10. Funnel (1 dim + 1 metric, 3-8 rows, values roughly decreasing) only for stages of a process: a top-5
            // ranking also decreases, and reads as a sorted bar, not a funnel
            if (dimCount == 1 && metricCount == 1 && rowCount >= 3 && rowCount <= 8
                && System.Text.RegularExpressions.Regex.IsMatch(dims[0].Name ?? "", @"(stage|step|phase|funnel)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                int metricIdx = classified.FindIndex(c => c.Classification == ColumnClass.Metric);
                var values = rows.Select(r => TryParseDouble(r[metricIdx])).Where(v => !double.IsNaN(v)).ToList();
                if (values.Count >= 3 && ChartShapeHeuristics.IsFunnelPattern(values))
                    return "funnel";
            }

            // 11. One dimension + metric(s) -> pie/bar/table
            if (dimCount == 1 && metricCount >= 1)
            {
                var primaryDim = dims.First();

                // a top-N cut (LIMIT / TOP / FETCH FIRST) is part of a larger whole: slices of it would misstate shares
                var sql = query.ExecutedSql ?? query.Input ?? "";
                bool cut = System.Text.RegularExpressions.Regex.IsMatch(sql, @"\b(limit\s+\d+|top\s*\(?\s*\d+|fetch\s+first)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!cut && primaryDim.DistinctCount >= 2 && primaryDim.DistinctCount <= 6)
                    return "pie";
                if (primaryDim.DistinctCount <= 40)
                    return "bar";
                return "table";
            }

            // 12. Large datasets
            if (rowCount > 50) return "table";

            return "table";
        }

        /// <summary>The metrics' largest values are within <paramref name="ratio"/>x of each other.</summary>
        private static bool SameScale(List<ClassifiedColumn> classified, List<List<object>> rows, double ratio)
        {
            var peaks = classified.Select((c, i) => (c, i)).Where(x => x.c.Classification == ColumnClass.Metric)
                .Select(x => rows.Select(r => x.i < r.Count ? TryParseDouble(r[x.i]) : double.NaN).Where(v => !double.IsNaN(v)).Select(Math.Abs).DefaultIfEmpty(0).Max())
                .ToList();
            if (peaks.Count < 2 || peaks.Min() <= 0) return false;
            if (classified.Where(c => c.Classification == ColumnClass.Metric).Select(c => c.IsPercent).Distinct().Count() > 1) return false;
            return peaks.Max() / peaks.Min() <= ratio;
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

        private static double TryParseDouble(object value)
        {
            if (value == null) return double.NaN;
            if (value is double d) return d;
            if (value is int i) return i;
            if (value is long l) return l;
            if (value is decimal dec) return (double)dec;
            if (double.TryParse(value.ToString(), System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                return parsed;
            return double.NaN;
        }

        private List<QueryModel> DeserializeQueryModels(object obj)
        {
            if (obj is List<QueryModel> list) return list;
            if (obj is JsonElement json)
                return JsonSerializer.Deserialize<List<QueryModel>>(json.GetRawText(),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            throw new ArgumentException($"Unexpected type for 'query_results': {obj.GetType().Name}");
        }

        private List<ExecutedQueryContext> DeserializeContexts(object obj)
        {
            if (obj is List<ExecutedQueryContext> list) return list;
            if (obj is JsonElement json)
                return JsonSerializer.Deserialize<List<ExecutedQueryContext>>(json.GetRawText(),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            throw new ArgumentException($"Unexpected type for 'query_contexts': {obj.GetType().Name}");
        }
    }
}

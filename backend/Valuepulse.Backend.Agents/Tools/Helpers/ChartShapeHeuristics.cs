using System;
using System.Collections.Generic;
using System.Linq;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// Shared data-shape rules for chart selection (boxplot eligibility, funnel shape, etc.).
    /// </summary>
    public static class ChartShapeHeuristics
    {
        /// <summary>Minimum rows sharing the same category value to justify a meaningful box plot.</summary>
        public const int MinObservationsPerCategoryForBoxplot = 5;

        /// <summary>
        /// Returns the largest number of rows that share the same value in <paramref name="dimensionColumnIndex"/>.
        /// </summary>
        public static int MaxObservationsPerCategory(IReadOnlyList<List<object>> rows, int dimensionColumnIndex)
        {
            if (rows == null || rows.Count == 0 || dimensionColumnIndex < 0)
                return 0;

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var r in rows)
            {
                if (r == null || r.Count <= dimensionColumnIndex) continue;
                string key = r[dimensionColumnIndex]?.ToString() ?? string.Empty;
                if (!counts.ContainsKey(key)) counts[key] = 0;
                counts[key]++;
            }

            return counts.Count == 0 ? 0 : counts.Values.Max();
        }

        /// <summary>
        /// Heuristic: column name suggests the metric is already aggregated (not raw observations for a distribution).
        /// </summary>
        public static bool NameSuggestsAggregateMetric(string? columnName)
        {
            if (string.IsNullOrEmpty(columnName)) return false;
            var n = columnName.ToLowerInvariant();
            string[] tokens =
            {
                "average_", "avg_", "mean_", "median_", "sum_", "total_", "count_", "min_", "max_",
                "aggregate", "aggregated", "_avg", "_mean", "_sum", "_total", "_count",
                " rowcount", "record_count"
            };
            foreach (var t in tokens)
            {
                if (n.Contains(t)) return true;
            }

            if (n.StartsWith("avg") || n.StartsWith("sum") || n.StartsWith("total") || n.StartsWith("count "))
                return true;

            return false;
        }

        /// <summary>
        /// True when a box plot is appropriate: one dimension + one metric, enough observations per category,
        /// and the metric does not look like a pre-aggregated column.
        /// </summary>
        public static bool ShouldRecommendBoxplot(IReadOnlyList<ClassifiedColumn> classified, IReadOnlyList<List<object>> rows)
        {
            if (classified == null || rows == null || rows.Count == 0) return false;

            int dimIdx = -1;
            int metricIdx = -1;
            for (int i = 0; i < classified.Count; i++)
            {
                if (classified[i].Classification == ColumnClass.Dimension && dimIdx < 0) dimIdx = i;
                if (classified[i].Classification == ColumnClass.Metric && metricIdx < 0) metricIdx = i;
            }

            if (dimIdx < 0 || metricIdx < 0) return false;
            if (NameSuggestsAggregateMetric(classified[metricIdx].Name)) return false;

            return MaxObservationsPerCategory(rows, dimIdx) >= MinObservationsPerCategoryForBoxplot;
        }

        /// <summary>
        /// Renderer guard: same logic as <see cref="ShouldRecommendBoxplot"/> but uses column indices and metric name from <see cref="ColumnInfo"/>.
        /// </summary>
        public static bool IsBoxplotRenderingAppropriate(
            IReadOnlyList<List<object>> rows,
            int dimensionColumnIndex,
            string? metricColumnName)
        {
            if (rows == null || rows.Count == 0 || dimensionColumnIndex < 0) return false;
            if (NameSuggestsAggregateMetric(metricColumnName)) return false;
            return MaxObservationsPerCategory(rows, dimensionColumnIndex) >= MinObservationsPerCategoryForBoxplot;
        }

        /// <summary>
        /// Values are mostly non-increasing along row order (typical funnel stages).
        /// </summary>
        public static bool IsFunnelPattern(List<double> values)
        {
            if (values == null || values.Count < 3) return false;
            int decreasingPairs = 0;
            for (int i = 0; i < values.Count - 1; i++)
                if (values[i] >= values[i + 1]) decreasingPairs++;
            return (double)decreasingPairs / (values.Count - 1) >= 0.7;
        }
    }
}

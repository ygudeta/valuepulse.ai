using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Valuepulse.Backend.Agents.Pipeline;

namespace Valuepulse.Backend.Agents.Agents.Dashboard
{
    /// <summary>A headline KPI's recent movement: last N days against the N days before, by the dataset's own latest date.</summary>
    public class KpiComparison
    {
        public double? Current { get; set; }
        public double? Previous { get; set; }
        public int Days { get; set; }
        /// <summary>"lower" when a fall is good news (delays, cancellations, cost), else "higher".</summary>
        public string BetterWhen { get; set; }
        /// <summary>Latest date in the data the window is anchored to (the data may not be current).</summary>
        public string AsOf { get; set; }
    }

    /// <summary>
    /// Builds the comparison query for a KPI deterministically from its metric expression, its table and the table's
    /// date column; no LLM. Returns null when the KPI has no single-table metric or no usable date column.
    /// </summary>
    public static class KpiComparisonSql
    {
        public const int Days = 30;
        public const string PeriodColumn = "vp_period";
        public const string ValueColumn = "vp_value";
        public const string AsOfColumn = "vp_as_of";

        private static readonly Regex LowerIsBetter = new(
            @"delay|cancel|disrupt|cost|spend|miss|error|fail|defect|churn|downtime|breach|late|incident|complaint|wait|deferr|mel\b|risk|violation|outage|backlog",
            RegexOptions.IgnoreCase);

        public static string BetterWhen(string metricName) => LowerIsBetter.IsMatch(metricName ?? "") ? "lower" : "higher";

        public static string Build(ExecutedQueryContext ctx, OrchestrationContext context)
        {
            var metric = ctx.Metrics?.FirstOrDefault(m => m != null && !string.IsNullOrWhiteSpace(m.Expression) && !string.IsNullOrWhiteSpace(m.SourceTableId));
            if (metric == null) return null;
            if (Regex.IsMatch(metric.Expression, @"\b(select|over)\b", RegexOptions.IgnoreCase)) return null;
            if (ctx.Metrics.Select(m => m?.SourceTableId).Where(t => t != null).Distinct().Count() > 1) return null;

            var dialect = (context.Connection?.PlatformName ?? "").ToLowerInvariant();
            bool databricks = dialect.Contains("databricks") || dialect.Contains("spark");
            bool postgres = dialect.Contains("postgres");
            if (!databricks && !postgres) return null;

            var meta = context.ScopedMetadata?.FirstOrDefault(t => string.Equals(t.TableVertex?.Key, metric.SourceTableId, StringComparison.OrdinalIgnoreCase));
            var fullName = meta?.TableVertex?.FullName;
            if (string.IsNullOrWhiteSpace(fullName)) return null;

            // sessions fill ColumnsWithProfiles; other loaders fill ColumnVertices; the semantic view has them too
            var columns = meta?.ColumnsWithProfiles?.Where(c => c?.Column != null).Select(c => c.Column)
                          ?? meta?.ColumnVertices
                          ?? context.SemanticViews?.FirstOrDefault(v => string.Equals(v.TableId, metric.SourceTableId, StringComparison.OrdinalIgnoreCase))?.Columns;
            var dateColumn = PickDateColumn(columns?.Select(c => (c.Name, c.DataType)));
            if (dateColumn == null) return null;

            string Q(string id) => databricks ? $"`{id.Replace("`", "")}`" : $"\"{id.Replace("\"", "")}\"";
            var table = string.Join(".", fullName.Split('.').Select(Q));
            var date = $"CAST(t.{Q(dateColumn)} AS DATE)";
            string Minus(int days) => databricks ? $"DATE_SUB(b.vp_max, {days})" : $"(b.vp_max - INTERVAL '{days} days')";

            return $@"WITH b AS (SELECT MAX(CAST({Q(dateColumn)} AS DATE)) AS vp_max FROM {table})
SELECT CASE WHEN {date} > {Minus(Days)} THEN 'current' ELSE 'previous' END AS {PeriodColumn},
       {metric.Expression} AS {ValueColumn},
       MAX(b.vp_max) AS {AsOfColumn}
FROM {table} t CROSS JOIN b
WHERE {date} > {Minus(Days * 2)} AND {date} <= b.vp_max
GROUP BY 1";
        }

        public static string PickDateColumnForTest(IEnumerable<(string Name, string DataType)> columns) => PickDateColumn(columns);

        /// <summary>The table's business date: a DATE/TIMESTAMP column, preferring *_date over load/ingestion times.</summary>
        internal static string PickDateColumn(IEnumerable<(string Name, string DataType)> columns)
        {
            var dates = (columns ?? Enumerable.Empty<(string, string)>())
                .Where(c => !string.IsNullOrWhiteSpace(c.Item1) && Regex.IsMatch(c.Item2 ?? "", "date|timestamp", RegexOptions.IgnoreCase))
                .Where(c => !Regex.IsMatch(c.Item1, @"ingest|load|_silver|processed|updated|created|etl|modified", RegexOptions.IgnoreCase))
                .Select(c => c.Item1)
                .ToList();
            return dates.FirstOrDefault(n => Regex.IsMatch(n, @"(^|_)date$", RegexOptions.IgnoreCase))
                   ?? dates.FirstOrDefault(n => n.Contains("date", StringComparison.OrdinalIgnoreCase))
                   ?? dates.FirstOrDefault();
        }

        public static KpiComparison Read(ExecutedQueryContext result, string metricName)
        {
            var cols = result?.QueryResult?.Output?.Columns?.Data;
            var rows = result?.QueryResult?.Output?.Rows?.Data;
            if (result?.QueryResult?.Success != true || cols == null || rows == null) return null;
            int p = cols.FindIndex(c => string.Equals(c.Name, PeriodColumn, StringComparison.OrdinalIgnoreCase));
            int v = cols.FindIndex(c => string.Equals(c.Name, ValueColumn, StringComparison.OrdinalIgnoreCase));
            int a = cols.FindIndex(c => string.Equals(c.Name, AsOfColumn, StringComparison.OrdinalIgnoreCase));
            if (p < 0 || v < 0) return null;
            double? Get(string period)
            {
                var row = rows.FirstOrDefault(r => string.Equals(r[p]?.ToString(), period, StringComparison.OrdinalIgnoreCase));
                if (row == null || row[v] == null) return null;
                return double.TryParse(row[v].ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
            }
            var cmp = new KpiComparison
            {
                Current = Get("current"),
                Previous = Get("previous"),
                Days = Days,
                BetterWhen = BetterWhen(metricName),
                AsOf = a >= 0 ? rows.FirstOrDefault()?[a]?.ToString() : null,
            };
            return cmp.Current == null || cmp.Previous == null ? null : cmp;
        }
    }
}

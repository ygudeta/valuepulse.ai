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

        /// <summary>
        /// A comparison sent back by the browser with a pinned answer, kept only in the shape the KPI card reads
        /// ({ current, previous, days, betterWhen, asOf }; camel or Pascal case); null when anything is off.
        /// </summary>
        public static Dictionary<string, object> Pinned(System.Text.Json.JsonElement? json)
        {
            if (json is not { ValueKind: System.Text.Json.JsonValueKind.Object } o) return null;
            System.Text.Json.JsonElement? Get(string name) =>
                o.TryGetProperty(name, out var v) || o.TryGetProperty(char.ToUpperInvariant(name[0]) + name[1..], out v) ? v : null;
            double? Num(string name) => Get(name) is { ValueKind: System.Text.Json.JsonValueKind.Number } v && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;
            string Text(string name) => Get(name) is { ValueKind: System.Text.Json.JsonValueKind.String } v ? v.GetString() : null;
            var current = Num("current");
            var previous = Num("previous");
            if (current == null || previous == null) return null;
            var days = Num("days") is { } n && n >= 1 && n <= 366 && n == Math.Floor(n) ? (int)n : KpiComparisonSql.Days;
            var asOf = Text("asOf");
            return new Dictionary<string, object>
            {
                ["current"] = current.Value,
                ["previous"] = previous.Value,
                ["days"] = days,
                ["betterWhen"] = Text("betterWhen") == "lower" ? "lower" : "higher",
                ["asOf"] = asOf != null && Regex.IsMatch(asOf, @"^\d{4}-\d{2}-\d{2}[0-9T:.\- +Z]{0,24}$") ? asOf : null,
            };
        }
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

        private static readonly Regex OneTableSelect = new(
            @"^\s*SELECT\s+(?<expr>.+?)\s+FROM\s+(?<table>(?:[`""]?\w+[`""]?\.){0,2}[`""]?\w+[`""]?)(?:\s+(?:AS\s+)?(?<alias>(?![`""]?LIMIT\b)[`""]?\w+[`""]?))?(?:\s+LIMIT\s+\d+)?(?:\s+OFFSET\s+0)?\s*;?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);

        /// <summary>
        /// The metric behind a chat answer that is one figure over one whole table, so its recent movement can be
        /// compared like a dashboard KPI. Anything else (a filter, a join, grouping, several columns) returns null:
        /// a change computed without the answer's own conditions would describe a different number.
        /// </summary>
        public static ExecutedQueryContext AnswerMetric(string sql, OrchestrationContext context)
        {
            var match = OneTableSelect.Match(UnwrapCleaning(sql) ?? sql ?? "");
            if (!match.Success) return null;
            var expr = Regex.Replace(match.Groups["expr"].Value.Trim(), @"\s+AS\s+[`""]?\w+[`""]?$", "", RegexOptions.IgnoreCase);
            if (!Regex.IsMatch(expr, @"\b(sum|count|avg)\s*\(", RegexOptions.IgnoreCase)) return null;
            if (Regex.IsMatch(expr, @"\b(select|from|over)\b|--|/\*", RegexOptions.IgnoreCase)) return null;
            var depth = 0;
            foreach (var ch in expr)
            {
                if (ch == '(') depth++;
                else if (ch == ')') depth--;
                else if (ch == ',' && depth == 0) return null; // a second column
            }

            static string Bare(string name) => (name ?? "").Replace("`", "").Replace("\"", "").ToLowerInvariant();
            var from = Bare(match.Groups["table"].Value);
            var tables = (context?.ScopedMetadata ?? new())
                .Where(t => t?.TableVertex?.Key != null && !string.IsNullOrWhiteSpace(t.TableVertex.FullName))
                .Where(t => Bare(t.TableVertex.FullName) == from || Bare(t.TableVertex.FullName).EndsWith("." + from))
                .ToList();
            if (tables.Count != 1) return null;

            // the comparison query names the table "t": drop the answer's own qualifiers
            foreach (var qualifier in new[] { Bare(match.Groups["alias"].Value), from.Split('.').Last() }.Where(q => q.Length > 0))
                expr = Regex.Replace(expr, $@"(?<![\w.])[`""]?{Regex.Escape(qualifier)}[`""]?\.", "", RegexOptions.IgnoreCase);

            return new ExecutedQueryContext
            {
                Metrics = new() { new() { Expression = expr, SourceTableId = tables[0].TableVertex.Key } },
            };
        }

        private const string Ident = @"[`""]?\w+[`""]?";
        private const string QualifiedTable = @"(?:[`""]?\w+[`""]?\.){0,2}[`""]?\w+[`""]?";

        /// <summary>
        /// The SQL engine writes a one-figure answer as a pipeline: a cleaning step that drops NULLs of the measured
        /// column, an aggregation over it, and an optional pass-through select ("WITH cte_cleaning AS (SELECT t1.x
        /// FROM tbl t1 WHERE t1.x IS NOT NULL), cte_aggregation AS (SELECT SUM(t1.x) AS total FROM cte_cleaning t1)
        /// SELECT t1.total FROM cte_aggregation t1"). That is the same figure as "SELECT SUM(x) FROM tbl" when the only
        /// condition is "x IS NOT NULL" and the aggregate reads only x (SUM, AVG and COUNT ignore NULLs anyway), so it
        /// is rewritten to that form; anything else (another condition, another column, COUNT(*)) returns null.
        /// </summary>
        internal static string UnwrapCleaning(string sql)
        {
            // names may be quoted ("cte_cleaning", AS "t1"): the engine's SQL comes back normalised that way
            const string Q = Ident;
            var m = Regex.Match(sql ?? "",
                $@"^\s*WITH\s+(?<c>{Q})\s+AS\s*\(\s*SELECT\s+(?<cols>[^()]+?)\s+FROM\s+(?<table>{QualifiedTable})(?:\s+(?:AS\s+)?(?<a1>(?![`""]?WHERE\b){Q}))?\s+WHERE\s+(?<filter>[^()]+?)\s*\)\s*,"
                + $@"\s*(?<g>{Q})\s+AS\s*\(\s*SELECT\s+(?<expr>.+?)\s+FROM\s+(?<c2>{Q})(?:\s+(?:AS\s+)?(?<a2>{Q}))?\s*\)"
                + $@"(?:\s*,\s*(?<f>{Q})\s+AS\s*\(\s*SELECT\s+(?:{Q}\.)?{Q}\s+FROM\s+(?<g2>{Q})(?:\s+(?:AS\s+)?{Q})?\s*\))?"
                + $@"\s*SELECT\s+(?:{Q}\.)?{Q}\s+FROM\s+(?<last>{Q})(?:\s+(?:AS\s+)?(?![`""]?LIMIT\b){Q})?(?:\s+LIMIT\s+\d+)?(?:\s+OFFSET\s+0)?\s*;?\s*$",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) return null;
            static string Name(Group g) => g.Value.Replace("`", "").Replace("\"", "");
            static bool Same(Group a, Group b) => a.Success && b.Success && Name(a).Equals(Name(b), StringComparison.OrdinalIgnoreCase);
            // aggregation reads the cleaning step; the last select reads the aggregation (or a pass-through of it)
            if (!Same(m.Groups["c2"], m.Groups["c"])) return null;
            if (m.Groups["f"].Success && !Same(m.Groups["g2"], m.Groups["g"])) return null;
            if (!Same(m.Groups["last"], m.Groups["g"]) && !Same(m.Groups["last"], m.Groups["f"])) return null;

            // drops the step's alias qualifier ("t1". or t1.), quoted or not
            static string Unqualify(string s, string alias) =>
                alias.Length > 0 ? Regex.Replace(s, $@"(?<![\w.`""])[`""]?{Regex.Escape(alias)}[`""]?\.", "", RegexOptions.IgnoreCase) : s;
            static string Bare(string s, string alias) => Unqualify(s.Trim(), alias).Replace("`", "").Replace("\"", "");
            var a1 = Name(m.Groups["a1"]);
            var filter = Regex.Match(Bare(m.Groups["filter"].Value, a1), @"^(?<col>\w+)\s+IS\s+NOT\s+NULL$", RegexOptions.IgnoreCase);
            if (!filter.Success) return null;
            var col = filter.Groups["col"].Value;
            // the cleaning step passes only the measured column through (named as itself, if named at all)
            var passed = Regex.Match(Bare(m.Groups["cols"].Value, a1), @"^(?<src>\w+)(?:\s+AS\s+(?<as>\w+))?$", RegexOptions.IgnoreCase);
            if (!passed.Success || !passed.Groups["src"].Value.Equals(col, StringComparison.OrdinalIgnoreCase)
                || (passed.Groups["as"].Success && !passed.Groups["as"].Value.Equals(col, StringComparison.OrdinalIgnoreCase))) return null;

            var expr = Regex.Replace(m.Groups["expr"].Value.Trim(), $@"\s+AS\s+{Q}$", "", RegexOptions.IgnoreCase);
            expr = Unqualify(expr, Name(m.Groups["a2"]));
            var agg = $@"(?:SUM|AVG|COUNT)\s*\(\s*(?:DISTINCT\s+)?[`""]?{Regex.Escape(col)}[`""]?\s*\)";
            if (!Regex.IsMatch(expr, $@"^(?:{agg}|ROUND\s*\(\s*{agg}\s*,\s*\d+\s*\))$", RegexOptions.IgnoreCase)) return null;

            // the expression names the column alone, so the table needs no alias
            return $"SELECT {expr} FROM {m.Groups["table"].Value}";
        }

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

using ValuePulse.Backend.Connectors.AI;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;

namespace ValuePulse.Backend.API.Service.Jobs
{
    /// <summary>
    /// The quality report: built after each run from warehouse aggregates over the whole table (value shares for
    /// categories, percentiles and a fixed-bin histogram for numbers) plus the run's own profile and check results, then
    /// compared with the last report and the 28-day baseline to find drift (PSI for mixes and shapes, median shifts,
    /// volume, blanks, new or vanished values, schema and freshness). The AI writes the bottom line from those numbers.
    /// </summary>
    public partial class QualityJobService
    {
        private const int TopValues = 20;
        private const int Bins = 10;

        /// <summary>Nightly: trims report detail past its period and deletes reports past theirs.</summary>
        [Hangfire.JobDisplayName("Quality report retention")]
        public async Task ApplyReportRetentionAsync()
        {
            var (trimmed, deleted) = await _graphService.ApplyQualityReportRetentionAsync(DateTime.UtcNow);
            _logger.LogInformation("Quality report retention: {Trimmed} trimmed, {Deleted} deleted", trimmed, deleted);
        }

        public async Task<QualityReportVertex?> BuildReportAsync(QualityProfileRunVertex def, string tableId, string runKey,
            List<(string name, ColumnProfileSnapshotVertex snapshot)> snapshots, List<ReportCheckResult> checks, ConnectionDB connection, string dialect)
        {
            var now = DateTime.UtcNow;
            var table = await _graphService.GetTableByIdAsync(tableId);
            var dto = await _graphService.GetTableWithColumnsByIdAsync(tableId);
            var provider = _serviceProvider.GetRequiredService<ValuePulse.Backend.Connectors.Profiling.DialectProviderFactory>().GetProvider(dialect);
            var unified = new UnifiedTable { Database = table.DataBaseName, Schema = table.SchemaName, Name = table.Name, Columns = dto.Columns.Select(c => new UnifiedColumn { Name = c.Name, DataType = c.DataType }).ToList() };
            var t = provider.GetQualifiedTableName(unified);
            var d = (dialect ?? "").ToLowerInvariant();
            string Str(string e) => d switch { "databricks" or "spark" or "bigquery" => $"CAST({e} AS STRING)", "postgres" or "postgresql" => $"CAST({e} AS TEXT)", "snowflake" => $"CAST({e} AS VARCHAR)", "mysql" => $"CAST({e} AS CHAR)", "oracle" or "oracledb" => $"TO_CHAR({e})", _ => $"CAST({e} AS NVARCHAR(4000))" };
            string Lit(string s) => $"'{s.Replace("'", "''")}'";
            string Inv(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            static double? Num(object? o) => o == null ? null : double.TryParse(o.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
            ColumnProfileSnapshotVertex? Snap(string name) => snapshots.FirstOrDefault(s => string.Equals(s.name, name, StringComparison.OrdinalIgnoreCase)).snapshot;

            var configs = def.ReportColumns ?? new();
            ReportColumnConfig Config(ColumnVertex c) => configs.FirstOrDefault(x => string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase)) ?? new ReportColumnConfig { Name = c.Name };
            var rows = snapshots.Count > 0 ? snapshots.Max(s => s.snapshot.TotalCount) : 0;

            // what each column is, from its classification (system columns are skipped unless chosen)
            var plan = dto.Columns.OrderBy(c => c.OrdinalPosition ?? 0).Select(c =>
            {
                var kind = c.Classification?.Kind ?? ClassificationTaxonomy.KindFor(c.Classification);
                var numeric = ColumnTypes.FromDataType(c.DataType) is ColumnType.Int or ColumnType.Decimal or ColumnType.Double or ColumnType.Float;
                var system = string.Equals(c.Classification?.CategoryKey, "system_metadata", StringComparison.OrdinalIgnoreCase) && kind != "datetime";
                var snap = Snap(c.Name);
                var lowCard = snap?.DistinctCount is > 0 and <= 50;
                return (col: c, cfg: Config(c), kind, numeric, skip: Config(c).Skip || (system && !configs.Any(x => x.Name == c.Name)),
                    distribution: kind is "category" or "flag" || (!numeric && lowCard && kind is not ("identifier" or "datetime")),
                    shape: numeric && kind is not "identifier");
            }).ToList();

            async Task<List<List<object>>> Q(string sql)
            {
                try { return (await ExecutePlatformQueryAsync(connection, sql, tableId, dialect))?.Output?.Rows?.Data ?? new(); }
                catch (Exception ex) { _logger.LogWarning(ex, "Report query failed for {Table}", table.FullName); return new(); }
            }

            // 1. value shares for categories: one pass per column, unioned (whole table, not a sample)
            var shares = new Dictionary<string, List<ReportValueShare>>(StringComparer.OrdinalIgnoreCase);
            var distCols = plan.Where(p => !p.skip && p.distribution && p.cfg.Distribution).ToList();
            if (distCols.Count > 0 && rows > 0)
            {
                var sql = string.Join("\nUNION ALL\n", distCols.Select(p =>
                {
                    var q = provider.QuoteIdentifier(p.col.Name);
                    return $"SELECT {Lit(p.col.Name)} AS c, {Str(q)} AS v, COUNT(*) AS n FROM {t} WHERE {q} IS NOT NULL GROUP BY {Str(q)}";
                }));
                foreach (var g in (await Q(sql)).GroupBy(r => r.ElementAtOrDefault(0)?.ToString() ?? ""))
                {
                    var list = g.Select(r => (v: r.ElementAtOrDefault(1)?.ToString() ?? "", n: (long)(Num(r.ElementAtOrDefault(2)) ?? 0))).OrderByDescending(x => x.n).ToList();
                    var filled = list.Sum(x => x.n);
                    var top = list.Take(TopValues).Select(x => new ReportValueShare { Value = x.v, Rows = x.n, Pct = filled > 0 ? Math.Round(100.0 * x.n / filled, 3) : 0 }).ToList();
                    var rest = list.Skip(TopValues).Sum(x => x.n);
                    if (rest > 0) top.Add(new ReportValueShare { Value = "(other)", Rows = rest, Pct = Math.Round(100.0 * rest / filled, 3) });
                    shares[g.Key] = top;
                }
            }

            // 2. numbers: percentiles and a histogram on fixed edges (set at the first report so every report is comparable)
            var shapeCols = plan.Where(p => !p.skip && p.shape && p.cfg.Shape).ToList();
            var quantiles = new Dictionary<string, double?[]>(StringComparer.OrdinalIgnoreCase);
            var hist = new Dictionary<string, (double[] edges, long[] counts)>(StringComparer.OrdinalIgnoreCase);
            var configChanged = false;
            if (shapeCols.Count > 0 && rows > 0)
            {
                var parts = new List<string>();
                var edgesOf = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in shapeCols)
                {
                    var safe = provider.GetSafeNumericCast(p.col.Name, p.col.DataType);
                    foreach (var pct in new[] { 0.05, 0.25, 0.5, 0.75, 0.95 }) parts.Add(provider.GetCastedPercentileExpression(safe, pct));
                    var edges = p.cfg.HistogramEdges;
                    if (edges == null || edges.Length != Bins + 1)
                    {
                        var s = Snap(p.col.Name);
                        double lo = Num(s?.MinValue) ?? 0, hi = Num(s?.MaxValue) ?? lo + 1;
                        if (hi <= lo) hi = lo + 1;
                        var pad = (hi - lo) * 0.1;
                        lo = lo >= 0 ? Math.Max(0, lo - pad) : lo - pad; hi += pad;
                        edges = Enumerable.Range(0, Bins + 1).Select(i => Math.Round(lo + (hi - lo) * i / Bins, 4)).ToArray();
                        var cfg = configs.FirstOrDefault(x => string.Equals(x.Name, p.col.Name, StringComparison.OrdinalIgnoreCase));
                        if (cfg == null) { cfg = new ReportColumnConfig { Name = p.col.Name }; configs.Add(cfg); }
                        cfg.HistogramEdges = edges;
                        configChanged = true;
                    }
                    edgesOf[p.col.Name] = edges;
                    // below the first edge, each bin, above the last edge
                    parts.Add($"SUM(CASE WHEN {safe} < {Inv(edges[0])} THEN 1 ELSE 0 END)");
                    for (int i = 0; i < Bins; i++)
                        parts.Add($"SUM(CASE WHEN {safe} >= {Inv(edges[i])} AND {safe} {(i == Bins - 1 ? "<=" : "<")} {Inv(edges[i + 1])} THEN 1 ELSE 0 END)");
                    parts.Add($"SUM(CASE WHEN {safe} > {Inv(edges[Bins])} THEN 1 ELSE 0 END)");
                }
                var row = (await Q($"SELECT {string.Join(", ", parts)} FROM {t}")).FirstOrDefault();
                if (row != null)
                {
                    var i = 0;
                    foreach (var p in shapeCols)
                    {
                        quantiles[p.col.Name] = Enumerable.Range(0, 5).Select(k => Num(row.ElementAtOrDefault(i + k))).ToArray();
                        i += 5;
                        hist[p.col.Name] = (edgesOf[p.col.Name], Enumerable.Range(0, Bins + 2).Select(k => (long)(Num(row.ElementAtOrDefault(i + k)) ?? 0)).ToArray());
                        i += Bins + 2;
                    }
                }
            }
            if (configChanged)
            {
                def.ReportColumns = configs;
                await _graphService.UpdateVertexAsync("QualityProfileRun", def.Key, def);
            }

            // 3. the report's columns
            var columns = plan.Where(p => !p.skip).Select(p =>
            {
                var s = Snap(p.col.Name);
                var c = new ReportColumn
                {
                    Name = p.col.Name,
                    Kind = p.kind,
                    Unit = p.col.Classification?.Unit,
                    Blanks = s?.NullCount ?? 0,
                    BlankPct = s != null && s.TotalCount > 0 ? Math.Round(100.0 * (s.NullCount ?? 0) / s.TotalCount, 3) : 0,
                    Distinct = s?.DistinctCount,
                    Values = shares.TryGetValue(p.col.Name, out var v) ? v : null,
                };
                if (p.numeric) { c.Min = Num(s?.MinValue); c.Max = Num(s?.MaxValue); c.Mean = s?.AverageValue; }
                else { c.MinText = s?.MinValue; c.MaxText = s?.MaxValue; }
                if (quantiles.TryGetValue(p.col.Name, out var qv)) c.Quantiles = qv;
                if (hist.TryGetValue(p.col.Name, out var h)) { c.HistogramEdges = h.edges; c.HistogramCounts = h.counts; }
                return c;
            }).ToList();

            // 4. history: the last report and the 28-day baseline (reports before this one)
            var history = await _graphService.GetQualityReportsAsync(def.Key, 60, now.AddDays(-29));
            var previous = history.Where(r => r.Status == "completed").OrderByDescending(r => r.CreatedAt).FirstOrDefault();
            var baseline = history.Where(r => r.Status == "completed" && r.CreatedAt >= now.AddDays(-28)).ToList();

            var report = new QualityReportVertex
            {
                DefinitionKey = def.Key,
                TableId = tableId,
                TableName = table.Name,
                RunKey = runKey,
                CreatedAt = now,
                Volume = new ReportVolume { Rows = rows, PreviousRows = previous?.Volume.Rows, BaselineRows = baseline.Count >= 3 ? Median(baseline.Select(r => (double)r.Volume.Rows)) : null },
                Schema = dto.Columns.OrderBy(c => c.OrdinalPosition ?? 0).Select(c => new ReportSchemaColumn { Name = c.Name, Type = c.DataType }).ToList(),
                Columns = columns,
                Checks = new ReportChecks
                {
                    Results = checks,
                    Passed = checks.Count(c => c.Status == "Success"),
                    Failed = checks.Count(c => c.Status == "Failed"),
                    BlockingFailed = checks.Count(c => c.Status == "Failed" && c.Severity == "blocking"),
                    Accepted = checks.Count(c => c.Status == "Accepted"),
                    Errors = checks.Count(c => c.Status == "Error"),
                },
            };

            // freshness: a load timestamp (ingest/load/updated) or the first date column
            var fresh = plan.FirstOrDefault(p => p.kind == "datetime" && System.Text.RegularExpressions.Regex.IsMatch(p.col.Name, "ingest|load|updated|modified", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).col
                ?? plan.FirstOrDefault(p => p.kind == "datetime").col;
            if (fresh != null && DateTime.TryParse(Snap(fresh.Name)?.MaxValue, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var newest))
                report.Freshness = new ReportFreshness { Column = fresh.Name, Newest = newest, AgeHours = Math.Round((now - newest).TotalHours, 1) };

            if (previous != null)
            {
                var before = previous.Schema.ToDictionary(s => s.Name, s => s.Type, StringComparer.OrdinalIgnoreCase);
                foreach (var s in report.Schema)
                    if (!before.TryGetValue(s.Name, out var type)) report.SchemaChanges.Add($"Column {s.Name} was added");
                    else if (!string.Equals(type, s.Type, StringComparison.OrdinalIgnoreCase)) report.SchemaChanges.Add($"Column {s.Name} changed type from {type} to {s.Type}");
                foreach (var s in previous.Schema.Where(s => report.Schema.All(x => !string.Equals(x.Name, s.Name, StringComparison.OrdinalIgnoreCase))))
                    report.SchemaChanges.Add($"Column {s.Name} was removed");
            }

            report.Drift = Drift(report, previous, baseline, def.Schedule?.Cron);
            report.BottomLine = await BottomLineAsync(report, def, table.FullName);

            var retention = def.Retention ?? new ReportRetention();
            report.DetailUntil = now.AddDays(retention.DetailDays);
            report.ExpiresAt = now.AddDays(retention.SummaryDays);
            var id = await _graphService.SaveQualityReportAsync(report);
            report.Key = id.Split('/').Last();
            report.Id = id;
            return report;
        }

        /// <summary>
        /// What moved. Against the last report a big move flags at once (sudden break); against the 28-day baseline a
        /// move flags when it is large, or moderate and seen in the previous report too (gradual drift, not noise).
        /// </summary>
        private static List<ReportDrift> Drift(QualityReportVertex now, QualityReportVertex? last, List<QualityReportVertex> baseline, string? cron)
        {
            var list = new List<ReportDrift>();
            static string Level(double psi) => psi >= 0.25 ? "drifted" : psi >= 0.1 ? "shifting" : "stable";
            string P(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

            // volume
            if (last != null && last.Volume.Rows > 0)
            {
                var ch = (now.Volume.Rows - last.Volume.Rows) / (double)last.Volume.Rows;
                if (Math.Abs(ch) >= 0.3)
                    list.Add(new ReportDrift { Kind = "volume", Against = "last", Score = Math.Round(ch * 100, 1), Level = "drifted", Text = $"Rows {(ch > 0 ? "rose" : "fell")} {P(Math.Abs(ch) * 100)}% since the last report ({last.Volume.Rows:N0} → {now.Volume.Rows:N0})" });
            }
            if (now.Volume.BaselineRows is > 0 && list.All(x => x.Kind != "volume"))
            {
                var ch = (now.Volume.Rows - now.Volume.BaselineRows.Value) / now.Volume.BaselineRows.Value;
                if (Math.Abs(ch) >= 0.15)
                    list.Add(new ReportDrift { Kind = "volume", Against = "baseline", Score = Math.Round(ch * 100, 1), Level = Math.Abs(ch) >= 0.3 ? "drifted" : "shifting", Text = $"Rows are {P(Math.Abs(ch) * 100)}% {(ch > 0 ? "above" : "below")} the 28-day norm ({now.Volume.BaselineRows:N0})" });
            }

            // freshness: the newest load didn't move since the last report
            if (now.Freshness?.Newest != null && last?.Freshness?.Newest != null && now.Freshness.Newest <= last.Freshness.Newest && (now.CreatedAt - last.CreatedAt).TotalHours >= 20)
                list.Add(new ReportDrift { Kind = "freshness", Column = now.Freshness.Column, Against = "last", Level = "drifted", Score = now.Freshness.AgeHours ?? 0, Text = $"No new data since the last report: newest {now.Freshness.Column} is still {now.Freshness.Newest:yyyy-MM-dd HH:mm}" });

            // schema
            foreach (var s in now.SchemaChanges)
                list.Add(new ReportDrift { Kind = "schema", Against = "last", Level = "drifted", Text = s });

            foreach (var c in now.Columns)
            {
                var lc = last?.Columns.FirstOrDefault(x => string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase));
                var bcs = baseline.Select(r => r.Columns.FirstOrDefault(x => string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase))).Where(x => x != null).ToList();
                var prevDrift = last?.Drift ?? new();

                // blanks
                if (lc != null && c.BlankPct - lc.BlankPct >= 2)
                    list.Add(new ReportDrift { Kind = "blanks", Column = c.Name, Against = "last", Score = Math.Round(c.BlankPct - lc.BlankPct, 2), Level = c.BlankPct - lc.BlankPct >= 5 ? "drifted" : "shifting", Text = $"{c.Name}: blanks rose from {P(lc.BlankPct)}% to {P(c.BlankPct)}%" });

                // category mix, and values that appeared or vanished
                if (c.Values is { Count: > 0 })
                {
                    if (lc?.Values is { Count: > 0 })
                    {
                        var psi = Psi(c.Values, lc.Values);
                        if (psi >= 0.25 || ValueMove(c.Values, lc.Values) == 2)
                            list.Add(new ReportDrift { Kind = "mix", Column = c.Name, Against = "last", Score = Math.Round(psi, 3), Level = "drifted", Text = $"{c.Name} mix changed sharply since the last report (PSI {psi:0.00}): {Movers(c.Values, lc.Values)}" });
                        var known = lc.Values.Select(v => v.Value).Concat(bcs.SelectMany(b => b!.Values ?? new()).Select(v => v.Value)).ToHashSet();
                        foreach (var v in c.Values.Where(v => v.Value != "(other)" && v.Pct >= 0.5 && !known.Contains(v.Value)))
                            list.Add(new ReportDrift { Kind = "values", Column = c.Name, Against = "last", Score = v.Pct, Level = "shifting", Text = $"{c.Name}: new value \"{v.Value}\" ({P(v.Pct)}% of rows)" });
                        foreach (var v in lc.Values.Where(v => v.Value != "(other)" && v.Pct >= 1 && c.Values.All(x => x.Value != v.Value)))
                            list.Add(new ReportDrift { Kind = "values", Column = c.Name, Against = "last", Score = v.Pct, Level = "shifting", Text = $"{c.Name}: value \"{v.Value}\" no longer appears (was {P(v.Pct)}%)" });
                    }
                    if (bcs.Count >= 3 && list.All(x => !(x.Column == c.Name && x.Kind == "mix")))
                    {
                        var avg = bcs.SelectMany(b => b!.Values ?? new()).GroupBy(v => v.Value).Select(g => new ReportValueShare { Value = g.Key, Pct = g.Sum(x => x.Pct) / bcs.Count }).ToList();
                        var psi = Psi(c.Values, avg);
                        // PSI under-weights small categories (4% → 11% scores only ~0.08), so a single value's move counts too
                        var move = ValueMove(c.Values, avg);
                        var strength = Math.Max(psi >= 0.25 ? 2 : psi >= 0.1 ? 1 : 0, move);
                        var persisted = prevDrift.Any(x => x.Kind == "mix" && x.Column == c.Name && x.Against == "baseline");
                        if (strength == 2 || (strength == 1 && persisted))
                            list.Add(new ReportDrift { Kind = "mix", Column = c.Name, Against = "baseline", Score = Math.Round(psi, 3), Level = strength == 2 ? "drifted" : "shifting", Text = $"{c.Name} mix is drifting from its 28-day norm: {Movers(c.Values, avg)} (PSI {psi:0.00})" });
                        else if (strength == 1)
                            list.Add(new ReportDrift { Kind = "mix", Column = c.Name, Against = "baseline", Score = Math.Round(psi, 3), Level = "watch", Text = $"{c.Name} mix is starting to move: {Movers(c.Values, avg)}; flagged if it persists" });
                    }
                }

                // numeric shape: histogram PSI on the same edges, and the median against the spread
                if (c.HistogramCounts != null && lc?.HistogramCounts != null && SameEdges(c.HistogramEdges, lc.HistogramEdges))
                {
                    var psi = PsiCounts(c.HistogramCounts, lc.HistogramCounts);
                    if (psi >= 0.25)
                        list.Add(new ReportDrift { Kind = "shape", Column = c.Name, Against = "last", Score = Math.Round(psi, 3), Level = "drifted", Text = $"{c.Name} distribution changed sharply since the last report (PSI {psi:0.00}); median {Q(lc, 2)} → {Q(c, 2)}{U(c)}" });
                }
                if (c.Quantiles != null && bcs.Count >= 3)
                {
                    var med = Median(bcs.Select(b => b!.Quantiles?[2]).Where(x => x != null).Select(x => x!.Value));
                    var iqr = Median(bcs.Where(b => b!.Quantiles?[1] != null && b.Quantiles?[3] != null).Select(b => b!.Quantiles![3]!.Value - b.Quantiles[1]!.Value));
                    var now50 = c.Quantiles[2];
                    if (now50 != null && iqr > 0)
                    {
                        var z = Math.Abs(now50.Value - med) / iqr;
                        var persisted = prevDrift.Any(x => x.Kind == "shape" && x.Column == c.Name && x.Against == "baseline");
                        if (z >= 1 || (z >= 0.5 && persisted))
                            list.Add(new ReportDrift { Kind = "shape", Column = c.Name, Against = "baseline", Score = Math.Round(z, 2), Level = z >= 1 ? "drifted" : "shifting", Text = $"{c.Name} median moved to {Fmt(now50.Value)}{U(c)} from a 28-day norm of {Fmt(med)} ({z:0.0}× the usual spread)" });
                        else if (z >= 0.5)
                            list.Add(new ReportDrift { Kind = "shape", Column = c.Name, Against = "baseline", Score = Math.Round(z, 2), Level = "watch", Text = $"{c.Name} median is starting to move ({Fmt(now50.Value)} vs {Fmt(med)}); flagged if it persists" });
                    }
                }
            }
            return list;

            static string Q(ReportColumn c, int i) => c.Quantiles?[i] is double v ? Fmt(v) : "–";
            static string U(ReportColumn c) => c.Unit != null ? " " + c.Unit : "";
        }

        private static string Movers(List<ReportValueShare> now, List<ReportValueShare> before)
        {
            var moves = now.Select(v => (v.Value, d: v.Pct - (before.FirstOrDefault(b => b.Value == v.Value)?.Pct ?? 0), v.Pct))
                .OrderByDescending(x => Math.Abs(x.d)).Take(2)
                .Select(x => $"{x.Value} {(x.d >= 0 ? "+" : "−")}{Math.Abs(x.d):0.#} pts (now {x.Pct:0.#}%)");
            return string.Join(", ", moves);
        }

        /// <summary>The biggest single-value move: 2 when a value moved 10+ points, 1 when 5+ points and by half or more, else 0.</summary>
        private static int ValueMove(List<ReportValueShare> now, List<ReportValueShare> before)
        {
            var best = 0;
            foreach (var v in now.Concat(before.Where(b => now.All(n => n.Value != b.Value)).Select(b => new ReportValueShare { Value = b.Value, Pct = 0 })))
            {
                if (v.Value == "(other)") continue;
                var was = before.FirstOrDefault(b => b.Value == v.Value)?.Pct ?? 0;
                var d = Math.Abs(v.Pct - was);
                var rel = Math.Max(v.Pct, was) / Math.Max(Math.Min(v.Pct, was), 0.5);
                if (d >= 10) return 2;
                if (d >= 5 && rel >= 1.5) best = 1;
            }
            return best;
        }

        /// <summary>Population Stability Index between two value-share lists (percentages).</summary>
        private static double Psi(List<ReportValueShare> a, List<ReportValueShare> e)
        {
            var keys = a.Select(x => x.Value).Union(e.Select(x => x.Value)).ToList();
            double sum = 0;
            foreach (var k in keys)
            {
                var pa = Math.Max((a.FirstOrDefault(x => x.Value == k)?.Pct ?? 0) / 100, 1e-4);
                var pe = Math.Max((e.FirstOrDefault(x => x.Value == k)?.Pct ?? 0) / 100, 1e-4);
                sum += (pa - pe) * Math.Log(pa / pe);
            }
            return sum;
        }

        private static double PsiCounts(long[] a, long[] e)
        {
            double ta = Math.Max(a.Sum(), 1), te = Math.Max(e.Sum(), 1), sum = 0;
            for (int i = 0; i < Math.Min(a.Length, e.Length); i++)
            {
                var pa = Math.Max(a[i] / ta, 1e-4); var pe = Math.Max(e[i] / te, 1e-4);
                sum += (pa - pe) * Math.Log(pa / pe);
            }
            return sum;
        }

        private static bool SameEdges(double[]? a, double[]? b) => a != null && b != null && a.Length == b.Length && a.Zip(b).All(x => Math.Abs(x.First - x.Second) < 1e-9);
        private static double Median(IEnumerable<double> xs) { var s = xs.OrderBy(x => x).ToArray(); return s.Length == 0 ? 0 : s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2; }
        private static string Fmt(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? v.ToString("N0", CultureInfo.InvariantCulture) : v.ToString("N2", CultureInfo.InvariantCulture);

        /// <summary>The bottom line: the AI reads the report's numbers (no rows) and says what matters; rules stand in if it can't.</summary>
        private async Task<ReportBottomLine> BottomLineAsync(QualityReportVertex r, QualityProfileRunVertex def, string tableName)
        {
            var verdict = r.Checks.BlockingFailed > 0 ? "stop" : r.Checks.Failed > 0 || r.Drift.Any(d => d.Level == "drifted") ? "caution" : "usable";
            var drifts = r.Drift.Where(d => d.Level is "drifted" or "shifting").OrderByDescending(d => d.Level == "drifted").ToList();
            var fallback = new ReportBottomLine
            {
                Verdict = verdict,
                Source = "rules",
                Text = verdict == "stop" ? $"Don't use yet: {r.Checks.BlockingFailed} blocking check{(r.Checks.BlockingFailed == 1 ? "" : "s")} fail."
                    : drifts.Count > 0 ? $"{(verdict == "usable" ? "Usable" : "Use with caution")}. {drifts[0].Text}."
                    : r.Checks.Failed > 0 ? $"Use with caution: {r.Checks.Failed} check{(r.Checks.Failed == 1 ? "" : "s")} fail."
                    : $"Usable. {r.Volume.Rows:N0} rows; nothing moved since the last report.",
                Findings = drifts.Take(5).Select(d => new ReportFinding { Title = d.Text, Detail = d.Against == "last" ? "Since the last report" : "Against the 28-day norm", Level = d.Level == "drifted" ? "warning" : "info" })
                    .Concat(r.Checks.Results.Where(c => c.Status == "Failed").Take(5).Select(c => new ReportFinding { Title = $"{c.Column}: {c.Detail}", Detail = $"{c.Type} check", Level = c.Severity == "blocking" ? "critical" : "warning" }))
                    .ToList(),
            };
            try
            {
                var ai = _serviceProvider.GetRequiredService<ValuePulse.Backend.Connectors.AI.OpenAIService>();
                var facts = new
                {
                    table = tableName,
                    purpose = def.Purpose,
                    audience = def.Audience,
                    rows = r.Volume.Rows,
                    previousRows = r.Volume.PreviousRows,
                    baselineRows = r.Volume.BaselineRows,
                    freshness = r.Freshness == null ? null : new { r.Freshness.Column, newest = r.Freshness.Newest?.ToString("yyyy-MM-dd HH:mm"), r.Freshness.AgeHours },
                    schemaChanges = r.SchemaChanges,
                    checks = new { r.Checks.Passed, r.Checks.Failed, r.Checks.BlockingFailed, r.Checks.Accepted, failing = r.Checks.Results.Where(c => c.Status == "Failed").Select(c => new { c.Column, c.Severity, c.Detail }) },
                    drift = r.Drift.Select(d => new { d.Kind, d.Column, d.Against, d.Level, d.Text }),
                    categories = r.Columns.Where(c => c.Values != null).Select(c => new { c.Name, top = c.Values!.Take(5).Select(v => $"{v.Value} {v.Pct:0.#}%") }),
                    numbers = r.Columns.Where(c => c.Quantiles != null).Select(c => new { c.Name, c.Unit, median = c.Quantiles![2], p5 = c.Quantiles[0], p95 = c.Quantiles[4] }),
                };
                var prompt = "You write the bottom line of a data quality report for business readers" + (def.Audience != null ? $" in {def.Audience}" : "") + ". " +
                    "From the facts below, say in at most three short sentences whether the table can be used and what changed that matters. Lead with the most important change. " +
                    "Use plain words and real numbers; no jargon like PSI unless you explain it. Then list up to 5 findings about the data itself. " +
                    "Findings are only for changes, problems and things worth acting on; when nothing changed, give at most two findings and never restate what the summary already says (row count, freshness, checks passing). " +
                    "Never comment on missing metadata (purpose, audience, owner). If previousRows is null this is the first report: say the baseline is set, and that changes will be tracked from the next report, without treating it as a problem.\n" +
                    $"Verdict from the rules (keep it unless the facts clearly say otherwise): {verdict}.\nFacts: {JsonSerializer.Serialize(facts)}\n" +
                    "Reply with JSON only: {\"verdict\": \"usable\" | \"caution\" | \"stop\", \"text\": \"...\", \"findings\": [{\"title\": \"...\", \"detail\": \"...\", \"level\": \"info\" | \"warning\" | \"critical\"}]}";
                var raw = (await ai.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "quality-report-writer", ComponentName = "Quality Report Writer", TierKey = "tier2" })).Trim();
                int a = raw.IndexOf('{'), b = raw.LastIndexOf('}');
                if (a < 0 || b <= a) return fallback;
                using var doc = JsonDocument.Parse(raw[a..(b + 1)]);
                var root = doc.RootElement;
                var v = root.TryGetProperty("verdict", out var vv) ? vv.GetString() : verdict;
                // the AI may soften wording, never the rules' verdict on blocking failures
                if (verdict == "stop") v = "stop";
                return new ReportBottomLine
                {
                    Verdict = v is "usable" or "caution" or "stop" ? v : verdict,
                    Source = "ai",
                    Text = root.TryGetProperty("text", out var tt) ? tt.GetString() ?? fallback.Text : fallback.Text,
                    Findings = root.TryGetProperty("findings", out var ff) && ff.ValueKind == JsonValueKind.Array
                        ? ff.EnumerateArray().Take(5).Select(f => new ReportFinding
                        {
                            Title = f.TryGetProperty("title", out var x) ? x.GetString() ?? "" : "",
                            Detail = f.TryGetProperty("detail", out var y) ? y.GetString() ?? "" : "",
                            Level = f.TryGetProperty("level", out var z) && z.GetString() is "info" or "warning" or "critical" ? z.GetString()! : "info",
                        }).Where(f => f.Title.Length > 0).ToList()
                        : fallback.Findings,
                };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "AI bottom line failed for {Table}", tableName);
                return fallback;
            }
        }
    }
}

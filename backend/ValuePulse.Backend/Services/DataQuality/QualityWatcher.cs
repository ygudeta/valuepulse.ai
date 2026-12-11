using System.Globalization;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.Services.DataQuality;

/// <summary>Something the watcher noticed in the run history, with a check that would catch it next time.</summary>
public sealed class WatchFinding
{
    /// <summary>volume | blanks | range | values | freshness</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("column")] public string? Column { get; set; }
    /// <summary>info | warning</summary>
    [JsonPropertyName("level")] public string Level { get; set; } = "info";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
    /// <summary>A check that would catch this next time (null when no check type fits, e.g. row count).</summary>
    [JsonPropertyName("check")] public SuggestedCheck? Check { get; set; }
}

public sealed class WatchReport
{
    /// <summary>How many completed runs the watcher learned from.</summary>
    [JsonPropertyName("runs")] public int Runs { get; set; }
    [JsonPropertyName("findings")] public List<WatchFinding> Findings { get; set; } = new();
    /// <summary>Ranges and blank limits learned from history, as checks (used by "Suggest checks").</summary>
    [JsonPropertyName("learned")] public List<SuggestedCheck> Learned { get; set; } = new();
}

/// <summary>
/// The quality agent's memory: what each column has looked like across the table's runs. From it, it learns the
/// normal range of every number and the usual share of blanks (so nobody has to type thresholds), and it flags what
/// changed in the latest run: row count swings, a jump in blanks, values outside anything seen before, more distinct
/// values in a category, and data that stopped refreshing. Uses the profile snapshots runs already store; no new
/// queries against the warehouse.
/// </summary>
public class QualityWatcher
{
    private readonly ArangoGraphService _graph;

    public QualityWatcher(ArangoGraphService graph) => _graph = graph;

    public async Task<WatchReport> WatchAsync(string tableId, int maxRuns = 12)
    {
        var report = new WatchReport();
        var runs = (await _graph.GetProfileRunsForTableAsync(tableId))
            // runs from before statuses were recorded have none: anything not failed and not the profile itself counts
            .Where(r => !string.IsNullOrEmpty(r.ExecutionBatchId)
                        && !string.Equals(r.Status, "failed", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(r.Status, "Active", StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.CreatedAt).TakeLast(maxRuns).ToList();
        report.Runs = runs.Count;
        if (runs.Count == 0) return report;
        var batches = runs.Select((r, i) => (r.ExecutionBatchId, i)).ToDictionary(x => x.ExecutionBatchId!, x => x.i);
        var latestRun = runs[^1];

        var table = await _graph.GetTableWithColumnsByIdAsync(tableId);
        if (table?.Columns == null) return report;

        // row count: the latest run against the usual (median of the earlier runs)
        var rowCounts = runs.Select(r => r.RowCount).ToList();
        if (rowCounts.Count >= 3)
        {
            var usual = Median(rowCounts.Take(rowCounts.Count - 1).Select(x => (double)x));
            var now = rowCounts[^1];
            if (usual > 0 && Math.Abs(now - usual) / usual >= 0.3)
                report.Findings.Add(new WatchFinding
                {
                    Kind = "volume",
                    Level = now < usual ? "warning" : "info",
                    Title = now < usual ? $"Row count fell {Pct(1 - now / usual)}" : $"Row count rose {Pct(now / usual - 1)}",
                    Detail = $"{now:N0} rows in the latest run; usually about {usual:N0}",
                });
        }

        foreach (var col in table.Columns)
        {
            var snaps = (await _graph.GetSnapshotsForColumnAsync(col.Id))
                .Where(s => s.ExecutionBatchId != null && batches.ContainsKey(s.ExecutionBatchId))
                .GroupBy(s => s.ExecutionBatchId!).Select(g => g.OrderByDescending(s => s.ProfiledAt).First())
                .OrderBy(s => batches[s.ExecutionBatchId!]).ToList();
            if (snaps.Count == 0) continue;
            var latest = snaps[^1];
            if (latest.ExecutionBatchId != latestRun.ExecutionBatchId) continue; // not in the latest run
            var before = snaps.Take(snaps.Count - 1).ToList();
            var kind = col.Classification?.Kind ?? ClassificationTaxonomy.KindFor(col.Classification);
            var numeric = ColumnTypes.FromDataType(col.DataType) is ColumnType.Int or ColumnType.Decimal or ColumnType.Double or ColumnType.Float;
            var unit = col.Classification?.Unit;
            SuggestedCheck Check(string type, Dictionary<string, object?> cond, string reason) =>
                new() { Column = col.Name, ColumnId = col.Key, Type = type, Conditions = cond, Severity = "warning", Reason = reason };

            // learned range for numbers: the span seen across runs, with 10% headroom (whole numbers stay whole)
            if (numeric && kind != "identifier" && snaps.Any(s => Num(s.MinValue) != null))
            {
                var mins = snaps.Select(s => Num(s.MinValue)).Where(x => x != null).Select(x => x!.Value).ToList();
                var maxs = snaps.Select(s => Num(s.MaxValue)).Where(x => x != null).Select(x => x!.Value).ToList();
                if (mins.Count > 0 && maxs.Count > 0)
                {
                    double lo = mins.Min(), hi = maxs.Max(), pad = Math.Max((hi - lo) * 0.1, Math.Abs(hi) * 0.02);
                    var whole = mins.Concat(maxs).All(v => Math.Abs(v - Math.Round(v)) < 1e-9);
                    double learnedLo = lo >= 0 ? Math.Max(0, lo - pad) : lo - pad, learnedHi = hi + pad;
                    if (whole) { learnedLo = Math.Floor(learnedLo); learnedHi = Math.Ceiling(learnedHi); }
                    else { learnedLo = Math.Round(learnedLo, 2); learnedHi = Math.Round(learnedHi, 2); }
                    report.Learned.Add(Check("plausibility", new() { ["minValue"] = learnedLo, ["maxValue"] = learnedHi },
                        $"Learned from {snaps.Count} run{(snaps.Count == 1 ? "" : "s")}: values have been {Fmt(lo)}–{Fmt(hi)}{(unit != null ? " " + unit : "")}"));

                    // the latest run went outside everything seen before
                    if (before.Count >= 2)
                    {
                        var bLo = before.Select(s => Num(s.MinValue)).Where(x => x != null).Select(x => x!.Value).DefaultIfEmpty(double.NaN).Min();
                        var bHi = before.Select(s => Num(s.MaxValue)).Where(x => x != null).Select(x => x!.Value).DefaultIfEmpty(double.NaN).Max();
                        var nLo = Num(latest.MinValue); var nHi = Num(latest.MaxValue);
                        var span = Math.Max(bHi - bLo, 1e-9);
                        if (!double.IsNaN(bHi) && nHi > bHi + span * 0.1)
                            report.Findings.Add(new WatchFinding { Kind = "range", Column = col.Name, Level = "warning", Title = $"{col.Name} reached a new high", Detail = $"Max {Fmt(nHi!.Value)}{U(unit)}; it had never been above {Fmt(bHi)}", Check = Check("plausibility", new() { ["minValue"] = Math.Floor(bLo), ["maxValue"] = Math.Ceiling(bHi + span * 0.1) }, "Flag values above what's been normal") });
                        if (!double.IsNaN(bLo) && nLo < bLo - span * 0.1)
                            report.Findings.Add(new WatchFinding { Kind = "range", Column = col.Name, Level = "warning", Title = $"{col.Name} reached a new low", Detail = $"Min {Fmt(nLo!.Value)}{U(unit)}; it had never been below {Fmt(bLo)}", Check = Check("plausibility", new() { ["minValue"] = Math.Floor(bLo - span * 0.1), ["maxValue"] = Math.Ceiling(bHi) }, "Flag values below what's been normal") });
                    }
                }
            }

            // blanks: the usual share, and a jump in the latest run
            var nullPcts = snaps.Select(s => s.TotalCount > 0 ? (double)(s.NullCount ?? 0) / s.TotalCount : 0).ToList();
            var maxNulls = snaps.Max(s => s.NullCount ?? 0);
            if (before.Count >= 2)
            {
                var usualPct = before.Select(s => s.TotalCount > 0 ? (double)(s.NullCount ?? 0) / s.TotalCount : 0).Max();
                var nowPct = nullPcts[^1];
                if (nowPct - usualPct >= 0.02 && nowPct >= usualPct * 2)
                    report.Findings.Add(new WatchFinding { Kind = "blanks", Column = col.Name, Level = "warning", Title = $"More blanks in {col.Name}", Detail = $"{Pct(nowPct)} blank now; at most {Pct(usualPct)} before", Check = Check("completeness", new() { ["nullCheck"] = "enabled", ["maxMissing"] = before.Max(s => s.NullCount ?? 0) }, "Allow only the blanks that have been normal") });
            }

            // categories: more distinct values than ever before (new codes, typos)
            if (kind is "category" or "flag" && before.Count >= 2)
            {
                var usualDistinct = before.Max(s => s.DistinctCount ?? 0);
                var nowDistinct = latest.DistinctCount ?? 0;
                if (usualDistinct > 0 && usualDistinct <= 50 && nowDistinct > usualDistinct)
                    report.Findings.Add(new WatchFinding
                    {
                        Kind = "values", Column = col.Name, Level = "warning",
                        Title = $"New values in {col.Name}",
                        Detail = $"{nowDistinct} different values now; never more than {usualDistinct} before",
                        Check = col.Classification?.AllowedValues is { Count: > 0 } av ? Check("conformity", new() { ["allowedValues"] = av }, "Only the values seen so far are allowed") : null,
                    });
            }

            // freshness: a load timestamp that stopped moving
            if (kind == "datetime" && before.Count >= 2 && (col.Name.Contains("ingest", StringComparison.OrdinalIgnoreCase) || col.Name.Contains("load", StringComparison.OrdinalIgnoreCase) || col.Name.Contains("updated", StringComparison.OrdinalIgnoreCase)))
            {
                var last3 = snaps.TakeLast(3).ToList();
                var lastTwo = last3.Select(s => s.MaxValue).ToList();
                // only meaningful when those runs are at least a day apart (three runs in an hour prove nothing)
                var spanDays = (last3[^1].ProfiledAt - last3[0].ProfiledAt).TotalDays;
                if (lastTwo.Count == 3 && spanDays >= 1 && lastTwo.Distinct().Count() == 1 && Date(lastTwo[0]) is { } stuck)
                    report.Findings.Add(new WatchFinding { Kind = "freshness", Column = col.Name, Level = "warning", Title = "The data hasn't refreshed", Detail = $"The newest {col.Name} is {stuck:yyyy-MM-dd HH:mm} in each of the last 3 runs", Check = Check("timeliness", new() { ["maxAgeDays"] = 2 }, "Flag data older than 2 days") });
            }
        }
        // a finding whose check the table already runs keeps its finding but offers no duplicate check
        var profile = (await _graph.GetActiveQualityProfilesAsync()).Where(p => p.TargetTableId == tableId).OrderByDescending(p => p.CreatedAt).FirstOrDefault();
        if (profile != null)
            foreach (var f in report.Findings.Where(f => f.Check != null))
            {
                var colId = "Column/" + f.Check!.ColumnId;
                var have = await _graph.GetRulesForColumnForProfileAsync(colId, profile.Id);
                if (have.Any(r => r.RuleDefinitionId == f.Check.Type && SameCheck(r.ConfiguredConditionsJson, f.Check.Conditions))) f.Check = null;
            }
        return report;
    }

    /// <summary>Same thresholds (ignoring key order and number formatting).</summary>
    private static bool SameCheck(string? savedJson, Dictionary<string, object?> proposed)
    {
        try
        {
            var saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, System.Text.Json.JsonElement>>(savedJson ?? "{}") ?? new();
            return proposed.All(kv => saved.TryGetValue(kv.Key, out var v) && string.Equals(v.ToString(), System.Text.Json.JsonSerializer.SerializeToElement(kv.Value).ToString(), StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private static double? Num(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    private static DateTime? Date(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : null;
    private static double Median(IEnumerable<double> xs) { var a = xs.OrderBy(x => x).ToArray(); return a.Length == 0 ? 0 : a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2; }
    private static string Pct(double r) => r.ToString("P0", CultureInfo.InvariantCulture);
    private static string Fmt(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? v.ToString("N0", CultureInfo.InvariantCulture) : v.ToString("N2", CultureInfo.InvariantCulture);
    private static string U(string? unit) => unit == null ? "" : " " + unit;
}

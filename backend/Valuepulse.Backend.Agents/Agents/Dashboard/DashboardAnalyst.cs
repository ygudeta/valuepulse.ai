using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.BI;

namespace Valuepulse.Backend.Agents.Agents.Dashboard
{
    // =========================================================================================================
    // Result contract
    // =========================================================================================================

    public class AnalystWarning
    {
        public string Title { get; set; }
        public string Detail { get; set; }
        /// <summary>"data feed" | "real change" | "unknown"</summary>
        public string LikelyCause { get; set; }
        /// <summary>Where it starts on the time axis (e.g. "2026-02-28"), for chart annotations.</summary>
        public string At { get; set; }
        public List<string> Widgets { get; set; } = new();
    }

    public class DashboardAnalysis
    {
        public string Headline { get; set; }
        public List<AnalystWarning> Warnings { get; set; } = new();
        public List<string> Findings { get; set; } = new();
        /// <summary>Widget title -> one-sentence insight read from its data.</summary>
        public Dictionary<string, string> Insights { get; set; } = new();
    }

    /// <summary>Trace stage for the build trace ("Checked the data").</summary>
    public class TraceAnalysis : TraceStage
    {
        public string Headline { get; set; }
        public List<AnalystWarning> Warnings { get; set; } = new();
        public List<string> Findings { get; set; } = new();
        public List<string> Checks { get; set; } = new();
    }

    // =========================================================================================================
    // Deterministic signals (no LLM): what a careful analyst checks before trusting a chart
    // =========================================================================================================

    public class DataSignal
    {
        public string Widget { get; set; }
        public string Series { get; set; }
        /// <summary>break | concentration | trend</summary>
        public string Kind { get; set; }
        public string At { get; set; }
        public double? Before { get; set; }
        public double? After { get; set; }
        public double? Share { get; set; }
        public string Top { get; set; }
        public string Format { get; set; }
        public double? Score { get; set; }
    }

    public static class DataSignals
    {
        private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}");

        /// <summary>
        /// Largest level shift in a series: the split where the mean before and after differ most relative to the
        /// spread inside each segment. A shift counts when it is large (score above 4) and material (over 40%
        /// relative change, or 10 points for a rate). Segments need at least 3 points each.
        /// </summary>
        public static (int Index, double Before, double After, double Score)? LevelShift(IReadOnlyList<double> y, string format = null)
        {
            int n = y.Count;
            if (n < 8) return null;
            (int, double, double, double)? best = null;
            for (int k = 3; k <= n - 3; k++)
            {
                var a = y.Take(k).ToList();
                var b = y.Skip(k).ToList();
                double ma = a.Average(), mb = b.Average();
                double va = a.Sum(v => (v - ma) * (v - ma)), vb = b.Sum(v => (v - mb) * (v - mb));
                double sd = Math.Sqrt((va + vb) / Math.Max(1, n - 2));
                double score = Math.Abs(mb - ma) / (sd + 1e-9 + Math.Abs(ma) * 0.01);
                if (best == null || score > best.Value.Item4) best = (k, ma, mb, score);
            }
            if (best == null) return null;
            var (idx, before, after, sc) = best.Value;
            bool isRate = format is "percent" or "percent100";
            double pts = Math.Abs(after - before) * (format == "percent" ? 100 : 1);
            double relative = Math.Abs(after - before) / Math.Max(Math.Abs(before), 1e-9);
            bool material = isRate ? pts >= 10 : relative >= 0.4;
            return sc >= 4 && material ? best : null;
        }

        public static List<DataSignal> FromComponents(IEnumerable<ChartComponent> components)
        {
            var signals = new List<DataSignal>();
            foreach (var c in components ?? Enumerable.Empty<ChartComponent>())
            {
                if (c?.View is not ChartView view || view.Dataset?.Dimensions == null || view.Dataset.Source == null) continue;
                var dims = view.Dataset.Dimensions;
                var rows = view.Dataset.Source;
                if (dims.Count < 2 || rows.Count < 2) continue;
                var xs = rows.Select(r => r.Count > 0 ? r[0]?.ToString() : null).ToList();
                bool time = dims[0].Type == "time" || xs.Take(5).All(x => x != null && IsoDate.IsMatch(x));
                bool uniqueX = xs.Distinct().Count() == xs.Count;

                for (int i = 1; i < dims.Count; i++)
                {
                    if (dims[i].Type != "number") continue;
                    var values = rows.Select(r => r.Count > i ? ToDouble(r[i]) : double.NaN).ToList();
                    if (values.Any(double.IsNaN)) continue;
                    var name = dims[i].DisplayName ?? dims[i].Name;

                    if (time && uniqueX)
                    {
                        var shift = LevelShift(values, dims[i].Format);
                        if (shift != null)
                            signals.Add(new DataSignal
                            {
                                Widget = c.Title, Series = name, Kind = "break", At = xs[shift.Value.Index],
                                Before = shift.Value.Before, After = shift.Value.After, Format = dims[i].Format,
                                Score = Math.Round(shift.Value.Score, 1),
                            });
                        else if (values.Count >= 6)
                            signals.Add(new DataSignal
                            {
                                Widget = c.Title, Series = name, Kind = "trend",
                                Before = values.Take(3).Average(), After = values.Skip(values.Count - 3).Average(), Format = dims[i].Format,
                            });
                    }
                    else if (!time && i == 1 && rows.Count >= 4 && dims[i].Format is null or "number" or "currency" && values.All(v => v >= 0))
                    {
                        var total = values.Sum();
                        if (total <= 0) continue;
                        var top = values.Select((v, k) => (v, k)).OrderByDescending(t => t.v).First();
                        signals.Add(new DataSignal
                        {
                            Widget = c.Title, Series = name, Kind = "concentration", Top = xs[top.k],
                            Share = Math.Round(top.v / total, 3), After = top.v, Format = dims[i].Format,
                        });
                    }
                }
            }
            return signals;
        }

        private static double ToDouble(object o) =>
            o == null ? double.NaN
            : o is double d ? d
            : double.TryParse(o.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
    }

    // =========================================================================================================
    // The analyst agent
    // =========================================================================================================

    /// <summary>
    /// Reads the data that came back (not the plan) the way an analyst would before publishing: finds level shifts
    /// that dominate trends, tests whether they come from the data feed (row counts and source files around the
    /// shift), notes concentration, and writes one plain insight per widget plus a dashboard headline. Signals are
    /// computed in code; one LLM call turns them into language, constrained to the numbers it is given.
    /// </summary>
    public class DashboardAnalyst
    {
        private readonly OpenAIService _ai;
        private readonly ParallelSqlExecutionTool _sql;
        private readonly ILogger<DashboardAnalyst> _logger;

        public DashboardAnalyst(OpenAIService ai, ParallelSqlExecutionTool sql, ILogger<DashboardAnalyst> logger)
        {
            _ai = ai;
            _sql = sql;
            _logger = logger;
        }

        public async Task<DashboardAnalysis> AnalyzeAsync(List<ChartComponent> components, OrchestrationContext context)
        {
            var signals = DataSignals.FromComponents(components);
            var breaks = signals.Where(s => s.Kind == "break").ToList();

            // Probe the feed at the most common break month: did row counts or source files change there?
            string probe = null;
            var at = breaks.GroupBy(b => MonthOf(b.At)).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
            if (at != null)
            {
                var widget = components.FirstOrDefault(c => breaks.Any(b => b.Widget == c.Title && MonthOf(b.At) == at));
                try { probe = await ProbeFeedAsync(widget, at, context); }
                catch (Exception ex) { _logger.LogInformation(ex, "Feed probe skipped."); }
            }

            var kpis = components.Where(c => c?.Type == "kpi" && c.Option is Dictionary<string, object>)
                .Select(c =>
                {
                    var o = (Dictionary<string, object>)c.Option;
                    return new { widget = c.Title, value = o.GetValueOrDefault("value"), format = o.GetValueOrDefault("format"), last30 = o.GetValueOrDefault("compare") };
                }).ToList();

            var summaries = components.Where(c => c?.View is ChartView).Select(c => new
            {
                widget = c.Title,
                type = c.Type,
                summary = Summarize((ChartView)c.View),
            }).ToList();
            // tables and maps have data too: their first rows / largest points (without these the analyst wrote
            // "no figures are supplied" under a full table)
            foreach (var c in components.Where(c => c?.View is ValuePulse.Backend.Models.API.BI.TableView tv && tv.Rows?.Count > 0))
            {
                var tv = (ValuePulse.Backend.Models.API.BI.TableView)c.View;
                summaries.Add(new { widget = c.Title, type = "table", summary = (object)new { columns = tv.Columns, firstRows = tv.Rows.Take(6).Select(r => string.Join(" | ", r)), rows = tv.Rows.Count } });
            }
            foreach (var c in components.Where(c => c?.View is ValuePulse.Backend.Models.API.BI.MapView mv && mv.Static?.Count > 0))
            {
                var mv = (ValuePulse.Backend.Models.API.BI.MapView)c.View;
                summaries.Add(new
                {
                    widget = c.Title, type = "map",
                    summary = (object)new { points = mv.Static!.Count, withCoordinates = mv.Static.Count(x => x.LatLon?.Length == 2 && double.TryParse(x.LatLon[0], NumberStyles.Any, CultureInfo.InvariantCulture, out var la) && la != 0), largest = mv.Static.OrderByDescending(x => x.Scale ?? 0).Take(6).Select(x => $"{x.Name}{(x.Extra?.Count > 0 ? " (" + string.Join(", ", x.Extra.Take(2)) + ")" : "")}") },
                });
            }

            // route (flow) and region maps keep their data in the option, not as points: without a summary the analyst
            // saw a planned map with no data and reported "coordinates not loaded"
            foreach (var c in components.Where(c => c != null && string.Equals(c.Type, "map", StringComparison.OrdinalIgnoreCase)
                                                   && !(c.View is ValuePulse.Backend.Models.API.BI.MapView m0 && m0.Static?.Count > 0)))
            {
                System.Text.Json.Nodes.JsonNode? opt = null;
                try { opt = System.Text.Json.JsonSerializer.SerializeToNode(c.Option ?? c.View); } catch { }
                System.Text.Json.Nodes.JsonArray? Find(System.Text.Json.Nodes.JsonNode? n, string key)
                {
                    if (n is System.Text.Json.Nodes.JsonObject o)
                        foreach (var kv in o)
                        {
                            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) && kv.Value is System.Text.Json.Nodes.JsonArray a && a.Count > 0) return a;
                            if (Find(kv.Value, key) is { } hit) return hit;
                        }
                    return null;
                }
                var flows = Find(opt, "flows");
                var regions = flows == null ? Find(opt, "regions") : null;
                var items = flows ?? regions;
                if (items == null) continue;
                summaries.Add(new
                {
                    widget = c.Title, type = flows != null ? "route map (one arc per origin-destination pair, coordinates present)" : "region map",
                    summary = (object)new { count = items.Count, first = items.Take(6).Select(x => x?.ToJsonString()) },
                });
            }

            var prompt = BuildPrompt(context, kpis, summaries, signals, probe);
            DashboardAnalysis analysis;
            try
            {
                var raw = await _ai.GetChatCompletionAsync(prompt, new AiModelRequestContext
                {
                    CompanyId = context.TenantId,
                    UserId = context.UserId,
                    SessionId = context.SessionId,
                    ComponentId = "dashboard-analyst",
                    ComponentName = "Dashboard Analyst",
                    TierKey = "tier2",
                });
                analysis = JsonSerializer.Deserialize<DashboardAnalysis>(LlmJsonHelper.ExtractJsonBlock(raw),
                               new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new DashboardAnalysis();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Dashboard analyst LLM step failed; using deterministic findings only.");
                analysis = new DashboardAnalysis();
            }

            // Deterministic floor: a detected break is always reported, even if the model drops it.
            foreach (var g in breaks.GroupBy(b => MonthOf(b.At)))
            {
                if (analysis.Warnings.Any(w => MonthOf(w.At) == g.Key)) continue;
                analysis.Warnings.Add(new AnalystWarning
                {
                    Title = $"Sharp shift in {g.Key}",
                    Detail = string.Join("; ", g.Take(4).Select(b => $"{b.Series}: {Fmt(b.Before, b.Format)} → {Fmt(b.After, b.Format)}")),
                    LikelyCause = "unknown",
                    At = g.First().At,
                    Widgets = g.Select(b => b.Widget).Distinct().ToList(),
                });
            }
            // Pin each warning to the exact x value the charts use, so annotations land on a point.
            foreach (var w in analysis.Warnings)
            {
                var exact = breaks.FirstOrDefault(b => MonthOf(b.At) == MonthOf(w.At));
                if (exact != null) w.At = exact.At;
                if (w.Widgets.Count == 0) w.Widgets = breaks.Where(b => MonthOf(b.At) == MonthOf(w.At)).Select(b => b.Widget).Distinct().ToList();
            }
            return analysis;
        }

        /// <summary>Applies insights to widgets and marks warning points on the affected time charts.</summary>
        public static void Apply(DashboardAnalysis analysis, List<ChartComponent> components)
        {
            if (analysis == null) return;
            foreach (var c in components)
            {
                // instructions meant for SQL generation never reach the reader
                if (c?.Insight?.Contains("[sql-hint]") == true) c.Insight = c.Insight[..c.Insight.IndexOf("[sql-hint]")].Trim();
                if (c?.Title != null && analysis.Insights.TryGetValue(c.Title, out var text) && !string.IsNullOrWhiteSpace(text))
                    c.Insight = text.Trim();
                if (c?.View is not ChartView view || view.Dataset?.Source == null) continue;
                var xs = view.Dataset.Source.Select(r => r.Count > 0 ? r[0]?.ToString() : null).ToHashSet();
                foreach (var w in analysis.Warnings.Where(w => w.At != null && (w.Widgets.Contains(c.Title) || xs.Contains(w.At))))
                {
                    var x = xs.Contains(w.At) ? w.At : xs.FirstOrDefault(v => MonthOf(v) == MonthOf(w.At));
                    if (x == null) continue;
                    view.Annotations ??= new List<ChartAnnotation>();
                    if (view.Annotations.All(a => a.X != x))
                        view.Annotations.Add(new ChartAnnotation { X = x, Label = w.LikelyCause == "data feed" ? "Data feed change" : w.Title, Kind = "warning" });
                }
            }
        }

        public static TraceAnalysis ToTrace(DashboardAnalysis a, int checkedWidgets)
        {
            var summary = a.Warnings.Count switch
            {
                0 => $"Checked {checkedWidgets} views: no data problems found",
                1 => $"1 thing to know before reading this: {a.Warnings[0].Title}",
                _ => $"{a.Warnings.Count} things to know before reading this dashboard",
            };
            return new TraceAnalysis
            {
                Stage = "analysis",
                Summary = summary,
                Headline = a.Headline,
                Warnings = a.Warnings,
                Findings = a.Findings,
                Checks = new List<string>
                {
                    "Level shifts in every trend (a sudden jump that dominates the chart)",
                    "Whether a shift lines up with a change in the data feed (rows and source files per month)",
                    "Concentration: one category carrying most of the total",
                },
            };
        }

        // ---------------------------------------------------------------- feed probe

        private async Task<string> ProbeFeedAsync(ChartComponent widget, string month, OrchestrationContext context)
        {
            var metric = widget?.UsedMetrics?.FirstOrDefault(m => m?.SourceTableId != null);
            if (metric == null) return null;
            var meta = context.ScopedMetadata?.FirstOrDefault(t => string.Equals(t.TableVertex?.Key, metric.SourceTableId, StringComparison.OrdinalIgnoreCase));
            var fullName = meta?.TableVertex?.FullName;
            var columns = meta?.ColumnsWithProfiles?.Where(c => c?.Column != null).Select(c => c.Column).ToList();
            if (fullName == null || columns == null) return null;
            var dialect = (context.Connection?.PlatformName ?? "").ToLowerInvariant();
            if (!dialect.Contains("databricks") && !dialect.Contains("postgres")) return null;
            bool databricks = dialect.Contains("databricks");
            string Q(string id) => databricks ? $"`{id}`" : $"\"{id}\"";
            var date = KpiComparisonSql.PickDateColumnForTest(columns.Select(c => (c.Name, c.DataType)));
            if (date == null) return null;
            var sourceCol = columns.FirstOrDefault(c => Regex.IsMatch(c.Name, "^(source_file|_?source|file_name|_input_file)$", RegexOptions.IgnoreCase))?.Name;
            var table = string.Join(".", fullName.Split('.').Select(Q));
            var anchor = DateTime.TryParse(month + "-01", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) ? m : DateTime.UtcNow;
            var from = anchor.AddMonths(-4).ToString("yyyy-MM-dd");
            var to = anchor.AddMonths(4).ToString("yyyy-MM-dd");
            var sql = $@"SELECT DATE_TRUNC('MONTH', CAST({Q(date)} AS DATE)) AS vp_month, COUNT(*) AS vp_rows"
                      + (sourceCol != null ? $", COUNT(DISTINCT {Q(sourceCol)}) AS vp_files, MIN({Q(sourceCol)}) AS vp_first_file, MAX({Q(sourceCol)}) AS vp_last_file" : "")
                      + $" FROM {table} WHERE CAST({Q(date)} AS DATE) >= DATE '{from}' AND CAST({Q(date)} AS DATE) < DATE '{to}' GROUP BY 1 ORDER BY 1";
            var result = await _sql.ExecuteAsync(new Dictionary<string, object>
            {
                { "queries", new List<SqlGenerationPayload> { new() { SuggestionTitle = "__feed_probe", Sql = sql, SqlTemplate = sql } } },
            }, context) as List<ExecutedQueryContext>;
            var q = result?.FirstOrDefault()?.QueryResult;
            if (q?.Success != true || q.Output?.Rows?.Data == null) return null;
            var cols = q.Output.Columns.Data.Select(c => c.Name).ToList();
            var sb = new StringBuilder($"Rows per month in {fullName} (date column {date}{(sourceCol != null ? $", source column {sourceCol}" : "")}):\n");
            foreach (var r in q.Output.Rows.Data)
                sb.AppendLine(string.Join(" | ", cols.Select((c, i) => $"{c.Replace("vp_", "")}={r[i]}")));
            return sb.ToString();
        }

        // ---------------------------------------------------------------- prompt

        private static object Summarize(ChartView view)
        {
            // hierarchies (treemap/sunburst): the branches and their largest children
            if (view.Tree?.Count > 0)
            {
                var total = view.Tree.Sum(t => t.Value ?? 0);
                return new
                {
                    hierarchy = view.Tree.OrderByDescending(t => t.Value ?? 0).Take(6).Select(t => new
                    {
                        name = t.Name,
                        value = Fmt(t.Value ?? 0, null),
                        share = total > 0 ? $"{(t.Value ?? 0) / total:P0}" : null,
                        children = (t.Children ?? new()).OrderByDescending(c => c.Value ?? 0).Take(3).Select(c => $"{c.Name}={Fmt(c.Value ?? 0, null)}"),
                    }),
                    total = Fmt(total, null),
                };
            }
            // flows (chord/sankey): the busiest nodes and how many links there are
            if (view.Graph?.Nodes?.Count > 0)
                return new
                {
                    flowNodes = view.Graph.Nodes.OrderByDescending(n => n.Value).Take(6).Select(n => $"{n.Name}={Fmt(n.Value, null)}"),
                    nodes = view.Graph.Nodes.Count,
                    links = view.Graph.Links?.Count ?? 0,
                };
            var dims = view.Dataset?.Dimensions ?? new();
            var rows = view.Dataset?.Source ?? new();
            if (dims.Count < 2 || rows.Count == 0) return null;
            var series = new List<object>();
            for (int i = 1; i < dims.Count && series.Count < 4; i++)
            {
                if (dims[i].Type != "number") continue;
                var vals = rows.Select(r => r.Count > i && double.TryParse(r[i]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : double.NaN)
                    .Where(v => !double.IsNaN(v)).ToList();
                if (vals.Count == 0) continue;
                var top = rows.Select(r => (x: r[0]?.ToString(), v: r.Count > i && double.TryParse(r[i]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : double.NaN))
                    .Where(t => !double.IsNaN(t.v)).OrderByDescending(t => t.v).Take(3).Select(t => $"{t.x}={Fmt(t.v, dims[i].Format)}").ToList();
                series.Add(new
                {
                    name = dims[i].DisplayName ?? dims[i].Name,
                    format = dims[i].Format,
                    first = Fmt(vals.First(), dims[i].Format),
                    last = Fmt(vals.Last(), dims[i].Format),
                    min = Fmt(vals.Min(), dims[i].Format),
                    max = Fmt(vals.Max(), dims[i].Format),
                    top3 = top,
                });
            }
            return new { x = dims[0].DisplayName ?? dims[0].Name, points = rows.Count, firstX = rows.First()[0], lastX = rows.Last()[0], series };
        }

        private static string BuildPrompt(OrchestrationContext context, object kpis, object summaries, List<DataSignal> signals, string probe)
        {
            var rules = context.BusinessRulesByTable?.Values.Take(6) ?? Enumerable.Empty<string>();
            var json = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
            return $@"You are a senior data analyst reviewing a dashboard before a business user sees it.
Work only from the numbers below. Never invent numbers, causes or comparisons that are not supported here.

# DASHBOARD REQUEST
{context.Message}

# HEADLINE KPIs (value, format, last 30 days vs previous 30)
{JsonSerializer.Serialize(kpis, json)}

# WIDGET DATA SUMMARIES
{JsonSerializer.Serialize(summaries, json)}

# SIGNALS DETECTED IN CODE (level shifts, concentration, trends)
{JsonSerializer.Serialize(signals, json)}

# DATA FEED AROUND THE SHIFT (rows and source files per month)
{probe ?? "(not available)"}

# BUSINESS RULES FROM THE GLOSSARY
{string.Join("\n", rules)}

# WHAT TO WRITE
1. warnings: one per distinct issue a reader must know first (usually a level shift that dominates several charts).
   - title: short plain phrase (e.g. ""Data feed changed in Feb 2026"" or ""Delays jumped in Feb 2026"").
   - detail: 1-2 sentences with the before/after numbers from SIGNALS and what it means for reading the charts.
   - likelyCause: ""data feed"" when row counts or source files change at the same month (say how), ""real change"" only if the feed is stable, else ""unknown"".
   - at: the x value of the shift from SIGNALS. widgets: affected widget titles.
2. findings: 2-4 short bullet facts a manager would act on (use the summaries; formatted numbers).
3. headline: one sentence bottom line for the whole dashboard; mention the warning if there is one.
4. insights: for every widget listed with data above, one short sentence (max 22 words) saying what its data shows, with numbers. Leave out a widget you have no data for; never write that figures are missing.
Formats: ""percent"" values are 0-1 ratios (write 0.779 as 77.9%); ""percent100"" are already percentages.

Return ONLY JSON:
{{""headline"": ""..."", ""warnings"": [{{""title"": """", ""detail"": """", ""likelyCause"": """", ""at"": """", ""widgets"": [""""]}}], ""findings"": [""""], ""insights"": {{""<widget title>"": ""...""}}}}";
        }

        internal static string MonthOf(string x) => x != null && x.Length >= 7 && Regex.IsMatch(x, @"^\d{4}-\d{2}") ? x[..7] : x;

        internal static string Fmt(double? v, string format)
        {
            if (v == null || double.IsNaN(v.Value)) return "-";
            var d = v.Value;
            return format switch
            {
                "percent" => (d * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%",
                "percent100" => d.ToString("0.0", CultureInfo.InvariantCulture) + "%",
                "currency" => "$" + d.ToString("#,##0", CultureInfo.InvariantCulture),
                _ => Math.Abs(d) >= 1000 ? d.ToString("#,##0", CultureInfo.InvariantCulture) : d.ToString("0.##", CultureInfo.InvariantCulture),
            };
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// Analyses beyond KPI / trend / ranking that this data actually supports, named with their fields, for the
    /// dashboard planner: flows (a table that looks up the same entity twice: departure -> arrival airport),
    /// hierarchies (a parent field with few values over a child with more: manufacturer -> aircraft model),
    /// time patterns (weekday x hour from a timestamp) and correlations (two measures across many entities).
    /// Built from the schema, the column profiles (distinct counts) and the metric views; nothing is guessed.
    /// </summary>
    public static class AnalysisOpportunities
    {
        private static readonly Regex Technical = new(@"(^|_)(id|key|uuid|guid|code_id)$|^source_file$|^ingestion|_at$|^is_|^has_", RegexOptions.IgnoreCase);
        private static readonly Regex Additive = new(@"^(sum|count)\s*\(|^count\(|total|count|events|flights|bookings|revenue|cost|minutes|hours|spend", RegexOptions.IgnoreCase);

        public sealed class Opportunity
        {
            public string Kind { get; set; } = "";
            public string Text { get; set; } = "";
        }

        public static List<Opportunity> Find(OrchestrationContext context)
        {
            var list = new List<Opportunity>();
            var views = context.SemanticViews ?? new();
            var inScope = views.Select(v => v.TableId).ToHashSet();
            string? Measure(string tableId, bool additive = true) => views.FirstOrDefault(v => v.TableId == tableId)?.Measures?
                .Where(m => m?.Name != null && (!additive || Additive.IsMatch($"{m.Expression} {m.Name}")))
                // the headline count first ("total_flights", "disruption_events"), then other totals
                .OrderBy(m => Regex.IsMatch(m.Name, @"^(total_)?[a-z]+s$|^total_|_count$|^count_", RegexOptions.IgnoreCase) && Regex.IsMatch(m.Expression ?? "", @"COUNT\(", RegexOptions.IgnoreCase) ? 0
                              : Regex.IsMatch(m.Name, "^total_", RegexOptions.IgnoreCase) ? 1 : 2)
                .Select(m => m.Name).FirstOrDefault();

            // 1. Flows: two lookups of the same table (departure/arrival, origin/destination)
            foreach (var mv in (context.MetricViews ?? new()).Where(v => inScope.Contains(v.BaseTableId)))
                foreach (var g in mv.Joins.GroupBy(j => j.TargetTableId).Where(g => g.Count() >= 2))
                {
                    var (a, b) = (g.ElementAt(0), g.ElementAt(1));
                    var field = new[] { "city", "name", "region", "country" }
                        .FirstOrDefault(f => a.Dimensions.Any(d => d.Name == f) && b.Dimensions.Any(d => d.Name == f));
                    var weight = Measure(mv.BaseTableId);
                    if (field == null || weight == null) continue;
                    list.Add(new Opportunity
                    {
                        Kind = "Flow",
                        Text = $"Flow (Sankey/Chord) of `{weight}` from {a.Role} {field} to {b.Role} {field}: visualPattern \"Flow\", dataContract.sourceDimension {{ id: \"{a.Alias}|{field}\", sourceTableId: \"{mv.Id}\" }}, targetDimension {{ id: \"{b.Alias}|{field}\", sourceTableId: \"{mv.Id}\" }}, weightMetric `{weight}` (table_id {mv.BaseTableId}). Put both in `dimensions` too.",
                    });
                }

            // per-table profiled columns (distinct counts, types)
            var profiled = (context.ScopedMetadata ?? new())
                .Where(t => t?.TableVertex?.Key != null)
                .ToDictionary(t => t.TableVertex.Key, t => (full: t.TableVertex.FullName, cols: (t.ColumnsWithProfiles ?? new())
                    .Where(c => c?.Column?.Name != null)
                    .Select(c => (name: c.Column.Name, type: (c.Column.DataType ?? "").ToLowerInvariant(),
                        distinct: c.Profile?.DistinctCount ?? (context.DistinctCounts != null && context.DistinctCounts.TryGetValue($"{t.TableVertex.FullName}.{c.Column.Name}".ToLowerInvariant(), out var n) ? n : (long?)null)))
                    .ToList()), StringComparer.OrdinalIgnoreCase);

            foreach (var v in views)
            {
                if (!profiled.TryGetValue(v.TableId, out var meta)) continue;
                var dimNames = (v.Dimensions ?? new()).Select(d => d.Name).Where(n => n != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var cats = meta.cols.Where(c => c.distinct != null && !Technical.IsMatch(c.name) && dimNames.Contains(c.name)
                                               && (c.type.Contains("string") || c.type.Contains("char"))).ToList();
                var measure = Measure(v.TableId);

                // 2. Hierarchy: a parent with 2-12 values over a child with more (up to 40), same table
                var parent = cats.Where(c => c.distinct is >= 2 and <= 12).OrderBy(c => c.distinct).FirstOrDefault();
                var child = parent.name == null ? default : cats.Where(c => c.name != parent.name && c.distinct > parent.distinct && c.distinct <= 40).OrderBy(c => c.distinct).FirstOrDefault();
                if (parent.name != null && child.name != null && measure != null)
                    list.Add(new Opportunity
                    {
                        Kind = "Hierarchy",
                        Text = $"Hierarchy (Treemap/Sunburst) of `{measure}` by `{parent.name}` ({parent.distinct} values) > `{child.name}` ({child.distinct}) in table_id {v.TableId}: visualPattern \"Hierarchy\", dataContract.hierarchyDimensions [{parent.name}, {child.name}]. Only for a total (sum or count), never a rate or average.",
                    });

                // 3. Time pattern: weekday x hour from a timestamp
                var ts = meta.cols.Where(c => c.type.Contains("timestamp") && !Technical.IsMatch(c.name) && !c.name.StartsWith("ingestion", StringComparison.OrdinalIgnoreCase))
                    // when it was planned or began, not when it ended or returned
                    .OrderBy(c => Regex.IsMatch(c.name, "scheduled|start|departure|purchase|booking|created|^timestamp$", RegexOptions.IgnoreCase) ? 0
                                  : Regex.IsMatch(c.name, "end|return|arrival|closed", RegexOptions.IgnoreCase) ? 2 : 1)
                    .FirstOrDefault();
                if (ts.name != null && measure != null && meta.full != null)
                {
                    var (wd, hr) = PatternExpressions(context, $"{meta.full}.{ts.name}");
                    list.Add(new Opportunity
                    {
                        Kind = "Pattern",
                        Text = $"Time pattern (Heatmap) of `{measure}` by weekday x hour of `{ts.name}` in table_id {v.TableId}: two dimensions {{ id: \"weekday\", name: \"Weekday\", expression: \"{wd}\" }} and {{ id: \"hour_of_day\", name: \"Hour of day\", expression: \"{hr}\" }}, sourceTableId {v.TableId}. Copy the expressions exactly.",
                    });
                }

                // 4. Correlation: two measures across many entities (13-2000 of them)
                var entity = meta.cols.Where(c => c.distinct is > 12 and <= 2000 && dimNames.Contains(c.name) && !Regex.IsMatch(c.name, "date|time|month|year", RegexOptions.IgnoreCase))
                    .OrderBy(c => c.distinct).FirstOrDefault();
                var two = (v.Measures ?? new()).Where(m => m?.Name != null).Select(m => m.Name).Take(2).ToList();
                if (entity.name != null && two.Count == 2)
                    list.Add(new Opportunity
                    {
                        Kind = "Correlation",
                        Text = $"Correlation (Scatter) per `{entity.name}` ({entity.distinct} points) in table_id {v.TableId}: two measures from this table, e.g. `{two[0]}` vs `{two[1]}`. visualPattern \"Correlation\", dataContract.entityDimension `{entity.name}`.",
                    });
            }
            // one of each kind per table at most, the most useful first
            // at most three of each kind, so no one kind crowds out the others
            return list.GroupBy(o => o.Text).Select(g => g.First())
                .GroupBy(o => o.Kind).SelectMany(g => g.Take(3))
                .OrderBy(o => o.Kind switch { "Flow" => 0, "Hierarchy" => 1, "Pattern" => 2, _ => 3 }).Take(12).ToList();
        }

        /// <summary>Weekday (sortable "1 Mon") and hour expressions in the connection's SQL dialect.</summary>
        public static (string weekday, string hour) PatternExpressions(OrchestrationContext context, string column)
        {
            var p = (context.Connection?.PlatformName ?? "databricks").ToLowerInvariant();
            // the hour is text ("07"): a number would be read as a measure, and a heatmap needs two categories
            if (p.Contains("postgres")) return ($"CONCAT(EXTRACT(ISODOW FROM {column})::int, ' ', TO_CHAR({column}, 'Dy'))", $"LPAD(EXTRACT(HOUR FROM {column})::int::text, 2, '0')");
            if (p.Contains("snowflake")) return ($"CONCAT(DAYOFWEEKISO({column}), ' ', DAYNAME({column}))", $"LPAD(HOUR({column})::string, 2, '0')");
            if (p.Contains("sqlserver") || p.Contains("mssql")) return ($"CONCAT(DATEPART(weekday, {column}), ' ', LEFT(DATENAME(weekday, {column}), 3))", $"RIGHT('0' + CAST(DATEPART(hour, {column}) AS varchar(2)), 2)");
            // Databricks / Spark: weekday() is 0 = Monday
            return ($"concat(weekday({column}) + 1, ' ', date_format({column}, 'E'))", $"lpad(cast(hour({column}) as string), 2, '0')");
        }

        public static string PlannerBlock(OrchestrationContext context)
        {
            var found = Find(context);
            if (found.Count == 0) return "";
            var sb = new StringBuilder();
            sb.AppendLine("# ANALYSIS OPPORTUNITIES (found in this data)");
            sb.AppendLine("A business dashboard is more than KPIs, lines and bars. When the brief allows, include at least two of these, each on the page it fits, with the fields named here:");
            foreach (var o in found) sb.AppendLine("- " + o.Text);
            return sb.ToString();
        }

        private static readonly Regex WeekdayOf = new(@"weekday\((?<c>[^()]+)\)|ISODOW FROM (?<c>[^)]+)\)|DAYOFWEEKISO\((?<c>[^()]+)\)|DATEPART\(weekday, (?<c>[^)]+)\)", RegexOptions.IgnoreCase);

        /// <summary>
        /// A widget that took the weekday of a time pattern but not its hour (the planner drops half the pair): add the
        /// hour from the same timestamp, so weekday x hour reads as a heatmap instead of a bar by weekday.
        /// </summary>
        public static void CompletePatterns(OrchestrationContext context, DashboardSuggestion w)
        {
            if (w?.Dimensions == null || w.Dimensions.Count != 1 || string.Equals(w.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase)) return;
            var wd = w.Dimensions[0];
            if (wd == null || w.Dimensions.Any(d => Regex.IsMatch($"{d.Id} {d.SqlAlias}", "hour", RegexOptions.IgnoreCase))) return;
            // our pattern expression, or a weekday field of the semantic layer ("start_day_of_week") traced to its column
            var expr = wd.Expression;
            var ours = !string.IsNullOrWhiteSpace(expr) && WeekdayOf.IsMatch(expr); // built from a timestamp already
            if (!ours)
            {
                if (!Regex.IsMatch($"{wd.Id} {wd.SqlAlias} {wd.Name}", @"weekday|day_of_week|day of week|\bdow\b", RegexOptions.IgnoreCase)) return;
                expr = context.SemanticViews?.FirstOrDefault(v => v.TableId == wd.SourceTableId)?.Dimensions?
                    .FirstOrDefault(d => string.Equals(d.Name, wd.Id, StringComparison.OrdinalIgnoreCase))?.Expression ?? expr;
            }
            var m = WeekdayOf.Match(expr ?? "");
            var column = m.Success ? m.Groups["c"].Value.Trim()
                : Regex.Match(expr ?? "", @"\(\s*`?(?<c>[A-Za-z_][\w.`]*)`?\s*[,)]").Groups["c"].Value;
            if (string.IsNullOrWhiteSpace(column)) return;
            // only a timestamp has an hour (a booking_date doesn't)
            var bare = column.Split('.').Last().Trim('`');
            var meta = context.ScopedMetadata?.FirstOrDefault(t => string.Equals(t.TableVertex?.Key, wd.SourceTableId, StringComparison.OrdinalIgnoreCase));
            var type = meta?.ColumnsWithProfiles?.FirstOrDefault(c => string.Equals(c?.Column?.Name, bare, StringComparison.OrdinalIgnoreCase))?.Column?.DataType ?? "";
            if (!ours && !type.Contains("timestamp", StringComparison.OrdinalIgnoreCase)) return;
            var (_, hour) = PatternExpressions(context, column);
            w.Dimensions.Add(new DimensionInfo { Id = "hour_of_day", Name = "Hour of day", SqlAlias = "hour_of_day", Expression = hour, Type = "string", SourceTableId = wd!.SourceTableId });
            w.VisualPattern = "Composition";
            w.LayoutRole = "Driver";
            w.Title = Regex.Replace(w.Title ?? "", @"\bby (\w+ )?Weekday\b", m0 => m0.Value + " and Hour", RegexOptions.IgnoreCase);
        }

        /// <summary>Planner fields named through a metric view inside the data contract become joined fields, and every
        /// contract field is also a widget dimension (so the query selects it and adds its join).</summary>
        public static void ResolveContract(OrchestrationContext context, DashboardSuggestion w)
        {
            var dc = w?.DataContract;
            if (dc == null) return;
            DimensionInfo? Fix(DimensionInfo? d) => d == null ? null : MetricViews.ResolvePlanned(context, d) ?? d;
            dc.SourceDimension = Fix(dc.SourceDimension);
            dc.TargetDimension = Fix(dc.TargetDimension);
            dc.EntityDimension = Fix(dc.EntityDimension);
            if (dc.HierarchyDimensions != null) dc.HierarchyDimensions = dc.HierarchyDimensions.Select(d => Fix(d)!).Where(d => d != null).ToList();
            w.Dimensions ??= new List<DimensionInfo>();
            foreach (var d in new[] { dc.SourceDimension, dc.TargetDimension }.Concat(dc.HierarchyDimensions ?? new()).Where(d => d != null))
                if (!w.Dimensions.Any(x => string.Equals(x?.SqlAlias ?? x?.Id, d!.SqlAlias ?? d.Id, StringComparison.OrdinalIgnoreCase)))
                    w.Dimensions.Add(d!);
        }
    }
}

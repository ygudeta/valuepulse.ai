using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>One lookup a metric view joins: flight.departure_airport -> airport.airport_code as "Departure airport".</summary>
    public sealed class MetricViewJoin
    {
        public string Role { get; set; } = "";
        public string Alias { get; set; } = "";
        public string TargetTableId { get; set; } = "";
        public string TargetTable { get; set; } = "";
        public string BaseColumn { get; set; } = "";
        public string TargetColumn { get; set; } = "";
        /// <summary>LEFT JOIN target AS alias ON base.col = alias.col (the base table by its full name).</summary>
        public string Sql { get; set; } = "";
        public List<ValuePulse.Backend.Models.Graph.Semantic.Dimension> Dimensions { get; set; } = new();
    }

    /// <summary>
    /// A fact table's measures with the fields of every table it looks up (like a Databricks metric view or a
    /// Snowflake semantic view). A relationship is a lookup only when the joined column is unique in the target
    /// table (checked against the data), so joining never multiplies the fact's rows and its measures stay right.
    /// </summary>
    public sealed class MetricView
    {
        public const string Prefix = "mv:";
        public string Id { get; set; } = "";
        public string BaseTableId { get; set; } = "";
        public string BaseTable { get; set; } = "";
        public string Name { get; set; } = "";
        public List<MetricViewJoin> Joins { get; set; } = new();
    }

    public static class MetricViews
    {
        private static readonly Regex JoinRx = new(
            // table parts may hold hyphens (BigQuery project ids such as my-project-123)
            @"JOIN\s+(?<target>[\w`.-]+)\s+ON\s+(?<lt>[\w`-]+(?:\.[\w`-]+)*)\.(?<lc>[\w`]+)\s*=\s*(?<rt>[\w`-]+(?:\.[\w`-]+)*)\.(?<rc>[\w`]+)",
            RegexOptions.IgnoreCase);

        /// <summary>Lookup fields that carry no business meaning (load metadata, surrogate ids).</summary>
        private static readonly Regex Technical = new(@"^(source_file|ingestion_.*|.*_id|record_.*|row_.*|etl_.*|load_.*)$", RegexOptions.IgnoreCase);

        private static string Clean(string s) => s.Replace("`", "");

        /// <summary>How a column of the base table is qualified in a join: a BigQuery path with a hyphenated project or four
        /// parts (project.catalog.namespace.table) can't qualify a column, so the table's own name does (its implicit alias).</summary>
        internal static string Ref(string table) => table.Contains('-') || table.Count(c => c == '.') >= 3 ? table.Split('.').Last() : table;

        /// <summary>(target table, base table, base column, target column) of "LEFT JOIN t ON a.x = t.y", from the base's side.</summary>
        public static (string target, string baseTable, string baseCol, string targetCol)? Parse(string? join)
        {
            var m = JoinRx.Match(join ?? "");
            if (!m.Success) return null;
            var target = Clean(m.Groups["target"].Value);
            var (lt, lc, rt, rc) = (Clean(m.Groups["lt"].Value), Clean(m.Groups["lc"].Value), Clean(m.Groups["rt"].Value), Clean(m.Groups["rc"].Value));
            if (string.Equals(rt, target, StringComparison.OrdinalIgnoreCase)) return (target, lt, lc, rc);
            if (string.Equals(lt, target, StringComparison.OrdinalIgnoreCase)) return (target, rt, rc, lc);
            return null;
        }

        /// <summary>
        /// A field of a table one or two relationships away from <paramref name="baseTableId"/> (booking -> flight ->
        /// aircraft.aircraft_type), joined through a subquery with one row per join key, so a lookup whose key repeats
        /// (several flight rows per flight_id) can never multiply the measures. Null when no path reaches the field.
        /// </summary>
        public static DimensionInfo? LookupField(OrchestrationContext context, string? baseTableId, Regex field, string name, string alias)
        {
            var views = context.AllSemanticViews ?? context.SemanticViews ?? new();
            var byId = views.Where(v => v?.TableId != null).GroupBy(v => v.TableId).ToDictionary(g => g.Key, g => g.First());
            if (baseTableId == null || !byId.TryGetValue(baseTableId, out var baseV)) return null;
            string? ColumnIn(SemanticViewVertex v) => (v.Dimensions ?? new()).Concat(v.TableColumns ?? new())
                .Where(d => d?.Name != null).Select(ColumnOf).FirstOrDefault(c => field.IsMatch(c));
            DimensionInfo Make(string baseTable, string baseCol, string sub) => new()
            {
                Id = $"{alias}_lookup", Name = name, SqlAlias = alias, Expression = $"{alias}.v", Type = "string",
                SourceTableId = baseTableId, JoinBase = baseTable,
                Join = $"LEFT JOIN ({sub}) AS {alias} ON {Ref(baseTable)}.{baseCol} = {alias}.k",
            };
            // one hop: the base table looks the field's table up directly
            foreach (var r1 in baseV.Relationships ?? new())
            {
                if (Parse(r1.JoinExpression) is not { } p1 || r1.TargetTableId == null || !byId.TryGetValue(r1.TargetTableId, out var v1)) continue;
                if (ColumnIn(v1) is { } col)
                    return Make(p1.baseTable, p1.baseCol, $"SELECT {p1.targetCol} AS k, MAX({col}) AS v FROM {p1.target} GROUP BY {p1.targetCol}");
            }
            // two hops: base -> middle -> field's table, reduced to one row per middle key
            foreach (var r1 in baseV.Relationships ?? new())
            {
                if (Parse(r1.JoinExpression) is not { } p1 || r1.TargetTableId == null || !byId.TryGetValue(r1.TargetTableId, out var mid)) continue;
                foreach (var r2 in mid.Relationships ?? new())
                {
                    if (Parse(r2.JoinExpression) is not { } p2 || r2.TargetTableId == null || r2.TargetTableId == baseTableId
                        || !byId.TryGetValue(r2.TargetTableId, out var end) || ColumnIn(end) is not { } col) continue;
                    var sub = $"SELECT m.{p1.targetCol} AS k, MAX(e.{col}) AS v FROM {p1.target} m JOIN {p2.target} e ON m.{p2.baseCol} = e.{p2.targetCol} GROUP BY m.{p1.targetCol}";
                    return Make(p1.baseTable, p1.baseCol, sub);
                }
            }
            return null;
        }

        /// <summary>The lookups each fact table could join, before checking uniqueness: (base view, join).</summary>
        public static List<(SemanticViewVertex view, string baseTable, MetricViewJoin join)> Candidates(IEnumerable<SemanticViewVertex> views)
        {
            var byId = views.Where(v => v?.TableId != null).GroupBy(v => v.TableId).ToDictionary(g => g.Key, g => g.First());
            var list = new List<(SemanticViewVertex, string, MetricViewJoin)>();
            foreach (var v in byId.Values.Where(v => v.Measures?.Count > 0))
            {
                var parsed = (v.Relationships ?? new())
                    .Select(r => (rel: r, p: Parse(r.JoinExpression)))
                    .Where(x => x.p != null && x.rel.TargetTableId != null && byId.ContainsKey(x.rel.TargetTableId) && x.rel.TargetTableId != v.TableId)
                    .ToList();
                foreach (var (rel, p) in parsed)
                {
                    var (target, baseTable, baseCol, targetCol) = p!.Value;
                    var entity = target.Split('.').Last();
                    // a table looked up twice (departure and arrival airport) is named by the column that points to it
                    var twice = parsed.Count(x => x.rel.TargetTableId == rel.TargetTableId) > 1;
                    var role = twice ? baseCol : entity;
                    var join = new MetricViewJoin
                    {
                        Role = role.Replace('_', ' '),
                        Alias = "j_" + Regex.Replace(role.ToLowerInvariant(), "[^a-z0-9_]", "_"),
                        TargetTableId = rel.TargetTableId,
                        TargetTable = target,
                        BaseColumn = baseCol,
                        TargetColumn = targetCol,
                    };
                    join.Role = char.ToUpperInvariant(join.Role[0]) + join.Role[1..];
                    join.Sql = $"LEFT JOIN {target} AS {join.Alias} ON {Ref(baseTable)}.{baseCol} = {join.Alias}.{targetCol}";
                    var targetView = byId[rel.TargetTableId];
                    join.Dimensions = (targetView.Dimensions ?? new())
                        .Where(d => d?.Name != null && IsColumn(d) && !Technical.IsMatch(d.Name)
                                    && !string.Equals(ColumnOf(d), targetCol, StringComparison.OrdinalIgnoreCase))
                        .GroupBy(d => ColumnOf(d), StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                        .Where(d => !Coordinate.IsMatch(ColumnOf(d)))
                        .Take(14)
                        // coordinates always come along (a map needs them), whether dimensions or plain columns
                        .Concat((targetView.Dimensions ?? new()).Concat(targetView.TableColumns ?? new())
                            .Where(c => c?.Name != null && Coordinate.IsMatch(ColumnOf(c))))
                        .GroupBy(d => ColumnOf(d), StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                        .ToList();
                    if (join.Dimensions.Count > 0 && !list.Any(x => x.Item1 == v && x.Item3.Alias == join.Alias))
                        list.Add((v, baseTable, join));
                }
            }
            return list;
        }

        private static readonly Regex Coordinate = new(@"^(lat|latitude|lon|lng|long|longitude)$|(^|_)(lat|latitude|lon|lng|longitude)$", RegexOptions.IgnoreCase);

        /// <summary>A dimension that is a plain column (so it can be read through the join's alias).</summary>
        private static bool IsColumn(ValuePulse.Backend.Models.Graph.Semantic.Dimension d) =>
            Regex.IsMatch(ColumnOf(d), @"^[A-Za-z_][A-Za-z0-9_]*$");

        private static string ColumnOf(ValuePulse.Backend.Models.Graph.Semantic.Dimension d) =>
            Clean(string.IsNullOrWhiteSpace(d.Expression) ? d.Name : d.Expression).Split('.').Last().Trim();

        /// <summary>Builds the views from the candidates whose target column is unique (unique: table.column -> bool).</summary>
        public static List<MetricView> Build(OrchestrationContext context, Func<string, string, bool?> unique)
        {
            var views = new List<MetricView>();
            var candidates = Candidates(context.SemanticViews ?? new());
            // a lookup whose key repeats (flight_id: ~2.4 rows per flight) is joined through one row per key, so it
            // can never multiply the fact's rows; an unchecked key (null) is left out until it has been checked
            MetricViewJoin Usable(MetricViewJoin j) => unique(j.TargetTable, j.TargetColumn) == true ? j : OneRowPerKey(j);
            // a lookup goes to the target's own key: unique, or the table's id/code repeated by duplicate rows
            // (flight.flight_id). A foreign key in the target (booking.flight_id) runs one-to-many: never a lookup.
            bool Lookup(MetricViewJoin j) => unique(j.TargetTable, j.TargetColumn) == true
                || (unique(j.TargetTable, j.TargetColumn) == false && OwnKey(j));
            var byTable = candidates.GroupBy(c => c.view.TableId).ToDictionary(g => g.Key, g => g.Select(c => c.join).Where(Lookup).ToList());
            foreach (var g in candidates.GroupBy(c => c.view.TableId))
            {
                var joins = g.Where(c => Lookup(c.join)).Select(c => Usable(c.join)).ToList();
                // a second step through a lookup (Booking -> Flight -> Aircraft), also one row per key of the first step
                foreach (var first in joins.ToList())
                    foreach (var next in (byTable.GetValueOrDefault(first.TargetTableId) ?? new())
                                 .Where(n => n.TargetTableId != g.Key && n.TargetTableId != first.TargetTableId))
                        if (joins.Count < 14 && SecondStep(first, next, g.First().baseTable) is { } two && !joins.Any(j => j.Alias == two.Alias))
                            joins.Add(two);
                if (joins.Count == 0) continue;
                var baseName = context.Datasets?.FirstOrDefault(d => d.Id == g.Key)?.Name ?? g.First().baseTable.Split('.').Last();
                baseName = Regex.Replace(baseName, @"\s+Product$", "", RegexOptions.IgnoreCase);
                views.Add(new MetricView
                {
                    Id = MetricView.Prefix + g.Key,
                    BaseTableId = g.Key,
                    BaseTable = g.First().baseTable,
                    Name = $"{baseName} + {string.Join(", ", joins.Select(j => j.Role))}",
                    Joins = joins,
                });
            }
            return views.OrderBy(v => v.Name).ToList();
        }

        private static string ColumnsOf(MetricViewJoin j, string prefix = "") =>
            string.Join(", ", j.Dimensions.Select(ColumnOf).Where(c => !string.Equals(c, j.TargetColumn, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(c => $"MAX({prefix}{c}) AS {c}"));

        /// <summary>The joined column is the target table's own key ("flight_id" on flight, "airport_code" on airport).</summary>
        private static bool OwnKey(MetricViewJoin j)
        {
            var entity = Clean(j.TargetTable).Split('.').Last().ToLowerInvariant();
            var stem = Regex.Escape(entity.TrimEnd('s'));
            return Regex.IsMatch(j.TargetColumn ?? "", $@"^(({Regex.Escape(entity)}|{stem})_?(id|code|key|number|no)|id|code|key)$", RegexOptions.IgnoreCase);
        }

        /// <summary>The same lookup through one row per key (the key repeats in the target table).</summary>
        private static MetricViewJoin OneRowPerKey(MetricViewJoin j)
        {
            var p = Parse(j.Sql);
            if (p == null || j.Dimensions.Count == 0) return j;
            var cols = ColumnsOf(j);
            return new MetricViewJoin
            {
                Role = j.Role, Alias = j.Alias, TargetTableId = j.TargetTableId, TargetTable = j.TargetTable,
                BaseColumn = j.BaseColumn, TargetColumn = j.TargetColumn, Dimensions = j.Dimensions,
                Sql = $"LEFT JOIN (SELECT {j.TargetColumn}{(cols.Length > 0 ? ", " + cols : "")} FROM {j.TargetTable} GROUP BY {j.TargetColumn}) AS {j.Alias} ON {Ref(p.Value.baseTable)}.{j.BaseColumn} = {j.Alias}.{j.TargetColumn}",
            };
        }

        /// <summary>A lookup of a lookup (Booking -> Flight -> Aircraft): the second table's fields per key of the first.</summary>
        private static MetricViewJoin? SecondStep(MetricViewJoin first, MetricViewJoin next, string baseTable)
        {
            var dims = next.Dimensions.Where(d => !string.Equals(ColumnOf(d), first.TargetColumn, StringComparison.OrdinalIgnoreCase)).Take(10).ToList();
            if (dims.Count == 0) return null;
            var alias = first.Alias + "_" + next.Alias.Replace("j_", "");
            var cols = string.Join(", ", dims.Select(ColumnOf).Distinct(StringComparer.OrdinalIgnoreCase).Select(c => $"MAX(e.{c}) AS {c}"));
            return new MetricViewJoin
            {
                Role = $"{first.Role} · {next.Role}",
                Alias = alias,
                TargetTableId = next.TargetTableId,
                TargetTable = next.TargetTable,
                BaseColumn = first.BaseColumn,
                TargetColumn = first.TargetColumn,
                Dimensions = dims,
                Sql = $"LEFT JOIN (SELECT m.{first.TargetColumn} AS {first.TargetColumn}, {cols} FROM {first.TargetTable} m JOIN {next.TargetTable} e ON m.{next.BaseColumn} = e.{next.TargetColumn} GROUP BY m.{first.TargetColumn}) AS {alias} ON {Ref(baseTable)}.{first.BaseColumn} = {alias}.{first.TargetColumn}",
            };
        }

        /// <summary>The views as datasets the builder lists next to the tables (dimension ids "mv:base|alias|name").</summary>
        public static List<DatasetReference> AsDatasets(OrchestrationContext context)
        {
            var list = new List<DatasetReference>();
            foreach (var mv in context.MetricViews ?? new())
            {
                var baseView = context.SemanticViews?.FirstOrDefault(v => v.TableId == mv.BaseTableId);
                if (baseView == null) continue;
                var dims = (baseView.Dimensions ?? new()).Select(d => new ValuePulse.Backend.Models.API.BI.Dimension
                {
                    Id = $"{mv.Id}||{d.Name}", Name = d.Label ?? d.Name, Label = d.Label ?? d.Name, Type = d.DataType, Flag = "dimension", Description = d.Description,
                }).ToList();
                foreach (var j in mv.Joins)
                    dims.AddRange(j.Dimensions.Select(d => new ValuePulse.Backend.Models.API.BI.Dimension
                    {
                        Id = $"{mv.Id}|{j.Alias}|{d.Name}", Name = $"{j.Role} · {d.Label ?? d.Name}", Label = $"{j.Role} · {d.Label ?? d.Name}",
                        Type = d.DataType, Flag = "dimension", Description = d.Description,
                    }));
                list.Add(new DatasetReference
                {
                    Id = mv.Id,
                    Name = mv.Name,
                    Type = "metric_view",
                    Dimensions = dims,
                    // the base table's plain columns, as on the table itself
                    Columns = (baseView.TableColumns ?? new()).Where(c => c?.Name != null).Select(c => new ValuePulse.Backend.Models.API.BI.Dimension
                    {
                        Id = $"{mv.Id}||{c.Name}", Name = c.Label ?? c.Name, Label = c.Label ?? c.Name, Type = c.DataType, Flag = "column", Description = c.Description,
                    }).ToList(),
                    Measures = (baseView.Measures ?? new()).Select(m => new ValuePulse.Backend.Models.API.BI.Measure
                    {
                        Id = $"{mv.Id}||{m.Name}", Name = m.Label ?? m.Name, Label = m.Label ?? m.Name, Expression = m.Expression, DataType = m.DataType, Flag = "measure", Description = m.Description,
                    }).ToList(),
                });
            }
            return list;
        }

        /// <summary>A field picked from a metric view ("mv:base|alias|name"); null when the id isn't one.</summary>
        public static (DimensionInfo? dim, MetricInfo? metric)? Resolve(OrchestrationContext context, string? id)
        {
            if (id == null || !id.StartsWith(MetricView.Prefix)) return null;
            var parts = id.Split('|');
            if (parts.Length != 3) return null;
            var mv = context.MetricViews?.FirstOrDefault(v => v.Id == parts[0]);
            if (mv == null) return null;
            var baseView = context.SemanticViews?.FirstOrDefault(v => v.TableId == mv.BaseTableId);
            if (parts[1].Length == 0)
            {
                var m = baseView?.Measures?.FirstOrDefault(x => string.Equals(x.Name, parts[2], StringComparison.OrdinalIgnoreCase));
                if (m != null)
                    return (null, new MetricInfo { Id = m.Name, Name = m.Label ?? m.Name, Expression = m.Expression ?? m.Name, SqlAlias = Slug(m.Label ?? m.Name), SourceTableId = mv.BaseTableId });
                var d0 = baseView?.Dimensions?.FirstOrDefault(x => string.Equals(x.Name, parts[2], StringComparison.OrdinalIgnoreCase))
                         ?? baseView?.TableColumns?.FirstOrDefault(x => string.Equals(x.Name, parts[2], StringComparison.OrdinalIgnoreCase));
                return d0 == null ? null : (new DimensionInfo { Id = d0.Name, Name = d0.Label ?? d0.Name, Expression = d0.Expression ?? d0.Name, Type = d0.DataType, SqlAlias = Slug(d0.Label ?? d0.Name), SourceTableId = mv.BaseTableId }, null);
            }
            var join = mv.Joins.FirstOrDefault(j => j.Alias == parts[1]);
            var dim = join?.Dimensions.FirstOrDefault(x => string.Equals(x.Name, parts[2], StringComparison.OrdinalIgnoreCase));
            if (join == null || dim == null) return null;
            var label = $"{join.Role} {dim.Label ?? dim.Name}";
            return (new DimensionInfo
            {
                Id = $"{join.Alias}_{dim.Name}",
                Name = $"{join.Role} · {dim.Label ?? dim.Name}",
                Expression = $"{join.Alias}.{ColumnOf(dim)}",
                Type = dim.DataType,
                SqlAlias = Slug(label),
                SourceTableId = join.TargetTableId,
                Join = join.Sql,
                JoinBase = mv.BaseTable,
            }, null);
        }

        private static string Slug(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');

        /// <summary>
        /// Coordinates for a map read through a metric view's lookup: the lookup the location field comes through
        /// (a joined "Airport · City"), else the base table's lookup on that location column (flight.departure_airport ->
        /// airport), else - with no location - the first lookup of the measure's table that has coordinates (then its key
        /// is the location). Null when no lookup carries latitude and longitude.
        /// </summary>
        public static List<DimensionInfo>? MapCoordinates(OrchestrationContext context, DimensionInfo? location, string? measureTable)
        {
            if (context.MetricViews == null) return null;
            bool Geo(MetricViewJoin j) => j.Dimensions.Any(d => LatCol.IsMatch(ColumnOf(d))) && j.Dimensions.Any(d => LonCol.IsMatch(ColumnOf(d)));
            MetricView? mv = null; MetricViewJoin? join = null;
            if (!string.IsNullOrWhiteSpace(location?.Join))
                foreach (var v in context.MetricViews)
                    if ((join = v.Joins.FirstOrDefault(j => j.Sql == location!.Join)) != null) { mv = v; break; }
            if (join == null && location != null)
            {
                var col = (location.Expression ?? location.Id ?? "").Split('.').Last().Trim('`', '"');
                mv = context.MetricViews.FirstOrDefault(v => v.BaseTableId == location.SourceTableId);
                join = mv?.Joins.FirstOrDefault(j => Geo(j) && string.Equals(j.BaseColumn, col, StringComparison.OrdinalIgnoreCase));
            }
            var addKey = false;
            if (join == null && location == null && measureTable != null)
            {
                mv = context.MetricViews.FirstOrDefault(v => v.BaseTableId == measureTable);
                join = mv?.Joins.FirstOrDefault(Geo);
                addKey = join != null;
            }
            if (mv == null || join == null || !Geo(join)) return null;
            var lat = ColumnOf(join.Dimensions.First(d => LatCol.IsMatch(ColumnOf(d))));
            var lon = ColumnOf(join.Dimensions.First(d => LonCol.IsMatch(ColumnOf(d))));
            DimensionInfo Field(string column, string name, string alias, string type) => new()
            {
                Id = $"{join.Alias}_{column}", Name = name, SqlAlias = alias, Expression = $"{join.Alias}.{column}",
                Type = type, SourceTableId = join.TargetTableId, Join = join.Sql, JoinBase = mv.BaseTable,
            };
            var list = new List<DimensionInfo>();
            // the location itself (one point per looked-up row): the base column the lookup joins on
            if (addKey) list.Add(new DimensionInfo
            {
                Id = join.BaseColumn, Name = join.Role, SqlAlias = Slug(join.Role), Expression = $"{Ref(mv.BaseTable)}.{join.BaseColumn}",
                Type = "string", SourceTableId = mv.BaseTableId, Join = join.Sql, JoinBase = mv.BaseTable,
            });
            list.Add(Field(lat, "Latitude", "latitude", "geo"));
            list.Add(Field(lon, "Longitude", "longitude", "geo"));
            return list;
        }

        private static readonly Regex LatCol = new(@"^(lat|latitude)$|(^|_)lat(itude)?$", RegexOptions.IgnoreCase);
        private static readonly Regex LonCol = new(@"^(lon|lng|long|longitude)$|(^|_)(lon|lng|longitude)$", RegexOptions.IgnoreCase);

        /// <summary>Compact list of the views for the dashboard planner (base, roles, a few fields each).</summary>
        public static string PlannerBlock(OrchestrationContext context)
        {
            if (context.MetricViews == null || context.MetricViews.Count == 0) return "";
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("# METRIC VIEWS (measures of a table broken down by fields of the tables it looks up)");
            sb.AppendLine("A measure may be grouped by a looked-up field: put that field in `dimensions` with `sourceTableId` = the view id and `id` = \"<alias>|<field>\". The join is added for you and never changes the measure's value.");
            var inScope = (context.SemanticViews ?? new()).Select(v => v.TableId).ToHashSet();
            foreach (var mv in context.MetricViews.Where(v => inScope.Contains(v.BaseTableId)))
            {
                sb.AppendLine($"- view `{mv.Id}` (base table_id {mv.BaseTableId}):");
                foreach (var j in mv.Joins)
                    sb.AppendLine($"    {j.Alias} = {j.Role}: {string.Join(", ", j.Dimensions.Take(8).Select(d => d.Name))}");
            }
            return sb.ToString();
        }

        /// <summary>A planner dimension that names a metric view ("sourceTableId": "mv:…", "id": "alias|field") made concrete.</summary>
        public static DimensionInfo? ResolvePlanned(OrchestrationContext context, DimensionInfo d)
        {
            if (d?.SourceTableId == null || !d.SourceTableId.StartsWith(MetricView.Prefix)) return null;
            var key = (d.Id ?? "").Contains('|') ? d.Id! : $"{d.Id}";
            var parts = key.Split('|');
            if (parts.Length != 2) return null;
            var hit = Resolve(context, $"{d.SourceTableId}|{parts[0]}|{parts[1]}");
            if (hit?.dim == null) return null;
            hit.Value.dim.Name = string.IsNullOrWhiteSpace(d.Name) ? hit.Value.dim.Name : d.Name;
            return hit.Value.dim;
        }
    }

    // (distinct counts live with the service below)
    /// <summary>Builds the session's metric views once, checking lookup uniqueness on the data (cached 6h per column).</summary>
    public sealed class MetricViewService
    {
        private static readonly ConcurrentDictionary<string, (bool unique, DateTime at)> Unique = new();
        private static readonly TimeSpan Ttl = TimeSpan.FromHours(6);
        private readonly ParallelSqlExecutionTool _sql;
        private readonly ILogger<MetricViewService> _logger;

        public MetricViewService(ParallelSqlExecutionTool sql, ILogger<MetricViewService> logger) { _sql = sql; _logger = logger; }

        private static readonly ConcurrentDictionary<string, (long n, DateTime at)> Distinct = new();
        private static readonly ConcurrentDictionary<string, (long n, DateTime at)> Rows = new();

        /// <summary>
        /// Rows per table in scope (one query, cached 6h): an empty table answers every question with 0 or nothing,
        /// so the planner is told which ones to leave out (route_airport, passenger_airport in the airline feed).
        /// </summary>
        private async Task RowCountsAsync(OrchestrationContext context, long conn)
        {
            var tables = (context.ScopedMetadata ?? new()).Where(t => t?.TableVertex?.FullName != null)
                .Select(t => (id: t.TableVertex.Key ?? "", full: t.TableVertex.FullName!)).Distinct().ToList();
            string Key(string full) => $"{conn}|{full}".ToLowerInvariant();
            var todo = tables.Where(t => !Rows.TryGetValue(Key(t.full), out var hit) || DateTime.UtcNow - hit.at > Ttl).Take(60).ToList();
            if (todo.Count > 0)
            {
                var sql = string.Join("\nUNION ALL\n", todo.Select((t, i) => $"SELECT {i} AS k, COUNT(*) AS n FROM {t.full}"));
                var res = await _sql.ExecuteAsync(new Dictionary<string, object>
                {
                    { "queries", new List<SqlGenerationPayload> { new() { SuggestionTitle = "__row_counts", Sql = sql, SqlTemplate = sql } } }
                }, context) as List<ExecutedQueryContext>;
                foreach (var r in res?.FirstOrDefault()?.QueryResult?.Output?.Rows?.Data ?? new())
                    if (r.Count >= 2 && int.TryParse(r[0]?.ToString(), out var i) && i >= 0 && i < todo.Count)
                        Rows[Key(todo[i].full)] = ((long)VizDataHelper.ExtractDouble(r[1]), DateTime.UtcNow);
            }
            context.EmptyTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in tables)
                if (Rows.TryGetValue(Key(t.full), out var hit) && hit.n == 0) { context.EmptyTables.Add(t.full); if (t.id.Length > 0) context.EmptyTables.Add(t.id); }
        }

        /// <summary>Which tables in scope have no rows (cached 6h), for the widget editor's source list.</summary>
        public async Task EmptyTablesAsync(OrchestrationContext context)
        {
            if (context?.Connection == null) return;
            try { await RowCountsAsync(context, context.Connection.Id); }
            catch (Exception ex) { _logger.LogWarning(ex, "Row counts skipped"); }
        }

        /// <summary>Planner block: the tables with no rows.</summary>
        public static string EmptyBlock(OrchestrationContext context)
        {
            var names = (context.EmptyTables ?? new()).Where(n => n.Contains('.')).ToList();
            return names.Count == 0 ? "" : "# EMPTY TABLES (0 rows - never use them for a widget; take the same facts from another table)\n" + string.Join("\n", names.Select(n => "- " + n)) + "\n";
        }
        private static readonly Regex NotCategory = new(@"(^|_)(id|key|uuid)$|^source_file$|^ingestion|description|note|comment|address|email|phone|url", RegexOptions.IgnoreCase);

        /// <summary>
        /// Distinct values of each text dimension (what a hierarchy or a scatter needs to know), one batched query,
        /// cached 6h. Profiles are used when the catalog has them; this fills the gap when it doesn't.
        /// </summary>
        private async Task DistinctCountsAsync(OrchestrationContext context, long conn)
        {
            context.DistinctCounts ??= new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var dims = (context.SemanticViews ?? new()).ToDictionary(v => v.TableId, v => (v.Dimensions ?? new()).Select(d => d.Name).Where(n => n != null).ToHashSet(StringComparer.OrdinalIgnoreCase));
            var wanted = new List<(string full, string col)>();
            foreach (var t in context.ScopedMetadata ?? new())
            {
                if (t?.TableVertex?.FullName == null || !dims.TryGetValue(t.TableVertex.Key ?? "", out var names)) continue;
                foreach (var c in t.ColumnsWithProfiles ?? new())
                {
                    var name = c?.Column?.Name; var type = (c?.Column?.DataType ?? "").ToLowerInvariant();
                    if (name == null || !names.Contains(name) || NotCategory.IsMatch(name) || !(type.Contains("string") || type.Contains("char"))) continue;
                    if (c!.Profile?.DistinctCount != null) { context.DistinctCounts[$"{t.TableVertex.FullName}.{name}"] = c.Profile.DistinctCount.Value; continue; }
                    wanted.Add((t.TableVertex.FullName, name));
                }
            }
            string Key(string full, string col) => $"{conn}|{full}.{col}".ToLowerInvariant();
            var todo = wanted.Where(w => !Distinct.TryGetValue(Key(w.full, w.col), out var hit) || DateTime.UtcNow - hit.at > Ttl).Take(250).ToList();
            if (todo.Count > 0)
            {
                var approx = (context.Connection?.PlatformName ?? "").Contains("databricks", StringComparison.OrdinalIgnoreCase);
                var sql = string.Join("\nUNION ALL\n", todo.Select((w, i) =>
                    $"SELECT {i} AS k, {(approx ? $"approx_count_distinct({w.col})" : $"COUNT(DISTINCT {w.col})")} AS d FROM {w.full}"));
                var res = await _sql.ExecuteAsync(new Dictionary<string, object>
                {
                    { "queries", new List<SqlGenerationPayload> { new() { SuggestionTitle = "__distinct_counts", Sql = sql, SqlTemplate = sql } } }
                }, context) as List<ExecutedQueryContext>;
                foreach (var r in res?.FirstOrDefault()?.QueryResult?.Output?.Rows?.Data ?? new())
                    if (r.Count >= 2 && int.TryParse(r[0]?.ToString(), out var i) && i >= 0 && i < todo.Count)
                        Distinct[Key(todo[i].full, todo[i].col)] = ((long)VizDataHelper.ExtractDouble(r[1]), DateTime.UtcNow);
            }
            foreach (var w in wanted)
                if (Distinct.TryGetValue(Key(w.full, w.col), out var hit)) context.DistinctCounts[$"{w.full}.{w.col}"] = hit.n;
        }

        /// <param name="probe">false = only use checks already cached (opening a board must not wait on Databricks)</param>
        /// <param name="distinct">also count distinct values per field (what the AI planner needs; slow)</param>
        public async Task EnsureAsync(OrchestrationContext context, bool probe = true, bool distinct = false)
        {
            if (context?.SemanticViews == null) return;
            // coordinates the semantic layer keeps as plain columns become Latitude/Longitude fields (maps need
            // them in manual widgets too, not only in AI plans); idempotent
            Agents.Dashboard.DashboardAgent.ExposeCoordinates(context);
            if (context.Connection == null) return;
            if (context.MetricViews != null && context.MetricViewsChecked && (!distinct || context.DistinctCounts != null)) return;
            try
            {
                var conn = context.Connection.Id;
                string Key(string t, string c) => $"{conn}|{t}|{c}".ToLowerInvariant();
                var needed = MetricViews.Candidates(context.SemanticViews)
                    .Select(c => (c.join.TargetTable, c.join.TargetColumn)).Distinct()
                    .Where(x => !Unique.TryGetValue(Key(x.TargetTable, x.TargetColumn), out var hit) || DateTime.UtcNow - hit.at > Ttl)
                    .ToList();
                if (needed.Count > 0 && !probe)
                {
                    // not checked yet: offer only the lookups already known; the builder's first use checks the rest
                    context.MetricViews = MetricViews.Build(context, (t, c) => Unique.TryGetValue(Key(t, c), out var hit) ? hit.unique : null);
                    return;
                }
                if (needed.Count > 0)
                {
                    var sql = string.Join("\nUNION ALL\n", needed.Select((x, i) =>
                        $"SELECT {i} AS k, COUNT(*) AS n, COUNT(DISTINCT {x.TargetColumn}) AS d FROM {x.TargetTable}"));
                    var res = await _sql.ExecuteAsync(new Dictionary<string, object>
                    {
                        { "queries", new List<SqlGenerationPayload> { new() { SuggestionTitle = "__metric_view_keys", Sql = sql, SqlTemplate = sql } } }
                    }, context) as List<ExecutedQueryContext>;
                    var rows = res?.FirstOrDefault()?.QueryResult?.Output?.Rows?.Data ?? new();
                    foreach (var r in rows)
                    {
                        if (r.Count < 3 || !int.TryParse(r[0]?.ToString(), out var i) || i < 0 || i >= needed.Count) continue;
                        var n = VizDataHelper.ExtractDouble(r[1]); var d = VizDataHelper.ExtractDouble(r[2]);
                        Unique[Key(needed[i].TargetTable, needed[i].TargetColumn)] = (n > 0 && Math.Abs(n - d) < 0.5, DateTime.UtcNow);
                    }
                }
                context.MetricViews = MetricViews.Build(context, (t, c) => Unique.TryGetValue(Key(t, c), out var hit) ? hit.unique : null);
                context.MetricViewsChecked = true;
                if (distinct) { await DistinctCountsAsync(context, conn); await RowCountsAsync(context, conn); }
                _logger.LogInformation("Metric views: {Count} ({Names})", context.MetricViews.Count, string.Join("; ", context.MetricViews.Select(v => v.Name)));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Metric views skipped");
                context.MetricViews = new List<MetricView>();
            }
        }
    }
}

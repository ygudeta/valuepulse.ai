using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// The fields a choropleth, a path map or a seat map needs, prepared the same way for the dashboard planner and
    /// for the widget editor: a region without coordinates; an origin and a destination each with its own
    /// coordinates; an aircraft type reached through the relationships with no double counting.
    /// </summary>
    public static class GeoWidgets
    {
        /// <summary>Planner patterns that name a specific visual (the planner may pick them by name).</summary>
        public const string PointMap = "PointMap", Choropleth = "Choropleth", PathMap = "PathMap", SeatMap = "SeatMap";

        private static readonly Regex Coord = new(@"(?i)(^|[_|])(lat|latitude|lon|lng|long|longitude)$");
        private static readonly Regex AircraftField = new(@"(?i)aircraft|equipment|fleet");

        public static bool IsCoord(DimensionInfo? d) => d != null && Coord.IsMatch(d.SqlAlias ?? d.Id ?? "");

        // what a request asks for in so many words
        private static readonly Regex PathAsk = new(@"(?i)\b(flight\s*paths?|paths?|routes?|lanes?|origin.{0,4}destination|o\s*&\s*d|network\s+map)\b");
        private static readonly Regex SeatAsk = new(@"(?i)\b(per\s+seat|seat\s*map|seats?\b.*\b(price|revenue|fare)|(price|revenue|fare)\b.*\bseats?)");
        private static readonly Regex OriginCol = new(@"(?i)^(origin|departure|dep|from|source)(_airport|_code|_city|_station)?$");
        private static readonly Regex DestCol = new(@"(?i)^(destination|dest|arrival|arr|to|target)(_airport|_code|_city|_station)?$");
        private static readonly Regex FareCol = new(@"(?i)^(fare_class|cabin_class|cabin|fare_family|booking_class)$");
        private static readonly Regex ValueWord = new(@"(?i)revenue|fare|price|passenger|booking|frequency");

        private static string Column(ValuePulse.Backend.Models.Graph.Semantic.Dimension d) =>
            ((string.IsNullOrWhiteSpace(d.Expression) ? d.Name : d.Expression) ?? "").Split('.').Last().Trim('`', '"', ' ');

        /// <summary>
        /// Must-answer guard: when the request names a view the plan left out (flight paths, price per seat), add the
        /// widget that answers it from the semantic model. Returns the titles added.
        /// </summary>
        public static List<string> EnsureRequested(List<DashboardSuggestion> suggestions, OrchestrationContext context)
        {
            var added = new List<string>();
            var msg = context.Message ?? "";
            var views = (context.AllSemanticViews ?? context.SemanticViews ?? new()).Where(v => v?.TableId != null && !(context.EmptyTables?.Contains(v.TableId) ?? false)).ToList();
            bool Has(string pattern) => suggestions.Any(w => w?.VisualPattern == pattern);
            DimensionInfo Dim(ValuePulse.Backend.Models.Graph.Semantic.Dimension d, string tableId) => new()
            {
                Id = Column(d), Name = string.IsNullOrWhiteSpace(d.Label) ? d.Name : d.Label, SqlAlias = Column(d), Expression = Column(d), Type = "string", SourceTableId = tableId,
            };
            MetricInfo? Measure(ValuePulse.Backend.Models.Graph.Semantic.SemanticViewVertex v, Regex prefer)
            {
                var m = (v.Measures ?? new()).Where(x => !string.IsNullOrWhiteSpace(x?.Expression))
                    .OrderByDescending(x => prefer.IsMatch(x.Name ?? "") ? 2 : ValueWord.IsMatch(x.Name ?? "") ? 1 : 0)
                    .ThenBy(x => Regex.IsMatch(x.Expression ?? "", "(?i)^SUM") ? 0 : 1).FirstOrDefault();
                if (m == null) return null;
                var name = string.IsNullOrWhiteSpace(m.Label) ? m.Name : m.Label;
                return new MetricInfo
                {
                    Id = m.Name, Name = name, SqlAlias = Regex.Replace(m.Name.ToLowerInvariant(), "[^a-z0-9]+", "_"), Expression = m.Expression, SourceTableId = v.TableId,
                    Format = Regex.IsMatch(m.Name ?? "", "(?i)revenue|fare|price|amount") ? "currency" : null,
                };
            }
            if (PathAsk.IsMatch(msg) && !Has(PathMap))
                foreach (var v in views.OrderByDescending(v => (v.Measures ?? new()).Any(m => Regex.IsMatch(m?.Name ?? "", "(?i)revenue")) ? 1 : 0))
                {
                    var fields = (v.Dimensions ?? new()).Concat(v.TableColumns ?? new()).Where(d => d?.Name != null).ToList();
                    var origin = fields.FirstOrDefault(d => OriginCol.IsMatch(Column(d)));
                    var dest = fields.FirstOrDefault(d => DestCol.IsMatch(Column(d)));
                    if (origin == null || dest == null || Measure(v, new Regex("(?i)revenue")) is not { } metric) continue;
                    var title = $"Flight Paths by {metric.Name}";
                    suggestions.Add(new DashboardSuggestion
                    {
                        Title = title, LayoutRole = "Driver", VisualPattern = PathMap, AnalysisType = "Network",
                        Description = $"Which paths do we fly, and which carry the most {metric.Name?.ToLowerInvariant()}? One line per origin-destination pair; thicker means more.",
                        Dimensions = new() { Dim(origin, v.TableId), Dim(dest, v.TableId) }, Metrics = new() { metric },
                    });
                    added.Add(title);
                    break;
                }
            if (SeatAsk.IsMatch(msg) && !Has(SeatMap))
                foreach (var v in views)
                {
                    var fare = (v.Dimensions ?? new()).Concat(v.TableColumns ?? new()).FirstOrDefault(d => d?.Name != null && FareCol.IsMatch(Column(d)));
                    if (fare == null || Measure(v, new Regex("(?i)^total_revenue|revenue")) is not { } metric) continue;
                    // only a source that reaches the aircraft (booking -> flight -> aircraft); an itinerary's cabin class can't
                    if (MetricViews.LookupField(context, v.TableId, new Regex("(?i)^(aircraft_type|aircraft_model|equipment_type)$"), "Aircraft type", "aircraft_type") == null) continue;
                    var title = $"{metric.Name} per Seat by Cabin";
                    suggestions.Add(new DashboardSuggestion
                    {
                        Title = title, LayoutRole = "Driver", VisualPattern = SeatMap, AnalysisType = "Pricing",
                        Description = "What does each seat earn, cabin by cabin? Each aircraft drawn from its cabin layout; switch aircraft to compare.",
                        Dimensions = new() { Dim(fare, v.TableId) }, Metrics = new() { metric },
                    });
                    added.Add(title);
                    break;
                }
            return added;
        }

        /// <summary>The chart type and map layer a pattern asks for (null when the pattern isn't one of these).</summary>
        public static (string chartType, string? layer)? Visual(string? pattern) => pattern switch
        {
            PointMap => ("map", "points"),
            Choropleth => ("map", "regions"),
            PathMap => ("map", "flows"),
            SeatMap => ("seatmap", null),
            _ => null,
        };

        /// <summary>The part of a request that asks for the path map (up to the next sentence or bracket end), or null.</summary>
        internal static string? PathClause(string msg)
        {
            foreach (Match m in PathAsk.Matches(msg))
            {
                int start = Math.Max(msg.LastIndexOfAny(new[] { '.', '(', ';' }, Math.Max(0, m.Index - 1)) + 1, 0);
                int end = msg.IndexOfAny(new[] { '.', ')', ';' }, m.Index + m.Length);
                var clause = msg[start..(end < 0 ? msg.Length : end)];
                if (Regex.IsMatch(clause, @"(?i)\b(map|arcs?|lines?|drawn)\b")) return clause;
            }
            return null;
        }

        /// <summary>A measure of the widget's base table whose name or label holds every word of <paramref name="phrase"/>.</summary>
        private static MetricInfo? MeasureNamed(OrchestrationContext context, DashboardSuggestion s, string phrase)
        {
            var words = Regex.Split(phrase.ToLowerInvariant(), "[^a-z]+").Where(w => w.Length > 2 && w != "the").ToList();
            if (words.Count == 0) return null;
            var tables = s.Metrics.Select(m => m?.SourceTableId).Concat(s.Dimensions.Select(d => d?.SourceTableId)).Where(t => t != null).ToHashSet();
            var views = (context.AllSemanticViews ?? context.SemanticViews ?? new()).Where(v => v?.TableId != null && tables.Contains(v.TableId));
            foreach (var v in views)
                foreach (var m in v.Measures ?? new())
                {
                    if (string.IsNullOrWhiteSpace(m?.Expression)) continue;
                    var text = $"{m.Name} {m.Label}".ToLowerInvariant().Replace('_', ' ');
                    if (!words.All(w => text.Contains(w) || (w == "average" && text.Contains("avg")))) continue;
                    var name = string.IsNullOrWhiteSpace(m.Label) ? m.Name : m.Label;
                    return new MetricInfo { Id = m.Name, Name = name, SqlAlias = Regex.Replace(m.Name.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_'), Expression = m.Expression, SourceTableId = v.TableId };
                }
            return null;
        }

        /// <summary>Prepare one widget's fields for its visual; returns the line to add to the SQL brief.</summary>
        public static string Prepare(DashboardSuggestion s, OrchestrationContext context, string chartType, string? layer)
        {
            s.Dimensions ??= new List<DimensionInfo>();
            s.Metrics ??= new List<MetricInfo>();
            if (chartType == "seatmap")
            {
                // the seat map divides each cabin's total by its seats itself: an average would be divided twice
                foreach (var m in s.Metrics.Where(m => m?.Expression != null))
                {
                    var avg = Regex.Match(m.Expression.Trim(), @"^(?i)AVG\((.+)\)$");
                    if (!avg.Success) continue;
                    m.Expression = $"SUM({avg.Groups[1].Value})";
                    m.Name = Regex.Replace(m.Name ?? "Revenue", @"(?i)^(average|avg)\s+|\s+per\s+(booking|passenger|seat|ticket)\b", "").Trim();
                    m.Name = string.IsNullOrWhiteSpace(m.Name) ? "Revenue" : "Total " + m.Name;
                    m.SqlAlias = Regex.Replace(m.Name.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
                    m.Id = m.SqlAlias;
                }
                if (!s.Dimensions.Any(d => AircraftField.IsMatch($"{d?.SqlAlias} {d?.Id} {d?.Name}")))
                {
                    // the aircraft type, through the relationships (booking -> flight -> aircraft), one row per key
                    var baseTable = s.Metrics.FirstOrDefault()?.SourceTableId ?? s.Dimensions.FirstOrDefault()?.SourceTableId;
                    if (MetricViews.LookupField(context, baseTable, new Regex("(?i)^(aircraft_type|aircraft_model|equipment_type|aircraft_type_name)$"),
                            "Aircraft type (via Flight → Aircraft)", "aircraft_type") is { } aircraft)
                        s.Dimensions.Insert(0, aircraft);
                }
                return "This is an aircraft seat map: one row per aircraft type and fare class, columns aircraft_type, fare_class, then the values. "
                    + "When reaching the aircraft type through other tables, first reduce each lookup to one row per join key so no measure is counted twice. ";
            }
            if (chartType != "map") return "";
            if (layer == "regions")
            {
                // the region is the breakdown; coordinates would split it into one row per location
                s.Dimensions = s.Dimensions.Where(d => !IsCoord(d)).ToList();
                return "This is a choropleth: one row per region (country, state or province of any country, US county or ZIP) with its values; no latitude or longitude. ";
            }
            if (layer == "flows")
            {
                var ends = s.Dimensions.Where(d => d != null && !IsCoord(d)).Take(2).ToList();
                // a planner that grouped by one "route" field (origin || '-' || dest) has no ends to place: use the base
                // table's origin and destination lookups that reach a table with coordinates
                string End(DimensionInfo d) => (d.Expression ?? d.Id ?? "").Split('.').Last().Trim('`', '"', ' ');
                if (!(ends.Count == 2 && OriginCol.IsMatch(End(ends[0])) && DestCol.IsMatch(End(ends[1]))) && context.MetricViews != null)
                {
                    var tableIds = s.Metrics.Select(m => m?.SourceTableId).Concat(ends.Select(d => d.SourceTableId)).Where(t => t != null).ToList();
                    foreach (var mv in context.MetricViews.Where(v => tableIds.Contains(v.BaseTableId) || tableIds.Contains(v.Id)))
                    {
                        DimensionInfo? Pick(Regex r, string name)
                        {
                            foreach (var j in mv.Joins.Where(j => r.IsMatch(j.BaseColumn ?? "")))
                            {
                                var d = new DimensionInfo { Id = j.BaseColumn, Name = name, SqlAlias = name.ToLowerInvariant(), Expression = j.BaseColumn, Type = "string", SourceTableId = mv.BaseTableId };
                                if (MetricViews.MapCoordinates(context, d, null) != null) return d;
                            }
                            return null;
                        }
                        if (Pick(OriginCol, "Origin") is { } from && Pick(DestCol, "Destination") is { } to) { ends = new() { from, to }; break; }
                    }
                }
                var dims = new List<DimensionInfo>(ends);
                for (int e = 0; e < ends.Count; e++)
                {
                    var coords = MetricViews.MapCoordinates(context, ends[e], null);
                    if (coords == null) continue;
                    var side = e == 0 ? "from" : "to";
                    foreach (var c in coords.Where(IsCoord))
                    {
                        var isLat = Regex.IsMatch(c.SqlAlias ?? "", "(?i)lat");
                        c.SqlAlias = $"{side}_{(isLat ? "latitude" : "longitude")}";
                        c.Id = $"{c.Id}_{side}";
                        c.Name = $"{(e == 0 ? "From" : "To")} {(isLat ? "latitude" : "longitude")}";
                        dims.Add(c);
                    }
                }
                s.Dimensions = dims;
                // what the request says about this map: "the 50 busiest routes ... coloured by average arrival delay"
                var clause = PathClause(context.Message ?? "");
                var extra = "";
                if (clause != null)
                {
                    var colour = Regex.Match(clause, @"(?i)colou?r(?:ed|s)?\s+(?:by|with)\s+(?:the\s+)?(?<m>[a-z][a-z \-]{2,40}?)(?=\s*(?:[,.;)]|\band\b|$))");
                    if (colour.Success && MeasureNamed(context, s, colour.Groups["m"].Value) is { } m
                        && !s.Metrics.Any(x => string.Equals(x?.Expression, m.Expression, StringComparison.OrdinalIgnoreCase)))
                    {
                        // width follows the first measure (volume), colour the second
                        if (s.Metrics.Count == 0) s.Metrics.Add(new MetricInfo { Id = "flights", Name = "Flights", SqlAlias = "flights", Expression = "COUNT(*)", SourceTableId = ends.FirstOrDefault()?.SourceTableId });
                        s.Metrics.Insert(Math.Min(1, s.Metrics.Count), m);
                        s.Metrics = s.Metrics.Take(2).ToList();
                    }
                    var top = Regex.Match(clause, @"(?i)\b(?:top\s+(?<n>\d{1,4})|(?<n>\d{1,4})\s+(?:busiest|largest|biggest|most|top|main|highest))\b");
                    if (top.Success) extra = $"Return only the {top.Groups["n"].Value} pairs with the largest {s.Metrics.FirstOrDefault()?.Name ?? "first measure"} (ORDER BY it DESC LIMIT {top.Groups["n"].Value}). ";
                }
                return "This is a flow map: one row per From -> To pair with its values, plus from_latitude, from_longitude, to_latitude, to_longitude. " + extra;
            }
            return "";
        }
    }
}

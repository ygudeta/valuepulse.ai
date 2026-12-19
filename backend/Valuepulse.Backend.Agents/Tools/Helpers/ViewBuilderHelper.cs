using System.Text.RegularExpressions;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;
using static Valuepulse.Backend.Agents.Tools.VisualizationTool;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public static class ViewBuilderHelper
    {
        /// <summary>
        /// A chart's data after a filter or refresh: the freshly built view, keeping the widget's chart type and
        /// the analyst's markers from the stored one. Charts are drawn from <c>view</c>; writing only
        /// <c>option</c> left them showing the old data.
        /// </summary>
        /// <summary>
        /// A stored value as a reader sees it: snake_case words become words ("call_center" -> "Call center",
        /// "Main_Cabin" -> "Main Cabin"). Codes ("ATL-JFK"), dates and numbers are unchanged. For labels only: ids
        /// and filter values keep the raw value.
        /// </summary>
        public static string Readable(string? value)
        {
            if (string.IsNullOrEmpty(value) || !Regex.IsMatch(value, "^[A-Za-z][A-Za-z0-9]*(_[A-Za-z0-9]+)+$")) return value ?? "";
            var words = value.Replace('_', ' ');
            return value == value.ToLowerInvariant() ? char.ToUpperInvariant(words[0]) + words[1..] : words;
        }

        public static object? MergeLiveView(object? previous, object? live)
        {
            if (live is not ChartView next) return live ?? previous;
            if (previous == null) return next;
            try
            {
                var old = System.Text.Json.Nodes.JsonNode.Parse(previous is string text ? text : System.Text.Json.JsonSerializer.Serialize(previous));
                if (old is not System.Text.Json.Nodes.JsonObject o) return next;
                if (o["type"]?.ToString() is { Length: > 0 } t && Enum.TryParse<ChartType>(t, true, out var type)) next.Type = type;
                if ((next.Annotations == null || next.Annotations.Count == 0) && o["annotations"] is System.Text.Json.Nodes.JsonArray a && a.Count > 0)
                    next.Annotations = System.Text.Json.JsonSerializer.Deserialize<List<ChartAnnotation>>(a.ToJsonString(),
                        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch { /* stored view unreadable: the live one stands */ }
            return next;
        }

        private static readonly string[] Palette = {
            "#6366F1", "#10B981", "#F59E0B", "#F43F5E",
            "#3B82F6", "#06B6D4", "#8B5CF6", "#EC4899"
        };

        private static string GetSafeColor(int i) => Palette[i % Palette.Length];

        public static string ResolveTitle(string title, string fallbackMetricName)
        {
            if (!string.IsNullOrWhiteSpace(title) && !title.Equals("Query Result", StringComparison.OrdinalIgnoreCase))
                return title;
            return fallbackMetricName ?? "Result";
        }

        /// <summary>
        /// Human-facing KPI label: LLM <see cref="VisualDirective.WidgetTitle"/>, then column classification, then <see cref="ResolveTitle"/>.
        /// </summary>
        public static string ResolveKpiDisplayTitle(VisualDirective directive, string queryTitle, ColumnInfo selectedCol)
        {
            var w = directive?.WidgetTitle?.Trim();
            if (!string.IsNullOrEmpty(w)) return w;

            var cls = selectedCol?.Classification?.Trim();
            if (!string.IsNullOrEmpty(cls)) return cls;

            return ResolveTitle(queryTitle, selectedCol?.Name);
        }

        public static ChartComponent BuildComponent(ExecutedQueryContext ctx)
        {
            string chartType = DetermineChartType(ctx);

            // KPI and Map produce fully self-contained components
            if (chartType == "kpi") return BuildKpiComponent(ctx);
            if (chartType == "map") return BuildMapComponent(ctx);
            if (chartType == "seatmap") return BuildSeatMap(ctx);

            var chartMetrics = ChartMetricsBuilder.BuildMetrics(ctx);
            object viewObject = null;
            object optionObject = null;

            if (chartType == "table")
                optionObject = BuildTableOption(ctx);
            else
                viewObject = GenerateView(ctx, chartType, chartMetrics);

            var fallbackMetric = chartMetrics.Y?.FirstOrDefault()?.Name ?? chartMetrics.Single?.FirstOrDefault()?.Name ?? chartMetrics.X?.FirstOrDefault()?.Name;

            var chartTitle = !string.IsNullOrWhiteSpace(ctx.Directive?.WidgetTitle)
                ? ctx.Directive.WidgetTitle.Trim()
                : ResolveTitle(ctx.QueryResult.Title, fallbackMetric);

            return new ChartComponent
            {
                Type = chartType,
                Title = chartTitle,
                Insight = ctx.Directive?.HeadlineInsight ?? ctx.Description,
                LayoutRole = ctx.LayoutRole ?? "Driver",
                Size = DetermineSize(ctx.LayoutRole),
                ExecutedSql = ctx.QueryResult.ExecutedSql,
                SqlTemplate = ctx.SqlTemplate,
                ExecutionTimeMs = ctx.QueryResult.ExecutionTimeMs,
                UsedMetrics = ctx.Metrics,
                UsedDimensions = ctx.Dimensions,
                ChartMetrics = chartMetrics,
                View = viewObject,
                Option = optionObject
            };
        }

        /// <summary>Table data for <see cref="ChartComponent.Option"/> (columns + rows), matching <c>VisualizationTool.CreateTableComponent</c>.</summary>
        private static object BuildTableOption(ExecutedQueryContext ctx)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;
            var fmtRows = new List<List<object>>();

            foreach (var r in rows)
            {
                var newRow = new List<object>();
                for (int i = 0; i < cols.Count; i++)
                {
                    if (i >= r.Count) { newRow.Add(""); continue; }
                    var c = cols[i];
                    if (c.Kind == "Metric" || IsNumeric(c.Type))
                        newRow.Add(FormatTableNumber(VizDataHelper.ExtractDouble(r[i]), GetTableFormatString(ctx, c.Name)));
                    else if (c.Kind == "Time" && LooksLikeDate(r[i]?.ToString()) && DateTime.TryParse(r[i]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
                        newRow.Add(dt.ToString("yyyy-MM-dd"));
                    else
                        newRow.Add(r[i]?.ToString() ?? "");
                }
                fmtRows.Add(newRow);
            }

            return new { columns = cols.Select(c => c.Name), rows = fmtRows };
        }

        private static string GetTableFormatString(ExecutedQueryContext ctx, string name)
        {
            if (ctx.Directive?.FormatRules?.TryGetValue(name, out var f) == true) return f;
            var c = ctx.QueryResult.Output.Columns.Data.FirstOrDefault(x => x.Name == name);
            if (c?.Format == "Currency") return "$#,##0.00";
            if (c?.Format == "Percent") return "0.0%";
            return "#,##0.##";
        }

        private static string FormatTableNumber(double val, string f)
        {
            try { return val.ToString(f, CultureInfo.InvariantCulture); }
            catch { return val.ToString("N2", CultureInfo.InvariantCulture); }
        }

        // =======================================================================
        // KPI COMPONENT
        // =======================================================================
        private static ChartComponent BuildKpiComponent(ExecutedQueryContext ctx)
        {
            var rows = ctx.QueryResult.Output.Rows.Data;
            var cols = ctx.QueryResult.Output.Columns.Data;

            string target = ctx.Directive?.AxisMapping?.YAxisColumns?.FirstOrDefault();
            int idx = GetColIndex(cols, target);
            if (idx == -1) idx = cols.FindIndex(c => c.Kind == "Metric");
            if (idx == -1) idx = cols.Count - 1;

            double val = VizDataHelper.ExtractDouble(rows[0][idx]);
            string randomColor = GetSafeColor(Math.Abs(Guid.NewGuid().GetHashCode()) % Palette.Length);

            var selectedCol = cols[idx];
            var chartMetrics = ChartMetricsBuilder.BuildMetrics(ctx);
            ChartMetricsBuilder.AlignKpiSingleToColumn(ctx, chartMetrics, selectedCol.Name);

            var displayTitle = ResolveKpiDisplayTitle(ctx.Directive, ctx.QueryResult.Title, selectedCol);
            if (chartMetrics.Single?.Count > 0)
                chartMetrics.Single[0].Name = displayTitle;

            return new ChartComponent
            {
                Type = "kpi",
                Title = displayTitle,
                Insight = ctx.Directive?.HeadlineInsight ?? ctx.Description,
                LayoutRole = ctx.LayoutRole ?? "Hero",
                Size = "small",
                ExecutedSql = ctx.QueryResult.ExecutedSql,
                SqlTemplate = ctx.SqlTemplate,
                ExecutionTimeMs = ctx.QueryResult.ExecutionTimeMs,
                UsedMetrics = ctx.Metrics,
                UsedDimensions = ctx.Dimensions,
                ChartMetrics = chartMetrics,
                Option = new Dictionary<string, object>
                {
                    { "value", val },
                    { "trend", ctx.Directive?.ColorSentiment ?? "neutral" },
                    { "symbol", ctx.Directive?.Icon },
                    { "color", randomColor },
                    { "format", ValueFormat(selectedCol, rows, idx, displayTitle) },
                    { "compare", ComparableTo(AlignComparison(ctx.Comparison, val, ValueFormat(selectedCol, rows, idx, displayTitle)), ValueFormat(selectedCol, rows, idx, displayTitle)) }
                }
            };
        }

        // =======================================================================
        // GEO INDEX RESOLUTION (shared by ViewBuilderHelper and VisualizationTool)
        // =======================================================================
        public static (int latIdx, int lonIdx) ResolveGeoIndices(
     List<ColumnInfo> cols, List<List<object>> rows, AxisMapping map)
        {
            int latIdx = -1;
            int lonIdx = -1;

            // --- Tier 1: Strict name matching via ColumnClassifier rules (GROUND TRUTH) ---
            // Look at actual column names first (e.g., 'lat', 'longitude').
            latIdx = cols.FindIndex(c => ColumnClassifier.IsGeoLatitude(c.Name.ToLowerInvariant()));
            lonIdx = cols.FindIndex(c => ColumnClassifier.IsGeoLongitude(c.Name.ToLowerInvariant()));

            // --- Tier 2: Kind-based fallback (METADATA) ---
            // If names are weird (e.g., 'coord1'), check the semantic metadata kind.
            if (latIdx == -1) latIdx = cols.FindIndex(c => string.Equals(c.Kind, "Latitude", StringComparison.OrdinalIgnoreCase));
            if (lonIdx == -1) lonIdx = cols.FindIndex(c => string.Equals(c.Kind, "Longitude", StringComparison.OrdinalIgnoreCase));

            // --- Tier 3: AI AxisMapping match (AI GUESS - FALLBACK) ---
            // Only check what the AI suggested if the database schema couldn't tell us.
            if (latIdx == -1) latIdx = GetColIndex(cols, map?.YAxisColumns?.FirstOrDefault());
            if (lonIdx == -1) lonIdx = GetColIndex(cols, map?.XAxisColumn);

            // --- Tier 4: Fuzzy AI AxisMapping-to-column alignment ---
            if (latIdx == -1 && !string.IsNullOrEmpty(map?.YAxisColumns?.FirstOrDefault()))
                latIdx = FuzzyGeoMatch(cols, map.YAxisColumns.First());
            if (lonIdx == -1 && !string.IsNullOrEmpty(map?.XAxisColumn))
                lonIdx = FuzzyGeoMatch(cols, map.XAxisColumn);

            // --- Tier 5: Name-based swap validation ---
            // If we have both, double check their names to ensure they weren't mapped backwards.
            if (latIdx != -1 && lonIdx != -1 && latIdx != lonIdx)
            {
                string latColName = cols[latIdx].Name.ToLowerInvariant();
                string lonColName = cols[lonIdx].Name.ToLowerInvariant();

                bool latNameIsActuallyLon = ColumnClassifier.IsGeoLongitude(latColName) && !ColumnClassifier.IsGeoLatitude(latColName);
                bool lonNameIsActuallyLat = ColumnClassifier.IsGeoLatitude(lonColName) && !ColumnClassifier.IsGeoLongitude(lonColName);

                if (latNameIsActuallyLon && lonNameIsActuallyLat)
                    (latIdx, lonIdx) = (lonIdx, latIdx);
            }

            // --- Tier 6: Range-based swap detection ---
            if (latIdx != -1 && lonIdx != -1 && latIdx != lonIdx && rows != null && rows.Count > 0)
            {
                int samplesToCheck = Math.Min(5, rows.Count);
                bool latLooksLikeLon = false;
                bool lonLooksLikeLat = false;

                for (int i = 0; i < samplesToCheck; i++)
                {
                    var r = rows[i];
                    if (r == null) continue;

                    double latVal = VizDataHelper.ExtractDouble(r[latIdx]);
                    double lonVal = VizDataHelper.ExtractDouble(r[lonIdx]);

                    if (Math.Abs(latVal) > 90 && Math.Abs(latVal) <= 180) latLooksLikeLon = true;
                    if (Math.Abs(lonVal) <= 90) lonLooksLikeLat = true;
                }

                if (latLooksLikeLon && lonLooksLikeLat)
                    (latIdx, lonIdx) = (lonIdx, latIdx);
            }

            // --- FINAL SAFETY NET: Ensure AI didn't map a string/dimension to coordinates ---
            if (latIdx != -1 && (cols[latIdx].Kind == "Dimension" || !IsNumeric(cols[latIdx].Type))) latIdx = -1;
            if (lonIdx != -1 && (cols[lonIdx].Kind == "Dimension" || !IsNumeric(cols[lonIdx].Type))) lonIdx = -1;

            return (latIdx, lonIdx);
        }

        private static int FuzzyGeoMatch(List<ColumnInfo> cols, string mappingHint)
        {
            string hintLower = mappingHint.Trim().ToLowerInvariant();
            for (int i = 0; i < cols.Count; i++)
            {
                string colLower = cols[i].Name.ToLowerInvariant();
                if (colLower == hintLower) return i;
                bool hintIsGeo = ColumnClassifier.IsGeoLatitude(hintLower) || ColumnClassifier.IsGeoLongitude(hintLower);
                bool colIsGeo = ColumnClassifier.IsGeoLatitude(colLower) || ColumnClassifier.IsGeoLongitude(colLower);
                if (hintIsGeo && colIsGeo && (colLower.Contains(hintLower) || hintLower.Contains(colLower)))
                    return i;
            }
            return -1;
        }

        // =======================================================================
        // MAP COMPONENT (with HTML tooltips matching VisualizationTool output)
        // =======================================================================
        // ---- map shapes: points (one lat/lon pair), flows (a from pair and a to pair), regions (a state/country) ----
        private static readonly Regex FromLat = new(@"(?i)^(from|origin|orig|departure|dep|src|source)_?.*(lat|latitude)$");
        private static readonly Regex FromLon = new(@"(?i)^(from|origin|orig|departure|dep|src|source)_?.*(lon|lng|long|longitude)$");
        private static readonly Regex ToLat = new(@"(?i)^(to|destination|dest|arrival|arr|dst|target)_?.*(lat|latitude)$");
        private static readonly Regex ToLon = new(@"(?i)^(to|destination|dest|arrival|arr|dst|target)_?.*(lon|lng|long|longitude)$");
        private static readonly Regex RegionCol = new(@"(?i)(^|_)(state|province|prefecture|country|nation|region|state_code|province_code|country_code|iso2|iso_a2|county|county_fips|fips|zip|zip_code|zipcode|postal_code|postcode|zcta)$");
        private static readonly Regex CoordCol = new(@"(?i)(^|_)(lat|latitude|lon|lng|long|longitude)$");

        public sealed record MapShapeInfo(string Kind, int FromLat, int FromLon, int ToLat, int ToLon, int Region);

        /// <summary>What a map result can draw: flows (two coordinate pairs), points (one pair), regions (a
        /// state/country column and no coordinates), or null.</summary>
        public static MapShapeInfo? MapShape(List<ColumnInfo> cols)
        {
            int Find(Regex r) => cols.FindIndex(c => r.IsMatch(c.Name ?? ""));
            int fLat = Find(FromLat), fLon = Find(FromLon), tLat = Find(ToLat), tLon = Find(ToLon);
            if (fLat >= 0 && fLon >= 0 && tLat >= 0 && tLon >= 0) return new("flows", fLat, fLon, tLat, tLon, -1);
            if (cols.Any(c => CoordCol.IsMatch(c.Name ?? ""))) return new("points", -1, -1, -1, -1, -1);
            int region = cols.FindIndex(c => RegionCol.IsMatch(c.Name ?? "") && c.Kind != "Metric");
            return region >= 0 ? new("regions", -1, -1, -1, -1, region) : null;
        }

        private sealed record MapMeasure(int idx, string name, double min, double max, string minLabel, string maxLabel);

        private static List<MapMeasure> MapMeasures(List<ColumnInfo> cols, List<List<object>> rows, ISet<int> skip, Metrics chartMetrics)
        {
            return Enumerable.Range(0, cols.Count)
                .Where(c => !skip.Contains(c) && !CoordCol.IsMatch(cols[c].Name ?? "") && (cols[c].Kind == "Metric" || IsNumeric(cols[c].Type)))
                .Select(c =>
                {
                    var label = DisplayNameFor(cols[c].Name, chartMetrics);
                    var fmt = ValueFormat(cols[c], rows, c, label);
                    var vs = rows.Where(r => r != null && r.Count > c && r[c] != null).Select(r => VizDataHelper.ExtractDouble(r[c])).Where(v => !double.IsNaN(v)).ToList();
                    double lo = vs.Count > 0 ? vs.Min() : 0, hi = vs.Count > 0 ? vs.Max() : 0;
                    return new MapMeasure(c, label, lo, hi, FormatCompact(lo, fmt), FormatCompact(hi, fmt));
                }).ToList();
        }

        private static double?[] MapValues(List<object> r, List<MapMeasure> measures) => measures.Select(ms =>
        {
            if (r.Count <= ms.idx || r[ms.idx] == null) return (double?)null;
            var v = VizDataHelper.ExtractDouble(r[ms.idx]);
            return double.IsNaN(v) ? null : ms.max > ms.min ? Math.Round((v - ms.min) / (ms.max - ms.min), 4) : 0.5;
        }).ToArray();

        private static string MapNote(List<ColumnInfo> cols, List<object> r, List<List<object>> rows, ISet<int> skip, Metrics chartMetrics)
        {
            var sb = new StringBuilder();
            for (int c = 0; c < cols.Count; c++)
            {
                if (skip.Contains(c) || CoordCol.IsMatch(cols[c].Name ?? "")) continue;
                string label = DisplayNameFor(cols[c].Name, chartMetrics);
                var rawVal = r.Count > c ? r[c] : null;
                string displayVal = rawVal?.ToString() ?? "-";
                if (cols[c].Kind == "Metric" || IsNumeric(cols[c].Type))
                    displayVal = FormatForTooltip(VizDataHelper.ExtractDouble(rawVal), ValueFormat(cols[c], rows, c, label));
                sb.Append($"<b>{System.Net.WebUtility.HtmlEncode(label)}:</b> {System.Net.WebUtility.HtmlEncode(displayVal)}<br/>");
            }
            return sb.ToString();
        }

        private static ChartComponent MapResult(ExecutedQueryContext ctx, Metrics chartMetrics, Dictionary<string, object> option, string fallbackTitle) => new ChartComponent
        {
            Type = "map",
            Title = ResolveTitle(ctx.QueryResult.Title, fallbackTitle),
            Insight = ctx.Directive?.HeadlineInsight ?? ctx.Description,
            LayoutRole = ctx.LayoutRole ?? "Driver",
            Size = DetermineSize(ctx.LayoutRole),
            ExecutedSql = ctx.QueryResult.ExecutedSql,
            SqlTemplate = ctx.SqlTemplate,
            ExecutionTimeMs = ctx.QueryResult.ExecutionTimeMs,
            UsedMetrics = ctx.Metrics,
            UsedDimensions = ctx.Dimensions,
            ChartMetrics = chartMetrics,
            Option = option
        };

        /// <summary>Geo graph: one curved line per from→to pair (width and colour follow measures), with the endpoints as points.</summary>
        private static ChartComponent BuildFlowMap(ExecutedQueryContext ctx, MapShapeInfo shape)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;
            var chartMetrics = ChartMetricsBuilder.BuildMetrics(ctx);
            var coords = new HashSet<int> { shape.FromLat, shape.FromLon, shape.ToLat, shape.ToLon };
            var names = Enumerable.Range(0, cols.Count).Where(c => !coords.Contains(c) && !CoordCol.IsMatch(cols[c].Name ?? "") && cols[c].Kind != "Metric" && !IsNumeric(cols[c].Type)).ToList();
            int fromName = names.Count > 0 ? names[0] : -1, toName = names.Count > 1 ? names[1] : -1;
            var skip = new HashSet<int>(coords) { fromName, toName };
            var measures = MapMeasures(cols, rows, skip, chartMetrics);
            var flows = new List<object>();
            var ends = new Dictionary<string, (double lat, double lon)>();
            foreach (var r in rows)
            {
                if (r == null) continue;
                double V(int i) => r.Count > i && r[i] != null ? VizDataHelper.ExtractDouble(r[i]) : double.NaN;
                double fa = V(shape.FromLat), fo = V(shape.FromLon), ta = V(shape.ToLat), to = V(shape.ToLon);
                if (new[] { fa, fo, ta, to }.Any(double.IsNaN) || Math.Abs(fa) > 90 || Math.Abs(ta) > 90) continue;
                string fn = fromName >= 0 ? VizDataHelper.ExtractString(r[fromName]) : "From", tn = toName >= 0 ? VizDataHelper.ExtractString(r[toName]) : "To";
                ends.TryAdd(fn, (fa, fo)); ends.TryAdd(tn, (ta, to));
                flows.Add(new
                {
                    id = Guid.NewGuid().ToString(),
                    name = $"{fn} → {tn}",
                    note = MapNote(cols, r, rows, skip, chartMetrics),
                    from = new[] { fa, fo }, to = new[] { ta, to },
                    m = MapValues(r, measures),
                });
            }
            var option = new Dictionary<string, object>
            {
                { "layer", "flows" },
                { "flows", flows },
                { "static", ends.Select(e => (object)new { id = Guid.NewGuid().ToString(), name = e.Key, note = "", endpoint = true, latlon = new[] { e.Value.lat, e.Value.lon } }).ToList() },
                { "measures", measures.Select(ms => new { ms.name, ms.min, ms.max, ms.minLabel, ms.maxLabel }).ToList() }
            };
            return MapResult(ctx, chartMetrics, option, "Flows");
        }

        private static readonly HashSet<string> UsStates = new(StringComparer.OrdinalIgnoreCase)
        {
            "AL","AK","AZ","AR","CA","CO","CT","DE","DC","FL","GA","HI","ID","IL","IN","IA","KS","KY","LA","ME","MD","MA","MI","MN","MS",
            "MO","MT","NE","NV","NH","NJ","NM","NY","NC","ND","OH","OK","OR","PA","RI","SC","SD","TN","TX","UT","VT","VA","WA","WV","WI","WY"
        };

        private static readonly HashSet<string> UsStateNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Alabama","Alaska","Arizona","Arkansas","California","Colorado","Connecticut","Delaware","District of Columbia","Florida","Georgia",
            "Hawaii","Idaho","Illinois","Indiana","Iowa","Kansas","Kentucky","Louisiana","Maine","Maryland","Massachusetts","Michigan","Minnesota",
            "Mississippi","Missouri","Montana","Nebraska","Nevada","New Hampshire","New Jersey","New Mexico","New York","North Carolina",
            "North Dakota","Ohio","Oklahoma","Oregon","Pennsylvania","Rhode Island","South Carolina","South Dakota","Tennessee","Texas","Utah",
            "Vermont","Virginia","Washington","West Virginia","Wisconsin","Wyoming","PR","Puerto Rico"
        };

        /// <summary>Choropleth: one value per state or country; the client shades the region outlines.</summary>
        private static ChartComponent BuildRegionMap(ExecutedQueryContext ctx, MapShapeInfo shape)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;
            var chartMetrics = ChartMetricsBuilder.BuildMetrics(ctx);
            var skip = new HashSet<int> { shape.Region };
            var measures = MapMeasures(cols, rows, skip, chartMetrics);
            var codes = rows.Where(r => r != null && r.Count > shape.Region && r[shape.Region] != null)
                .Select(r => VizDataHelper.ExtractString(r[shape.Region])?.Trim() ?? "").Where(v => v.Length > 0).ToList();
            var colName = cols[shape.Region].Name ?? "";
            // which outlines: a state column of US postal codes -> US states; otherwise countries (ISO codes or names)
            // which outlines: from the column's name first, then from the values themselves
            var level = Regex.IsMatch(colName, "(?i)zip|postal|postcode|zcta") ? "us-zip"
                : Regex.IsMatch(colName, "(?i)county|fips") ? "us-county"
                : (codes.Count > 0 && codes.All(c => UsStates.Contains(c) || UsStateNames.Contains(c))) ? "us-state"
                // states and provinces of any other country (or a mix, e.g. US + Canada): world admin-1 outlines
                : Regex.IsMatch(colName, "(?i)state|province|prefecture|canton|oblast|departement|department") ? "province"
                : "country";
            var regions = rows.Where(r => r != null && r.Count > shape.Region && r[shape.Region] != null).Select(r => (object)new
            {
                id = Guid.NewGuid().ToString(),
                code = VizDataHelper.ExtractString(r[shape.Region])?.Trim(),
                name = VizDataHelper.ExtractString(r[shape.Region])?.Trim(),
                note = MapNote(cols, r, rows, skip, chartMetrics),
                m = MapValues(r, measures),
            }).ToList();
            var option = new Dictionary<string, object>
            {
                { "layer", "regions" },
                { "regionLevel", level },
                // the column the regions come from: a click filters the board by it (drill-down)
                { "dimension", colName },
                { "regions", regions },
                { "static", new List<object>() },
                { "measures", measures.Select(ms => new { ms.name, ms.min, ms.max, ms.minLabel, ms.maxLabel }).ToList() }
            };
            return MapResult(ctx, chartMetrics, option, "Regions");
        }

        // ---- seat map: values per aircraft type and fare class; the client draws each type's cabin layout ----
        private static readonly Regex AircraftCol = new(@"(?i)(aircraft|fleet|equipment|model|airframe|tail)");
        private static readonly Regex FareCol = new(@"(?i)(fare|cabin|class|product)");
        private static readonly Regex NonAdditive = new(@"(?i)(avg|average|mean|median|rate|ratio|pct|percent|per_|_per|factor|share)");

        private static ChartComponent BuildSeatMap(ExecutedQueryContext ctx)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;
            var chartMetrics = ChartMetricsBuilder.BuildMetrics(ctx);
            bool IsValue(int c) => cols[c].Kind == "Metric" || IsNumeric(cols[c].Type);
            int air = cols.FindIndex(c => AircraftCol.IsMatch(c.Name ?? "") && c.Kind != "Metric" && !IsNumeric(c.Type));
            int fare = cols.FindIndex(c => FareCol.IsMatch(c.Name ?? "") && c.Kind != "Metric" && !IsNumeric(c.Type));
            var texts = Enumerable.Range(0, cols.Count).Where(c => !IsValue(c)).ToList();
            if (air < 0) air = texts.FirstOrDefault(c => c != fare, -1);
            if (fare < 0) fare = texts.FirstOrDefault(c => c != air, -1);
            var valueCols = Enumerable.Range(0, cols.Count).Where(c => c != air && c != fare && IsValue(c)).ToList();
            var measures = valueCols.Select(c =>
            {
                var label = DisplayNameFor(cols[c].Name, chartMetrics);
                var fmt = ValueFormat(cols[c], rows, c, label);
                return new { name = label, format = fmt, additive = fmt != "percent" && fmt != "percent100" && !NonAdditive.IsMatch(cols[c].Name ?? "") };
            }).ToList();
            var aircraft = rows.Where(r => r != null)
                .GroupBy(r => air >= 0 && r.Count > air ? VizDataHelper.ExtractString(r[air])?.Trim() ?? "" : "All aircraft")
                .Select(g => (object)new
                {
                    type = g.Key,
                    fares = g.Select(r => new
                    {
                        fare = fare >= 0 && r.Count > fare ? VizDataHelper.ExtractString(r[fare])?.Trim() ?? "" : "All",
                        values = valueCols.Select(c => r.Count > c && r[c] != null ? (double?)VizDataHelper.ExtractDouble(r[c]) : null).ToArray(),
                    }).ToList(),
                }).ToList();
            var option = new Dictionary<string, object> { { "aircraft", aircraft }, { "measures", measures } };
            return new ChartComponent
            {
                Type = "seatmap",
                Title = ResolveTitle(ctx.QueryResult.Title, "Seat map"),
                Insight = ctx.Directive?.HeadlineInsight ?? ctx.Description,
                LayoutRole = ctx.LayoutRole ?? "Driver",
                Size = DetermineSize(ctx.LayoutRole),
                ExecutedSql = ctx.QueryResult.ExecutedSql,
                SqlTemplate = ctx.SqlTemplate,
                ExecutionTimeMs = ctx.QueryResult.ExecutionTimeMs,
                UsedMetrics = ctx.Metrics,
                UsedDimensions = ctx.Dimensions,
                ChartMetrics = chartMetrics,
                Option = option
            };
        }

        private static ChartComponent BuildMapComponent(ExecutedQueryContext ctx)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;
            var map = ctx.Directive?.AxisMapping;

            var shape = MapShape(cols);
            if (shape?.Kind == "flows") return BuildFlowMap(ctx, shape);
            if (shape?.Kind == "regions") return BuildRegionMap(ctx, shape);

            var (latIdx, lonIdx) = ResolveGeoIndices(cols, rows, map);

            int nameIdx = GetColIndex(cols, map?.SeriesColumn);
            if (nameIdx == -1) nameIdx = cols.FindIndex(c => c.Kind == "Dimension");

            var chartMetrics = ChartMetricsBuilder.BuildMetrics(ctx);

            if (latIdx == -1 || lonIdx == -1)
            {
                return BuildComponent(new ExecutedQueryContext
                {
                    QueryResult = ctx.QueryResult,
                    SqlTemplate = ctx.SqlTemplate,
                    Description = ctx.Description,
                    LayoutRole = ctx.LayoutRole,
                    Directive = new VisualDirective { ChartType = "table", HeadlineInsight = "Map data missing coordinates." },
                    VisualPattern = ctx.VisualPattern,
                    Metrics = ctx.Metrics,
                    Dimensions = ctx.Dimensions
                });
            }

            // Bubble map: size and colour follow the first measure (light -> deep blue), so the eye goes to the
            // biggest values; tooltips use business names and formats instead of SQL aliases.
            // a second coordinate column (e.g. a joined airport's latitude) is position, never a value to size by
            bool IsCoordinate(int c) => System.Text.RegularExpressions.Regex.IsMatch(cols[c].Name ?? "", @"(?i)(^|_)(lat|latitude|lon|lng|long|longitude)$");
            int valueIdx = Enumerable.Range(0, cols.Count)
                .FirstOrDefault(c => c != latIdx && c != lonIdx && c != nameIdx && !IsCoordinate(c) && (cols[c].Kind == "Metric" || IsNumeric(cols[c].Type)), -1);
            double vMin = 0, vMax = 0;
            if (valueIdx >= 0)
            {
                var vals = rows.Where(r => r != null && r.Count > valueIdx && r[valueIdx] != null).Select(r => VizDataHelper.ExtractDouble(r[valueIdx])).Where(v => !double.IsNaN(v)).ToList();
                if (vals.Count > 0) { vMin = vals.Min(); vMax = vals.Max(); }
            }
            string[] ramp = { "#bcd7f5", "#8db9ec", "#5d97df", "#3574cf", "#1d4fa8" };
            // every measure's range, so the widget editor can size by one and colour by another (drawn client-side)
            var measureIdx = Enumerable.Range(0, cols.Count)
                .Where(c => c != latIdx && c != lonIdx && c != nameIdx && !IsCoordinate(c) && (cols[c].Kind == "Metric" || IsNumeric(cols[c].Type)))
                .ToList();
            var measures = measureIdx.Select(c =>
            {
                var label = DisplayNameFor(cols[c].Name, chartMetrics);
                var fmt = ValueFormat(cols[c], rows, c, label);
                var vs = rows.Where(r => r != null && r.Count > c && r[c] != null).Select(r => VizDataHelper.ExtractDouble(r[c])).Where(v => !double.IsNaN(v)).ToList();
                double lo = vs.Count > 0 ? vs.Min() : 0, hi = vs.Count > 0 ? vs.Max() : 0;
                return new { idx = c, name = label, min = lo, max = hi, minLabel = FormatCompact(lo, fmt), maxLabel = FormatCompact(hi, fmt) };
            }).ToList();

            var staticList = new List<object>();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r == null || r.Count <= Math.Max(latIdx, lonIdx) || r[latIdx] == null || r[lonIdx] == null) continue;
                var lat = VizDataHelper.ExtractDouble(r[latIdx]);
                var lon = VizDataHelper.ExtractDouble(r[lonIdx]);
                if (double.IsNaN(lat) || double.IsNaN(lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180) continue;

                var sb = new StringBuilder();
                for (int c = 0; c < cols.Count; c++)
                {
                    if (c == latIdx || c == lonIdx || c == nameIdx) continue;
                    string label = DisplayNameFor(cols[c].Name, chartMetrics);
                    var rawVal = r.Count > c ? r[c] : null;
                    string displayVal = rawVal?.ToString() ?? "-";
                    if (cols[c].Kind == "Metric" || IsNumeric(cols[c].Type))
                        displayVal = FormatForTooltip(VizDataHelper.ExtractDouble(rawVal), ValueFormat(cols[c], rows, c, label));
                    sb.Append($"<b>{System.Net.WebUtility.HtmlEncode(label)}:</b> {System.Net.WebUtility.HtmlEncode(displayVal)}<br/>");
                }

                double t = valueIdx >= 0 && vMax > vMin && r.Count > valueIdx ? (VizDataHelper.ExtractDouble(r[valueIdx]) - vMin) / (vMax - vMin) : 0.5;
                if (double.IsNaN(t)) t = 0.5;
                staticList.Add(new
                {
                    id = Guid.NewGuid().ToString(),
                    name = (nameIdx != -1 && r.Count > nameIdx) ? VizDataHelper.ExtractString(r[nameIdx]) : "Location",
                    note = sb.ToString(),
                    color = ramp[(int)Math.Round(t * (ramp.Length - 1))],
                    symbol = "vp:i-[mdi--map-marker]",
                    scale = Math.Round(0.8 + 1.6 * t, 2),
                    // each measure on 0..1 (null when missing), in the order of "measures"
                    m = measures.Select(ms =>
                    {
                        if (r.Count <= ms.idx || r[ms.idx] == null) return (double?)null;
                        var v = VizDataHelper.ExtractDouble(r[ms.idx]);
                        return double.IsNaN(v) ? null : ms.max > ms.min ? Math.Round((v - ms.min) / (ms.max - ms.min), 4) : 0.5;
                    }).ToArray(),
                    latlon = new[] { lat, lon }
                });
            }

            var mapOption = new Dictionary<string, object>
            {
                { "static", staticList },
                { "measures", measures.Select(ms => new { ms.name, ms.min, ms.max, ms.minLabel, ms.maxLabel }).ToList() }
            };

            var mapFallback = (nameIdx != -1 ? cols[nameIdx].Name : null) ?? cols.FirstOrDefault(c => c.Kind == "Dimension")?.Name ?? "Map";
            return new ChartComponent
            {
                Type = "map",
                Title = ResolveTitle(ctx.QueryResult.Title, mapFallback),
                Insight = ctx.Directive?.HeadlineInsight ?? ctx.Description,
                LayoutRole = ctx.LayoutRole ?? "Driver",
                Size = DetermineSize(ctx.LayoutRole),
                ExecutedSql = ctx.QueryResult.ExecutedSql,
                SqlTemplate = ctx.SqlTemplate,
                ExecutionTimeMs = ctx.QueryResult.ExecutionTimeMs,
                UsedMetrics = ctx.Metrics,
                UsedDimensions = ctx.Dimensions,
                ChartMetrics = chartMetrics,
                Option = mapOption
            };
        }

        private static int GetColIndex(List<ColumnInfo> cols, string n) =>
            string.IsNullOrEmpty(n) ? -1 : cols.FindIndex(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase));

        private static object GenerateView(ExecutedQueryContext ctx, string typeStr, Metrics metrics)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;

            // Table uses ChartComponent.Option (BuildTableOption); KPI/Map are handled in BuildComponent before reaching here.
            if (!Enum.TryParse<ChartType>(typeStr, true, out var chartType)) chartType = ChartType.bar;

            var view = new ChartView
            {
                Type = chartType,
                //Encode = BuildEncode(cols, metrics, chartType)
            };

            switch (chartType)
            {
                case ChartType.tree:
                case ChartType.treemap:
                case ChartType.sunburst:
                    view.Tree = BuildTreeData(cols, rows, metrics);
                    view.Dataset = null;
                    break;

                case ChartType.graph:
                    view.Graph = BuildGraphData(cols, rows, metrics);
                    view.Dataset = null;
                    break;

                case ChartType.sankey:
                case ChartType.chord:
                    view.Dataset = BuildNetworkDataset(cols, rows, metrics);
                    break;

                case ChartType.boxplot:
                    view.Dataset = BuildBoxplotDataset(cols, rows, metrics);
                    // Boxplot has fixed encoding generated in dataset build
                    //view.Encode = new ChartEncode { X = new List<object> { 0 }, Y = new List<object> { 1, 2, 3, 4, 5 }, Tooltip = new List<object> { 0, 1, 2, 3, 4, 5 } };
                    break;

                case ChartType.candle:
                    view.Dataset = BuildCandlestickDataset(cols, rows, metrics);
                    // Candle has fixed encoding generated in dataset build
                   // view.Encode = new ChartEncode { X = new List<object> { 0 }, Y = new List<object> { 1, 2, 3, 4 }, Tooltip = new List<object> { 0, 1, 2, 3, 4 } };
                    break;

                default:
                    view.Dataset = ShapeForChart(PlotOnly(WithSum(BuildStandardDataset(cols, rows, metrics), ctx.Directive?.PlotSum), ctx.Directive?.PlotOnly), chartType.ToString());
                    break;
            }

            // the rows the question is about (the worst / best / top N) stand out; the rest are context
            if (ctx.Directive?.Emphasis is > 0 && view.Dataset?.Dimensions?.Count == 2 && (view.Dataset.Source?.Count ?? 0) > ctx.Directive.Emphasis)
                view.Emphasis = ctx.Directive.Emphasis;

            // a missing category reads as "Unspecified", never as a blank legend entry or slice
            if (view.Dataset?.Source != null && view.Dataset.Dimensions?.Count > 0 && view.Dataset.Dimensions[0].Type != "number")
                foreach (var row in view.Dataset.Source)
                    if (row.Count > 0 && (row[0] == null || string.IsNullOrWhiteSpace(row[0]?.ToString())))
                        row[0] = "Unspecified";

            return view;
        }

        /// <summary>
        /// Business-readable shapes for category/time charts:
        /// - long data (x, category, value) is pivoted to one series per category (top 8, the rest as "Other"),
        ///   instead of plotting the category column as if it were a series;
        /// - a bar chart over more than 20 categories keeps the 15 largest, instead of hundreds of slivers.
        /// </summary>
        /// <summary>
        /// The comparison runs the KPI's metric formula as written (a 0-1 ratio), but the KPI's own query may have
        /// scaled it (x100 for a percentage). Put the comparison on the headline value's scale so "Last 30 days"
        /// and the change are read in the same units as the number above them.
        /// </summary>
        /// <summary>
        /// A rate's "vs previous 30 days" must be a rate too: a comparison outside the headline's scale (a count of
        /// 4,532 under a 0.95 share) measures something else and is dropped rather than shown as "453200%".
        /// </summary>
        public static KpiComparison? ComparableTo(KpiComparison? cmp, string format)
        {
            if (cmp?.Current == null || cmp.Previous == null) return cmp;
            var limit = format == "percent" ? 1.5 : format == "percent100" ? 150 : double.MaxValue;
            return Math.Abs(cmp.Current.Value) > limit || Math.Abs(cmp.Previous.Value) > limit ? null : cmp;
        }

        /// <summary>
        /// Power-of-ten alignment applies to rates only. A count or sum that happens to be 100x the last-30-days
        /// window (an all-time total) is normal and must keep its own scale.
        /// </summary>
        public static KpiComparison AlignComparison(KpiComparison cmp, double headline, string format) =>
            format != null && format.StartsWith("percent", StringComparison.Ordinal) ? AlignComparison(cmp, headline) : cmp;

        public static KpiComparison AlignComparison(KpiComparison cmp, double headline)
        {
            if (cmp?.Current == null || cmp.Previous == null || double.IsNaN(headline)) return cmp;
            var reference = Math.Max(Math.Abs(cmp.Current.Value), Math.Abs(cmp.Previous.Value));
            if (reference == 0) return cmp;
            var ratio = Math.Abs(headline) / reference;
            // the same quantity off by a clean power of ten (x100 for %, /100 the other way)
            foreach (var f in new[] { 100.0, 0.01 })
                if (ratio > f * 0.5 && ratio < f * 2)
                    return new KpiComparison
                    {
                        Current = cmp.Current * f,
                        Previous = cmp.Previous * f,
                        Days = cmp.Days,
                        BetterWhen = cmp.BetterWhen,
                        AsOf = cmp.AsOf,
                    };
            return cmp;
        }

        internal static ChartDataset ShapeForChart(ChartDataset ds, string chartType)
        {
            if (ds?.Dimensions == null || ds.Dimensions.Count < 2 || ds.Source == null || ds.Source.Count == 0) return ds;
            // (category, month, value): months go along the axis and categories become the series, not the reverse
            if (ds.Dimensions[0].Type != "time")
            {
                var timeIdx = ds.Dimensions.FindIndex(1, d => d.Type == "time");
                if (timeIdx > 0)
                {
                    var order = new[] { timeIdx }.Concat(Enumerable.Range(0, ds.Dimensions.Count).Where(i => i != timeIdx)).ToList();
                    ds = new ChartDataset
                    {
                        Dimensions = order.Select(i => ds.Dimensions[i]).ToList(),
                        Source = ds.Source.Select(r => order.Select(i => i < r.Count ? r[i] : null).ToList()).ToList(),
                    };
                }
            }
            // weekday names read Monday to Sunday, not alphabetically
            var dayIdx = Enumerable.Range(0, ds.Dimensions.Count).FirstOrDefault(i => ds.Dimensions[i].Type != "number" && ds.Source.Count > 0
                && ds.Source.All(r => r.Count > i && WeekdayRank(r[i]?.ToString()) >= 0), -1);
            if (dayIdx >= 0)
                ds.Source = ds.Source.OrderBy(r => WeekdayRank(r[dayIdx]?.ToString()))
                    .ThenBy(r => dayIdx == 0 && r.Count > 1 ? r[1]?.ToString() : null, StringComparer.Ordinal).ToList();
            // a time axis reads left to right in date order, whatever order the query returned (a trend
            // written as a ranking comes back largest first)
            if (ds.Dimensions[0].Type == "time")
                ds.Source = ds.Source.OrderBy(r => r.Count > 0 ? r[0]?.ToString() : null, StringComparer.Ordinal).ToList();
            var type = (chartType ?? "").ToLowerInvariant();
            if (type is not ("line" or "area" or "bar" or "combo")) return ds;

            var valueIdx = Enumerable.Range(1, ds.Dimensions.Count - 1).Where(i => ds.Dimensions[i].Type == "number").ToList();
            var categoryIdx = Enumerable.Range(1, ds.Dimensions.Count - 1).Where(i => ds.Dimensions[i].Type != "number").ToList();

            if (categoryIdx.Count >= 1 && valueIdx.Count >= 1)
            {
                // Long data repeats each x once per category (month x reason): pivot it into one series per category.
                // A label that comes with each x (airport code next to airport name) is not a category: drop it.
                var xs = ds.Source.Select(r => r.Count > 0 ? r[0]?.ToString() : null).ToList();
                var repeated = xs.Count > xs.Distinct().Count();
                if (repeated && categoryIdx.Count == 1)
                    ds = Pivot(ds, categoryIdx[0], valueIdx[0]);
                else
                {
                    var keep = new[] { 0 }.Concat(valueIdx).ToList();
                    ds = new ChartDataset
                    {
                        Dimensions = keep.Select(i => ds.Dimensions[i]).ToList(),
                        Source = ds.Source.Select(r => keep.Select(i => i < r.Count ? r[i] : null).ToList()).ToList(),
                    };
                }
            }

            // a ranking of categories reads largest first (top 15 of a long one); ordered categories (hour, month,
            // age band, grade) keep their own order
            if (type == "bar" && ds.Dimensions[0].Type != "time" && ds.Dimensions.Count > 1 && ds.Source.Count > 1
                && (ds.Source.Count > 20 || !OrderedCategory.IsMatch(ds.Dimensions[0].Name ?? "")))
            {
                var first = 1;
                var sorted = ds.Source
                    .OrderByDescending(r => r.Count > first && r[first] != null ? VizDataHelper.ExtractDouble(r[first]) : double.MinValue);
                ds.Source = (ds.Source.Count > 20 ? sorted.Take(15) : sorted).ToList();
            }
            return ds;
        }

        private static readonly System.Text.RegularExpressions.Regex OrderedCategory = new(
            @"(^|_|\s)(hour|hr|month|mon|weekday|day|dow|week|quarter|qtr|year|yr|band|bucket|range|bin|tier|grade|level|stage|step|age|decile|quartile|percentile|rank)(_|\s|$|s$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static ChartDataset Pivot(ChartDataset ds, int catIdx, int valIdx)
        {
            // six named series at most (every palette has six slots that read apart side by side); the rest is "Other"
            const int top = 6;
            string Key(object o) => o?.ToString() ?? "Unspecified";
            double Val(List<object> r) => r.Count > valIdx && r[valIdx] != null ? VizDataHelper.ExtractDouble(r[valIdx]) : 0;

            var totals = ds.Source.GroupBy(r => Key(r.Count > catIdx ? r[catIdx] : null))
                .Select(g => (Cat: g.Key, Total: g.Sum(Val)))
                .OrderByDescending(x => x.Total).ToList();
            var kept = totals.Take(top).Select(x => x.Cat).ToList();
            var valueDim = ds.Dimensions[valIdx];
            // rates and percentages can't be added up, so extra categories are dropped rather than summed into "Other"
            var additive = !(valueDim.Format ?? "").StartsWith("percent");
            var hasOther = additive && totals.Count > top;
            var series = hasOther ? kept.Append("Other").ToList() : kept;

            var xs = new List<object>();
            var cells = new Dictionary<string, Dictionary<string, double>>();
            foreach (var r in ds.Source)
            {
                var x = r.Count > 0 ? r[0] : null;
                var xk = Key(x);
                if (!cells.ContainsKey(xk)) { cells[xk] = new(); xs.Add(x); }
                var c = Key(r.Count > catIdx ? r[catIdx] : null);
                var col = kept.Contains(c) ? c : hasOther ? "Other" : null;
                if (col == null) continue;
                cells[xk][col] = cells[xk].GetValueOrDefault(col) + Val(r);
            }
            return new ChartDataset
            {
                Dimensions = new List<ChartDimension> { ds.Dimensions[0] }
                    .Concat(series.Select(sname => new ChartDimension { Name = sname, DisplayName = Readable(sname), Type = "number", Format = valueDim.Format }))
                    .ToList(),
                Source = xs.Select(x => new List<object> { x }
                        // a missing cell is a gap, not a zero, for rates (a 0% dive that never happened); amounts are 0
                        .Concat(series.Select(sname => cells[Key(x)].TryGetValue(sname, out var v) ? (object)v : additive ? 0d : null!))
                        .ToList())
                    .ToList(),
            };
        }

        // --- Business names & value formats (legends, tooltips, KPI values) ---

        internal static string FormatForTooltip(double v, string format) =>
            double.IsNaN(v) ? "-" :
            format == "percent" ? (v * 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%" :
            format == "percent100" ? v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%" :
            format == "currency" ? "$" + v.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture) :
            Math.Abs(v) >= 100 ? v.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture) : v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Business name for a result column: the planned metric/dimension name whose alias produced it.</summary>
        internal static string DisplayNameFor(string column, Metrics metrics)
        {
            if (string.IsNullOrEmpty(column)) return column;
            var all = new[] { metrics?.Single, metrics?.X, metrics?.Y }.Where(l => l != null).SelectMany(l => l);
            var hit = all.FirstOrDefault(m => m != null && !string.IsNullOrWhiteSpace(m.Name) &&
                (string.Equals(m.SqlAlias, column, StringComparison.OrdinalIgnoreCase) || string.Equals(m.Id, column, StringComparison.OrdinalIgnoreCase)));
            if (hit != null) return hit.Name;
            var t = Regex.Replace(column.Replace('_', ' '), "([a-z])([A-Z])", "$1 $2").Trim();
            return t.Length == 0 ? column : char.ToUpperInvariant(t[0]) + t[1..];
        }

        private static readonly Regex MoneyWords = new(@"\b(revenue|sales|cost|costs|price|fare|fares|spend|profit|income|amount|margin usd|gmv)\b", RegexOptions.IgnoreCase);
        private static readonly Regex CountWords = new(@"\b(count|number|num|qty|quantity|bookings|passengers|per)\b", RegexOptions.IgnoreCase);

        /// <summary>Short label for a legend end: $6.7M, 45.2K, 12.5%.</summary>
        internal static string FormatCompact(double v, string format)
        {
            if (double.IsNaN(v)) return "-";
            if (format is "percent" or "percent100") return FormatForTooltip(v, format);
            var a = Math.Abs(v);
            var (n, unit) = a >= 1e9 ? (v / 1e9, "B") : a >= 1e6 ? (v / 1e6, "M") : a >= 1e4 ? (v / 1e3, "K") : (v, "");
            var text = unit == "" ? (a >= 100 ? n.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture) : n.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
                                  : n.ToString(Math.Abs(n) >= 100 ? "0" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + unit;
            return (format == "currency" ? "$" : "") + text;
        }

        private static readonly Regex RatioWords = new(@"\b(rate|share|percent|pct|ratio|performance|factor|compliance|utili[sz]ation|otp)\b|%", RegexOptions.IgnoreCase);

        /// <summary>
        /// How a numeric column should read: a ratio-named measure whose values sit in 0..1 is a percentage
        /// (0.8 -> 80%), one already in 0..100 is "percent100"; currency by column format; otherwise a number.
        /// </summary>
        internal static string ValueFormat(ColumnInfo col, List<List<object>> rows, int idx, string displayName = null)
        {
            var currency = string.Equals(col?.Format, "Currency", StringComparison.OrdinalIgnoreCase)
                           || (string.IsNullOrEmpty(col?.Format) && MoneyWords.IsMatch(((col?.Name ?? "") + " " + (displayName ?? "")).Replace('_', ' '))
                               && !CountWords.IsMatch(((col?.Name ?? "") + " " + (displayName ?? "")).Replace('_', ' ')));
            var named = string.Equals(col?.Format, "Percent", StringComparison.OrdinalIgnoreCase)
                        || RatioWords.IsMatch((col?.Name ?? "").Replace('_', ' ')) || RatioWords.IsMatch(displayName ?? "");
            // "ancillary share of revenue" is a share, not money: a ratio word wins over a currency guess from "revenue"
            if (!named || rows == null || rows.Count == 0) return currency ? "currency" : "number";
            double max = 0; bool any = false;
            foreach (var r in rows.Take(500))
            {
                if (idx >= r.Count || r[idx] == null) continue;
                var v = VizDataHelper.ExtractDouble(r[idx]);
                if (double.IsNaN(v)) continue;
                any = true; max = Math.Max(max, Math.Abs(v));
            }
            if (!any) return currency ? "currency" : "number";
            return max <= 1.0001 ? "percent" : max <= 100.0001 && !currency ? "percent100" : currency ? "currency" : "number";
        }

        // --- Data Builders ---

        /// <summary>
        /// Adds the sum of value columns as one more measure ("Flight disruptions" = cancelled + delayed arrivals per row),
        /// so the chart can plot what the headline and tiles count. Unchanged when a column is missing.
        /// </summary>
        public static ChartDataset WithSum(ChartDataset dataset, (string Name, List<string> Columns)? sum)
        {
            if (sum is not { } s || s.Columns == null || s.Columns.Count < 2 || string.IsNullOrWhiteSpace(s.Name)) return dataset;
            var idx = s.Columns.Select(c => dataset.Dimensions.FindIndex(d => string.Equals(d.Name, c, StringComparison.OrdinalIgnoreCase))).ToList();
            if (idx.Any(i => i < 0) || dataset.Dimensions.Any(d => string.Equals(d.Name, s.Name, StringComparison.OrdinalIgnoreCase))) return dataset;
            dataset.Dimensions.Add(new ChartDimension { Name = s.Name, DisplayName = s.Name, Type = "number", Format = dataset.Dimensions[idx[0]].Format });
            foreach (var row in dataset.Source)
            {
                double total = 0;
                foreach (var i in idx)
                {
                    if (i >= row.Count || row[i] == null) continue;
                    try { total += Convert.ToDouble(row[i], CultureInfo.InvariantCulture); } catch { /* not a number: adds nothing */ }
                }
                row.Add(total);
            }
            return dataset;
        }

        /// <summary>Keep the category columns and only the listed value columns (a rate without its own counts).</summary>
        private static ChartDataset PlotOnly(ChartDataset dataset, List<string>? keep)
        {
            if (keep == null || keep.Count == 0) return dataset;
            var idx = dataset.Dimensions
                .Select((d, i) => (d, i))
                .Where(x => x.d.Type != "number" || keep.Contains(x.d.Name, StringComparer.OrdinalIgnoreCase))
                .Select(x => x.i)
                .ToList();
            if (idx.Count == dataset.Dimensions.Count || !idx.Any(i => dataset.Dimensions[i].Type == "number")) return dataset;
            var shaped = new ChartDataset();
            shaped.Dimensions.AddRange(idx.Select(i => dataset.Dimensions[i]));
            foreach (var row in dataset.Source) shaped.Source.Add(idx.Select(i => i < row.Count ? row[i] : null).ToList());
            return shaped;
        }

        private static ChartDataset BuildStandardDataset(List<ColumnInfo> cols, List<List<object>> rows, Metrics metrics)
        {
            var dataset = new ChartDataset();

            // 1. Define Dimensions (Schema) using Data Inference
            for (int i = 0; i < cols.Count; i++)
            {
                string cType;

                if (rows != null && rows.Count > 0)
                {
                    // Use actual data to infer type
                    cType = ColumnClassifier.OrdinalName.IsMatch(cols[i].Name ?? "") ? "ordinal" : InferDimensionType(rows, i);
                }
                else
                {
                    // Fallback to metadata if no rows exist
                    var c = cols[i];
                    if (c.Kind == "Metric" || IsNumeric(c.Type)) cType = "number";
                    else if (c.Kind == "Time" || IsTimeType(c.Type)) cType = "time";
                    else cType = "ordinal";
                }

                dataset.Dimensions.Add(new ChartDimension
                {
                    Name = cols[i].Name,
                    Type = cType,
                    DisplayName = DisplayNameFor(cols[i].Name, metrics),
                    Format = cType == "number" ? ValueFormat(cols[i], rows, i, DisplayNameFor(cols[i].Name, metrics)) : null,
                });
            }

            // 2. Populate Data using ParseValue
            foreach (var r in rows)
            {
                var rowData = new List<object>();
                for (int i = 0; i < cols.Count; i++)
                {
                    if (i >= r.Count) rowData.Add(null);
                    else rowData.Add(ParseValue(r[i]));
                }
                dataset.Source.Add(rowData);
            }
            return dataset;
        }

        private static List<ChartTreeItem> BuildTreeData(List<ColumnInfo> cols, List<List<object>> rows, Metrics metrics)
        {
            var dimIds = new HashSet<string>(metrics.X?.Select(x => x.Id) ?? new List<string>());
            if (metrics.Single != null) dimIds.UnionWith(metrics.Single.Where(x => x.Flag == "dimension").Select(x => x.Id));

            var dimIndices = dimIds.Select(id => cols.FindIndex(c => c.Name == id)).Where(i => i != -1).ToList();
            if (!dimIndices.Any()) dimIndices = cols.Select((c, i) => new { c, i }).Where(x => x.c.Kind == "Dimension").Select(x => x.i).ToList();

            int vIdx = cols.FindIndex(c => c.Name == metrics.Y?.FirstOrDefault()?.Id);
            if (vIdx == -1) vIdx = cols.FindIndex(c => c.Kind == "Metric");

            var rootChildren = new List<ChartTreeItem>();

            foreach (var r in rows)
            {
                if (r == null || r.Count <= vIdx) continue;
                double val = VizDataHelper.ExtractDouble(r[vIdx]);

                List<ChartTreeItem> currentLevel = rootChildren;

                foreach (var dIdx in dimIndices)
                {
                    string key = VizDataHelper.ExtractString(r[dIdx]);
                    if (string.IsNullOrEmpty(key)) key = "Unknown";

                    var child = currentLevel.FirstOrDefault(c => c.Name == key);
                    if (child == null)
                    {
                        child = new ChartTreeItem { Name = key, Value = 0, Children = new List<ChartTreeItem>() };
                        currentLevel.Add(child);
                    }
                    child.Value += val;
                    currentLevel = child.Children;
                }
            }
            return rootChildren;
        }

        /// <summary>
        /// A readable flow: the 12 nodes that carry the most (as source or target); the rest become "Other", links
        /// between the same pair are summed, and a node's link to itself (Other to Other) is dropped.
        /// </summary>
        private static readonly string[] Days = { "mon", "tue", "wed", "thu", "fri", "sat", "sun" };

        /// <summary>0 for Monday ... 6 for Sunday ("Mon", "Monday", "1 Mon"); -1 when the value isn't a weekday.</summary>
        internal static int WeekdayRank(string? value)
        {
            var v = (value ?? "").Trim().ToLowerInvariant();
            v = Regex.Replace(v, @"^\d+\s+", "");
            if (v.Length < 3) return -1;
            var i = Array.IndexOf(Days, v[..3]);
            return i >= 0 && (v.Length == 3 || CultureInfo.InvariantCulture.DateTimeFormat.DayNames.Any(d => d.Equals(v, StringComparison.OrdinalIgnoreCase))) ? i : -1;
        }

        internal static List<List<object>> FoldFlows(List<List<object>> rows, int srcIdx, int tgtIdx, int valIdx, int keep = 12)
        {
            if (rows == null || srcIdx < 0 || tgtIdx < 0) return rows ?? new();
            double V(List<object> r) => valIdx >= 0 && valIdx < r.Count ? VizDataHelper.ExtractDouble(r[valIdx]) : 1;
            string S(List<object> r, int i) => i < r.Count ? VizDataHelper.ExtractString(r[i]) ?? "" : "";
            var totals = new Dictionary<string, double>();
            foreach (var r in rows.Where(r => r != null))
                foreach (var n in new[] { S(r, srcIdx), S(r, tgtIdx) }) totals[n] = totals.GetValueOrDefault(n) + V(r);
            if (totals.Count <= keep) return rows;
            var kept = totals.OrderByDescending(kv => kv.Value).Take(keep).Select(kv => kv.Key).ToHashSet();
            string Map(string n) => kept.Contains(n) ? n : "Other";
            var width = Math.Max(Math.Max(srcIdx, tgtIdx), valIdx) + 1;
            return rows.Where(r => r != null)
                .GroupBy(r => (s: Map(S(r, srcIdx)), t: Map(S(r, tgtIdx))))
                .Where(g => g.Key.s != g.Key.t)
                .Select(g =>
                {
                    var row = Enumerable.Repeat<object>(null!, width).ToList();
                    row[srcIdx] = g.Key.s; row[tgtIdx] = g.Key.t;
                    if (valIdx >= 0) row[valIdx] = g.Sum(V);
                    return row;
                }).ToList();
        }

        private static ChartGraph BuildGraphData(List<ColumnInfo> cols, List<List<object>> rows, Metrics metrics)
        {
            int srcIdx = cols.FindIndex(c => c.Name == metrics.X?.FirstOrDefault()?.Name);
            int tgtIdx = cols.FindIndex(c => c.Name == metrics.Single?.FirstOrDefault()?.Name);
            int valIdx = cols.FindIndex(c => c.Name == metrics.Y?.FirstOrDefault()?.Name);

            if (srcIdx == -1) srcIdx = 0;
            if (tgtIdx == -1) tgtIdx = 1;
            if (valIdx == -1) valIdx = cols.FindIndex(c => c.Kind == "Metric");

            rows = FoldFlows(rows, srcIdx, tgtIdx, valIdx);
            var nodesMap = new Dictionary<string, GraphNode>();
            var links = new List<GraphLink>();
            var categories = new HashSet<string> { "Node" };

            foreach (var r in rows)
            {
                if (r == null) continue;
                string s = VizDataHelper.ExtractString(r[srcIdx]);
                string t = VizDataHelper.ExtractString(r[tgtIdx]);
                double v = valIdx != -1 ? VizDataHelper.ExtractDouble(r[valIdx]) : 1;

                if (!nodesMap.ContainsKey(s)) nodesMap[s] = new GraphNode { Id = s, Name = s, Value = 0, Category = 0 };
                if (!nodesMap.ContainsKey(t)) nodesMap[t] = new GraphNode { Id = t, Name = t, Value = 0, Category = 0 };

                nodesMap[s].Value += v;
                nodesMap[t].Value += v;
                links.Add(new GraphLink { Source = s, Target = t });
            }

            return new ChartGraph
            {
                Nodes = nodesMap.Values.ToList(),
                Links = links,
                Categories = categories.Select(c => new GraphCategory { Name = c }).ToList()
            };
        }

        private static ChartDataset BuildNetworkDataset(List<ColumnInfo> cols, List<List<object>> rows, Metrics metrics)
        {
            // Identify Columns
            int srcIdx = cols.FindIndex(c => c.Name == metrics.X?.FirstOrDefault()?.Name);
            int tgtIdx = cols.FindIndex(c => c.Name == metrics.Single?.FirstOrDefault()?.Name);
            int valIdx = cols.FindIndex(c => c.Name == metrics.Y?.FirstOrDefault()?.Name);

            if (srcIdx == -1) srcIdx = 0;
            if (tgtIdx == -1) tgtIdx = 1;
            if (valIdx == -1) valIdx = cols.FindIndex(c => c.Kind == "Metric");
            rows = FoldFlows(rows, srcIdx, tgtIdx, valIdx);
            if (valIdx == -1) valIdx = cols.FindIndex(c => c.Kind == "Metric");

            var dataset = new ChartDataset();
            var distinctNodes = new HashSet<string>();
            var orderedNodes = new List<string>();

            // Adjacency list for cycle detection: Source -> { Targets }
            var graphMap = new Dictionary<string, HashSet<string>>();

            foreach (var r in rows)
            {
                if (r == null) continue;

                string source = VizDataHelper.ExtractString(r[srcIdx]);
                string target = VizDataHelper.ExtractString(r[tgtIdx]);
                double val = valIdx != -1 ? VizDataHelper.ExtractDouble(r[valIdx]) : 1;

                // 1. Basic Validation
                if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(target) || source == target)
                    continue; // Skip empty or self-loops

                // 2. Cycle Detection: Check if Target connects back to Source
                if (IsReachable(graphMap, target, source))
                    continue; // Cycle detected, skip this link

                // 3. Update Graph & Dataset
                if (!graphMap.ContainsKey(source)) graphMap[source] = new HashSet<string>();
                graphMap[source].Add(target);

                if (distinctNodes.Add(source)) orderedNodes.Add(source);
                if (distinctNodes.Add(target)) orderedNodes.Add(target);

                dataset.Source.Add(new List<object> { source, target, val });
            }

            // 4. Populate Dimensions
            foreach (var node in orderedNodes)
            {
                dataset.Dimensions.Add(new ChartDimension { Name = node });
            }

            return dataset;
        }

        // DFS to check if 'end' is reachable from 'start'
        private static bool IsReachable(Dictionary<string, HashSet<string>> graph, string start, string end)
        {
            if (start == end) return true;
            if (!graph.ContainsKey(start)) return false;

            var stack = new Stack<string>(graph[start]);
            var visited = new HashSet<string>();

            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node == end) return true;

                if (visited.Add(node) && graph.ContainsKey(node))
                {
                    foreach (var child in graph[node])
                        stack.Push(child);
                }
            }
            return false;
        }
        private static ChartDataset BuildBoxplotDataset(List<ColumnInfo> cols, List<List<object>> rows, Metrics metrics)
        {
            var dataset = new ChartDataset();
            string catId = metrics.X?.FirstOrDefault()?.Id;
            string valId = metrics.Y?.FirstOrDefault()?.Id;

            int catIdx = cols.FindIndex(c => c.Name == catId);
            int valIdx = cols.FindIndex(c => c.Name == valId);
            if (catIdx == -1) catIdx = cols.FindIndex(c => c.Kind == "Dimension");
            if (valIdx == -1) valIdx = cols.FindIndex(c => c.Kind == "Metric");

            if (catIdx != -1) dataset.Dimensions.Add(new ChartDimension { Name = cols[catIdx].Name, Type = "ordinal" });

            var groups = new Dictionary<string, List<double>>();
            foreach (var r in rows)
            {
                if (r == null || r.Count <= Math.Max(catIdx, valIdx)) continue;
                string key = VizDataHelper.ExtractString(r[catIdx]);
                double val = VizDataHelper.ExtractDouble(r[valIdx]);
                if (!groups.ContainsKey(key)) groups[key] = new List<double>();
                groups[key].Add(val);
            }

            foreach (var kvp in groups)
            {
                var sorted = kvp.Value.OrderBy(x => x).ToList();
                dataset.Source.Add(new List<object>
                {
                    kvp.Key,
                    sorted.First(),
                    GetPercentile(sorted, 0.25),
                    GetPercentile(sorted, 0.50),
                    GetPercentile(sorted, 0.75),
                    sorted.Last()
                });
            }
            return dataset;
        }

        private static ChartDataset BuildCandlestickDataset(List<ColumnInfo> cols, List<List<object>> rows, Metrics metrics)
        {
            var dataset = new ChartDataset();
            var dateCol = metrics.X?.FirstOrDefault();
            int dateIdx = cols.FindIndex(c => c.Name == dateCol?.Id);
            if (dateIdx == -1) dateIdx = cols.FindIndex(c => c.Kind == "Time");

            var measureIndices = metrics.Y?.Select(m => cols.FindIndex(c => c.Name == m.Id)).ToList() ?? new List<int>();

            if (dateIdx != -1) dataset.Dimensions.Add(new ChartDimension { Name = cols[dateIdx].Name, Type = "ordinal" });

            foreach (var r in rows)
            {
                if (r == null) continue;
                var newRow = new List<object> { VizDataHelper.ExtractString(r[dateIdx]) };
                foreach (var idx in measureIndices) if (idx != -1) newRow.Add(VizDataHelper.ExtractDouble(r[idx]));
                dataset.Source.Add(newRow);
            }
            return dataset;
        }

        // --- Core Helpers ---

        private static ChartEncode BuildEncode(List<ColumnInfo> cols, Metrics metrics, ChartType type)
        {
            var encode = new ChartEncode();
            int GetIdx(string name) => cols.FindIndex(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

            var xIndices = metrics.X?.Select(m => GetIdx(m.Name)).Where(i => i != -1).Cast<object>().ToList();
            var yIndices = metrics.Y?.Select(m => GetIdx(m.Name)).Where(i => i != -1).Cast<object>().ToList();
            var sIndices = metrics.Single?.Select(m => GetIdx(m.Name)).Where(i => i != -1).Cast<object>().ToList();

            switch (type)
            {
                case ChartType.pie:
                case ChartType.donut:
                    encode.ItemName = xIndices;
                    encode.Value = sIndices?.FirstOrDefault() ?? yIndices?.FirstOrDefault();
                    break;
                case ChartType.scatter:
                case ChartType.bubble:
                    encode.X = xIndices;
                    encode.Y = yIndices;
                    if (sIndices?.Any() == true) encode.Value = sIndices.First();
                    break;
                case ChartType.heatmap:
                    encode.X = xIndices as List<object>;
                    encode.Y = yIndices as List<object>;
                    encode.Value = sIndices?.FirstOrDefault();
                    break;
                default:
                    encode.X = xIndices;
                    encode.Y = yIndices;
                    if (sIndices?.Any() == true) encode.Angle = sIndices;
                    break;
            }
            encode.Tooltip = Enumerable.Range(0, cols.Count).Cast<object>().ToList();
            return encode;
        }

        private static string DetermineChartType(ExecutedQueryContext ctx)
        {
            if (!string.IsNullOrEmpty(ctx.Directive?.ChartType)) return ctx.Directive.ChartType.ToLowerInvariant();
            if (!string.IsNullOrEmpty(ctx.QueryResult.RecommendedChartType)) return ctx.QueryResult.RecommendedChartType.ToLowerInvariant();
            return "table";
        }
        private static string DetermineSize(string role) => role == "Hero" ? "small" : role == "Driver" ? "medium" : "large";

        private static readonly HashSet<string> NumericTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "tinyint", "smallint", "mediumint", "int", "integer", "bigint", "smallserial", "serial", "bigserial",
            "decimal", "dec", "numeric", "number", "float", "float4", "float8", "double", "double precision", "real",
            "money", "smallmoney", "bit", "byte", "short", "long", "byteint"
        };
        private static bool IsNumeric(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return false;
            var normalized = type.Trim().ToLowerInvariant().Split('(')[0].Trim().Replace(" unsigned", "");
            return NumericTypes.Contains(normalized);
        }

        private static readonly HashSet<string> TimeTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "date", "time", "datetime", "timestamp", "timestamp without time zone", "timestamp with time zone",
            "time without time zone", "time with time zone", "timestamptz", "datetime2", "smalldatetime",
            "datetimeoffset", "timestamp_ntz", "timestamp_ltz", "timestamp_tz", "year"
        };
        private static bool IsTimeType(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return false;
            return TimeTypes.Contains(type.Trim().ToLowerInvariant().Split('(')[0].Trim());
        }

        private static double GetPercentile(List<double> s, double p) => s.Count == 0 ? 0 : s[(int)Math.Max(0, Math.Ceiling(p * s.Count) - 1)];

        // --- Type Inference Logic ---

        public enum DetectedValueType { Number, Time, String }

        /// <summary>
        /// A date or timestamp: it parses AND has a date part (a 4-digit year or a month name). A time of day such as
        /// "14:29:00" parses too, but as today's date, so it stays text.
        /// </summary>
        public static bool LooksLikeDate(string? s) =>
            !string.IsNullOrWhiteSpace(s)
            && System.Text.RegularExpressions.Regex.IsMatch(s, @"\d{4}|\b(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out _);

        public static DetectedValueType DetectValueType(object value)
        {
            if (value == null) return DetectedValueType.String;
            if (value is int or long or short or decimal or double or float) return DetectedValueType.Number;
            if (value is DateTime) return DetectedValueType.Time;
            var s = value.ToString()?.Trim();
            if (string.IsNullOrEmpty(s)) return DetectedValueType.String;
            if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out _)) return DetectedValueType.Number;
            if (LooksLikeDate(s)) return DetectedValueType.Time;
            return DetectedValueType.String;
        }

        public static object ParseValue(object value)
        {
            if (value == null) return null;
            if (value is int or long or short or decimal or double or float) return Convert.ToDouble(value);
            if (value is DateTime dt) return (dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : dt).ToString("yyyy-MM-dd");
            var s = value.ToString()?.Trim();
            if (string.IsNullOrEmpty(s)) return null;
            if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var num)) return num;
            if (LooksLikeDate(s) && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)) return time.ToString("yyyy-MM-dd");
            return s;
        }

        public static string InferDimensionType(List<List<object>> rows, int columnIndex)
        {
            int numberCount = 0, timeCount = 0, stringCount = 0;
            foreach (var r in rows)
            {
                if (r == null || r.Count <= columnIndex) continue;
                switch (DetectValueType(r[columnIndex]))
                {
                    case DetectedValueType.Number: numberCount++; break;
                    case DetectedValueType.Time: timeCount++; break;
                    default: stringCount++; break;
                }
            }
            if (timeCount > numberCount && timeCount > stringCount) return "time";
            if (numberCount > stringCount) return "number";
            return "ordinal";
        }
    }
}
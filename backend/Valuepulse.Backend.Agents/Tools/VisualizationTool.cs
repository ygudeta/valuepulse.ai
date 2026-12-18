using OpenAI.Responses;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;
using static Valuepulse.Backend.Agents.Tools.Helpers.VizDataHelper;

namespace Valuepulse.Backend.Agents.Tools
{
    public class VisualizationTool : ITool
    {
        public string Name => "visualization_tool";
        public string Description => "Transforms query results into final JSON structures. Supports Intelligence Directives and Legacy flows.";
        public string GetParametersSchema() => @"{ ""query_contexts"": ""(New) ExecutedQueryContext list."", ""query_results"": ""(Legacy) QueryModel list."" }";

        public class VizResult
        {
            public Dictionary<string, object>Option { get; set; } = new();
            public List<SeriesItem> Series { get; set; } = new();
        }

        //public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        //{
        //    var chartComponents = new List<ChartComponent>();

        //    // 1. NEW FLOW
        //    if (parameters.TryGetValue("query_contexts", out var contextsObj))
        //    {
        //        var queryContexts = GetQueryContextsFromParameters(contextsObj);
        //        foreach (var ctx in queryContexts) chartComponents.Add(ProcessContext(ctx));
        //    }
        //    // 2. LEGACY FLOW
        //    else if (parameters.TryGetValue("query_results", out var resultsObj))
        //    {
        //        var results = GetQueryModelsFromParameters(resultsObj);
        //        foreach (var res in results)
        //        {
        //            var ctx = new ExecutedQueryContext
        //            {
        //                QueryResult = res,
        //                LayoutRole = "Driver",
        //                VisualPattern = "General",
        //                Description = "Legacy Flow"
        //            };
        //            if (string.IsNullOrEmpty(res.RecommendedChartType))
        //                res.RecommendedChartType = (res.Output.Columns.Data.Count(c => c.Kind == "Metric") == 1) ? "kpi" : "table";

        //            chartComponents.Add(ProcessContext(ctx));
        //        }
        //    }
        //    return Task.FromResult<object>(chartComponents);
        //}

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var chartComponents = new List<ChartComponent>();

            // 1. NEW FLOW (Intelligence Directives)
            if (parameters.TryGetValue("query_contexts", out var contextsObj))
            {
                var queryContexts = GetQueryContextsFromParameters(contextsObj);
                foreach (var ctx in queryContexts) chartComponents.Add(ProcessContext(ctx));
            }
            // 2. LEGACY FLOW (Trusting IntelligentChartSelectionTool)
            else if (parameters.TryGetValue("query_results", out var resultsObj))
            {
                var results = GetQueryModelsFromParameters(resultsObj);

                var ctx = results;

                // --- FIX STEP 2: Safety Net for Chart Type ---
                // If upstream tool failed (null/empty), use heuristic based on the lists we just built


                chartComponents.Add(ProcessContext(ctx));

                //foreach (var res in results)
                //{
                //    // --- FIX STEP 1: Hydrate Context Metadata ---
                //    // We must populate Metrics/Dimensions lists and fix Column Kinds 
                //    // so downstream charts (like Pie) can find indices correctly.
                //    var legacyMetrics = new List<MetricInfo>();
                //    var legacyDimensions = new List<DimensionInfo>();

                //    if (res.Output?.Columns?.Data != null)
                //    {
                //        foreach (var col in res.Output.Columns.Data)
                //        {
                //            // auto-detect if Kind is missing or Unknown
                //            bool isNum = IsNumeric(col.Type) || col.Kind == "Metric";

                //            // Force the Kind so FindIndex works later
                //            col.Kind = isNum ? "Metric" : "Dimension";

                //            if (isNum)
                //                legacyMetrics.Add(new MetricInfo { Id = col.Name, Name = col.Name, SqlAlias = col.Name });
                //            else
                //                legacyDimensions.Add(new DimensionInfo { Id = col.Name, Name = col.Name, SqlAlias = col.Name });
                //        }
                //    }

                //    // Create Context with populated lists
                //    var visualDirective = new VisualDirective();
                //    // Trust upstream or default to table
                //    visualDirective.ChartType = !string.IsNullOrEmpty(res.RecommendedChartType) ? res.RecommendedChartType : "table";
                //    visualDirective.AxisMapping = new AxisMapping(); 
                //    var ctx = new ExecutedQueryContext
                //    {
                //        QueryResult = res,
                //        LayoutRole = "Driver",
                //        VisualPattern = "General",
                //        Description = "Legacy Flow",
                //        Directive = visualDirective,
                //        Metrics = legacyMetrics,      
                //        Dimensions = legacyDimensions // <--- Now Populated

                //    };

                //    // --- FIX STEP 2: Safety Net for Chart Type ---
                //    // If upstream tool failed (null/empty), use heuristic based on the lists we just built
                //    if (string.IsNullOrEmpty(res.RecommendedChartType))
                //    {
                //        int mCount = legacyMetrics.Count;
                //        int dCount = legacyDimensions.Count;
                //        int tCount = res.Output.Columns.Data.Count(c => c.Kind == "Time" || c.Type.Contains("Date", StringComparison.OrdinalIgnoreCase));

                //        if (mCount == 1 && dCount == 0 && tCount == 0)
                //            res.RecommendedChartType = "kpi";
                //        else if (tCount > 0 && mCount > 0)
                //            res.RecommendedChartType = "line";
                //        else if (dCount > 0 && mCount > 0)
                //            res.RecommendedChartType = "bar";
                //        else
                //            res.RecommendedChartType = "table";

                //        ctx.Directive.ChartType = res.RecommendedChartType;
                //    }

                //    chartComponents.Add(ProcessContext(ctx));
                //}
            }
            return Task.FromResult<object>(chartComponents);
        }

        private ChartComponent ProcessContext(ExecutedQueryContext ctx)
        {
            try
            {
                if (ctx.QueryResult == null || ctx.QueryResult.Success == false)
                    return CreateTableComponentForError(ctx);

                bool isEmpty = ctx.Directive?.ChartType?.Equals("empty", StringComparison.OrdinalIgnoreCase) == true;
                bool noData = ctx.QueryResult.Output?.Rows?.Data == null || !ctx.QueryResult.Output.Rows.Data.Any();

                if (isEmpty || noData) return CreateEmptyStateComponent(ctx);

                return RenderComponent(ctx);
            }
            catch (Exception ex)
            {
                return CreateTableComponentForError(ctx, $"Rendering Error: {ex.Message}");
            }
        }

        private ChartComponent RenderComponent(ExecutedQueryContext ctx)
        {
            string type = ctx.Directive?.ChartType ?? ctx.QueryResult.RecommendedChartType ?? "table";
            VizResult result;

            switch (type.ToLowerInvariant())
            {
                case "kpi": return CreateKpiComponent(ctx);
                case "table": return CreateTableComponent(ctx);

                // Cartesian (Standard)
                case "bar":
                case "line":
                case "area":
                case "histogram":
                    result = CreateCartesianChart(ctx, type.ToLowerInvariant());
                    break;

                case "bar_horizontal":
                    result = CreateCartesianChart(ctx, type.ToLowerInvariant());
                    break;

                // Scatter / Bubble (Restored Specific Logic)
                case "scatter":
                case "bubble":
                    result = CreateScatterChart(ctx, type.ToLowerInvariant());
                    break;

                // Specialized
                case "waterfall": result = CreateWaterfallChart(ctx); break;
                case "heatmap": result = CreateHeatmapChart(ctx); break;
                case "candlestick": result = CreateCandlestickChart(ctx); break;
                case "boxplot": result = CreateBoxplotChart(ctx); break;

                // Circular/Hierarchical
                case "pie":
                case "doughnut": result = CreatePieChart(ctx); break;
                case "treemap": result = CreateTreemapChart(ctx); break;
                case "sunburst": result = CreateSunburstChart(ctx); break;

                // Geo/Flow
                case "sankey": result = CreateSankeyChart(ctx); break;
                case "map": result = CreateMapChart(ctx); break;
                case "gauge": result = CreateGaugeChart(ctx); break;

                default: return CreateTableComponent(ctx);
            }

            EChartsThemeHelper.ApplyTheme(result, type);

            var chartMetrics = ChartMetricsBuilder.BuildMetrics(ctx);
            var fallbackMetric = chartMetrics.Y?.FirstOrDefault()?.Name ?? chartMetrics.Single?.FirstOrDefault()?.Name ?? chartMetrics.X?.FirstOrDefault()?.Name;

            var displayTitle = !string.IsNullOrWhiteSpace(ctx.Directive?.WidgetTitle)
                ? ctx.Directive.WidgetTitle.Trim()
                : ViewBuilderHelper.ResolveTitle(ctx.QueryResult.Title, fallbackMetric);

            var component = new ChartComponent
            {
                Type = type,
                Title = displayTitle,
                Insight = ctx.Directive?.HeadlineInsight ?? ctx.Description,
                LayoutRole = ctx.LayoutRole,
                Size = DetermineSize(ctx),
                ExecutedSql = ctx.QueryResult.ExecutedSql,
                SqlTemplate = ctx.SqlTemplate,
                ExecutionTimeMs = ctx.QueryResult.ExecutionTimeMs,
                Option = result.Option,
                Series = result.Series,
                UsedMetrics = ctx.Metrics,
                UsedDimensions = ctx.Dimensions,
                ChartMetrics = chartMetrics
            };

            if (ctx.Directive != null)
            {
                component.InternalConfig = CreateConfigFromDirective(ctx.Directive);
            }

            return component;
        }

        // --- 1. KPI & Table ---

        private ChartComponent CreateKpiComponent(ExecutedQueryContext ctx)
        {
            var rows = ctx.QueryResult.Output.Rows.Data;
            var cols = ctx.QueryResult.Output.Columns.Data;

            // 1. Determine exactly which column is being used for the Value
            //    (Priority: Directive -> First Metric -> Last Column)
            string target = ctx.Directive?.AxisMapping?.YAxisColumns?.FirstOrDefault();
            int idx = GetColIndex(cols, target);
            if (idx == -1) idx = cols.FindIndex(c => c.Kind == "Metric");
            if (idx == -1) idx = cols.Count - 1;

            // 2. Extract Data
            double val = VizDataHelper.ExtractDouble(rows[0][idx]);
            string fmt = GetFormatString(ctx, cols[idx].Name);

            // 3. Select Random Color
            string randomColor = _palette[Math.Abs(Guid.NewGuid().GetHashCode()) % _palette.Length];

            var chartMetrics = ChartMetricsBuilder.BuildMetrics(ctx);
            var selectedCol = cols[idx];
            ChartMetricsBuilder.AlignKpiSingleToColumn(ctx, chartMetrics, selectedCol.Name);

            var displayTitle = ViewBuilderHelper.ResolveKpiDisplayTitle(ctx.Directive, ctx.QueryResult.Title, selectedCol);
            if (chartMetrics.Single?.Count > 0)
                chartMetrics.Single[0].Name = displayTitle;

            // recent movement, when one was computed, on the same scale as the headline
            var format = ViewBuilderHelper.ValueFormat(selectedCol, ctx.QueryResult.Output.Rows.Data, idx, displayTitle);
            var headline = double.TryParse(Convert.ToString(val, System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : double.NaN;
            var compare = ViewBuilderHelper.ComparableTo(ViewBuilderHelper.AlignComparison(ctx.Comparison, headline, format), format);

            // 6. Return Component
            return new ChartComponent
            {
                Type = "kpi",
                Title = displayTitle,
                Insight = ctx.Directive?.HeadlineInsight ?? ctx.Description,
                LayoutRole = ctx.LayoutRole,
                Size = "small",
                ExecutedSql = ctx.QueryResult.ExecutedSql,
                SqlTemplate = ctx.SqlTemplate,
                UsedMetrics = ctx.Metrics,
                UsedDimensions = ctx.Dimensions,
                ChartMetrics = chartMetrics, // <--- Now aligned with the value
                Option = new Dictionary<string, object>
                {
                    //{ "value", FormatNumber(val, fmt) },
                    { "value",val },
                    { "trend", ctx.Directive?.ColorSentiment ?? "neutral" },
                    { "symbol", ctx.Directive?.Icon },
                    { "color", randomColor },
                    // how the value reads (a 0..1 rate is a percentage), like the view builder's KPI
                    { "format", format },
                    { "compare", compare }
                }
            };
        }

        private ChartComponent CreateTableComponent(ExecutedQueryContext ctx)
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
                        newRow.Add(FormatNumber(VizDataHelper.ExtractDouble(r[i]), GetFormatString(ctx, c.Name)));
                    else if (c.Kind == "Time" && Helpers.ViewBuilderHelper.LooksLikeDate(r[i]?.ToString()) && DateTime.TryParse(r[i].ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt))
                        newRow.Add(dt.ToString("yyyy-MM-dd"));
                    else
                        newRow.Add(r[i]?.ToString() ?? "");
                }
                fmtRows.Add(newRow);
            }
            var fallbackMetric = cols.FirstOrDefault(c => c.Kind == "Metric")?.Name ?? cols.FirstOrDefault()?.Name;
            return new ChartComponent
            {
                Type = "table",
                Title = ViewBuilderHelper.ResolveTitle(ctx.QueryResult.Title, fallbackMetric),
                Size = DetermineSize(ctx),
                Option = new { columns = cols.Select(c => c.Name), rows = fmtRows },
                ExecutedSql = ctx.QueryResult.ExecutedSql,
                SqlTemplate = ctx.SqlTemplate,
                UsedMetrics = ctx.Metrics,
                UsedDimensions = ctx.Dimensions,
            };
        }

        // --- 2. Cartesian (Bar, Line, Area) ---

        private VizResult CreateCartesianChart(ExecutedQueryContext ctx, string type)
        {
            var q = ctx.QueryResult;
            var cols = q.Output.Columns.Data;
            var rows = q.Output.Rows.Data;
            var map = ctx.Directive?.AxisMapping;

            int xIdx = GetColIndex(cols, map?.XAxisColumn);
            int sIdx = GetColIndex(cols, map?.SeriesColumn);

            if (xIdx == -1) xIdx = cols.FindIndex(c => c.Kind == "Dimension" || c.Kind == "Time");
            if (xIdx == -1 && cols.Count > 0) xIdx = 0;
            if (sIdx == xIdx) sIdx = -1;

            // Redirect to Pivot Logic if a Series Column is present
            if (sIdx != -1) return CreatePivotChart(ctx, type, xIdx, sIdx);

            var yIndices = new List<int>();
            if (map?.YAxisColumns != null) foreach (var n in map.YAxisColumns) yIndices.Add(GetColIndex(cols, n));

            // Fallback: Grab all metrics if no specific Y axis defined
            if (!yIndices.Any() || yIndices.Contains(-1))
            {
                yIndices.Clear();
                for (int i = 0; i < cols.Count; i++)
                    if (i != xIdx && (cols[i].Kind == "Metric" || IsNumeric(cols[i].Type))) yIndices.Add(i);
            }

            var xData = rows.Select(r => r.Count > xIdx ? r[xIdx] : "").ToList();

            // 1. Initialize Lists
            var series = new List<object>();
            var meta = new List<SeriesItem>();

            bool isHoriz = type == "bar_horizontal";
            string cType = (type == "area") ? "line" : (isHoriz ? "bar" : type);
            string stack = ctx.Directive?.FeatureFlags?.Contains("stack") == true ? "total" : null;

            foreach (var yIdx in yIndices)
            {
                var name = cols[yIdx].Name;
                var fmt = GetFormatString(ctx, name);
                var data = rows.Select(r => r.Count > yIdx ? (object)VizDataHelper.ExtractDouble(r[yIdx]) : null).ToList();
                string color = GetSafeColor(series.Count);

                series.Add(new
                {

                    name = name,
                    type = cType,
                    stack = stack,
                    data = data,
                    label = new { show = isHoriz, position = "right", formatter = ToTooltipFmt(fmt) },
                    itemStyle = new { color = color },
                    areaStyle = type == "area" ? new { opacity = 0.5 } : null
                });

                // 2. Populate Metadata
                meta.Add(new SeriesItem { Name = name, Color = color, Id = name });
            }

            var catAx = new { type = "category", data = xData, name = cols[xIdx].Name };
            var valAx = new { type = "value", axisLabel = new { formatter = ToAxisFmt(yIndices.Any() ? GetFormatString(ctx, cols[yIndices[0]].Name) : "") } };

            // 3. Pass meta to helper
            return BuildFinalOption(isHoriz, catAx, valAx, series, meta, ctx);
        }

        private VizResult CreatePivotChart(ExecutedQueryContext ctx, string type, int xIdx, int sIdx)
        {
            var rows = ctx.QueryResult.Output.Rows.Data;
            var cols = ctx.QueryResult.Output.Columns.Data;
            int vIdx = cols.FindIndex(c => c.Kind == "Metric" && cols.IndexOf(c) != xIdx && cols.IndexOf(c) != sIdx);
            if (vIdx == -1) vIdx = cols.Count - 1;

            var xLbls = rows.Select(r => VizDataHelper.ExtractString(r[xIdx])).Distinct().Where(s => !string.IsNullOrEmpty(s)).ToList();
            var sLbls = rows.Select(r => VizDataHelper.ExtractString(r[sIdx])).Distinct().Where(s => !string.IsNullOrEmpty(s)).ToList();
            var map = new Dictionary<string, Dictionary<string, double>>();

            foreach (var r in rows)
            {
                if (r.Count <= Math.Max(xIdx, Math.Max(sIdx, vIdx))) continue;
                string k = VizDataHelper.ExtractString(r[xIdx]);
                string s = VizDataHelper.ExtractString(r[sIdx]);
                if (!map.ContainsKey(k)) map[k] = new Dictionary<string, double>();
                map[k][s] = VizDataHelper.ExtractDouble(r[vIdx]);
            }

            var series = new List<object>();
            var meta = new List<SeriesItem>(); // Init List

            string fmt = GetFormatString(ctx, cols[vIdx].Name);
            bool isHoriz = type == "bar_horizontal";
            string cType = (type == "area") ? "line" : (isHoriz ? "bar" : type);
            bool stack = ctx.Directive?.FeatureFlags?.Contains("stack") == true || type == "area";

            for (int i = 0; i < sLbls.Count; i++)
            {
                string s = sLbls[i];
                var d = xLbls.Select(x => map.ContainsKey(x) && map[x].ContainsKey(s) ? (object)map[x][s] : null).ToList();
                string color = GetSafeColor(i);

                series.Add(new
                {
                    name = s,
                    type = cType,
                    stack = stack ? "total" : null,
                    data = d,
                    itemStyle = new { color },
                });

                // Populate Metadata
                meta.Add(new SeriesItem { Name = s, Color = color, Id = s });
            }

            var catAx = new { type = "category", data = xLbls };
            var valAx = new { type = "value", axisLabel = new { formatter = ToAxisFmt(fmt) } };
            return BuildFinalOption(isHoriz, catAx, valAx, series, meta, ctx);
        }

        // --- 3. Scatter / Bubble ---

        private VizResult CreateScatterChart(ExecutedQueryContext ctx, string type)
        {

            var rows = ctx.QueryResult.Output.Rows.Data;
            var cols = ctx.QueryResult.Output.Columns.Data;
            var map = ctx.Directive?.AxisMapping;

            int xIdx = GetColIndex(cols, map?.XAxisColumn);
            int yIdx = GetColIndex(cols, map?.YAxisColumns?.FirstOrDefault());
            int szIdx = GetColIndex(cols, map?.SizeColumn);
            int eIdx = GetColIndex(cols, map?.SeriesColumn);

            if (xIdx == -1) xIdx = cols.FindIndex(c => c.Kind == "Metric");
            if (yIdx == -1) yIdx = cols.FindLastIndex(c => c.Kind == "Metric");
            if (eIdx == -1) eIdx = cols.FindIndex(c => c.Kind == "Dimension");
            if (szIdx == -1) szIdx = (type == "bubble") ? cols.FindIndex(c => c.Kind == "Metric" && c != cols[xIdx] && c != cols[yIdx]) : -1;

            if (xIdx == -1 || yIdx == -1) return CreateCartesianChart(ctx, "bar");

            var data = rows.Select(r => new object[] {
                VizDataHelper.ExtractDouble(r[xIdx]),
                VizDataHelper.ExtractDouble(r[yIdx]),
                szIdx != -1 ? VizDataHelper.ExtractDouble(r[szIdx]) : 15,
                eIdx != -1 ? VizDataHelper.ExtractString(r[eIdx]) : "Item"
            }).ToList();

            string fmtX = GetFormatString(ctx, cols[xIdx].Name);
            string fmtY = GetFormatString(ctx, cols[yIdx].Name);
            string color = GetSafeColor(0);

            var series = new[] {
                new {
                    name = ctx.QueryResult.Title,
                    type = "scatter",
                    data = data,
                    symbolSize = (szIdx != -1) ? (object)new { __functionName = "bubbleSize" } : 15,
                    itemStyle = new { color = color, opacity = 0.8 },
                    encode = new { x = 0, y = 1, tooltip = new[] { 3, 0, 1, 2 } }
                }
            };



            var opt = new
            {
                tooltip = new { trigger = "item" },
                grid = new { top = "10%", right = "10%", bottom = "10%", left = "10%", containLabel = true },
                xAxis = new { type = "value", name = cols[xIdx].Name, scale = true, axisLabel = new { formatter = ToAxisFmt(fmtX) } },
                yAxis = new { type = "value", name = cols[yIdx].Name, scale = true, splitLine = new { show = true, lineStyle = new { type = "dashed" } }, axisLabel = new { formatter = ToAxisFmt(fmtY) } },
                series = series
            };

            // Fix: Return Metadata
            return new VizResult { Option = ToDict(opt), Series = new List<SeriesItem> { new SeriesItem { Name = cols[yIdx].Name, Color = color } } };
        }

        // --- 4. Specialized Shapes ---

        private VizResult CreateWaterfallChart(ExecutedQueryContext ctx)
        {
            var rows = ctx.QueryResult.Output.Rows.Data;
            var cols = ctx.QueryResult.Output.Columns.Data;

            int nIdx = cols.FindIndex(c => c.Kind == "Dimension");
            int vIdx = cols.FindIndex(c => c.Kind == "Metric");
            if (vIdx == -1) vIdx = cols.Count - 1;
            if (nIdx == -1) nIdx = 0;

            var cats = new List<string>();
            var vals = new List<double>();
            var placeholders = new List<double>();
            double sum = 0;

            foreach (var r in rows)
            {
                if (r == null || r.Count <= Math.Max(nIdx, vIdx)) continue;

                string c = VizDataHelper.ExtractString(r[nIdx]);
                double v = VizDataHelper.ExtractDouble(r[vIdx]);

                cats.Add(c);

                // Waterfall Logic
                if (v >= 0)
                {
                    placeholders.Add(sum);
                    vals.Add(v);
                    sum += v;
                }
                else
                {
                    sum += v; // Subtract (v is negative)
                    placeholders.Add(sum);
                    vals.Add(Math.Abs(v));
                }
            }

            var series = new List<object> {
        // FIX: Invisible Placeholder Series
                new {
                    name = "Placeholder",
                    type = "bar",
                    stack = "all",
                    itemStyle = new { borderColor = "rgba(0,0,0,0)", color = "rgba(0,0,0,0)" }, // Backup visual hidden
                    emphasis = new { itemStyle = new { borderColor = "rgba(0,0,0,0)", color = "rgba(0,0,0,0)" } }, // No hover effect
                    tooltip = new { show = false }, // FIX: Don't show tooltip for empty space
                    data = placeholders
                },
                // Actual Data Series
                new {
                    name = ctx.QueryResult.Title,
                    type = "bar",
                    stack = "all",
                    data = vals,
                    label = new { show = true, position = "top" }
                }
            };

            var meta = new List<SeriesItem> { new SeriesItem { Name = cols[vIdx].Name } };


            return BuildFinalOption(false, new { type = "category", data = cats }, new { type = "value" }, series, meta, ctx);
        }

        private VizResult CreateHeatmapChart(ExecutedQueryContext ctx)
        {
            var rows = ctx.QueryResult.Output.Rows.Data;
            var cols = ctx.QueryResult.Output.Columns.Data;

            // Auto-detect dimensions
            int xIdx = cols.FindIndex(c => c.Kind == "Dimension");
            int yIdx = cols.FindLastIndex(c => c.Kind == "Dimension");
            int vIdx = cols.FindIndex(c => c.Kind == "Metric");

            // Fallback if we don't have enough dimensions
            if (xIdx == -1 || yIdx == -1 || xIdx == yIdx) return CreateCartesianChart(ctx, "bar");

            // FIX: Sort axis labels alphabetically or logically to ensure grid coherence
            var xLbls = rows.Select(r => VizDataHelper.ExtractString(r[xIdx])).Distinct().OrderBy(k => k).ToList();
            var yLbls = rows.Select(r => VizDataHelper.ExtractString(r[yIdx])).Distinct().OrderBy(k => k).ToList();

            var data = new List<object[]>();
            double maxVal = 0;

            foreach (var r in rows)
            {
                if (r == null || r.Count <= Math.Max(xIdx, Math.Max(yIdx, vIdx))) continue;

                int xPos = xLbls.IndexOf(VizDataHelper.ExtractString(r[xIdx]));
                int yPos = yLbls.IndexOf(VizDataHelper.ExtractString(r[yIdx]));
                double val = VizDataHelper.ExtractDouble(r[vIdx]);

                if (val > maxVal) maxVal = val;

                if (xPos != -1 && yPos != -1)
                    data.Add(new object[] { xPos, yPos, val });
            }

            var opt = new
            {
                tooltip = new { position = "top" },
                grid = new { height = "50%", top = "10%", containLabel = true },
                xAxis = new { type = "category", data = xLbls, splitArea = new { show = true } },
                yAxis = new { type = "category", data = yLbls, splitArea = new { show = true } },
                // FIX: Add visualMap to generate colors
                visualMap = new
                {
                    min = 0,
                    max = maxVal,
                    calculable = true,
                    orient = "horizontal",
                    left = "center",
                    bottom = "0%"
                },
                series = new[] {
            new {
                type = "heatmap",
                data = data,
                label = new { show = true }
            }
        }
            };

            var meta = new List<SeriesItem> { new SeriesItem { Name = (vIdx != -1 ? cols[vIdx].Name : "Value") } };

            return new VizResult { Option = ToDict(opt), Series = meta };
        }

        private VizResult CreateCandlestickChart(ExecutedQueryContext ctx)
        {
            var rows = ctx.QueryResult.Output.Rows.Data;
            var cols = ctx.QueryResult.Output.Columns.Data;

            int dIdx = cols.FindIndex(c => c.Kind == "Time" || c.Kind == "Dimension");

            // FIX: Explicitly find financial columns by name pattern
            int openIdx = cols.FindIndex(c => c.Name.ToLower().Contains("open"));
            int closeIdx = cols.FindIndex(c => c.Name.ToLower().Contains("close"));
            int highIdx = cols.FindIndex(c => c.Name.ToLower().Contains("high"));
            int lowIdx = cols.FindIndex(c => c.Name.ToLower().Contains("low"));

            // Fallback logic: If names don't match, take first 4 distinct metrics
            if (openIdx == -1 || closeIdx == -1 || highIdx == -1 || lowIdx == -1)
            {
                var metrics = cols.Select((c, i) => i).Where(i => IsNumeric(cols[i].Type) && i != dIdx).Take(4).ToList();
                if (metrics.Count < 4) return CreateCartesianChart(ctx, "line"); // Not enough data
                openIdx = metrics[0];
                closeIdx = metrics[1];
                lowIdx = metrics[2]; // ECharts expects Open, Close, Low, High
                highIdx = metrics[3];
            }

            var dates = new List<string>();
            var values = new List<List<double>>();

            foreach (var r in rows)
            {
                if (r == null) continue;
                dates.Add(r[dIdx]?.ToString());

                // ECharts Standard Order: [Open, Close, Lowest, Highest]
                values.Add(new List<double> {
            VizDataHelper.ExtractDouble(r[openIdx]),
            VizDataHelper.ExtractDouble(r[closeIdx]),
            VizDataHelper.ExtractDouble(r[lowIdx]),
            VizDataHelper.ExtractDouble(r[highIdx])
        });
            }

            var opt = new
            {
                xAxis = new { data = dates },
                yAxis = new { scale = true },
                series = new[] {
            new {
                type = "candlestick",
                data = values,
                itemStyle = new {
                    color = "#ec0000",        // Bullish (Up)
                    color0 = "#00da3c",       // Bearish (Down)
                    borderColor = "#8A0000",
                    borderColor0 = "#008F28"
                }
            }
        },
                tooltip = new { trigger = "axis" },
                dataZoom = new[] { new { type = "slider", bottom = "5%" } }
            };

            var meta = new List<SeriesItem> {
                new SeriesItem { Name = ctx.QueryResult.Title }
            };

            return new VizResult { Option = ToDict(opt), Series = meta };
        }

        private VizResult CreateBoxplotChart(ExecutedQueryContext ctx)
        {
            var rows = ctx.QueryResult.Output.Rows.Data;
            var cols = ctx.QueryResult.Output.Columns.Data;

            int dimIdx = cols.FindIndex(c => c.Kind == "Dimension");
            int valIdx = cols.FindIndex(c => c.Kind == "Metric");

            // Fallback
            if (dimIdx == -1 || valIdx == -1) return CreateCartesianChart(ctx, "bar");

            if (!ChartShapeHeuristics.IsBoxplotRenderingAppropriate(rows, dimIdx, cols[valIdx].Name))
                return CreateCartesianChart(ctx, "bar");

            // 1. Group Data by Category
            var groups = new Dictionary<string, List<double>>();
            foreach (var r in rows)
            {
                if (r == null || r.Count <= Math.Max(dimIdx, valIdx)) continue;
                string key = VizDataHelper.ExtractString(r[dimIdx]);
                double val = VizDataHelper.ExtractDouble(r[valIdx]);

                if (!groups.ContainsKey(key)) groups[key] = new List<double>();
                groups[key].Add(val);
            }

            // 2. Calculate Quartiles per Group
            var axisData = new List<string>();
            var boxData = new List<List<double>>();

            foreach (var kvp in groups)
            {
                axisData.Add(kvp.Key);
                var sorted = kvp.Value.OrderBy(x => x).ToList();

                // Simple Quartile Calculation
                // ECharts expects: [min, Q1, median, Q3, max]
                double min = sorted.First();
                double max = sorted.Last();
                double med = GetPercentile(sorted, 0.5);
                double q1 = GetPercentile(sorted, 0.25);
                double q3 = GetPercentile(sorted, 0.75);

                boxData.Add(new List<double> { min, q1, med, q3, max });
            }

            var opt = new
            {
                tooltip = new { trigger = "item", confine = true },
                xAxis = new { type = "category", data = axisData, boundaryGap = true, nameGap = 30 },
                yAxis = new { type = "value", scale = true, splitArea = new { show = true } },
                series = new[] {
                    new {
                        name = "boxplot",
                        type = "boxplot",
                        data = boxData,
                        itemStyle = new { color = "#b8c5f2", borderColor = "#5470c6" }
                    }
                }
            };


            var meta = new List<SeriesItem> {
                new SeriesItem { Name = cols[valIdx].Name}
            };

            return new VizResult { Option = ToDict(opt), Series = meta };
        }

        // Helper for Boxplot Math
        private double GetPercentile(List<double> sorted, double percentile)
        {
            if (!sorted.Any()) return 0;
            int index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
            if (index < 0) index = 0;
            return sorted[index];
        }
        // --- 5. Circular & Hierarchical ---

        private VizResult CreatePieChart(ExecutedQueryContext ctx)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;
            int nIdx = GetColIndex(cols, ctx.Directive?.AxisMapping?.XAxisColumn);
            int vIdx = GetColIndex(cols, ctx.Directive?.AxisMapping?.YAxisColumns?.FirstOrDefault());
            if (nIdx == -1) nIdx = cols.FindIndex(c => c.Kind == "Dimension");
            if (vIdx == -1) vIdx = cols.FindIndex(c => c.Kind == "Metric");

            var data = new List<object>();
            var meta = new List<SeriesItem>(); // Init List

            for (int i = 0; i < rows.Count; i++)
            {
                string n = VizDataHelper.ExtractString(rows[i][nIdx]);
                double v = VizDataHelper.ExtractDouble(rows[i][vIdx]);
                string c = GetSafeColor(i);

                data.Add(new { name = n, value = v, itemStyle = new { color = c } });

                // Populate Metadata (Slices)
                meta.Add(new SeriesItem { Name = n, Color = c, Id = n });
            }

            var opt = new
            {
                tooltip = new { trigger = "item", formatter = "{b}: {c} ({d}%)" },
                legend = new { top = "bottom", type = "scroll" },
                series = new[] { new { type = "pie", radius = ctx.Directive?.ChartType == "doughnut" ? new[] { "40%", "70%" } : new[] { "0%", "70%" }, data } }
            };

            return new VizResult { Option = ToDict(opt), Series = meta };
        }

        private VizResult CreateTreemapChart(ExecutedQueryContext ctx)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;

            // 1. Identify all Dimensions (Hierarchy) and the Value (Metric)
            var dimIndices = cols.Select((c, i) => new { c, i })
                                 .Where(x => x.c.Kind == "Dimension")
                                 .Select(x => x.i)
                                 .ToList();

            int vIdx = cols.FindIndex(c => c.Kind == "Metric");

            // Safety Fallback
            if (vIdx == -1) vIdx = cols.Count - 1;
            if (!dimIndices.Any()) return CreateCartesianChart(ctx, "bar");

            // 2. Build Hierarchy Tree
            var rootChildren = new List<object>();

            // We group by the first dimension, then the second, etc.
            // Since C# LINQ GroupBy is hard to do dynamically for N levels, we use a recursive helper or simple tree builder.
            // For simplicity and robustness in a single method, we assume up to 2 levels of hierarchy commonly, 
            // or build a distinct path approach.

            var rootNode = new Node { Name = "Root", Children = new Dictionary<string, Node>() };

            foreach (var r in rows)
            {
                if (r == null || r.Count <= vIdx) continue;

                double val = VizDataHelper.ExtractDouble(r[vIdx]);
                Node current = rootNode;

                foreach (var dIdx in dimIndices)
                {
                    string key = VizDataHelper.ExtractString(r[dIdx]);
                    if (string.IsNullOrEmpty(key)) key = "Unknown";

                    if (!current.Children.ContainsKey(key))
                    {
                        current.Children[key] = new Node { Name = key, Children = new Dictionary<string, Node>() };
                    }
                    current = current.Children[key];
                }
                // Add value to the leaf
                current.Value += val;
            }

            // 3. Convert to ECharts Data Format
            var data = NodeToChartData(rootNode).children;

            var opt = new
            {
                series = new[] {
                    new {
                        type = "treemap",
                        data = data,
                        visibleMin = 300,
                        leafDepth = 1, // Show first level, drill for others
                        label = new { show = true, formatter = "{b}" },
                        upperLabel = new { show = true, height = 30 },
                        itemStyle = new { borderColor = "#fff" }
                    }
                },
                tooltip = new { formatter = "{b}: {c}" }
            };

            var meta = new List<SeriesItem> { new SeriesItem { Name = (vIdx != -1 ? ctx.QueryResult.Output.Columns.Data[vIdx].Name : "Value"), Id = (vIdx != -1 ? ctx.QueryResult.Output.Columns.Data[vIdx].Name : "Value") } };
            return new VizResult { Option = ToDict(opt), Series = meta };
        }

        private dynamic NodeToChartData(Node n)
        {
            // Leaf node
            if (n.Children == null || n.Children.Count == 0)
                return new { name = n.Name, value = n.Value };

            // Parent node
            var childrenList = n.Children.Values.Select(child => NodeToChartData(child)).ToList();
            return new { name = n.Name, children = childrenList };
        }

        private VizResult CreateSunburstChart(ExecutedQueryContext ctx)
        {
            // Re-use the exact same logic as Treemap to build the tree data
            // (Copy the logic from steps 1 and 2 of CreateTreemapChart above)
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;
            var dimIndices = cols.Select((c, i) => new { c, i }).Where(x => x.c.Kind == "Dimension").Select(x => x.i).ToList();
            int vIdx = cols.FindIndex(c => c.Kind == "Metric");
            if (vIdx == -1) vIdx = cols.Count - 1;

            if (!dimIndices.Any()) return CreatePieChart(ctx); // Fallback to Pie if flat

            var rootNode = new Node { Name = "Root", Children = new Dictionary<string, Node>() };

            foreach (var r in rows)
            {
                if (r == null || r.Count <= vIdx) continue;
                double val = VizDataHelper.ExtractDouble(r[vIdx]);
                Node current = rootNode;
                foreach (var dIdx in dimIndices)
                {
                    string key = VizDataHelper.ExtractString(r[dIdx]);
                    if (string.IsNullOrEmpty(key)) key = "Unknown";
                    if (!current.Children.ContainsKey(key)) current.Children[key] = new Node { Name = key, Children = new Dictionary<string, Node>() };
                    current = current.Children[key];
                }
                current.Value += val;
            }

            var data = NodeToChartData(rootNode).children;

            var opt = new
            {
                series = new[] {
                    new {
                        type = "sunburst",
                        data = data,
                        radius = new object[] { "15%", "80%" },
                        itemStyle = new { borderRadius = 5, borderWidth = 2, borderColor = "#fff" },
                        label = new { rotate = "radial" }
                    }
                },
                tooltip = new { formatter = "{b}: {c}" }
            };

            // ... existing logic ...

            // FIX: Create Metadata
            var meta = new List<SeriesItem> {
                new SeriesItem { Name = cols[vIdx].Name}
            };

            return new VizResult { Option = ToDict(opt), Series = meta };
        }
        // --- 6. Flow & Geo ---
        private VizResult CreateSankeyChart(ExecutedQueryContext ctx)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;

            // Simple Mapping: Source -> Target -> Value
            int srcIdx = GetColIndex(cols, ctx.Directive?.AxisMapping?.XAxisColumn);
            int tgtIdx = GetColIndex(cols, ctx.Directive?.AxisMapping?.SeriesColumn);
            int valIdx = GetColIndex(cols, ctx.Directive?.AxisMapping?.YAxisColumns?.FirstOrDefault());

            if (srcIdx == -1) srcIdx = 0;
            if (tgtIdx == -1) tgtIdx = 1;
            if (valIdx == -1) valIdx = cols.FindIndex(c => c.Kind == "Metric");

            var nodes = new HashSet<string>();
            var links = new List<object>();

            foreach (var r in rows)
            {
                if (r == null || r.Count <= Math.Max(srcIdx, Math.Max(tgtIdx, valIdx))) continue;

                string s = VizDataHelper.ExtractString(r[srcIdx]);
                string t = VizDataHelper.ExtractString(r[tgtIdx]);
                double v = VizDataHelper.ExtractDouble(r[valIdx]);

                nodes.Add(s);
                nodes.Add(t);
                links.Add(new { source = s, target = t, value = v });
            }

            var data = nodes.Select(n => new { name = n }).ToList();

            var opt = new
            {
                series = new[] {
            new {
                type = "sankey",
                data = data,
                links = links,
                // FIX: Removed layout="none" to let ECharts calculate positions
                emphasis = new { focus = "adjacency" }
            }
        },
                tooltip = new { trigger = "item" }
            };

            // ... existing logic ...

            // FIX: Create Metadata
            var meta = new List<SeriesItem> {
                new SeriesItem { Name = cols[valIdx].Name }
            };

            return new VizResult { Option = ToDict(opt), Series = meta };
        }

        private VizResult CreateMapChart(ExecutedQueryContext ctx)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows.Data;
            var map = ctx.Directive?.AxisMapping;

            // 1. Resolve Coordinate Columns (shared defensive helper)
            var (latIdx, lonIdx) = ViewBuilderHelper.ResolveGeoIndices(cols, rows, map);

            // Resolve Name Column (for the short label)
            int nameIdx = GetColIndex(cols, map?.SeriesColumn);
            if (nameIdx == -1) nameIdx = cols.FindIndex(c => c.Kind == "Dimension");

            if (latIdx == -1 || lonIdx == -1)
                return new VizResult { Option = CreateTableComponent(ctx).Option.ToDict(), Series = new List<SeriesItem>() };

            var staticList = new List<object>();

            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];

                // 2. Build HTML Tooltip
                var sb = new System.Text.StringBuilder();
                for (int c = 0; c < cols.Count; c++)
                {
                    // Skip coordinates in the text (redundant)
                    if (c == latIdx || c == lonIdx) continue;

                    string label = cols[c].Name;
                    var rawVal = r[c];

                    // Apply Formatting (Currency, etc.) if it's a number
                    string displayVal = rawVal?.ToString() ?? "-";
                    if (cols[c].Kind == "Metric" || IsNumeric(cols[c].Type))
                    {
                        double d = VizDataHelper.ExtractDouble(rawVal);
                        string fmt = GetFormatString(ctx, label);
                        displayVal = FormatNumber(d, fmt);
                    }

                    // HTML Format: <b>Revenue:</b> $500<br/>
                    sb.Append($"<b>{label}:</b> {displayVal}<br/>");
                }

                // 3. Construct Object
                staticList.Add(new
                {
                    id = Guid.NewGuid().ToString(),
                    name = (nameIdx != -1) ? VizDataHelper.ExtractString(r[nameIdx]) : "Location",
                    note = sb.ToString(),
                    color = GetSafeColor(i),
                    symbol = "vp:i-[mdi--map-marker]",
                    latlon = new[]
                            {
                        VizDataHelper.ExtractDouble(r[latIdx]),
                        VizDataHelper.ExtractDouble(r[lonIdx])
                    }
                });
            }

            // 4. Return Custom Schema
            var opt = new { @static = staticList };
            return new VizResult { Option = ToDict(opt) };
        }

        private VizResult CreateGaugeChart(ExecutedQueryContext ctx)
        {
            var rows = ctx.QueryResult.Output.Rows.Data;
            var cols = ctx.QueryResult.Output.Columns.Data;

            //// Safety check
            if (rows == null || !rows.Any() || rows[0].Count == 0)
            {
                // We create the empty component temporarily to get its standardized Option
                var emptyComp = CreateEmptyStateComponent(ctx);

                // We "wrap" that option into a VizResult so RenderComponent can process it
                return new VizResult { Option = ToDict(emptyComp.Option) };
            }

            // Grab first metric
            int vIdx = cols.FindIndex(c => c.Kind == "Metric");
            if (vIdx == -1) vIdx = 0;

            double val = VizDataHelper.ExtractDouble(rows[0][vIdx]);
            string colName = cols[vIdx].Name;
            var col = cols[vIdx];
            string fmt = GetFormatString(ctx, colName);
            bool isPercent = fmt.IndexOf('%') >= 0
                || string.Equals(col.Format, "Percent", StringComparison.OrdinalIgnoreCase);

            // Context Aware Limits
            double max = 100;

            if (isPercent)
            {
                // If data is 0.85, map to 85? Or is it already 85?
                // Simple heuristic: if val <= 1, assume decimal percent -> scale to 100
                if (val <= 1 && val > -1) val = val * 100;
            }
            else
            {
                // For raw numbers, set max to nice round number above value
                max = val == 0 ? 100 : val * 1.25;
            }

            var opt = new
            {
                series = new[] {
            new {
                type = "gauge",
                max = max,
                detail = new { formatter = "{value}" + (isPercent ? "%" : "") },
                data = new[] { new { value = Math.Round(val, 2), name = ctx.QueryResult.Title } },
                axisLine = new {
                    lineStyle = new {
                        width = 10,
                        // Color zones: [pos, color] -> 30% Red, 70% Yellow, 100% Green
                        color = new object[] {
                            new object[] { 0.3, "#fd666d" },
                            new object[] { 0.7, "#e6a23c" },
                            new object[] { 1, "#67c23a" }
                        }
                    }
                }
            }
        }
            };

            var meta = new List<SeriesItem> { new SeriesItem { Name = ctx.QueryResult.Title } };

            return new VizResult { Option = ToDict(opt), Series = meta };
        }
        // --- Helpers ---

        private VizResult BuildFinalOption(bool isHoriz, object xAx, object yAx, List<object> series, List<SeriesItem> meta, ExecutedQueryContext ctx)
        {
            // FIX: Smart DataZoom Logic
            // Enable if manually requested OR if data is dense (>20 rows) for Cartesian charts
            bool dense = ctx.QueryResult.Output.Rows.Data.Count > 20;
            bool explicitZoom = ctx.Directive?.FeatureFlags?.Contains("dataZoom") == true;

            object dZoom = (dense || explicitZoom)
                ? new object[] { new { type = "slider", show = true, bottom = 10 }, new { type = "inside" } }
                : null;

            var opt = new
            {
                tooltip = new { trigger = "axis", axisPointer = new { type = "shadow" } },
                // FIX: Use containLabel instead of hardcoded %, allows ECharts to fit labels automatically
                grid = new { top = 60, left = 20, right = 40, bottom = 40, containLabel = true },
                legend = new { top = "bottom", type = "scroll" },
                xAxis = isHoriz ? yAx : xAx,
                yAxis = isHoriz ? xAx : yAx,
                series = series,
                dataZoom = dZoom,
                color = _palette // Global palette
            };

            // Meta is often null now as we rely on ECharts, but we keep the property for compatibility
            return new VizResult { Option = ToDict(opt), Series = meta ?? new List<SeriesItem>() };
        }

        private ChartComponent CreateEmptyStateComponent(ExecutedQueryContext ctx)
        {
            var fallbackMetric = ctx.QueryResult.Output?.Columns?.Data?.FirstOrDefault(c => c.Kind == "Metric")?.Name ?? ctx.QueryResult.Output?.Columns?.Data?.FirstOrDefault()?.Name;
            return new ChartComponent { Type = "kpi", Title = ViewBuilderHelper.ResolveTitle(ctx.QueryResult.Title, fallbackMetric), Size = "small", Option = new { value = "No Data", trend = "neutral" } };
        }

        private ChartComponent CreateTableComponentForError(ExecutedQueryContext ctx, string msg = null) =>
            new ChartComponent { Type = "table", Title = "Error", Size = "large", Option = new { columns = new[] { "Error" }, rows = new[] { new[] { msg ?? ctx.QueryResult.ErrorMessage } } } };

        private string GetFormatString(ExecutedQueryContext ctx, string name)
        {
            if (ctx.Directive?.FormatRules?.TryGetValue(name, out var f) == true) return f;
            var c = ctx.QueryResult.Output.Columns.Data.FirstOrDefault(x => x.Name == name);
            if (c?.Format == "Currency") return "$#,##0.00";
            if (c?.Format == "Percent") return "0.0%";
            return "#,##0.##";
        }

        private string FormatNumber(double val, string f) { try { return val.ToString(f, CultureInfo.InvariantCulture); } catch { return val.ToString("N2"); } }
        private string ToTooltipFmt(string f) => f.Contains("$") ? "${c}" : f.Contains("%") ? "{c}%" : "{c}";
        private string ToAxisFmt(string f) => f.Contains("$") ? "${value}" : f.Contains("%") ? "{value}%" : "{value}";
        private int GetColIndex(List<ColumnInfo> cols, string n) => string.IsNullOrEmpty(n) ? -1 : cols.FindIndex(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        private bool IsNumeric(string t) => t != null && (t.Contains("int") || t.Contains("double") || t.Contains("number") || t.Contains("decimal") || t.Contains("money"));
        private string GetSafeColor(int i) => _palette[i % _palette.Length];
        private string DetermineSize(ExecutedQueryContext ctx) => ctx.LayoutRole == "Hero" ? "small" : ctx.LayoutRole == "Driver" ? "medium" : "large";

        private List<ExecutedQueryContext> GetQueryContextsFromParameters(object obj) =>
            obj is JsonElement j ? JsonSerializer.Deserialize<List<ExecutedQueryContext>>(j.GetRawText(), _jsonOpts) : (List<ExecutedQueryContext>)obj;

        //private List<QueryModel> GetQueryModelsFromParameters(object obj) =>
        //    obj is JsonElement j ? JsonSerializer.Deserialize<List<QueryModel>>(j.GetRawText(), _jsonOpts) : (List<QueryModel>)obj;

        private ExecutedQueryContext GetQueryModelsFromParameters(object obj) =>
           obj is JsonElement j ? JsonSerializer.Deserialize<ExecutedQueryContext>(j.GetRawText(), _jsonOpts) : (ExecutedQueryContext)obj;

        private Dictionary<string, object> ToDict(object o) => JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(o));

        // private readonly string[] _palette = { "#5470c6", "#91cc75", "#fac858", "#ee6666", "#73c0de", "#3ba272", "#fc8452", "#9a60b4" };


        // NEW (Matches EChartsThemeHelper)
        private readonly string[] _palette = {
                "#6366F1", // Indigo
                "#10B981", // Emerald
                "#F59E0B", // Amber
                "#F43F5E", // Rose
                "#3B82F6", // Blue
                "#06B6D4", // Cyan
                "#8B5CF6", // Violet
                "#EC4899"  // Pink
            };

        private readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };


        private WidgetConfig CreateConfigFromDirective(VisualDirective d)
        {
            return new WidgetConfig
            {
                ChartType = d.ChartType,
                ColorSentiment = d.ColorSentiment,
                FeatureFlags = d.FeatureFlags ?? new List<string>(),
                FormatRules = d.FormatRules ?? new Dictionary<string, string>(),

                // Map the Axis definitions so we know "What goes where" during a refresh
                AxisMapping = new ConfigAxisMapping
                {
                    X = d.AxisMapping?.XAxisColumn,
                    Y = d.AxisMapping?.YAxisColumns ?? new List<string>(),
                    Series = d.AxisMapping?.SeriesColumn,
                    Size = d.AxisMapping?.SizeColumn
                }
            };
        }

    }

    public static class Extensions { public static Dictionary<string, object> ToDict(this object o, Func<object, object> f = null) => JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(o)); }
}
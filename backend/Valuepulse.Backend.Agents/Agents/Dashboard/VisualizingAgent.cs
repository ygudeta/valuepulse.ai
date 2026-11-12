using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB; // Assuming ColumnInfo is in this namespace

namespace Valuepulse.Backend.Agents.Agents.Dashboard
{
    public class VisualizationAgent
    {
        public Task<OrchestrationResult> ExecuteAsync(List<QueryModel> queryModels)
        {
            var chartComponents = new List<object>();

            foreach (var queryModel in queryModels)
            {
                if (queryModel?.Output?.Rows?.Data == null || !queryModel.Output.Rows.Data.Any())
                    continue;

                string chartType = queryModel.RecommendedChartType ?? GetFallbackChartType(queryModel);
                chartComponents.Add(CreateChartByType(queryModel, queryModel.Title, chartType));
            }

            return Task.FromResult(new OrchestrationResult
            {
                Output = chartComponents,
                ShouldTerminate = true
            });
        }

        // --- NEW METHOD START ---
        // Moved from SqlAgent to make it reusable by the Orchestrator.
        public bool IsDataChartable(QueryModel queryModel)
        {
            if (queryModel?.Output?.Rows?.Data == null || !queryModel.Output.Rows.Data.Any())
            {
                return false;
            }

            var columns = queryModel.Output.Columns.Data;
            // Check for at least one categorical and one numeric column.
            if (columns.Count < 2) return false;

            bool hasNumericColumn = columns.Any(IsNumericColumn);
            bool hasCategoricalColumn = columns.Any(c => !IsNumericColumn(c));

            return hasNumericColumn && hasCategoricalColumn;
        }

        // Helper for IsDataChartable
        private bool IsNumericColumn(ColumnInfo col)
        {
            if (col?.Type == null) return false;
            var type = col.Type.ToLowerInvariant();
            return type.Contains("int") || type.Contains("decimal") || type.Contains("double") || type.Contains("float") || type.Contains("number") || type.Contains("long");
        }
        // --- NEW METHOD END ---

        private object CreateChartByType(QueryModel queryModel, string title, string chartType)
        {
            var normalizedChartType = chartType.ToLowerInvariant().Replace(" ", "");
            try
            {
                switch (normalizedChartType)
                {
                    case "kpi": return CreateKpiCard(queryModel, title);
                    case "bar": return CreateBarChart(queryModel, title);
                    case "line": return CreateLineChart(queryModel, title);
                    case "pie": return CreatePieChart(queryModel, title);
                    case "radar": return CreateRadarChart(queryModel, title);
                    case "waterfall": return CreateWaterfallChart(queryModel, title);
                    case "funnel": return CreateFunnelChart(queryModel, title);
                    case "gauge": return CreateGaugeChart(queryModel, title);
                    case "treemap": return CreateTreemapChart(queryModel, title);
                    case "scatter": return CreateScatterPlotChart(queryModel, title);
                    case "bubble": return CreateBubbleChart(queryModel, title);
                    case "heatmap": return CreateHeatmapChart(queryModel, title);
                    case "sankey": return CreateSankeyDiagram(queryModel, title);
                    case "table": default: return CreateTable(queryModel, title);
                }
            }
            catch (Exception)
            {
                return CreateTable(queryModel, $"Error: Could not render '{title}' as a {chartType}.");
            }
        }

        #region Chart Creation Methods

        private object CreateKpiCard(QueryModel query, string title) => new { type = "kpi", title, value = query.Output.Rows.Data.FirstOrDefault()?.FirstOrDefault(), executedSql = query.ExecutedSql };
        private object CreateTable(QueryModel query, string title) => new { type = "table", title, size = "large", header = query.Output.Columns.Data.Select(c => c.Name).ToList(), rows = query.Output.Rows.Data, executedSql = query.ExecutedSql };

        private object CreateBarChart(QueryModel query, string title) => CreateSeriesChart(query, title, "bar");
        private object CreateLineChart(QueryModel query, string title) => CreateSeriesChart(query, title, "line");

        private object CreateSeriesChart(QueryModel query, string title, string chartType)
        {
            var columns = query.Output.Columns.Data.ToList();
            var rows = query.Output.Rows.Data.Where(r => r != null && r.Any()).ToList();

            if (columns.Count >= 3 && (IsNumericColumn(columns[2]) || columns.Count(IsNumericColumn) == 1))
            {
                var numericColIndex = columns.FindIndex(IsNumericColumn);
                if (numericColIndex < 0) numericColIndex = 2;

                var dimensionIndex = 0;
                var seriesIndex = 1;

                var xAxisLabels = rows.Select(r => r[dimensionIndex]?.ToString()).Distinct().OrderBy(x => x).ToList();
                var seriesNames = rows.Select(r => r[seriesIndex]?.ToString()).Distinct().OrderBy(x => x).ToList();

                var seriesData = seriesNames.Select(seriesName => new
                {
                    name = seriesName,
                    type = chartType,
                    smooth = chartType == "line",
                    emphasis = new { focus = "series" },
                    data = xAxisLabels.Select(label => {
                        var row = rows.FirstOrDefault(r => r[dimensionIndex]?.ToString() == label && r[seriesIndex]?.ToString() == seriesName);
                        return row != null ? row[numericColIndex] : null;
                    }).ToList()
                }).ToList();

                return new
                {
                    type = "chart",
                    title,
                    size = "large",
                    executedSql = query.ExecutedSql,
                    option = new
                    {
                        tooltip = new { trigger = "axis" },
                        legend = new { data = seriesNames, top = "bottom" },
                        xAxis = new { type = "category", data = xAxisLabels },
                        yAxis = new { type = "value" },
                        series = seriesData,
                        grid = new { left = "3%", right = "4%", bottom = "15%", containLabel = true }
                    }
                };
            }

            var xIndex = columns.FindIndex(c => !IsNumericColumn(c));
            if (xIndex == -1) xIndex = 0; // Fallback
            var yIndex = columns.FindIndex(IsNumericColumn);
            if (yIndex == -1) yIndex = 1; // Fallback

            string xAxisName = columns[xIndex].Name;
            string yAxisName = columns[yIndex].Name;

            return new
            {
                type = "chart",
                title,
                size = "medium",
                executedSql = query.ExecutedSql,
                option = new
                {
                    tooltip = new { trigger = "axis" },
                    xAxis = new { type = "category", name = xAxisName, data = rows.Select(r => r[xIndex]).ToList() },
                    yAxis = new { type = "value", name = yAxisName },
                    series = new[] { new { data = rows.Select(r => r[yIndex]).ToList(), type = chartType, smooth = chartType == "line" } }
                }
            };
        }

        private object CreatePieChart(QueryModel query, string title)
        {
            var pieData = query.Output.Rows.Data.Where(r => r != null && r.Count > 1).Select(r => new { value = r[1], name = r[0] }).ToList();
            return new { type = "chart", title, size = "medium", executedSql = query.ExecutedSql, option = new { tooltip = new { trigger = "item" }, legend = new { top = "bottom" }, series = new[] { new { type = "pie", radius = "70%", data = pieData, emphasis = new { itemStyle = new { shadowBlur = 10, shadowOffsetX = 0, shadowColor = "rgba(0, 0, 0, 0.5)" } } } }, grid = new { bottom = "20%" } } };
        }

        private object CreateRadarChart(QueryModel query, string title)
        {
            var columns = query.Output.Columns.Data;
            var rows = query.Output.Rows.Data.Where(r => r != null && r.Any()).ToList();
            var indicators = columns.Skip(1).Select(c => new { name = c.Name }).ToList();
            var seriesData = rows.Where(r => r.Count > indicators.Count)
                                 .Select(r => new { name = r[0]?.ToString(), value = r.Skip(1).ToList() }).ToList();

            return new { type = "chart", title, size = "large", executedSql = query.ExecutedSql, option = new { tooltip = new { trigger = "item" }, legend = new { data = seriesData.Select(s => s.name).ToList() }, radar = new { indicator = indicators }, series = new[] { new { type = "radar", data = seriesData } } } };
        }

        private object CreateWaterfallChart(QueryModel query, string title)
        {
            var rows = query.Output.Rows.Data.Where(r => r != null && r.Count > 1).ToList();
            var data = new List<object>();
            decimal total = 0;
            data.Add("Start");

            foreach (var row in rows)
            {
                if (decimal.TryParse(row[1]?.ToString(), out var val)) { data.Add(val); total += val; } else { data.Add(0); }
            }
            data.Add(new { value = total, itemStyle = new { color = "#666" } });

            return new { type = "chart", title, size = "large", executedSql = query.ExecutedSql, option = new { xAxis = new { type = "category", data = new[] { "Start" }.Concat(rows.Select(r => r[0].ToString())).Concat(new[] { "Total" }).ToList() }, yAxis = new { type = "value" }, series = new[] { new { type = "waterfall", data } } } };
        }

        private object CreateFunnelChart(QueryModel query, string title)
        {
            var data = query.Output.Rows.Data.Where(r => r != null && r.Count > 1).Select(r => new { value = r[1], name = r[0] }).ToList();
            return new { type = "chart", title, size = "medium", executedSql = query.ExecutedSql, option = new { tooltip = new { trigger = "item", formatter = "{b} : {c}" }, series = new[] { new { type = "funnel", data } } } };
        }

        private object CreateGaugeChart(QueryModel query, string title)
        {
            var value = query.Output.Rows.Data.FirstOrDefault()?.FirstOrDefault() ?? 0;
            return new { type = "chart", title, size = "small", executedSql = query.ExecutedSql, option = new { series = new[] { new { type = "gauge", detail = new { formatter = "{value}" }, data = new[] { new { value, name = title } } } } } };
        }

        private object CreateTreemapChart(QueryModel query, string title)
        {
            var data = query.Output.Rows.Data.Where(r => r != null && r.Count > 2).Select(r => new { name = r[1], value = r[2], path = $"{r[0]}/{r[1]}" }).ToList();
            return new { type = "chart", title, size = "large", executedSql = query.ExecutedSql, option = new { series = new[] { new { type = "treemap", data } } } };
        }

        private object CreateScatterPlotChart(QueryModel query, string title)
        {
            var data = query.Output.Rows.Data.Where(r => r != null && r.Count > 1).Select(r => new[] { r[0], r[1] }).ToList();
            return new { type = "chart", title, size = "medium", executedSql = query.ExecutedSql, option = new { xAxis = new { type = "value" }, yAxis = new { type = "value" }, series = new[] { new { type = "scatter", data } } } };
        }

        private object CreateBubbleChart(QueryModel query, string title)
        {
            var data = query.Output.Rows.Data.Where(r => r != null && r.Count > 3).Select(r => new object[] { r[0], r[1], r[2], r[3] }).ToList();
            return new { type = "chart", title, size = "large", executedSql = query.ExecutedSql, option = new { xAxis = new { type = "value" }, yAxis = new { type = "value" }, series = new[] { new { type = "scatter", symbolSize = "function(data){ return Math.sqrt(data[2]) * 2; }", data } } } };
        }

        private object CreateHeatmapChart(QueryModel query, string title)
        {
            var validRows = query.Output.Rows.Data.Where(r => r != null && r.Count > 2).ToList();
            var xLabels = validRows.Select(r => r[0]).Distinct().ToList();
            var yLabels = validRows.Select(r => r[1]).Distinct().ToList();
            var data = validRows.Select(r => new[] { xLabels.IndexOf(r[0]), yLabels.IndexOf(r[1]), r[2] }).ToList();
            return new { type = "chart", title, size = "large", executedSql = query.ExecutedSql, option = new { xAxis = new { type = "category", data = xLabels }, yAxis = new { type = "category", data = yLabels }, visualMap = new { min = 0, max = 10000, calculable = true, orient = "horizontal", left = "center" }, series = new[] { new { type = "heatmap", data } } } };
        }

        private object CreateSankeyDiagram(QueryModel query, string title)
        {
            var rows = query.Output.Rows.Data.Where(r => r != null && r.Count > 2).ToList();
            var nodes = rows.Select(r => r[0].ToString()).Concat(rows.Select(r => r[1].ToString())).Distinct().Select(name => new { name }).ToList();
            var links = rows.Select(r => new { source = r[0].ToString(), target = r[1].ToString(), value = r[2] }).ToList();
            return new { type = "chart", title, size = "large", executedSql = query.ExecutedSql, option = new { series = new[] { new { type = "sankey", nodes, links, emphasis = new { focus = "adjacency" } } } } };
        }
        #endregion

        private string GetFallbackChartType(QueryModel queryModel)
        {
            var columns = queryModel.Output.Columns.Data;
            if (columns.Count == 1 && IsNumericColumn(columns[0])) return "kpi";
            if (columns.Count >= 2) return "bar"; // Default to bar for 2 or more columns
            return "table";
        }
    }
}
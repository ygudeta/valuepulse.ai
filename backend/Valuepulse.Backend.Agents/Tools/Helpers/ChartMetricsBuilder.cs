using System;
using System.Collections.Generic;
using System.Linq;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// Shared chart-axis placement for <see cref="Metrics"/> (x, y, single), aligned with
    /// <c>VisualizationTool</c> behavior: resolve slots from <see cref="MetricInfo"/> / <see cref="DimensionInfo"/>
    /// via SqlAlias and Name, and populate optional <see cref="SemanticView"/> fields when available.
    /// </summary>
    public static class ChartMetricsBuilder
    {
        public static Metrics BuildMetrics(ExecutedQueryContext ctx)
        {
            var m = new Metrics { X = new List<SemanticView>(), Y = new List<SemanticView>(), Single = new List<SemanticView>() };

            var map = ctx.Directive?.AxisMapping;
            string type = ctx.Directive?.ChartType?.ToLowerInvariant()
                          ?? ctx.QueryResult?.RecommendedChartType?.ToLowerInvariant()
                          ?? "table";

            bool hasSpecificMapping = map != null &&
                                     (!string.IsNullOrEmpty(map.XAxisColumn) ||
                                      (map.YAxisColumns != null && map.YAxisColumns.Any()));

            if (!hasSpecificMapping)
            {
                bool isSingleBucketChart = type.Contains("kpi") || type.Contains("gauge") || type.Contains("card")
                    || IsPieLikeChartType(type) || type.Contains("funnel");

                if (isSingleBucketChart)
                {
                    if (ctx.Metrics != null)
                        foreach (var mt in ctx.Metrics.Where(x => x != null))
                            AddIfNotNull(m.Single, FromMetricInfo(mt));
                    if (ctx.Dimensions != null)
                        foreach (var d in ctx.Dimensions.Where(x => x != null))
                            AddIfNotNull(m.X, FromDimensionInfo(d));
                }
                else
                {
                    if (ctx.Dimensions != null)
                        foreach (var d in ctx.Dimensions.Where(x => x != null))
                            AddIfNotNull(m.X, FromDimensionInfo(d));
                    if (ctx.Metrics != null)
                        foreach (var mt in ctx.Metrics.Where(x => x != null))
                            AddIfNotNull(m.Y, FromMetricInfo(mt));
                }

                if (IsTableChartType(type))
                    ConsolidateTableMetrics(m);
                return m;
            }

            SemanticView FindField(string name, string defaultFlag)
            {
                if (string.IsNullOrEmpty(name)) return null;

                var met = ctx.Metrics?.FirstOrDefault(x =>
                    x != null &&
                    ((!string.IsNullOrEmpty(x.SqlAlias) && x.SqlAlias.Equals(name, StringComparison.OrdinalIgnoreCase)) ||
                     (!string.IsNullOrEmpty(x.Name) && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))));
                if (met != null) return FromMetricInfo(met);

                var dim = ctx.Dimensions?.FirstOrDefault(x =>
                    x != null &&
                    ((!string.IsNullOrEmpty(x.SqlAlias) && x.SqlAlias.Equals(name, StringComparison.OrdinalIgnoreCase)) ||
                     (!string.IsNullOrEmpty(x.Name) && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))));
                if (dim != null) return FromDimensionInfo(dim);

                return SemanticViewFromOutputColumn(FindOutputColumn(ctx, name), defaultFlag);
            }

            if (type.Contains("map"))
            {
                string lonCol = map.XAxisColumn;
                string latCol = map.YAxisColumns?.FirstOrDefault();

                if (!string.IsNullOrEmpty(map.XAxisColumn)) AddIfNotNull(m.X, FindField(map.XAxisColumn, "dimension"));
                if (map.YAxisColumns?.Any() == true) AddIfNotNull(m.Y, FindField(map.YAxisColumns[0], "dimension"));

                if (!string.IsNullOrEmpty(map.SizeColumn))
                    AddIfNotNull(m.Single, FindField(map.SizeColumn, "measure"));

                if (map.YAxisColumns != null && map.YAxisColumns.Count > 1)
                    foreach (var col in map.YAxisColumns.Skip(1))
                        AddIfNotNull(m.Single, FindField(col, "measure"));

                if (!string.IsNullOrEmpty(map.SeriesColumn))
                    AddIfNotNull(m.Single, FindField(map.SeriesColumn, "dimension"));

                AddMapNonGeoSemanticsToSingle(ctx, m, lonCol, latCol, map);
            }
            else if (type.Contains("scatter") || type.Contains("bubble"))
            {
                if (!string.IsNullOrEmpty(map.XAxisColumn)) AddIfNotNull(m.X, FindField(map.XAxisColumn, "measure"));
                if (map.YAxisColumns?.Any() == true) AddIfNotNull(m.Y, FindField(map.YAxisColumns[0], "measure"));

                if (!string.IsNullOrEmpty(map.SizeColumn))
                    AddIfNotNull(m.Single, FindField(map.SizeColumn, "measure"));
            }
            else if (type.Contains("kpi") || type.Contains("gauge") || type.Contains("card"))
            {
                if (map.YAxisColumns != null)
                    foreach (var col in map.YAxisColumns)
                        AddIfNotNull(m.Single, FindField(col, "measure"));
            }
            else if (IsPieLikeChartType(type) || type.Contains("funnel"))
            {
                if (!string.IsNullOrEmpty(map.XAxisColumn)) AddIfNotNull(m.X, FindField(map.XAxisColumn, "dimension"));
                if (map.YAxisColumns?.Any() == true) AddIfNotNull(m.Single, FindField(map.YAxisColumns[0], "measure"));
            }
            else
            {
                if (!string.IsNullOrEmpty(map.XAxisColumn))
                    AddIfNotNull(m.X, FindField(map.XAxisColumn, "dimension"));

                if (map.YAxisColumns != null)
                    foreach (var col in map.YAxisColumns)
                        AddIfNotNull(m.Y, FindField(col, "measure"));

                if (!string.IsNullOrEmpty(map.SeriesColumn))
                    AddIfNotNull(m.Single, FindField(map.SeriesColumn, "dimension"));
            }

            if (IsTableChartType(type))
                ConsolidateTableMetrics(m);
            else
                BackfillChartMetricsSlots(ctx, type, m, map);

            return m;
        }

        private static bool IsPieLikeChartType(string type)
        {
            if (string.IsNullOrEmpty(type)) return false;
            return type.Contains("pie") || type.Contains("donut") || type.Contains("doughnut");
        }

        private static ColumnInfo FindOutputColumn(ExecutedQueryContext ctx, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var cols = ctx.QueryResult?.Output?.Columns?.Data;
            if (cols == null) return null;
            return cols.FirstOrDefault(c => c != null && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        private static SemanticView SemanticViewFromOutputColumn(ColumnInfo col, string preferredFlag)
        {
            if (col == null) return null;
            string flag = preferredFlag;
            if (!string.IsNullOrEmpty(col.Kind))
            {
                if (col.Kind.Equals("Metric", StringComparison.OrdinalIgnoreCase)) flag = "measure";
                else flag = "dimension";
            }
            return new SemanticView
            {
                Id = col.Name,
                Name = col.Name,
                Flag = flag,
                SqlAlias = col.Name,
                Type = col.Type
            };
        }

        /// <summary>
        /// Ensures X/Y/Single are populated when axis names match query output but not ctx.Metrics/Dimensions,
        /// or when mapping is partial (e.g. chart type overridden without full remapping).
        /// </summary>
        private static void BackfillChartMetricsSlots(ExecutedQueryContext ctx, string type, Metrics m, AxisMapping map)
        {
            if (m == null || ctx?.QueryResult?.Output?.Columns?.Data == null) return;
            var cols = ctx.QueryResult.Output.Columns.Data;

            if (IsPieLikeChartType(type) || type.Contains("funnel"))
            {
                if (m.X == null || !m.X.Any())
                {
                    if (!string.IsNullOrEmpty(map?.XAxisColumn))
                        AddIfNotNull(m.X, SemanticViewFromOutputColumn(FindOutputColumn(ctx, map.XAxisColumn), "dimension"));
                    if (m.X == null || !m.X.Any())
                    {
                        var d = cols.FirstOrDefault(c => c != null && !IsMetricKind(c));
                        AddIfNotNull(m.X, SemanticViewFromOutputColumn(d, "dimension"));
                    }
                }
                if (m.Single == null || !m.Single.Any())
                {
                    var yName = map?.YAxisColumns?.FirstOrDefault();
                    if (!string.IsNullOrEmpty(yName))
                        AddIfNotNull(m.Single, SemanticViewFromOutputColumn(FindOutputColumn(ctx, yName), "measure"));
                    if (m.Single == null || !m.Single.Any())
                    {
                        var met = cols.FirstOrDefault(c => c != null && IsMetricKind(c));
                        AddIfNotNull(m.Single, SemanticViewFromOutputColumn(met, "measure"));
                    }
                }
                return;
            }

            if (type.Contains("kpi") || type.Contains("gauge") || type.Contains("card"))
            {
                if (m.Single == null || !m.Single.Any())
                {
                    if (map?.YAxisColumns != null)
                    {
                        foreach (var colName in map.YAxisColumns)
                            AddIfNotNull(m.Single, SemanticViewFromOutputColumn(FindOutputColumn(ctx, colName), "measure"));
                    }
                    if (m.Single == null || !m.Single.Any())
                    {
                        var met = cols.FirstOrDefault(c => c != null && IsMetricKind(c));
                        AddIfNotNull(m.Single, SemanticViewFromOutputColumn(met, "measure"));
                    }
                }
                return;
            }

            if (type.Contains("scatter") || type.Contains("bubble"))
            {
                if ((m.X == null || !m.X.Any()) && !string.IsNullOrEmpty(map?.XAxisColumn))
                    AddIfNotNull(m.X, SemanticViewFromOutputColumn(FindOutputColumn(ctx, map.XAxisColumn), "measure"));
                if ((m.Y == null || !m.Y.Any()) && map?.YAxisColumns?.Any() == true)
                    AddIfNotNull(m.Y, SemanticViewFromOutputColumn(FindOutputColumn(ctx, map.YAxisColumns[0]), "measure"));
                return;
            }

            if (type.Contains("map"))
                return;

            // Cartesian: bar, line, heatmap, sankey, etc.
            if (m.X == null || !m.X.Any())
            {
                if (!string.IsNullOrEmpty(map?.XAxisColumn))
                    AddIfNotNull(m.X, SemanticViewFromOutputColumn(FindOutputColumn(ctx, map.XAxisColumn), "dimension"));
                if (m.X == null || !m.X.Any())
                {
                    var d = cols.FirstOrDefault(c => c != null && !IsMetricKind(c));
                    AddIfNotNull(m.X, SemanticViewFromOutputColumn(d, "dimension"));
                }
            }
            if (m.Y == null || !m.Y.Any())
            {
                if (map?.YAxisColumns != null)
                {
                    foreach (var colName in map.YAxisColumns)
                        AddIfNotNull(m.Y, SemanticViewFromOutputColumn(FindOutputColumn(ctx, colName), "measure"));
                }
                if (m.Y == null || !m.Y.Any())
                {
                    foreach (var c in cols.Where(c => c != null && IsMetricKind(c)))
                        AddIfNotNull(m.Y, SemanticViewFromOutputColumn(c, "measure"));
                }
            }
        }

        private static bool IsMetricKind(ColumnInfo c) =>
            c != null && string.Equals(c.Kind, "Metric", StringComparison.OrdinalIgnoreCase);

        private static bool IsTableChartType(string type) =>
            string.Equals(type?.Trim(), "table", StringComparison.OrdinalIgnoreCase);

        private static bool MatchesColumnName(string name, string sqlAlias, string columnHint)
        {
            if (string.IsNullOrEmpty(columnHint)) return false;
            return (!string.IsNullOrEmpty(sqlAlias) && sqlAlias.Equals(columnHint, StringComparison.OrdinalIgnoreCase))
                   || (!string.IsNullOrEmpty(name) && name.Equals(columnHint, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Map: lon/lat stay in X/Y; other dimensions and measures (not geo axes; size metric skipped when already mapped) go to <see cref="Metrics.Single"/>.
        /// </summary>
        private static void AddMapNonGeoSemanticsToSingle(ExecutedQueryContext ctx, Metrics m, string lonCol, string latCol, AxisMapping axisMap)
        {
            bool IsGeoAxis(string name, string sqlAlias) =>
                MatchesColumnName(name, sqlAlias, lonCol) || MatchesColumnName(name, sqlAlias, latCol);

            if (ctx.Dimensions != null)
            {
                foreach (var d in ctx.Dimensions.Where(x => x != null))
                {
                    if (IsGeoAxis(d.Name, d.SqlAlias)) continue;
                    AddIfNotNull(m.Single, FromDimensionInfo(d));
                }
            }

            if (ctx.Metrics != null)
            {
                foreach (var mt in ctx.Metrics.Where(x => x != null))
                {
                    if (IsGeoAxis(mt.Name, mt.SqlAlias)) continue;
                    if (!string.IsNullOrEmpty(axisMap?.SizeColumn) &&
                        MatchesColumnName(mt.Name, mt.SqlAlias, axisMap.SizeColumn))
                        continue;
                    AddIfNotNull(m.Single, FromMetricInfo(mt));
                }
            }
        }

        /// <summary>
        /// Table widgets: axis mapping still reflects X/Y/series selection, but <see cref="Metrics"/>
        /// exposes every resolved field in <see cref="Metrics.Single"/> only (order: X, then Y, then Single).
        /// </summary>
        private static void ConsolidateTableMetrics(Metrics m)
        {
            if (m?.X == null || m.Y == null || m.Single == null) return;

            var merged = new List<SemanticView>();
            foreach (var list in new[] { m.X, m.Y, m.Single })
            {
                foreach (var item in list)
                    AddIfNotNull(merged, item);
            }

            m.X.Clear();
            m.Y.Clear();
            m.Single.Clear();
            foreach (var item in merged)
                m.Single.Add(item);
        }

        /// <summary>
        /// KPI widgets: align the single value slot to the metric that best matches the selected output column.
        /// </summary>
        public static void AlignKpiSingleToColumn(ExecutedQueryContext ctx, Metrics chartMetrics, string columnName)
        {
            if (chartMetrics?.Single == null || string.IsNullOrEmpty(columnName)) return;

            var met = ctx.Metrics?.FirstOrDefault(x =>
                x != null &&
                ((!string.IsNullOrEmpty(x.SqlAlias) && x.SqlAlias.Equals(columnName, StringComparison.OrdinalIgnoreCase)) ||
                 (!string.IsNullOrEmpty(x.Name) && x.Name.Equals(columnName, StringComparison.OrdinalIgnoreCase))));

            if (met != null)
            {
                chartMetrics.Single.Clear();
                chartMetrics.Single.Add(FromMetricInfo(met));
                return;
            }

            chartMetrics.Single.Clear();
            chartMetrics.Single.Add(new SemanticView
            {
                Id = columnName,
                Name = columnName,
                Flag = "measure"
            });
        }

        public static SemanticView FromMetricInfo(MetricInfo m)
        {
            if (m == null) return null;
            return new SemanticView
            {
                Id = m.Id,
                Name = m.Name,
                Flag = "measure",
                Expression = m.Expression,
                SqlAlias = m.SqlAlias,
                Format = m.Format,
                Type = InferMeasureType(m)
            };
        }

        public static SemanticView FromDimensionInfo(DimensionInfo d)
        {
            if (d == null) return null;
            return new SemanticView
            {
                Id = d.Id,
                Name = d.Name,
                Flag = "dimension",
                Expression = d.Expression,
                SqlAlias = d.SqlAlias,
                Type = string.IsNullOrEmpty(d.Type) ? null : d.Type
            };
        }

        private static string InferMeasureType(MetricInfo m)
        {
            if (m?.Format != null)
            {
                if (m.Format.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                    m.Format.Contains("Percent", StringComparison.OrdinalIgnoreCase))
                    return "float";
            }
            return null;
        }

        private static void AddIfNotNull(List<SemanticView> list, SemanticView item)
        {
            if (item == null || list == null) return;
            if (!list.Any(x => string.Equals(x.Id, item.Id, StringComparison.OrdinalIgnoreCase)))
                list.Add(item);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;

namespace ValuePulse.Backend.API.Hubs
{
    /// <summary>
    /// Overlays friendly labels from enriched <see cref="DatasetReference"/> rows onto widget measures,
    /// dimensions, and <see cref="Metrics"/> slots. Optionally falls back to all board datasets when
    /// the widget has no <see cref="WidgetCommon.Semantic"/> and no <c>usedTableIds</c> (e.g. BI detail read).
    /// </summary>
    public static class WidgetDatasetFriendlyLabelsHelper
    {
        public static void ApplyDatasetFriendlyLabels(
            WidgetCommon widget,
            ChartComponent? component,
            OrchestrationContext context,
            HashSet<string>? usedTableIds,
            bool fallbackToAllDatasetsWhenUnscoped = false)
        {
            if (context.Datasets == null || !context.Datasets.Any())
                return;

            var datasets = ResolveDatasetsForWidget(context.Datasets, widget, usedTableIds, fallbackToAllDatasetsWhenUnscoped);
            if (!datasets.Any())
                return;

            if (widget.Measures != null)
            {
                foreach (var wm in widget.Measures)
                {
                    var match = FindMeasureInDatasets(datasets, wm?.Id, wm?.Name, component?.UsedMetrics);
                    if (match != null)
                        MergeMeasureFromDataset(wm, match);
                }
            }

            if (widget.Dimensions != null)
            {
                foreach (var wd in widget.Dimensions)
                {
                    var match = FindDimensionInDatasets(datasets, wd?.Id, wd?.Name, component?.UsedDimensions);
                    if (match != null)
                        MergeDimensionFromDataset(wd, match);
                }
            }

            if (widget.Metrics == null)
                return;

            void ApplySemantic(SemanticView sv)
            {
                if (sv == null || string.IsNullOrEmpty(sv.Id)) return;

                if (string.Equals(sv.Flag, "measure", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(sv.Flag, "numeric", StringComparison.OrdinalIgnoreCase))
                {
                    var match = FindMeasureInDatasets(datasets, sv.Id, sv.Name, component?.UsedMetrics);
                    if (match != null)
                    {
                        if (!string.IsNullOrEmpty(match.Label)) sv.Display ??= match.Label;
                        sv.Description ??= match.Description;
                        sv.Expression ??= match.Expression;
                        sv.Type ??= match.DataType;
                        if (match.Synonym != null && match.Synonym.Count > 0)
                            sv.Synonym ??= string.Join(", ", match.Synonym);
                    }
                }
                else
                {
                    var match = FindDimensionInDatasets(datasets, sv.Id, sv.Name, component?.UsedDimensions);
                    if (match != null)
                    {
                        if (!string.IsNullOrEmpty(match.Label)) sv.Display ??= match.Label;
                        sv.Description ??= match.Description;
                        sv.Type ??= match.Type;
                        if (match.Synonym != null && match.Synonym.Count > 0)
                            sv.Synonym ??= string.Join(", ", match.Synonym);
                    }
                }
            }

            if (widget.Metrics.X != null) foreach (var sv in widget.Metrics.X) ApplySemantic(sv);
            if (widget.Metrics.Y != null) foreach (var sv in widget.Metrics.Y) ApplySemantic(sv);
            if (widget.Metrics.Single != null) foreach (var sv in widget.Metrics.Single) ApplySemantic(sv);
        }

        public static List<DatasetReference> ResolveDatasetsForWidget(
            List<DatasetReference> all,
            WidgetCommon widget,
            HashSet<string>? usedTableIds,
            bool fallbackToAllDatasetsWhenUnscoped)
        {
            if (usedTableIds != null && usedTableIds.Count > 0)
            {
                var list = all.Where(d => d?.Id != null && usedTableIds.Contains(d.Id)).ToList();
                if (list.Any()) return list;
            }

            if (!string.IsNullOrEmpty(widget.Semantic))
            {
                var one = all.Where(d => d != null && string.Equals(d.Id, widget.Semantic, StringComparison.OrdinalIgnoreCase)).ToList();
                if (one.Any()) return one;
            }

            if (fallbackToAllDatasetsWhenUnscoped && all != null && all.Count > 0)
                return all.Where(d => d != null).ToList();

            return new List<DatasetReference>();
        }

        private static void MergeMeasureFromDataset(Measure target, Measure source)
        {
            if (target == null || source == null) return;
            if (!string.IsNullOrEmpty(source.Label)) target.Label = source.Label;
            if (!string.IsNullOrEmpty(source.Description)) target.Description = source.Description;
            if (!string.IsNullOrEmpty(source.Expression)) target.Expression = source.Expression;
            if (!string.IsNullOrEmpty(source.DataType)) target.DataType = source.DataType;
            if (!string.IsNullOrEmpty(source.Name)) target.Name = source.Name;
        }

        private static void MergeDimensionFromDataset(Dimension target, Dimension source)
        {
            if (target == null || source == null) return;
            if (!string.IsNullOrEmpty(source.Label)) target.Label = source.Label;
            if (!string.IsNullOrEmpty(source.Description)) target.Description = source.Description;
            if (!string.IsNullOrEmpty(source.Type)) target.Type = source.Type;
            if (!string.IsNullOrEmpty(source.Name)) target.Name = source.Name;
        }

        private static bool FieldKeyMatches(string? id, string? name, string? candId, string? candName)
        {
            if (!string.IsNullOrEmpty(id))
            {
                if (!string.IsNullOrEmpty(candId) && string.Equals(id, candId, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!string.IsNullOrEmpty(candName) && string.Equals(id, candName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (!string.IsNullOrEmpty(name))
            {
                if (!string.IsNullOrEmpty(candId) && string.Equals(name, candId, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!string.IsNullOrEmpty(candName) && string.Equals(name, candName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static Measure? FindMeasureInDatasets(
            List<DatasetReference> datasets,
            string? id,
            string? name,
            List<MetricInfo>? usedMetrics)
        {
            foreach (var ds in datasets)
            {
                var m = FindMeasureInDataset(ds, id, name);
                if (m != null) return m;
            }

            if (usedMetrics == null || !usedMetrics.Any())
                return null;

            foreach (var um in usedMetrics)
            {
                if (um == null) continue;
                bool linkedToField =
                    (!string.IsNullOrEmpty(id) &&
                     (string.Equals(id, um.SqlAlias, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(id, um.Name, StringComparison.OrdinalIgnoreCase))) ||
                    (!string.IsNullOrEmpty(name) &&
                     (string.Equals(name, um.SqlAlias, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(name, um.Name, StringComparison.OrdinalIgnoreCase)));
                if (!linkedToField) continue;

                foreach (var ds in datasets)
                {
                    var m = FindMeasureInDataset(ds, um.Name, um.Name);
                    if (m != null) return m;
                    if (!string.IsNullOrEmpty(um.Id))
                    {
                        m = FindMeasureInDataset(ds, um.Id, um.Name);
                        if (m != null) return m;
                    }
                }
            }

            return null;
        }

        private static Measure? FindMeasureInDataset(DatasetReference? ds, string? id, string? name)
        {
            if (ds?.Measures == null) return null;
            foreach (var m in ds.Measures)
            {
                if (m != null && FieldKeyMatches(id, name, m.Id, m.Name))
                    return m;
            }
            return null;
        }

        private static Dimension? FindDimensionInDatasets(
            List<DatasetReference> datasets,
            string? id,
            string? name,
            List<DimensionInfo>? usedDimensions)
        {
            foreach (var ds in datasets)
            {
                var d = FindDimensionInDataset(ds, id, name);
                if (d != null) return d;
            }

            if (usedDimensions == null || !usedDimensions.Any())
                return null;

            foreach (var ud in usedDimensions)
            {
                if (ud == null) continue;
                bool linkedToField =
                    (!string.IsNullOrEmpty(id) &&
                     (string.Equals(id, ud.SqlAlias, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(id, ud.Name, StringComparison.OrdinalIgnoreCase))) ||
                    (!string.IsNullOrEmpty(name) &&
                     (string.Equals(name, ud.SqlAlias, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(name, ud.Name, StringComparison.OrdinalIgnoreCase)));
                if (!linkedToField) continue;

                foreach (var ds in datasets)
                {
                    var d = FindDimensionInDataset(ds, ud.Name, ud.Name);
                    if (d != null) return d;
                    if (!string.IsNullOrEmpty(ud.Id))
                    {
                        d = FindDimensionInDataset(ds, ud.Id, ud.Name);
                        if (d != null) return d;
                    }
                }
            }

            return null;
        }

        private static Dimension? FindDimensionInDataset(DatasetReference? ds, string? id, string? name)
        {
            if (ds?.Dimensions != null)
            {
                foreach (var d in ds.Dimensions)
                {
                    if (d != null && FieldKeyMatches(id, name, d.Id, d.Name))
                        return d;
                }
            }
            if (ds?.Columns != null)
            {
                foreach (var c in ds.Columns)
                {
                    if (c != null && FieldKeyMatches(id, name, c.Id, c.Name))
                        return c;
                }
            }
            return null;
        }
    }
}

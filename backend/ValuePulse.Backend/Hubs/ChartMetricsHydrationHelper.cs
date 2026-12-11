using System;
using System.Collections.Generic;
using System.Linq;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.Graph.Semantic;
using GraphDimension = ValuePulse.Backend.Models.Graph.Semantic.Dimension;
using GraphMeasure = ValuePulse.Backend.Models.Graph.Semantic.Measure;

namespace ValuePulse.Backend.API.Hubs
{
    /// <summary>
    /// Enriches <see cref="Metrics"/> (x / y / single) with fields available from
    /// <see cref="MetricInfo"/>/<see cref="DimensionInfo"/>, graph semantics, and enriched datasets.
    /// </summary>
    public static class ChartMetricsHydrationHelper
    {
        public static void Hydrate(Metrics? metrics, ChartComponent? component, OrchestrationContext? context)
        {
            if (metrics == null || context == null) return;

            var views = context.SemanticViews ?? new List<SemanticViewVertex>();
            var datasets = context.Datasets;

            void EnrichList(List<SemanticView>? list)
            {
                if (list == null) return;
                foreach (var sv in list)
                    EnrichOne(sv, component, views, datasets);
            }

            EnrichList(metrics.X);
            EnrichList(metrics.Y);
            EnrichList(metrics.Single);
        }

        private static void EnrichOne(
            SemanticView sv,
            ChartComponent? component,
            IEnumerable<SemanticViewVertex> views,
            List<DatasetReference>? datasets)
        {
            if (sv == null) return;

            var usedM = component?.UsedMetrics;
            var usedD = component?.UsedDimensions;

            MetricInfo? mi = FindMetricInfo(sv, usedM);
            DimensionInfo? di = FindDimensionInfo(sv, usedD);

            if (string.Equals(sv.Flag, "measure", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sv.Flag, "numeric", StringComparison.OrdinalIgnoreCase))
            {
                if (mi != null)
                {
                    sv.Expression ??= mi.Expression;
                    sv.SqlAlias ??= mi.SqlAlias;
                    sv.Format ??= mi.Format;
                    sv.Type ??= InferMeasureType(mi);
                }

                var gm = FindGraphMeasure(views, sv, mi);
                if (gm != null)
                {
                    sv.Description ??= gm.Description;
                    sv.Display ??= gm.Label;
                    sv.Expression ??= gm.Expression;
                    sv.Type ??= gm.DataType;
                    sv.Synonym ??= JoinSynonyms(gm.Synonyms);
                    sv.Name ??= gm.Name;
                }

                MergeFromDatasetMeasure(sv, datasets, mi);
            }
            else
            {
                if (di != null)
                {
                    sv.Expression ??= di.Expression;
                    sv.SqlAlias ??= di.SqlAlias;
                    sv.Type ??= di.Type;
                }

                var gd = FindGraphDimension(views, sv, di);
                if (gd != null)
                {
                    sv.Description ??= gd.Description;
                    sv.Display ??= gd.Label;
                    sv.Expression ??= gd.Expression;
                    sv.Type ??= gd.DataType;
                    sv.Synonym ??= JoinSynonyms(gd.Synonyms);
                    sv.Name ??= gd.Name;
                }

                MergeFromDatasetDimension(sv, datasets, di);
            }
        }

        private static MetricInfo? FindMetricInfo(SemanticView sv, List<MetricInfo>? list)
        {
            if (list == null) return null;
            return list.FirstOrDefault(m =>
                m != null && FieldKeyMatches(sv.Id, sv.Name, m.Id, m.Name, m.SqlAlias));
        }

        private static DimensionInfo? FindDimensionInfo(SemanticView sv, List<DimensionInfo>? list)
        {
            if (list == null) return null;
            return list.FirstOrDefault(d =>
                d != null && FieldKeyMatches(sv.Id, sv.Name, d.Id, d.Name, d.SqlAlias));
        }

        private static bool FieldKeyMatches(string? id, string? name, string? candId, string? candName, string? candAlias)
        {
            if (!string.IsNullOrEmpty(id))
            {
                if (!string.IsNullOrEmpty(candId) && string.Equals(id, candId, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!string.IsNullOrEmpty(candName) && string.Equals(id, candName, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!string.IsNullOrEmpty(candAlias) && string.Equals(id, candAlias, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (!string.IsNullOrEmpty(name))
            {
                if (!string.IsNullOrEmpty(candId) && string.Equals(name, candId, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!string.IsNullOrEmpty(candName) && string.Equals(name, candName, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!string.IsNullOrEmpty(candAlias) && string.Equals(name, candAlias, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static GraphMeasure? FindGraphMeasure(IEnumerable<SemanticViewVertex> views, SemanticView sv, MetricInfo? mi)
        {
            foreach (var view in views)
            {
                if (view.Measures == null) continue;
                var m = view.Measures.FirstOrDefault(g =>
                    g != null &&
                    (string.Equals(g.Name, sv.Name, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(g.Name, sv.Id, StringComparison.OrdinalIgnoreCase) ||
                     (mi != null && mi.Name != null && string.Equals(g.Name, mi.Name, StringComparison.OrdinalIgnoreCase)) ||
                     (mi != null && !string.IsNullOrEmpty(mi.SqlAlias) && string.Equals(g.Name, mi.SqlAlias, StringComparison.OrdinalIgnoreCase))));
                if (m != null) return m;
            }
            return null;
        }

        private static GraphDimension? FindGraphDimension(IEnumerable<SemanticViewVertex> views, SemanticView sv, DimensionInfo? di)
        {
            foreach (var view in views)
            {
                if (view.Dimensions != null)
                {
                    var d = view.Dimensions.FirstOrDefault(g =>
                        g != null &&
                        (string.Equals(g.Name, sv.Name, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(g.Name, sv.Id, StringComparison.OrdinalIgnoreCase) ||
                         (di != null && di.Name != null && string.Equals(g.Name, di.Name, StringComparison.OrdinalIgnoreCase)) ||
                         (di != null && !string.IsNullOrEmpty(di.SqlAlias) && string.Equals(g.Name, di.SqlAlias, StringComparison.OrdinalIgnoreCase))));
                    if (d != null) return d;
                }
                if (view.TableColumns != null)
                {
                    var c = view.TableColumns.FirstOrDefault(g =>
                        g != null &&
                        (string.Equals(g.Name, sv.Name, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(g.Name, sv.Id, StringComparison.OrdinalIgnoreCase)));
                    if (c != null) return c;
                }
            }
            return null;
        }

        private static void MergeFromDatasetMeasure(SemanticView sv, List<DatasetReference>? datasets, MetricInfo? mi)
        {
            if (datasets == null) return;
            foreach (var ds in datasets)
            {
                if (ds?.Measures == null) continue;
                foreach (var m in ds.Measures)
                {
                    if (m == null) continue;
                    if (!FieldKeyMatches(sv.Id, sv.Name, m.Id, m.Name, null)) continue;
                    sv.Display ??= m.Label;
                    sv.Description ??= m.Description;
                    sv.Expression ??= m.Expression;
                    sv.Type ??= m.DataType;
                    if (m.Synonym != null && m.Synonym.Count > 0)
                        sv.Synonym ??= string.Join(", ", m.Synonym);
                    return;
                }
            }
        }

        private static void MergeFromDatasetDimension(SemanticView sv, List<DatasetReference>? datasets, DimensionInfo? di)
        {
            if (datasets == null) return;
            foreach (var ds in datasets)
            {
                if (ds?.Dimensions != null)
                {
                    foreach (var d in ds.Dimensions)
                    {
                        if (d == null) continue;
                        if (!FieldKeyMatches(sv.Id, sv.Name, d.Id, d.Name, null)) continue;
                        sv.Display ??= d.Label;
                        sv.Description ??= d.Description;
                        sv.Type ??= d.Type;
                        if (d.Synonym != null && d.Synonym.Count > 0)
                            sv.Synonym ??= string.Join(", ", d.Synonym);
                        return;
                    }
                }
                if (ds?.Columns != null)
                {
                    foreach (var c in ds.Columns)
                    {
                        if (c == null) continue;
                        if (!FieldKeyMatches(sv.Id, sv.Name, c.Id, c.Name, null)) continue;
                        sv.Display ??= c.Label;
                        sv.Description ??= c.Description;
                        sv.Type ??= c.Type;
                        if (c.Synonym != null && c.Synonym.Count > 0)
                            sv.Synonym ??= string.Join(", ", c.Synonym);
                        return;
                    }
                }
            }
        }

        private static string? JoinSynonyms(List<string>? synonyms)
        {
            if (synonyms == null || synonyms.Count == 0) return null;
            return string.Join(", ", synonyms.Where(s => !string.IsNullOrWhiteSpace(s)));
        }

        private static string? InferMeasureType(MetricInfo m)
        {
            if (m.Format != null && (m.Format.Contains("Currency", StringComparison.OrdinalIgnoreCase) ||
                m.Format.Contains("Percent", StringComparison.OrdinalIgnoreCase)))
                return "float";
            return null;
        }
    }
}

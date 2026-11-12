using System;
using System.Collections.Generic;
using System.Linq;
using ValuePulse.Backend.Models.API.BI;

namespace ValuePulse.Backend.API.Hubs
{
    /// <summary>
    /// Fills <see cref="Metrics"/> x/y/single <see cref="SemanticView"/> entries from the widget's own
    /// <see cref="WidgetCommon.Measures"/> and <see cref="WidgetCommon.Dimensions"/> (posted with the widget),
    /// matching by id/name. This is the preferred source when the client sends full measure/dimension metadata.
    /// </summary>
    public static class WidgetMetricsCatalogMergeHelper
    {
        public static void MergeFromWidgetMeasuresAndDimensions(WidgetCommon? widget)
        {
            if (widget?.Metrics == null) return;

            void EnrichList(IEnumerable<SemanticView>? list)
            {
                if (list == null) return;
                foreach (var sv in list)
                    EnrichOne(sv, widget);
            }

            EnrichList(widget.Metrics.X);
            EnrichList(widget.Metrics.Y);
            EnrichList(widget.Metrics.Single);
        }

        private static void EnrichOne(SemanticView? sv, WidgetCommon widget)
        {
            if (sv == null) return;
            if (string.IsNullOrEmpty(sv.Id) && string.IsNullOrEmpty(sv.Name)) return;

            var m = FindMeasure(widget, sv);
            if (m != null)
            {
                ApplyMeasure(sv, m);
                return;
            }

            var d = FindDimension(widget, sv);
            if (d != null)
                ApplyDimension(sv, d);
        }

        private static Measure? FindMeasure(WidgetCommon widget, SemanticView sv)
        {
            if (widget.Measures == null) return null;
            foreach (var m in widget.Measures)
            {
                if (m != null && FieldKeyMatches(sv.Id, sv.Name, m.Id, m.Name))
                    return m;
            }
            return null;
        }

        private static Dimension? FindDimension(WidgetCommon widget, SemanticView sv)
        {
            if (widget.Dimensions == null) return null;
            foreach (var d in widget.Dimensions)
            {
                if (d != null && FieldKeyMatches(sv.Id, sv.Name, d.Id, d.Name))
                    return d;
            }
            return null;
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

        private static void ApplyMeasure(SemanticView sv, Measure m)
        {
            if (!string.IsNullOrEmpty(m.Label)) sv.Display ??= m.Label;
            if (!string.IsNullOrEmpty(m.Description)) sv.Description ??= m.Description;
            if (!string.IsNullOrEmpty(m.Expression)) sv.Expression ??= m.Expression;
            if (!string.IsNullOrEmpty(m.DataType)) sv.Type ??= m.DataType;
            if (m.Synonym != null && m.Synonym.Count > 0)
                sv.Synonym ??= string.Join(", ", m.Synonym.Where(s => !string.IsNullOrWhiteSpace(s)));
        }

        private static void ApplyDimension(SemanticView sv, Dimension d)
        {
            if (!string.IsNullOrEmpty(d.Label)) sv.Display ??= d.Label;
            if (!string.IsNullOrEmpty(d.Description)) sv.Description ??= d.Description;
            if (!string.IsNullOrEmpty(d.Type)) sv.Type ??= d.Type;
            if (d.Synonym != null && d.Synonym.Count > 0)
                sv.Synonym ??= string.Join(", ", d.Synonym.Where(s => !string.IsNullOrWhiteSpace(s)));
        }
    }
}

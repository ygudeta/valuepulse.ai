using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Valuepulse.Backend.Agents.Agents.Dashboard; // Contains ChartComponent
using ValuePulse.Backend.Models.API.BI; // Contains WidgetCommon and concrete types

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public static class WidgetFactory
    {
        /// <summary>
        /// Factory method to build a concrete Widget (Chart, Kpi, Table, Map) from an AI Component.
        /// </summary>
        public static WidgetCommon Create(ChartComponent component, WidgetCommon? originalWidget, string name)
        {
            WidgetCommon newWidget = null;
            string type = component.Type?.ToLowerInvariant() ?? "bar";

            // =========================================================
            // 1. INSTANTIATE CONCRETE CLASSES
            // =========================================================

            // --- KPI ---
            if (type == "kpi")
            {
                object kpiValue = "N/A";
                string kpiTrend = null;
                string kpiSign = null;

                // Robust extraction from Dictionary, JsonElement, or Object
                if (component.Option is Dictionary<string, object> dict)
                {
                    if (dict.TryGetValue("value", out var val)) kpiValue = val;
                    if (dict.TryGetValue("trend", out var tr)) kpiTrend = tr?.ToString();
                    if (dict.TryGetValue("sign", out var sn)) kpiSign = sn?.ToString();
                }
                else if (component.Option is JsonElement jsonEl)
                {
                    try
                    {
                        if (jsonEl.TryGetProperty("value", out var v)) kpiValue = v.ToString();
                        if (jsonEl.TryGetProperty("trend", out var t)) kpiTrend = t.GetString();
                        if (jsonEl.TryGetProperty("sign", out var s)) kpiSign = s.GetString();
                    }
                    catch { /* Ignore */ }
                }

                newWidget = new WidgetKpi
                {
                    Type = "kpi",
                    Option = new WidgetKpi.KpiOption
                    {
                        Value = kpiValue,
                        Trend = kpiTrend,
                        Sign = kpiSign
                    }
                };
            }
            // --- TABLE ---
            else if (type == "table")
            {
                var viewTable = new ViewTable();
                try
                {
                    var json = JsonSerializer.Serialize(component.Option);
                    viewTable = JsonSerializer.Deserialize<ViewTable>(json) ?? new ViewTable();
                }
                catch { /* Ignore */ }

                newWidget = new WidgetTable
                {
                    Type = "table",
                    Option = viewTable
                };
            }
            // --- MAP ---
            else if (type == "map")
            {
                var viewMap = new ViewMap();
                try
                {
                    var json = JsonSerializer.Serialize(component.Option);
                    viewMap = JsonSerializer.Deserialize<ViewMap>(json) ?? new ViewMap();
                }
                catch { /* Ignore */ }

                newWidget = new WidgetMap
                {
                    Type = "map",
                    Option = viewMap
                };
            }
            // --- GENERIC CHART (Bar, Line, etc) ---
            else
            {
                var echartsOpts = new EChartsInitOpts();

                if (component.Option is Dictionary<string, object> sourceDict)
                {
                    foreach (var kvp in sourceDict) echartsOpts[kvp.Key] = kvp.Value;
                }
                else if (component.Option is JsonElement jsonEl)
                {
                    try
                    {
                        var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(jsonEl.GetRawText());
                        if (dict != null) foreach (var kvp in dict) echartsOpts[kvp.Key] = kvp.Value;
                    }
                    catch { }
                }
                else if (component.Option != null)
                {
                    try
                    {
                        var json = JsonSerializer.Serialize(component.Option);
                        var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(json);
                        if (dict != null) foreach (var kvp in dict) echartsOpts[kvp.Key] = kvp.Value;
                    }
                    catch { }
                }

                newWidget = new WidgetChart
                {
                    Type = type,
                    Option = echartsOpts
                };
            }

            // =========================================================
            // 2. MAP BASE PROPERTIES
            // =========================================================
            newWidget.Id = originalWidget?.Id ?? Guid.NewGuid().ToString();
            newWidget.Owner = originalWidget?.Owner;
            newWidget.Created = originalWidget?.Created ?? DateTime.UtcNow;

            newWidget.Name = name;
            newWidget.Description = component.Description;
            newWidget.LayoutRole = component.LayoutRole;
            newWidget.Query = component.ExecutedSql;
            newWidget.Insight = component.Insight;

            newWidget.Metrics = component.ChartMetrics;
            newWidget.Series = component.Series;

            // =========================================================
            // 3. MAP DEFINITIONS (Semantic Fields)
            // =========================================================
            newWidget.Measures = new List<ValuePulse.Backend.Models.API.BI.Measure>();
            newWidget.Dimensions = new List<ValuePulse.Backend.Models.API.BI.Dimension>();

            // Copy from original
            if (originalWidget != null)
            {
                if (originalWidget.Measures != null) newWidget.Measures.AddRange(originalWidget.Measures);
                if (originalWidget.Dimensions != null) newWidget.Dimensions.AddRange(originalWidget.Dimensions);
            }

            // Merge new Metrics
            if (component.UsedMetrics != null)
            {
                foreach (var metric in component.UsedMetrics)
                {
                    if (!newWidget.Measures.Any(m => m.Id == metric.Id))
                    {
                        newWidget.Measures.Add(new ValuePulse.Backend.Models.API.BI.Measure
                        {
                            Id = metric.Id,
                            Name = metric.Name,
                            Expression = metric.Expression,
                            Label = metric.Name,
                            Flag = "measure",
                            DataType = (metric.Format != null && metric.Format.Contains("Curr")) ? "currency" : "numeric"
                        });
                    }
                }
            }

            // Merge new Dimensions
            if (component.UsedDimensions != null)
            {
                foreach (var dim in component.UsedDimensions)
                {
                    if (!newWidget.Dimensions.Any(d => d.Id == dim.Id))
                    {
                        newWidget.Dimensions.Add(new ValuePulse.Backend.Models.API.BI.Dimension
                        {
                            Id = dim.Id,
                            Name = dim.Name,
                            Label = dim.Name,
                            Type = dim.Type,
                            Flag = "dimension"
                        });
                    }
                }
            }

            return newWidget;
        }
    }
}
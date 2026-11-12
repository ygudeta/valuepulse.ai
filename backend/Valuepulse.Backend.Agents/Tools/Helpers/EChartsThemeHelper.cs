using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    public static class EChartsThemeHelper
    {
        // Matches the updated VisualizationTool palette
        private static readonly string[] Palette = {
            "#6366F1", // Indigo
            "#10B981", // Emerald
            "#F59E0B", // Amber
            "#F43F5E", // Rose
            "#3B82F6", // Blue
            "#06B6D4", // Cyan
            "#8B5CF6", // Violet
            "#EC4899"  // Pink
        };

        public static void ApplyTheme(dynamic result, string type)
        {
            if (result == null || result.Option == null) return;

            // Ensure option is a workable Dictionary
            var opt = ToDict(result.Option);

            // 1. Global Clean Up
            ApplyGlobalStyles(opt);

            // 2. Chart Specific Beautification
            switch (type.ToLowerInvariant())
            {
                case "line":
                case "area":
                    ApplyLineStyles(opt);
                    break;
                case "bar":
                case "bar_horizontal":
                case "histogram":
                case "waterfall":
                    ApplyBarStyles(opt);
                    break;
                case "pie":
                case "doughnut":
                    ApplyPieStyles(opt, type.ToLowerInvariant() == "doughnut");
                    break;
            }

            // Write back the modified dictionary to the result object
            result.Option = opt;
        }

        private static void ApplyGlobalStyles(Dictionary<string, object> opt)
        {
            opt["color"] = Palette;

            opt["grid"] = new
            {
                top = 40,
                right = 30,
                bottom = 30,
                left = 20,
                containLabel = true,
                show = false
            };

            if (opt.ContainsKey("yAxis"))
            {
                var yObj = ToDict(opt["yAxis"]);
                yObj["splitLine"] = new { show = true, lineStyle = new { type = "dashed", color = "#E5E7EB" } };
                yObj["axisLine"] = new { show = false };
                yObj["axisTick"] = new { show = false };
                yObj["axisLabel"] = new { color = "#6B7280", fontSize = 11 };
                opt["yAxis"] = yObj;
            }

            if (opt.ContainsKey("xAxis"))
            {
                var xObj = ToDict(opt["xAxis"]);
                xObj["axisLine"] = new { show = true, lineStyle = new { color = "#E5E7EB" } };
                xObj["axisTick"] = new { show = false };
                xObj["axisLabel"] = new { color = "#6B7280", fontSize = 11, interval = "auto" };
                xObj["splitLine"] = new { show = false };
                opt["xAxis"] = xObj;
            }

            opt["tooltip"] = new
            {
                trigger = "axis",
                backgroundColor = "#FFFFFF",
                borderColor = "#E5E7EB",
                borderWidth = 1,
                padding = new[] { 10, 15 },
                textStyle = new { color = "#1F2937", fontSize = 12 },
                extraCssText = "box-shadow: 0 4px 6px -1px rgba(0, 0, 0, 0.1), 0 2px 4px -1px rgba(0, 0, 0, 0.06); border-radius: 8px;"
            };
        }

        private static void ApplyLineStyles(Dictionary<string, object> opt)
        {
            var seriesList = GetSeriesList(opt);
            if (!seriesList.Any()) return;

            var newSeries = new List<object>();

            for (int i = 0; i < seriesList.Count; i++)
            {
                var s = ToDict(seriesList[i]);
                string color = Palette[i % Palette.Length];

                s["smooth"] = 0.4;
                s["symbol"] = "circle";
                s["symbolSize"] = 6;
                s["showSymbol"] = false;
                s["lineStyle"] = new { width = 3, shadowColor = "rgba(0,0,0,0.1)", shadowBlur = 10, shadowOffsetY = 5 };

                s["areaStyle"] = new
                {
                    opacity = 0.2,
                    color = new
                    {
                        type = "linear",
                        x = 0,
                        y = 0,
                        x2 = 0,
                        y2 = 1,
                        colorStops = new[] {
                            new { offset = 0, color = color },
                            new { offset = 1, color = "rgba(255, 255, 255, 0)" }
                        }
                    }
                };
                newSeries.Add(s);
            }
            opt["series"] = newSeries;
        }

        private static void ApplyBarStyles(Dictionary<string, object> opt)
        {
            var seriesList = GetSeriesList(opt);
            if (!seriesList.Any()) return;

            var newSeries = new List<object>();

            foreach (var item in seriesList)
            {
                var s = ToDict(item);
                s["itemStyle"] = new { borderRadius = new[] { 4, 4, 0, 0 } };
                s["barMaxWidth"] = 40;
                newSeries.Add(s);
            }
            opt["series"] = newSeries;
        }

        private static void ApplyPieStyles(Dictionary<string, object> opt, bool isDoughnut)
        {
            var seriesList = GetSeriesList(opt);
            if (!seriesList.Any()) return;

            var newSeries = new List<object>();

            foreach (var item in seriesList)
            {
                var s = ToDict(item);
                s["radius"] = isDoughnut ? new[] { "60%", "80%" } : new[] { "0%", "80%" };
                s["itemStyle"] = new { borderRadius = 5, borderColor = "#fff", borderWidth = 2 };
                s["label"] = new { show = false };
                s["emphasis"] = new
                {
                    label = new { show = true, fontSize = 14, fontWeight = "bold" },
                    scale = true,
                    scaleSize = 10
                };
                newSeries.Add(s);
            }
            opt["series"] = newSeries;
            opt["legend"] = new { bottom = "0%", left = "center", icon = "circle" };
        }

        // --- SAFE HELPERS ---

        /// <summary>
        /// Safely extracts the 'series' list from the options, handling JsonElement vs List
        /// </summary>
        private static List<object> GetSeriesList(Dictionary<string, object> opt)
        {
            if (!opt.TryGetValue("series", out var val) || val == null)
                return new List<object>();

            if (val is List<object> list) return list;

            // Handle JsonElement (The source of your error)
            if (val is JsonElement el && el.ValueKind == JsonValueKind.Array)
            {
                return JsonSerializer.Deserialize<List<object>>(el.GetRawText());
            }

            if (val is object[] arr) return arr.ToList();

            return new List<object>();
        }

        /// <summary>
        /// Safely converts any object (JsonElement, anonymous obj) to Dictionary
        /// </summary>
        private static Dictionary<string, object> ToDict(object obj)
        {
            if (obj == null) return new Dictionary<string, object>();
            if (obj is Dictionary<string, object> d) return d;

            // Serialize and Deserialize to ensure we get a clean Dictionary
            var json = JsonSerializer.Serialize(obj);
            return JsonSerializer.Deserialize<Dictionary<string, object>>(json) ?? new Dictionary<string, object>();
        }
    }
}
using System.Text.Json;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.API.Hubs.Mapper
{
    public static class BoardMapper
    {
        public static BoardVertex ToDomain(BoardGenRequest input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));

            var board = new BoardVertex();

            // 1. Basic Fields
            board.Name = CleanName(input.Name);
            board.Description = input.Note;
            board.Created = DateTime.UtcNow;
            board.Thread = input.Thread;
            board.Filters = input.Filters;
            board.GlobalFilterCandidates = input.GlobalFilterCandidates;
            board.Analysis = input.Analysis;
            board.Pages = input.Pages;
            board.Palette = string.IsNullOrWhiteSpace(input.Palette) ? null : input.Palette;
            board.Parameters = input.Parameters;
            board.Calculations = input.Calculations;
            board.ValueColors = input.ValueColors is { Count: > 0 } vc ? vc.Where(kv => System.Text.RegularExpressions.Regex.IsMatch(kv.Value ?? "", "^#[0-9a-fA-F]{6}$")).Take(500).ToDictionary(kv => kv.Key, kv => kv.Value) : null;
            board.DataMode = input.DataMode is "extract" ? "extract" : null;

            if (Enum.TryParse<FlagsEntityStatus>(input.Status, true, out var status))
                board.Status = status;
            else
                board.Status = FlagsEntityStatus.Active;

            // 2. Schedule
            if (input.Schedule != null)
            {
                board.Schedule = new Schedule
                {
                    Cron = input.Schedule.Cron,
                    Id = input.Schedule.Id,
                    Timezone = input.Schedule.Timezone,
                    Mode = input.Schedule.Mode,
                    Paused = input.Schedule.Paused == true ? true : null
                };
            }
            if (input.Schedules != null)
                board.Schedules = input.Schedules.Where(s => s != null).Select(s => new Schedule
                {
                    Id = s.Id,
                    Cron = s.Cron,
                    Timezone = s.Timezone,
                    Mode = s.Mode,
                    Paused = s.Paused == true ? true : null
                }).ToList();

            // 3. Sources
            if (input.Sources != null)
            {
                board.Sources = input.Sources.Select(s =>
                {
                    var record = new SourceRecord(); 
                    record["from"] = s.From?.ToLower() ?? "product";
                    record["entity"] = s.Entity; // Case sensitive key for DB
                    return record;
                }).ToList();
            }

            if (input.Semantics != null)
                board.Semantics = input.Semantics;

            // 4. Widgets (The complex part)
            board.Widgets = new List<WidgetCommon>();
            if (input.Widgets != null)
            {
                foreach (var w in input.Widgets)
                {
                    board.Widgets.Add(ToDomainWidget(w));
                }
            }

            return board;
        }

        public static WidgetCommon ToDomainWidget(WidgetGenDto input)
        {
            WidgetCommon widget;
            string type = input.Type?.ToLowerInvariant() ?? "table";

            // =========================================================
            // A. POLYMORPHIC FACTORY & OPTION DESERIALIZATION
            // =========================================================
            switch (type)
            {
                case "kpi":
                    widget = new WidgetKpi
                    {
                        Option = ConvertOption<WidgetKpi.KpiOption>(input.Option) ?? new WidgetKpi.KpiOption()
                    };
                    break;

                case "html": // <--- NEW CASE
                    widget = new WidgetHtml
                    {
                        Option = ConvertOption<WidgetHtml.HtmlOption>(input.Option) ?? new WidgetHtml.HtmlOption()
                    };
                    break;

                case "image": // <--- NEW CASE
                    widget = new WidgetImage
                    {
                        Option = ConvertOption<WidgetImage.ImageOption>(input.Option) ?? new WidgetImage.ImageOption()
                    };
                    break;

                case "map":
                    widget = new WidgetMap
                    {
                        Option = ConvertOption<ViewMap>(input.Option) ?? new ViewMap(),
                        View = input.View
                    };
                    break;

                case "table":
                    widget = new WidgetTable
                    {
                        Option = ConvertOption<ViewTable>(input.Option) ?? new ViewTable(),
                        View = input.View
                    };
                    break;

                default:
                    // Charts (bar, line, pie, area, scatter, etc.)
                    widget = new WidgetChart
                    {
                        Option = ConvertOption<EChartsInitOpts>(input.Option) ?? new EChartsInitOpts(),
                        View= input.View
                    };
                    break;
            }

            // =========================================================
            // B. COMMON PROPERTY MAPPING
            // =========================================================

            widget.Type = input.Type;
            widget.Id = input.Id?.ToString() ?? Guid.NewGuid().ToString();
            widget.Name = input.Name;
            widget.Description = input.Note;
            widget.Query = input.Query;
            widget.QueryTemplate = input.QueryTemplate;
            widget.Semantic = input.Semantic;
            widget.Created = DateTime.UtcNow;
            widget.LayoutRole = input.LayoutRole;
            widget.Insight = input.Insight;

            if (input.Sources != null)
                widget.Sources = input.Sources;

            widget.Display = input.Display;
            widget.Page = input.Page;

            // Map Config (Brain)
            if (input.Config != null)
            {
                widget.Config = input.Config;
            }

            // Map Grid
            if (input.Grid != null)
            {
                widget.Grid = new GridPosition
                {
                    X = input.Grid.X,
                    Y = input.Grid.Y,
                    W = input.Grid.W,
                    H = input.Grid.H
                };
            }

            // =========================================================
            // C. METRICS & SERIES MAPPING
            // =========================================================

            // Map Series
            widget.Series = new List<SeriesItem>();
            if (input.Series != null)
            {
                widget.Series = input.Series.Select(s => new SeriesItem
                {
                    Id = s.Id,
                    Color = s.Color,
                    Custom = s.Custom == true ? true : null,
                    Name = s.Id?.ToString() ?? "Series"
                }).ToList();
            }

            // Map Metrics (full SemanticView or legacy strings via MetricsInputJsonConverter)
            widget.Metrics = input.Metrics ?? new Metrics();

            // =========================================================
            // D. DIMENSIONS / MEASURES (explicit or derived from metrics)
            // =========================================================

            if (input.Dimensions != null && input.Dimensions.Count > 0)
                widget.Dimensions = input.Dimensions;
            else
                widget.Dimensions = DeriveDimensionsFromMetrics(widget.Metrics);

            if (input.Measures != null && input.Measures.Count > 0)
                widget.Measures = input.Measures;
            else
                widget.Measures = DeriveMeasuresFromMetrics(widget.Metrics);

            return widget;
        }
        /// <summary>
        /// HELPER: Converts generic JSON object (JsonElement) to specific C# Type.
        /// This fixes the issue where Options were being lost or treated as raw objects.
        /// </summary>
        private static T ConvertOption<T>(object input)
        {
            if (input == null) return default;

            try
            {
                // If the input is already a JsonElement (standard for System.Text.Json 'object' property)
                if (input is JsonElement jsonElement)
                {
                    // If it's a "Null" kind JSON token, return default
                    if (jsonElement.ValueKind == JsonValueKind.Null || jsonElement.ValueKind == JsonValueKind.Undefined)
                        return default;

                    return jsonElement.Deserialize<T>(new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                }

                // If it's somehow already the target type
                if (input is T target) return target;

                // Fallback: Serialize to string and deserialize back to T
                var json = JsonSerializer.Serialize(input);
                return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
            }
            catch
            {
                // If conversion fails, return null/default rather than crashing
                return default;
            }
        }

        private static string CleanName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "New Dashboard";
            name = name.Trim();
            // Remove JSON artifacts if AI returned raw JSON as name
            if (name.StartsWith("{") && name.EndsWith("}"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(name);
                    if (doc.RootElement.TryGetProperty("intent", out var i)) return i.GetString();
                }
                catch { }
            }
            return name;
        }

        private static List<Dimension> DeriveDimensionsFromMetrics(Metrics? metrics)
        {
            if (metrics?.X == null || metrics.X.Count == 0)
                return new List<Dimension>();

            return metrics.X.Select(x => new Dimension
            {
                Id = !string.IsNullOrEmpty(x.Id) ? x.Id : (x.Name ?? Guid.NewGuid().ToString()),
                Name = x.Name ?? x.Id ?? "",
                Flag = "dimension",
                Label = x.Display,
                Type = x.Type,
                Description = x.Description
            }).ToList();
        }

        private static List<Measure> DeriveMeasuresFromMetrics(Metrics? metrics)
        {
            var measuresList = (metrics?.Y ?? new List<SemanticView>())
                .Concat(metrics?.Single ?? new List<SemanticView>());

            return measuresList.Select(m => new Measure
            {
                Id = !string.IsNullOrEmpty(m.Id) ? m.Id : (m.Name ?? Guid.NewGuid().ToString()),
                Name = m.Name ?? m.Id ?? "",
                Flag = "measure",
                Label = m.Display,
                Expression = m.Expression,
                DataType = m.Type
            }).ToList();
        }
    }
}
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer; // Assumes QueryModel exists here. If not, remove or define it.

namespace Valuepulse.Backend.Agents.Agents.Dashboard
{
    // ==================================================================================
    // 1. THE STRATEGIC SUGGESTION (Output of DashboardSuggestionTool)
    // ==================================================================================
    public class DashboardSuggestion
    {
        public DashboardSuggestion()
        {
            GlobalFilterCandidates = new List<GlobalFilterDefinition>();
        }
        [JsonPropertyName("title")]
        public string Title { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }

        /// <summary>
        /// Where on the grid should this go? (Hero, Trend, Driver, Detail)
        /// </summary>
        [JsonPropertyName("layoutRole")]
        public string LayoutRole { get; set; } = "Driver";

        /// <summary>Page (tab) name for multi-area dashboards, e.g. "Crew & Disruptions". Null = one page.</summary>
        [JsonPropertyName("page")]
        public string? Page { get; set; }

        /// <summary>Migration: the reference visual (r1p1v1…) this widget rebuilds.</summary>
        [JsonPropertyName("referenceId")]
        public string? ReferenceId { get; set; }

        /// <summary>Migration: how each source field was mapped to this data.</summary>
        [JsonPropertyName("fieldMap")]
        public List<ReferenceFieldMap>? FieldMap { get; set; }

        /// <summary>
        /// FRONTIER UPGRADE: The Strategic Intent.
        /// Values: "Trend", "Ranking", "Composition", "Correlation", "Flow", "Hierarchy", "Distribution"
        /// </summary>
        [JsonPropertyName("visualPattern")]
        public string VisualPattern { get; set; }

        [JsonPropertyName("analysisType")]
        public string AnalysisType { get; set; }

        /// <summary>Result shape the visual needs (seat map, path map, choropleth); told to the SQL writer, never shown.</summary>
        [JsonIgnore]
        public string? SqlHint { get; set; }

        [JsonPropertyName("prompt")]
        public string Prompt { get; set; }

        // --- STANDARD DATA (Legacy / Simple Charts) ---
        [JsonPropertyName("metrics")]
        public List<MetricInfo> Metrics { get; set; } = new List<MetricInfo>();

        [JsonPropertyName("dimensions")]
        public List<DimensionInfo> Dimensions { get; set; } = new List<DimensionInfo>();

        // --- FRONTIER UPGRADE: THE DATA CONTRACT ---
        // Filled ONLY when visualPattern is complex (Correlation, Flow, Hierarchy)
        [JsonPropertyName("dataContract")]
        public VisualDataContract DataContract { get; set; }

        [JsonPropertyName("filters")]
        public List<FilterInfo> Filters { get; set; } = new List<FilterInfo>();

        [JsonPropertyName("globalFilterCandidates")]
        public List<GlobalFilterDefinition> GlobalFilterCandidates { get; set; } = new List<GlobalFilterDefinition>();
    }

    /// <summary>
    /// Defines the specific schema required for advanced visual patterns.
    /// The LLM MUST fill these specific slots if it chooses a complex pattern.
    /// </summary>
    public class VisualDataContract
    {
        // --- PATTERN: CORRELATION / BUBBLE ---
        // Requires: Entity + X + Y (+ Size)
        [JsonPropertyName("xAxisMetric")]
        public MetricInfo XAxisMetric { get; set; }

        [JsonPropertyName("yAxisMetric")]
        public MetricInfo YAxisMetric { get; set; }

        [JsonPropertyName("sizeMetric")]
        public MetricInfo SizeMetric { get; set; } // Optional

        [JsonPropertyName("entityDimension")]
        public DimensionInfo EntityDimension { get; set; }


        // --- PATTERN: FLOW (SANKEY) ---
        // Requires: Source + Target + Weight
        [JsonPropertyName("sourceDimension")]
        public DimensionInfo SourceDimension { get; set; }

        [JsonPropertyName("targetDimension")]
        public DimensionInfo TargetDimension { get; set; }

        [JsonPropertyName("weightMetric")]
        public MetricInfo WeightMetric { get; set; }


        // --- PATTERN: HIERARCHY (SUNBURST / TREEMAP) ---
        // Requires: List of dimensions in order (Parent -> Child)
        [JsonPropertyName("hierarchyDimensions")]
        public List<DimensionInfo> HierarchyDimensions { get; set; }
    }

 
    // --- UPDATED SQL PIPELINE MODELS ---

    public class SqlGenerationPayload
    {
        public string SuggestionTitle { get; set; }
        public string Sql { get; set; }
        public string SqlTemplate { get; set; }
        public string Description { get; set; }
        public string LayoutRole { get; set; }
        public string VisualPattern { get; set; }
        public VisualDataContract DataContract { get; set; }
        public List<MetricInfo> Metrics { get; set; } = new();
        public List<DimensionInfo> Dimensions { get; set; } = new();
        public string CorrelationId { get; set; }
    }

    public class ExecutedQueryContext
    {
        public QueryModel QueryResult { get; set; }
        public string SqlTemplate { get; set; }

        public string Description { get; set; }
        public string LayoutRole { get; set; }

        // --- NEW: The AI Directive (The Brains) ---
        public VisualDirective Directive { get; set; }

        // Passed through Context
        public string VisualPattern { get; set; }
        public VisualDataContract DataContract { get; set; }

        public List<MetricInfo> Metrics { get; set; } = new();
        public List<DimensionInfo> Dimensions { get; set; } = new();
        public string CorrelationId { get; set; }

        /// <summary>Headline KPIs only: last 30 days against the 30 before (see KpiComparisonSql).</summary>
        public KpiComparison Comparison { get; set; }
    }

    // --- NEW CLASS: The Final Decision from VisualIntelligenceTool ---
    public class VisualDirective
    {
        /// <summary>When set, the chart plots only these value columns (the table still shows every column).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public List<string>? PlotOnly { get; set; }

        /// <summary>
        /// The chart plots this sum of value columns as one measure ("Flight disruptions" = cancelled + delayed arrivals)
        /// when the answer's headline and tiles are about that sum; the table keeps the columns themselves.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public (string Name, List<string> Columns)? PlotSum { get; set; }

        /// <summary>Emphasis: how many leading rows (the ones the question asks about) are drawn in colour, the rest grey.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public int? Emphasis { get; set; }

        [JsonPropertyName("chartType")]
        public string ChartType { get; set; } // "bar", "line", "kpi", "table", "empty"

        [JsonPropertyName("headlineInsight")]
        public string HeadlineInsight { get; set; }

        /// <summary>
        /// Short human-facing label for the widget (KPI card title, chart header). Populated by the
        /// SQL execution path in VisualIntelligenceTool; optional for other callers.
        /// </summary>
        [JsonPropertyName("widgetTitle")]
        public string WidgetTitle { get; set; }

        [JsonPropertyName("category")]
        public string Category { get; set; } //   Semantic tag (e.g., "Finance", "Sales") determined by AI

        [JsonPropertyName("icon")]
        public string Icon { get; set; } // Specific icon code (e.g., "vp:i-[mdi--cart]") resolved by C#


        [JsonPropertyName("colorSentiment")]
        public string ColorSentiment { get; set; } // "positive", "negative", "neutral"

        [JsonPropertyName("featureFlags")]
        public List<string> FeatureFlags { get; set; } = new List<string>(); // "dataZoom", "toolbox", "stack"

        [JsonPropertyName("axisMapping")]
        public AxisMapping AxisMapping { get; set; }

        [JsonPropertyName("formatRules")]
        public Dictionary<string, string> FormatRules { get; set; } = new Dictionary<string, string>();
    }

    public class AxisMapping
    {
        [JsonPropertyName("xAxisColumn")]
        public string XAxisColumn { get; set; }

        [JsonPropertyName("yAxisColumns")]
        public List<string> YAxisColumns { get; set; } = new List<string>();

        [JsonPropertyName("seriesColumn")]
        public string SeriesColumn { get; set; } // For Grouping/Stacking

        // For Scatter/Bubble
        [JsonPropertyName("sizeColumn")]
        public string SizeColumn { get; set; }
    }

    // --- NEW CLASS: C# Calculated Stats for the AI ---
    public class ColumnDataProfile
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public double Min { get; set; }
        public double Max { get; set; }
        public int DistinctCount { get; set; }
        public int NullCount { get; set; }
        public bool IsMonotonic { get; set; } // Always increasing?
        public double AvgStringLength { get; set; }
    }

    // [ChartComponent and StringOrNumberConverter remain UNCHANGED]
    public class ChartComponent
    {
        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("title")]
        public string Title { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }

        [JsonPropertyName("layoutRole")]
        public string LayoutRole { get; set; }

        [JsonPropertyName("insight")]
        public string Insight { get; set; }

        [JsonPropertyName("size")]
        public string Size { get; set; }

        [JsonPropertyName("executedSql")]
        public string ExecutedSql { get; set; }

        [JsonPropertyName("sqlTemplate")]
        public string SqlTemplate { get; set; } 

        [JsonPropertyName("executionTimeMs")]
        public double ExecutionTimeMs { get; set; }

        [JsonPropertyName("option")]
        public object Option { get; set; }

        [JsonPropertyName("view")]
        public object View { get; set; }

        [JsonPropertyName("usedMetrics")]
        public List<MetricInfo> UsedMetrics { get; set; }

        [JsonPropertyName("usedDimensions")]
        public List<DimensionInfo> UsedDimensions { get; set; }

        [JsonPropertyName("series")]
        public List<SeriesItem> Series { get; set; } = new();

        [JsonPropertyName("chartMetrics")]
        public Metrics ChartMetrics { get; set; }

        [JsonPropertyName("config")]
        public WidgetConfig? InternalConfig { get; set; }
    }


    // ==================================================================================
    // 2. PRIMITIVES (Building Blocks)
    // ==================================================================================
    public class MetricInfo
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("sqlAlias")]
        public string SqlAlias { get; set; }

        [JsonPropertyName("expression")]
        public string Expression { get; set; }

        [JsonPropertyName("sourceTableId")]
        public string SourceTableId { get; set; }

        [JsonPropertyName("format")]
        public string Format { get; set; }
    }

    public class DimensionInfo
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("sqlAlias")]
        public string SqlAlias { get; set; }

        [JsonPropertyName("expression")]
        public string Expression { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; } // e.g., "date", "string", "geo"

        [JsonPropertyName("sourceTableId")]
        public string SourceTableId { get; set; }

        /// <summary>A field read through a metric view's lookup: the join to add ("LEFT JOIN airport AS j_departure_airport ON …").</summary>
        [JsonPropertyName("join")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Join { get; set; }

        /// <summary>The fact table the join starts from (its full name, used unaliased in the query).</summary>
        [JsonPropertyName("joinBase")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? JoinBase { get; set; }
    }


    public class FilterInfo
    {
        [JsonPropertyName("dimension")]
        public string Dimension { get; set; }

        [JsonPropertyName("operator")]
        public string Operator { get; set; }

        // FIX: This attribute tells the serializer to use the custom logic below
        [JsonPropertyName("value")]
        [JsonConverter(typeof(StringOrNumberConverter))]
        public string Value { get; set; }
    }


    public class CachedKpi
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public string Sql { get; set; }

        /// <summary>Arango table key (without the Table/ prefix); used for lineage and data quality on KPI fast lane.</summary>
        public string? TableId { get; set; }
    }


    public class StringOrNumberConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                // 1. Handle Standard Strings
                case JsonTokenType.String:
                    return reader.GetString();

                // 2. Handle Numbers (The original fix)
                case JsonTokenType.Number:
                    var span = reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan;
                    return Encoding.UTF8.GetString(span);

                // 3. Handle Booleans
                case JsonTokenType.True:
                    return "true";
                case JsonTokenType.False:
                    return "false";

                // 4. Handle Nulls
                case JsonTokenType.Null:
                    return null;

                // 5. NEW: Handle Arrays (Fixes 'Unexpected token type StartArray')
                case JsonTokenType.StartArray:
                    var items = new List<string>();
                    // Manually iterate through the array tokens
                    while (reader.Read())
                    {
                        if (reader.TokenType == JsonTokenType.EndArray) break;

                        // Extract value based on type
                        switch (reader.TokenType)
                        {
                            case JsonTokenType.String:
                                items.Add(reader.GetString());
                                break;
                            case JsonTokenType.Number:
                                var numSpan = reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan;
                                items.Add(Encoding.UTF8.GetString(numSpan));
                                break;
                            case JsonTokenType.True: items.Add("true"); break;
                            case JsonTokenType.False: items.Add("false"); break;
                            default:
                                // Skip nested objects/arrays to be safe
                                if (reader.TokenType == JsonTokenType.StartObject || reader.TokenType == JsonTokenType.StartArray)
                                    reader.TrySkip();
                                break;
                        }
                    }
                    // Flatten list: ["A", "B"] -> "A,B"
                    return string.Join(",", items);

                // 6. Fallback for Objects or unexpected tokens
                default:
                    reader.TrySkip();
                    return "";
            }
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value);
        }
    }






    public class ReferenceFieldMap
    {
        [System.Text.Json.Serialization.JsonPropertyName("from")] public string From { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("to")] public string To { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("note")] public string? Note { get; set; }
    }
}

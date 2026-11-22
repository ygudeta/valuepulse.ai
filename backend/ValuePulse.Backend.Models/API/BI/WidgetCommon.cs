using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.BI
{
    /// <summary>
    /// Corresponds to the TypeScript TypeBI namespace.
    /// This is the abstract base class for all widget types.
    /// </summary>
    /// 

    [JsonDerivedType(typeof(WidgetChart), typeDiscriminator: "Chart")]
    [JsonDerivedType(typeof(WidgetKpi), typeDiscriminator: "Kpi")]
    [JsonDerivedType(typeof(WidgetTable), typeDiscriminator: "Table")]
    [JsonDerivedType(typeof(WidgetMap), typeDiscriminator: "Map")]
    [JsonDerivedType(typeof(WidgetHtml), typeDiscriminator: "html")]
    [JsonDerivedType(typeof(WidgetImage), typeDiscriminator: "image")]
    public abstract class WidgetCommon : Common
    {
        protected WidgetCommon()
        {
            Sources = new List<SourceRecord>();
        }
        [JsonPropertyName("type")]
        //[JsonConverter(typeof(JsonStringEnumConverter))]
        // public FlagsDashboards Type { get; set; }]
        public string Type { get; set; }

        [JsonPropertyName("created")]
        public DateTime Created { get; set; }

        [JsonPropertyName("owner")]
        public UserLight Owner { get; set; }

        [JsonPropertyName("grid")]
        public GridPosition Grid { get; set; }

        [JsonPropertyName("semantic")]
        public string Semantic { get; set; }

        [JsonPropertyName("dimensions")]
        public List<Dimension> Dimensions { get; set; }

        [JsonPropertyName("measures")]
        public List<Measure> Measures { get; set; }

        [JsonPropertyName("metrics")]
        public Metrics? Metrics { get; set; }

        [JsonPropertyName("series")]
        public List<SeriesItem>? Series { get; set; }

        [JsonPropertyName("query")]
        public string Query { get; set; }

        [JsonPropertyName("queryTemplate")]
        public string QueryTemplate { get; set; }        

        [JsonPropertyName("layoutRole")]
        public string LayoutRole { get; set; }

        [JsonPropertyName("insight")]
        public string Insight { get; set; }

        [JsonPropertyName("sources")]
        public List<SourceRecord> Sources { get; set; }

        [JsonPropertyName("config")]
        public WidgetConfig? Config { get; set; }

        /// <summary>How the widget is shown (labels, legend, sort, goal...), set in the widget editor.</summary>
        [JsonPropertyName("display")]
        public WidgetDisplay? Display { get; set; }

        /// <summary>Page (tab) id the widget is on; empty = the board's first page.</summary>
        [JsonPropertyName("page")]
        public string? Page { get; set; }

        [JsonExtensionData]
        public Dictionary<string, object> AdditionalProperties { get; set; }
    }

    /// <summary>
    /// Presentation choices a business user makes in the widget editor. Applied when the chart is drawn, so changing
    /// them never re-runs the query. Every field is optional: unset means "automatic".
    /// </summary>
    public class WidgetDisplay
    {
        /// <summary>Show values on bars, points and slices.</summary>
        [JsonPropertyName("labels")] public bool? Labels { get; set; }
        /// <summary>auto | top | bottom | none</summary>
        [JsonPropertyName("legend")] public string? Legend { get; set; }
        /// <summary>auto | desc | asc | label</summary>
        [JsonPropertyName("sort")] public string? Sort { get; set; }
        /// <summary>Keep only the first N categories (after sorting).</summary>
        [JsonPropertyName("top")] public int? Top { get; set; }
        /// <summary>auto | number | percent | currency | compact</summary>
        [JsonPropertyName("format")] public string? Format { get; set; }
        [JsonPropertyName("decimals")] public int? Decimals { get; set; }
        /// <summary>Target drawn as a line on charts; progress on a KPI.</summary>
        [JsonPropertyName("goal")] public double? Goal { get; set; }
        [JsonPropertyName("goalLabel")] public string? GoalLabel { get; set; }
        /// <summary>higher | lower: which direction is good (colours KPI changes).</summary>
        [JsonPropertyName("better")] public string? Better { get; set; }
        /// <summary>KPI: show the vs-previous-period comparison (default on).</summary>
        [JsonPropertyName("compare")] public bool? Compare { get; set; }
        /// <summary>Show the AI's one-line insight under the title (default on).</summary>
        [JsonPropertyName("insight")] public bool? Insight { get; set; }
        /// <summary>Map markers and basemap (drawn client-side).</summary>
        [JsonPropertyName("map")] public MapDisplay? Map { get; set; }
        /// <summary>Seat map: the aircraft shown and how seats are shaded (drawn client-side).</summary>
        [JsonPropertyName("seat")] public SeatDisplay? Seat { get; set; }
        /// <summary>Chart marks: size, shape, opacity, line style (drawn client-side).</summary>
        [JsonPropertyName("marks")] public MarksDisplay? Marks { get; set; }
        /// <summary>Quick table calculation, analytics (reference lines, trend, forecast), click action and what-if settings:
        /// all drawn in the browser, kept as they come (calc, analytics, action, whatIf).</summary>
        [JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
    }

    /// <summary>How a chart draws its marks (Tableau's Marks card); never re-runs the query.</summary>
    public class MarksDisplay
    {
        /// <summary>Size multiplier 0.5..2: bar thickness, line width, point size.</summary>
        [JsonPropertyName("size")] public double? Size { get; set; }
        /// <summary>auto | circle | square | diamond | triangle | none</summary>
        [JsonPropertyName("shape")] public string? Shape { get; set; }
        [JsonPropertyName("opacity")] public double? Opacity { get; set; }
        /// <summary>auto | smooth | straight | step</summary>
        [JsonPropertyName("line")] public string? Line { get; set; }
        /// <summary>round | square</summary>
        [JsonPropertyName("corners")] public string? Corners { get; set; }
    }

    public class SeatDisplay
    {
        /// <summary>Aircraft type shown first (as it appears in the data).</summary>
        [JsonPropertyName("aircraft")] public string? Aircraft { get; set; }
        /// <summary>Measure index that shades the seats.</summary>
        [JsonPropertyName("measure")] public int? Measure { get; set; }
        /// <summary>Divide each cabin's value by its seats (additive measures).</summary>
        [JsonPropertyName("perSeat")] public bool? PerSeat { get; set; }
        /// <summary>Sequential ramp id.</summary>
        [JsonPropertyName("color")] public string? Color { get; set; }
    }

    /// <summary>How a map widget draws its points; never re-runs the query.</summary>
    public class MapDisplay
    {
        /// <summary>points | regions (choropleth) | flows (geo graph). Changes the query, so it re-runs.</summary>
        [JsonPropertyName("layer")] public string? Layer { get; set; }
        /// <summary>Choropleth outlines: auto | country | province (world states/provinces) | us-state | us-county | us-zip.</summary>
        [JsonPropertyName("regionLevel")] public string? RegionLevel { get; set; }
        /// <summary>Path map: draw only the N biggest routes (0 = all).</summary>
        [JsonPropertyName("top")] public int? Top { get; set; }
        /// <summary>circle | square | plus | diamond | triangle | triangleDown | star | cross | pin</summary>
        [JsonPropertyName("shape")] public string? Shape { get; set; }
        /// <summary>Marker size multiplier (0.5..2.5).</summary>
        [JsonPropertyName("size")] public double? Size { get; set; }
        /// <summary>Measure index that sets marker size; -1 = same size for every point.</summary>
        [JsonPropertyName("sizeBy")] public int? SizeBy { get; set; }
        /// <summary>Measure index that sets marker colour; -1 = one colour.</summary>
        [JsonPropertyName("colorBy")] public int? ColorBy { get; set; }
        /// <summary>Sequential ramp id (blue | orange | green | purple | gray) or, with colorBy -1, a hex colour.</summary>
        [JsonPropertyName("color")] public string? Color { get; set; }
        /// <summary>Fill opacity 0.2..1.</summary>
        [JsonPropertyName("opacity")] public double? Opacity { get; set; }
        [JsonPropertyName("labels")] public bool? Labels { get; set; }
        /// <summary>auto | light | muted | dark | navy | streets | terrain</summary>
        [JsonPropertyName("basemap")] public string? Basemap { get; set; }
        /// <summary>Points drawn as a density (heat) surface instead of marks.</summary>
        [JsonPropertyName("density")] public bool? Density { get; set; }
        /// <summary>Background washout 0..0.9 (the basemap fades, the data keeps full strength).</summary>
        [JsonPropertyName("washout")] public double? Washout { get; set; }
        /// <summary>Place names and borders over the basemap (default on).</summary>
        [JsonPropertyName("placeNames")] public bool? PlaceNames { get; set; }
    }

    /// <summary>
    /// Persists the "Visual Intelligence" decisions (Axes, Formats, Flags).
    /// Used to regenerate the chart option during a Refresh without asking AI.
    /// </summary>
    public class WidgetConfig
    {
        [JsonPropertyName("chartType")]
        public string ChartType { get; set; }

        [JsonPropertyName("colorSentiment")]
        public string? ColorSentiment { get; set; }

        [JsonPropertyName("axisMapping")]
        public ConfigAxisMapping AxisMapping { get; set; } = new();

        [JsonPropertyName("formatRules")]
        public Dictionary<string, string> FormatRules { get; set; } = new();

        [JsonPropertyName("featureFlags")]
        public List<string> FeatureFlags { get; set; } = new();
    }

    public class ConfigAxisMapping
    {
        [JsonPropertyName("x")]
        public string? X { get; set; }

        [JsonPropertyName("y")]
        public List<string> Y { get; set; } = new();

        [JsonPropertyName("series")]
        public string? Series { get; set; }

        [JsonPropertyName("size")]
        public string? Size { get; set; }
    }
}

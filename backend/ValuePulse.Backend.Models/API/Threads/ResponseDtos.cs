using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Repository.DataQuality;

namespace ValuePulse.Backend.API.Hubs.Mapper
{

    // Base class for all response chunks, matching TypeAIChat.FormatCompound
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(FormatHtmlDto), "html")]
    [JsonDerivedType(typeof(FormatMarkdownDto), "markdown")]
    [JsonDerivedType(typeof(FormatListDto), "list")]
    [JsonDerivedType(typeof(FormatSqlDto), "sql")]
    [JsonDerivedType(typeof(FormatButtonsDto), "buttons")]
    [JsonDerivedType(typeof(FormatCardsDto), "cards")]
    [JsonDerivedType(typeof(FormatDisksDto), "disks")]
    [JsonDerivedType(typeof(FormatRecordsDto), "records")]
    [JsonDerivedType(typeof(FormatLineageDto), "lineage")]
    [JsonDerivedType(typeof(FormatQualityDto), "quality")]
    [JsonDerivedType(typeof(FormatTabsDto), "tabs")]
    [JsonDerivedType(typeof(FormatTableDto), "table")]
    [JsonDerivedType(typeof(FormatChartDto), "chart")]
    // UPDATED: Changed from "kpi" to "kpis" to match your frontend requirement
    [JsonDerivedType(typeof(FormatKpiDto), "kpis")]
    [JsonDerivedType(typeof(FormatKpiComparisonDto), "kpi_comparison")]
    [JsonDerivedType(typeof(FormatDataQualityWarningDto), "data_quality_warnings")]
    [JsonDerivedType(typeof(FormatForecastChartDto), "forecast_chart")]
    [JsonDerivedType(typeof(FormatTableListDto), "table_list")]
    [JsonDerivedType(typeof(FormatTableSchemaDto), "table_schema")]
    [JsonDerivedType(typeof(FormatProfileSummaryDto), "profile_summary")]
    [JsonDerivedType(typeof(FormatAnomalyFindingsDto), "anomaly_findings")]
    [JsonDerivedType(typeof(FormatGlossaryEntryDto), "glossary_entry")]
    [JsonDerivedType(typeof(FormatDashboardDto), "dashboard")]
    [JsonDerivedType(typeof(FormatMapDto), "map")]
    [JsonDerivedType(typeof(FormatIntroductionDto), "introduction")]
    public abstract class FormatCompoundBaseDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        // REMOVED: public abstract string Type { get; }
        // System.Text.Json now handles the "type" field automatically based on the attributes above.

        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("symbol")]
        public string? Symbol { get; set; }

        [JsonPropertyName("color")]
        public string? Color { get; set; }
    }

    // Corresponds to TypeAIChat.ResponseAction
    public class ResponseActionDto
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; } = "followup";

        [JsonPropertyName("prompt")]
        public string? Prompt { get; set; }

        [JsonPropertyName("reference")]
        public object Reference { get; set; }

        [JsonPropertyName("value")]
        public object? Value { get; set; }

        [JsonPropertyName("target")]
        public string? Target { get; set; }
    }

    // --- Primitive Formats ---

    public class FormatHtmlDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public string Data { get; set; }
    }

    public class FormatMarkdownDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public string Data { get; set; }
    }

    public class FormatIntroductionDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("sub")]
        public string? Sub { get; set; }
    }

    public class FormatListDto : FormatCompoundBaseDto
    {
        public class ListItem
        {
            [JsonPropertyName("html")]
            public string Html { get; set; }

            [JsonPropertyName("action")]
            public ResponseActionDto? Action { get; set; }

            [JsonPropertyName("size")]
            public string? Size { get; set; }

            // --- MATCHED WITH TS: supports nesting ---
            [JsonPropertyName("chunks")]
            public List<FormatCompoundBaseDto>? Chunks { get; set; }
        }

        [JsonPropertyName("data")]
        public List<ListItem> Data { get; set; } = new();

        [JsonPropertyName("style")]
        public string? Style { get; set; } // "disc" or "decimal"

        [JsonPropertyName("gap")]
        public string? Gap { get; set; }
    }

    // Matches TypeAIChat.FormatSQL  
    public class FormatSqlDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public string Data { get; set; } // The SQL string

        // --- MATCHED WITH TS: supports nesting ---
        [JsonPropertyName("chunks")]
        public List<FormatCompoundBaseDto>? Chunks { get; set; }
    }

    public class FormatButtonsDto : FormatCompoundBaseDto
    {
        public class ButtonItem
        {
            [JsonPropertyName("html")]
            public string Html { get; set; }

            [JsonPropertyName("action")]
            public ResponseActionDto? Action { get; set; }

            [JsonPropertyName("color")]
            public string? Color { get; set; }
        }

        [JsonPropertyName("data")]
        public List<ButtonItem> Data { get; set; } = new();

        [JsonPropertyName("justify")]
        public string Justify { get; set; } = "left";
    }

    // --- Complex Data Formats ---

    // --- Custom UI Component Formats (derived from components.js) ---

    // For createKpiComparisonCard
    public class FormatKpiComparisonDto : FormatCompoundBaseDto
    {
        public class KpiComparisonData
        {
            [JsonPropertyName("currentValue")]
            public double CurrentValue { get; set; }

            [JsonPropertyName("previousValue")]
            public double PreviousValue { get; set; }

            [JsonPropertyName("percentageChange")]
            public double PercentageChange { get; set; }

            [JsonPropertyName("summary")]
            public string Summary { get; set; }
        }

        [JsonPropertyName("data")]
        public KpiComparisonData Data { get; set; }
    }

    // For createDataQualityWarningElement
    public class FormatDataQualityWarningDto : FormatCompoundBaseDto
    {
        public class DataQualityWarningItem
        {
            [JsonPropertyName("columnName")]
            public string ColumnName { get; set; }

            [JsonPropertyName("message")]
            public string Message { get; set; }
        }

        [JsonPropertyName("data")]
        public List<DataQualityWarningItem> Data { get; set; }
    }

    // For createForecastChartElement
    public class FormatForecastChartDto : FormatCompoundBaseDto
    {
        public class ForecastChartData
        {
            [JsonPropertyName("historicalData")]
            public Dictionary<DateTime, double> HistoricalData { get; set; }

            [JsonPropertyName("forecastedData")]
            public Dictionary<DateTime, double> ForecastedData { get; set; }
        }

        [JsonPropertyName("data")]
        public ForecastChartData Data { get; set; }
    }

    // For createTableListElement
    public class FormatTableListDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public object Data { get; set; } // The original TableListComponent is already camelCase
    }

    // For createTableSchemaElement
    public class FormatTableSchemaDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public object Data { get; set; } // The original TableSchemaComponent is already camelCase
    }

    // For createProfileSummaryElement
    public class FormatProfileSummaryDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public object Data { get; set; } // The original TableProfilingResult is already camelCase
    }

    // For createAnomalyFindingsElement
    public class FormatAnomalyFindingsDto : FormatCompoundBaseDto
    {
        public class AnomalyFindingItem
        {
            [JsonPropertyName("dataPoint")]
            public string DataPoint { get; set; }

            [JsonPropertyName("value")]
            public double Value { get; set; }

            [JsonPropertyName("reason")]
            public string Reason { get; set; }
        }

        [JsonPropertyName("data")]
        public List<AnomalyFindingItem> Data { get; set; }
    }

    // For createGlossaryEntryElement
    public class FormatGlossaryEntryDto : FormatCompoundBaseDto
    {
        public class GlossaryEntryData
        {
            [JsonPropertyName("term")]
            public string Term { get; set; }

            [JsonPropertyName("type")]
            public string Type { get; set; }

            [JsonPropertyName("parentTable")]
            public string ParentTable { get; set; }

            [JsonPropertyName("definition")]
            public string Definition { get; set; }

            [JsonPropertyName("technicalDetails")]
            public string TechnicalDetails { get; set; }
        }

        [JsonPropertyName("data")]
        public GlossaryEntryData Data { get; set; }
    }

    // For createDashboardElement
    public class FormatDashboardDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public List<object> Data { get; set; } // Can contain other mapped components
    }

    public class FormatKpiDto : FormatCompoundBaseDto
    {
        // 1. Matched the TS discriminator via the Base Class Attribute "kpis"

        // 2. Match the TS property: data: Array<{...}>
        [JsonPropertyName("data")]
        public List<KpiItemDto> Data { get; set; } = new();

        public class KpiItemDto
        {
            [JsonPropertyName("name")]
            public string Name { get; set; }

            [JsonPropertyName("value")]
            public object Value { get; set; }

            [JsonPropertyName("note")]
            public string? Note { get; set; }

            [JsonPropertyName("trend")]
            public string? Trend { get; set; } // "up" | "down"

            [JsonPropertyName("sign")]
            public string? Sign { get; set; } // "positive" | "negative"

            [JsonPropertyName("color")]
            public string? Color { get; set; }

            [JsonPropertyName("symbol")]
            public string? Symbol { get; set; }

            // Optional: If you pass small sparklines later
            [JsonPropertyName("chart")]
            public object? Chart { get; set; }
        }
    }

    public class Kpi
    {
        [JsonPropertyName("option")]
        public KpiOption Option { get; set; }

        public class KpiOption
        {
            [JsonPropertyName("value")]
            public object Value { get; set; }

            [JsonPropertyName("trend")]
            public string? Trend { get; set; }

            [JsonPropertyName("sign")]
            public string? Sign { get; set; }

            [JsonPropertyName("color")]
            public string? Color { get; set; }

            [JsonPropertyName("symbol")]
            public string? Symbol { get; set; }
        }
    }

    // --- In file: Models/API/AIChat/ResponseDtos.cs ---

    // Corresponds to TypeAIChat.FormatCards
    public class FormatCardsDto : FormatCompoundBaseDto
    {
        public class CardItem
        {
            [JsonPropertyName("html")]
            public string Html { get; set; }

            [JsonPropertyName("action")]
            public ResponseActionDto? Action { get; set; }

            // Custom extension property, useful for UI hints
            [JsonPropertyName("color")]
            public string? Color { get; set; }

            [JsonPropertyName("symbol")]
            public string? Symbol { get; set; }

            [JsonPropertyName("style")]
            public string? Style { get; set; }
        }

        [JsonPropertyName("data")]
        public List<CardItem> Data { get; set; } = new();

        [JsonPropertyName("chunks")]
        public List<FormatCompoundBaseDto>? Chunks { get; set; }
    }

    // Matches TypeAIChat.FormatDisks -> Uses TypeData.Disk
    public class FormatDisksDto : FormatCompoundBaseDto
    {
        // Represents TypeData.Disk
        public class DiskDto
        {
            public class DiskMetric
            {
                [JsonPropertyName("value")]
                public double Value { get; set; }
                [JsonPropertyName("label")]
                public string Label { get; set; }
            }

            [JsonPropertyName("letter")]
            public string Letter { get; set; }
            [JsonPropertyName("name")]
            public string Name { get; set; }
            [JsonPropertyName("used")]
            public DiskMetric Used { get; set; }
            [JsonPropertyName("capacity")]
            public DiskMetric Capacity { get; set; }
        }

        [JsonPropertyName("data")]
        public List<DiskDto> Data { get; set; } = new();

        [JsonPropertyName("chunks")]
        public List<FormatCompoundBaseDto>? Chunks { get; set; }
    }

    // Matches TypeAIChat.FormatRecords -> Uses TypeData.Record
    public class FormatRecordsDto : FormatCompoundBaseDto
    {
        // Represents TypeData.Record
        public class RecordDto
        {
            [JsonPropertyName("from")]
            public string From { get; set; } // "product", "connection", etc.

            [JsonPropertyName("entity")]
            public object Entity { get; set; } // Complex entity object
        }

        [JsonPropertyName("data")]
        public List<RecordDto> Data { get; set; } = new();

        [JsonPropertyName("extended")]
        public bool? Extended { get; set; }

        [JsonPropertyName("chunks")]
        public List<FormatCompoundBaseDto>? Chunks { get; set; }
    }

    // Matches TypeAIChat.FormatLineage -> Uses TypeData.RepositoryCompound
    public class FormatLineageDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public object Data { get; set; } // Represents TypeData.RepositoryCompound

        [JsonPropertyName("chunks")]
        public List<FormatCompoundBaseDto>? Chunks { get; set; }
    }

    /// <summary>Chunk type "quality" — aligns with ChunkQuality / QualityInsights on the client.</summary>
    public class FormatQualityDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public RepositoryQuality Data { get; set; } = null!;
    }

    // Matches TypeAIChat.FormatTabs
    public class FormatTabsDto : FormatCompoundBaseDto
    {
        // Data is a list of specific Format types (Chart, Table, SQL, Map, Lineage)
        [JsonPropertyName("data")]
        public List<FormatCompoundBaseDto> Data { get; set; } = new();

        [JsonPropertyName("names")]
        public List<string>? Names { get; set; }
    }


    public class FormatTableDto : FormatCompoundBaseDto
    {
        // Represents TypeData.ViewTable. Assuming HTMLMarkup is a string.
        public class ViewTableDto
        {
            [JsonPropertyName("columns")]
            public List<string> Columns { get; set; }

            [JsonPropertyName("rows")]
            public List<List<string>> Rows { get; set; } // TypeApp.HTMLMarkup is string

            [JsonPropertyName("limit")]
            public int Limit { get; set; }

            // Custom addition for backend-to-frontend filter logic, not in TS but needed
            [JsonPropertyName("executedSql")]
            public string? ExecutedSql { get; set; }
        }

        [JsonPropertyName("data")]
        public ViewTableDto Data { get; set; }

        [JsonPropertyName("chunks")]
        public List<FormatCompoundBaseDto>? Chunks { get; set; }
    }

    // Matches TypeAIChat.FormatChart
    public class FormatChartDto : FormatCompoundBaseDto
    {
        public class ChartDataDto
        {
            [JsonPropertyName("option")]
            public object Option { get; set; } // EChartsInitOpts

            [JsonPropertyName("view")]
            public object View { get; set; }

            [JsonPropertyName("action")]
            public ResponseActionDto? Action { get; set; }
        }

        [JsonPropertyName("data")]
        public ChartDataDto Data { get; set; }

        [JsonPropertyName("chunks")]
        public List<FormatCompoundBaseDto>? Chunks { get; set; }
    }


    public class MapMarkerDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("latlon")]
        public string[] LatLon { get; set; }

        [JsonPropertyName("color")]
        public string Color { get; set; }

        [JsonPropertyName("note")]
        public string Note { get; set; } // HTML tooltip

        [JsonPropertyName("symbol")]
        public string Symbol { get; set; }

        [JsonPropertyName("extra")]
        public List<string> Extra { get; set; } = new();
    }

    public class ViewMapDto
    {
        // This matches "static?: Array<...>"
        [JsonPropertyName("static")]
        public List<MapMarkerDto> Static { get; set; } = new();

    }

    // 2. Define the Map Component (TypeAIChat.FormatCompound)
    public class FormatMapDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public ViewMapDto Data { get; set; } = new();
    }

}
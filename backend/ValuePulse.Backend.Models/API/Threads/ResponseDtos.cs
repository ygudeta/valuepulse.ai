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
    [JsonDerivedType(typeof(FormatSqlInsightDto), "sql_insight")]
    [JsonDerivedType(typeof(FormatButtonsDto), "buttons")]
    [JsonDerivedType(typeof(FormatCardsDto), "cards")]
    [JsonDerivedType(typeof(FormatDisksDto), "disks")]
    [JsonDerivedType(typeof(FormatRecordsDto), "records")]
    [JsonDerivedType(typeof(FormatLineageDto), "lineage")]
    [JsonDerivedType(typeof(FormatQualityDto), "quality")]
    [JsonDerivedType(typeof(FormatAnswerContextDto), "context")]
    [JsonDerivedType(typeof(FormatEvidenceDto), "evidence")]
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
    [JsonDerivedType(typeof(FormatDocumentDto), "document")]
    [JsonDerivedType(typeof(FormatWorkDto), "work")]
    [JsonDerivedType(typeof(FormatInvestigationDto), "investigation")]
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

    /// <summary>A deck or report written in Work mode: the document as JSON (slides or sections, sources), previewed in the chat and built as .pptx / .docx / .pdf.</summary>
    public class FormatDocumentDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public string Data { get; set; } = "{}";
    }

    /// <summary>A work answer: the question only; the client shows the cards the reader may see.</summary>
    public class FormatWorkDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public string Data { get; set; } = "";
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
    /// <summary>
    /// Explorer SQL assistant answer card: what the query returns, how it works, the data it uses, how ambiguous parts
    /// were read, what was fixed, and checks (dialect, valid, read-only).
    /// </summary>
    public class FormatSqlInsightDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("headline")] public string? Headline { get; set; }
        [JsonPropertyName("summary")] public string? Summary { get; set; }
        [JsonPropertyName("steps")] public List<string> Steps { get; set; } = new();
        [JsonPropertyName("tables")] public List<SqlInsightTable> Tables { get; set; } = new();
        [JsonPropertyName("assumptions")] public List<string> Assumptions { get; set; } = new();
        [JsonPropertyName("fixes")] public List<string> Fixes { get; set; } = new();
        [JsonPropertyName("checks")] public List<SqlInsightCheck> Checks { get; set; } = new();
        /// <summary>What stands out in the result (after the query ran).</summary>
        [JsonPropertyName("highlights")] public List<string> Highlights { get; set; } = new();
        /// <summary>Business definitions the answer used: KPIs, glossary terms, ontology entities and relationships, rules.</summary>
        [JsonPropertyName("context")] public List<SqlInsightContext> Context { get; set; } = new();
        [JsonPropertyName("caveat")] public string? Caveat { get; set; }
    }

    public class SqlInsightTable
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("why")] public string? Why { get; set; }
    }

    public class SqlInsightContext
    {
        /// <summary>kpi | term | entity | relationship | rule</summary>
        [JsonPropertyName("kind")] public string Kind { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("detail")] public string? Detail { get; set; }
    }

    public class SqlInsightCheck
    {
        [JsonPropertyName("label")] public string Label { get; set; } = "";
        /// <summary>ok | warn | info</summary>
        [JsonPropertyName("status")] public string Status { get; set; } = "ok";
        [JsonPropertyName("detail")] public string? Detail { get; set; }
    }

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

            /// <summary>small | large | full</summary>
            [JsonPropertyName("size")]
            public string? Size { get; set; }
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

            /// <summary>Recent movement, as on the dashboard KPI: { current, previous, days, betterWhen, asOf, format }.</summary>
            [JsonPropertyName("compare")]
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public object? Compare { get; set; }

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

    /// <summary>
    /// Chunk type "context": how an answer was reached. The product it was asked against, every asset of that product
    /// (the ones the SQL read marked used), the business concepts matched in the question, and the reasoning stages in
    /// the same shape as PulseBI's build trace (data, definitions, model, results).
    /// </summary>
    public class FormatAnswerContextDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public AnswerContext Data { get; set; } = new();
    }

    /// <summary>Chunk type "evidence": supporting tables and SQL, folded behind "Show evidence" (deep research).</summary>
    public class FormatEvidenceDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public List<FormatCompoundBaseDto> Data { get; set; } = new();
    }

    public class AnswerContext
    {
        [JsonPropertyName("question")] public string? Question { get; set; }
        [JsonPropertyName("productId")] public long? ProductId { get; set; }
        [JsonPropertyName("productName")] public string? ProductName { get; set; }
        /// <summary>The product whose ontology is drawn (the 360 product, or the asset's own when it has one).</summary>
        [JsonPropertyName("ontologyProductId")] public long? OntologyProductId { get; set; }
        [JsonPropertyName("assets")] public List<AnswerAsset> Assets { get; set; } = new();
        [JsonPropertyName("concepts")] public List<string> Concepts { get; set; } = new();
        /// <summary>What the answer measures and assumes, and how much of the entity it covers.</summary>
        [JsonPropertyName("basis")] public AnswerBasisDto? Basis { get; set; }
        /// <summary>Source, filters, definition and row count behind the answer's numbers (the number popover reads this).</summary>
        [JsonPropertyName("provenance")] public AnswerProvenanceDto? Provenance { get; set; }
        /// <summary>The id the answer's checks are asked for by (its SQL stays on the server); null when it can't be checked.</summary>
        [JsonPropertyName("checkId")] public string? CheckId { get; set; }
        /// <summary>Trace stages, each {title, stage}; stage carries the PulseBI trace fields (stage, summary, ...).</summary>
        [JsonPropertyName("stages")] public List<AnswerStage> Stages { get; set; } = new();
        /// <summary>Set only when "Certified sources only" was on for this answer (null otherwise: nothing changes in Reasoning).</summary>
        [JsonPropertyName("certified")] public CertifiedSourcesInfo? Certified { get; set; }
    }

    /// <summary>What "Certified sources only" did for one answer: that it was on, and which certified items were used.</summary>
    public class CertifiedSourcesInfo
    {
        [JsonPropertyName("on")] public bool On { get; set; } = true;
        [JsonPropertyName("line")] public string Line { get; set; } = "Certified sources only: on";
        /// <summary>The answer was declined: nothing was used.</summary>
        [JsonPropertyName("refused")] public bool Refused { get; set; }
        [JsonPropertyName("reason")] public string? Reason { get; set; }
        [JsonPropertyName("products")] public List<string> Products { get; set; } = new();
        [JsonPropertyName("glossaryTerms")] public List<string> GlossaryTerms { get; set; } = new();
        [JsonPropertyName("metrics")] public List<string> Metrics { get; set; } = new();
        /// <summary>Uncertified products that may hold the answer, named and labelled "not certified, not used".</summary>
        [JsonPropertyName("notUsed")] public List<string> NotUsed { get; set; } = new();
    }

    /// <summary>
    /// Where the answer's numbers came from, built once per answer from its SQL, tables, basis and definitions (no model call).
    /// A null field or empty list means "not known": the popover shows "Not available", never a guess.
    /// </summary>
    public class AnswerProvenanceDto
    {
        [JsonPropertyName("product")] public string? Product { get; set; }
        /// <summary>Tables the SQL read that the reader may see (hidden ones are left out).</summary>
        [JsonPropertyName("tables")] public List<string> Tables { get; set; } = new();
        /// <summary>The WHERE conditions of the SQL, one per condition ("year = 2025").</summary>
        [JsonPropertyName("filters")] public List<string> Filters { get; set; } = new();
        /// <summary>True when the filters could be read from the SQL (an empty list then means "no filter").</summary>
        [JsonPropertyName("filtersKnown")] public bool FiltersKnown { get; set; }
        [JsonPropertyName("metrics")] public List<ProvenanceMetricDto> Metrics { get; set; } = new();
        /// <summary>Rows behind the number; null when not known.</summary>
        [JsonPropertyName("rowCount")] public long? RowCount { get; set; }
        /// <summary>What the row count counts: "rows aggregated" or "rows in the result".</summary>
        [JsonPropertyName("rowCountLabel")] public string? RowCountLabel { get; set; }
        [JsonPropertyName("sql")] public string? Sql { get; set; }
        /// <summary>Result columns that hold the answer's measure: only their cells get a popover (dimensions, ids and dates do not).</summary>
        [JsonPropertyName("measureColumns")] public List<string> MeasureColumns { get; set; } = new();
        /// <summary>Every cell of those columns (of the result the reader already sees), column by column: a number in the summary text that reads as one of them gets the popover, naming the cell.</summary>
        [JsonPropertyName("measureCells")] public List<ProvenanceColumnDto> MeasureCells { get; set; } = new();    }

    public class ProvenanceColumnDto
    {
        [JsonPropertyName("column")] public string Column { get; set; } = "";
        /// <summary>number | currency | percent (a 0-1 ratio) | percent100</summary>
        [JsonPropertyName("format")] public string Format { get; set; } = "number";
        [JsonPropertyName("values")] public List<double?> Values { get; set; } = new();
    }

    public class ProvenanceMetricDto
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        /// <summary>business | semantic | composed</summary>
        [JsonPropertyName("kind")] public string Kind { get; set; } = "composed";
        [JsonPropertyName("formula")] public string? Formula { get; set; }
        [JsonPropertyName("meaning")] public string? Meaning { get; set; }
        /// <summary>"Certified" / "Not certified" exactly as stored for the saved KPI; null when no KPI record backs the metric.</summary>
        [JsonPropertyName("certification")] public string? Certification { get; set; }
    }

    /// <summary>
    /// What the browser sends after an answer is shown: which answer (the id the server gave it, never its SQL) and the
    /// thread's earlier choices. For a chip edit: the chip's id, the comparison and the new value; the server builds the
    /// condition from those parts over the SQL it kept for that answer.
    /// </summary>
    public class AnswerCheckRequest
    {
        [JsonPropertyName("answerId")] public string? AnswerId { get; set; }
        /// <summary>The thread's remembered choices: ambiguity term → reading key.</summary>
        [JsonPropertyName("choices")] public Dictionary<string, string>? Choices { get; set; }
        [JsonPropertyName("chipId")] public string? ChipId { get; set; }
        [JsonPropertyName("operator")] public string? Operator { get; set; }
        [JsonPropertyName("value")] public string? Value { get; set; }
        /// <summary>For a rerun by reading: the key of the reading (the server builds its SQL).</summary>
        [JsonPropertyName("readingKey")] public string? ReadingKey { get; set; }
    }

    /// <summary>The answer a structured rerun gives: computed by the server from the SQL it built, shown as a table, with its own id to check.</summary>
    public class AnswerRerunDto
    {
        [JsonPropertyName("answerId")] public string AnswerId { get; set; } = "";
        [JsonPropertyName("label")] public string Label { get; set; } = "";
        [JsonPropertyName("columns")] public List<string> Columns { get; set; } = new();
        [JsonPropertyName("rows")] public List<List<string?>> Rows { get; set; } = new();
        [JsonPropertyName("truncated")] public bool Truncated { get; set; }
    }

    /// <summary>Check, chips and (when the question really has two readings) the choices: all arrive after the answer, never before it.</summary>
    public class AnswerCheckResponse
    {
        [JsonPropertyName("check")] public AnswerCheckDto? Check { get; set; }
        [JsonPropertyName("chips")] public List<AnswerChipDto> Chips { get; set; } = new();
        /// <summary>Set only when readings give different results and the thread has no choice for this term yet.</summary>
        [JsonPropertyName("ask")] public AnswerAskDto? Ask { get; set; }
        /// <summary>The thread already chose a reading for this term and the answer shown is not it: the reading to rerun with (RerunAnswer builds its SQL).</summary>
        [JsonPropertyName("rerunKey")] public string? RerunKey { get; set; }
        [JsonPropertyName("rerunLabel")] public string? RerunLabel { get; set; }
        /// <summary>The SQL a chip edit produced (rerun the answer with it); null when the edit was refused.</summary>
        [JsonPropertyName("editedSql")] public string? EditedSql { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
        /// <summary>The result of a structured rerun (chip edit or reading choice), computed on the server.</summary>
        [JsonPropertyName("rerun")] public AnswerRerunDto? Rerun { get; set; }
        /// <summary>The key a thread remembers this ranking's reading under ("rank:publisher_name"); null when the answer is not a ranking.</summary>
        [JsonPropertyName("term")] public string? Term { get; set; }
        /// <summary>The thread's chip edits kept on the server (key "kind|column" → what it replaced and the new comparison and value), so a later answer can be rerun with them.</summary>
        [JsonPropertyName("edits")] public Dictionary<string, AnswerChipEditDto>? Edits { get; set; }
    }

    public class AnswerChipEditDto
    {
        [JsonPropertyName("from")] public string From { get; set; } = "";
        [JsonPropertyName("operator")] public string Operator { get; set; } = "=";
        [JsonPropertyName("value")] public string Value { get; set; } = "";
    }

    public class AnswerCheckDto
    {
        /// <summary>checked | differs | skipped | unavailable | none</summary>
        [JsonPropertyName("status")] public string Status { get; set; } = "none";
        [JsonPropertyName("reason")] public string? Reason { get; set; }
        [JsonPropertyName("method")] public string? Method { get; set; }
        [JsonPropertyName("answer")] public double? Answer { get; set; }
        [JsonPropertyName("second")] public double? Second { get; set; }
        [JsonPropertyName("difference")] public double? Difference { get; set; }
        [JsonPropertyName("rows")] public long? Rows { get; set; }
        [JsonPropertyName("distinctRows")] public long? DistinctRows { get; set; }
    }

    public class AnswerChipDto
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("kind")] public string Kind { get; set; } = "";
        [JsonPropertyName("label")] public string Label { get; set; } = "";
        [JsonPropertyName("value")] public string Value { get; set; } = "";
        [JsonPropertyName("editable")] public bool Editable { get; set; }
        [JsonPropertyName("options")] public List<AnswerChipOptionDto> Options { get; set; } = new();
        /// <summary>For an editable period/filter chip: the column (fixed), its comparison, the value and the comparisons allowed.</summary>
        [JsonPropertyName("column")] public string? Column { get; set; }
        [JsonPropertyName("operator")] public string? Operator { get; set; }
        [JsonPropertyName("literal")] public string? Literal { get; set; }
        [JsonPropertyName("numeric")] public bool Numeric { get; set; }
        [JsonPropertyName("operators")] public List<string> Operators { get; set; } = new();
    }

    public class AnswerChipOptionDto
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("label")] public string Label { get; set; } = "";
    }

    public class AnswerAskDto
    {
        [JsonPropertyName("term")] public string Term { get; set; } = "";
        [JsonPropertyName("readings")] public List<AnswerReadingDto> Readings { get; set; } = new();
    }

    public class AnswerReadingDto
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("label")] public string Label { get; set; } = "";
        [JsonPropertyName("leader")] public string? Leader { get; set; }
        [JsonPropertyName("value")] public string? Value { get; set; }
        [JsonPropertyName("sql")] public string Sql { get; set; } = "";
        [JsonPropertyName("current")] public bool Current { get; set; }
    }

    public class AnswerBasisDto
    {
        [JsonPropertyName("metric")] public string? Metric { get; set; }
        [JsonPropertyName("measure")] public string? Measure { get; set; }
        [JsonPropertyName("entity")] public string? Entity { get; set; }
        [JsonPropertyName("assumptions")] public List<string> Assumptions { get; set; } = new();
        [JsonPropertyName("appearsWhen")] public string? AppearsWhen { get; set; }
        [JsonPropertyName("shown")] public int? Shown { get; set; }
        [JsonPropertyName("total")] public long? Total { get; set; }
        [JsonPropertyName("truncated")] public bool Truncated { get; set; }
        /// <summary>Key figures of the main measure over the full answer (computed in the warehouse).</summary>
        [JsonPropertyName("figures")] public AnswerFiguresDto? Figures { get; set; }
    }

    public class AnswerFiguresDto
    {
        [JsonPropertyName("measure")] public string Measure { get; set; } = "";
        [JsonPropertyName("format")] public string Format { get; set; } = "number";
        [JsonPropertyName("rows")] public long Rows { get; set; }
        [JsonPropertyName("total")] public double? Total { get; set; }
        [JsonPropertyName("average")] public double? Average { get; set; }
        [JsonPropertyName("min")] public double? Min { get; set; }
        [JsonPropertyName("max")] public double? Max { get; set; }
        [JsonPropertyName("minLabel")] public string? MinLabel { get; set; }
        [JsonPropertyName("maxLabel")] public string? MaxLabel { get; set; }
        [JsonPropertyName("top5Share")] public double? Top5Share { get; set; }
        /// <summary>What the measure counts ("cancelled + diverted flights") when the answer's metric defines it.</summary>
        [JsonPropertyName("definition")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Definition { get; set; }
        /// <summary>The query kept only its top N rows: the figures describe those rows (no total; label the rows tile "Top N").</summary>
        [JsonPropertyName("topN")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? TopN { get; set; }
        /// <summary>What one row is when finer than the answer's entity ("flight date and route"): the rows tile's label.</summary>
        [JsonPropertyName("rowsLabel")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? RowsLabel { get; set; }
        /// <summary>Don't show the rows tile ("Flight dates 7" is only the grouping's size); at most four tiles show.</summary>
        [JsonPropertyName("hideRows")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HideRows { get; set; }
    }

    public class AnswerAsset
    {
        [JsonPropertyName("id")] public long Id { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("tableKey")] public string? TableKey { get; set; }
        [JsonPropertyName("table")] public string? Table { get; set; }
        [JsonPropertyName("entity")] public string? Entity { get; set; }
        [JsonPropertyName("used")] public bool Used { get; set; }
    }

    public class AnswerStage
    {
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("stage")] public object Stage { get; set; } = new();
    }

    // Matches TypeAIChat.FormatTabs
    public class FormatTabsDto : FormatCompoundBaseDto
    {
        // Data is a list of specific Format types (Chart, Table, SQL, Map, Lineage)
        [JsonPropertyName("data")]
        public List<FormatCompoundBaseDto> Data { get; set; } = new();

        [JsonPropertyName("names")]
        public List<string>? Names { get; set; }

        /// <summary>How to rebuild this visual as a live PulseBI widget (its SQL and chart settings), so it can be added to a dashboard without asking again.</summary>
        [JsonPropertyName("widget")]
        public AnswerWidgetDto? Widget { get; set; }
    }

    /// <summary>An answer's visual as a dashboard widget: the query and how it is drawn.</summary>
    public class AnswerWidgetDto
    {
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
        [JsonPropertyName("sql")] public string Sql { get; set; } = "";
        /// <summary>bar, line, pie, map, kpi, table, ...</summary>
        [JsonPropertyName("chartType")] public string ChartType { get; set; } = "table";
        [JsonPropertyName("x")] public string? X { get; set; }
        [JsonPropertyName("y")] public List<string> Y { get; set; } = new();
        [JsonPropertyName("series")] public string? Series { get; set; }
        [JsonPropertyName("size")] public string? Size { get; set; }
        [JsonPropertyName("columns")] public List<string> Columns { get; set; } = new();
        [JsonPropertyName("measures")] public List<string> Measures { get; set; } = new();
        [JsonPropertyName("dimensions")] public List<string> Dimensions { get; set; } = new();
        /// <summary>A KPI's last-30-days comparison computed with the answer ({ current, previous, days, betterWhen, asOf });
        /// the pinned widget keeps it, as a dashboard built by the AI keeps the one computed when it was built.</summary>
        [JsonPropertyName("compare")] public System.Text.Json.JsonElement? Compare { get; set; }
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

        /// <summary>Point size, 0.8..2.4, from the first measure (bigger = larger value).</summary>
        [JsonPropertyName("scale")]
        public double? Scale { get; set; }

        /// <summary>Each measure on 0..1, in the order of <see cref="ViewMapDto.Measures"/> (size / colour / legend).</summary>
        [JsonPropertyName("m")]
        public double?[]? M { get; set; }

        /// <summary>A flow's end (drawn as a small neutral dot).</summary>
        [JsonPropertyName("endpoint")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Endpoint { get; set; }
    }

    public class MapMeasureDto
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("min")] public double Min { get; set; }
        [JsonPropertyName("max")] public double Max { get; set; }
        [JsonPropertyName("minLabel")] public string? MinLabel { get; set; }
        [JsonPropertyName("maxLabel")] public string? MaxLabel { get; set; }
    }

    public class ViewMapDto
    {
        // This matches "static?: Array<...>"
        [JsonPropertyName("static")]
        public List<MapMarkerDto> Static { get; set; } = new();

        /// <summary>The numeric columns behind the points: the map sizes and shades by them and shows a legend.</summary>
        [JsonPropertyName("measures")]
        public List<MapMeasureDto>? Measures { get; set; }

        /// <summary>points (default) | flows (a line per origin-destination pair) | regions (choropleth).</summary>
        [JsonPropertyName("layer")]
        public string? Layer { get; set; }

        /// <summary>Flow lines: {id, name, note, from:[lat,lon], to:[lat,lon], m:[...]}, passed through as built.</summary>
        [JsonPropertyName("flows")]
        public System.Text.Json.Nodes.JsonNode? Flows { get; set; }

        /// <summary>Choropleth regions, their outline level and the source column, passed through as built.</summary>
        [JsonPropertyName("regions")]
        public System.Text.Json.Nodes.JsonNode? Regions { get; set; }

        [JsonPropertyName("regionLevel")]
        public string? RegionLevel { get; set; }

        [JsonPropertyName("dimension")]
        public string? Dimension { get; set; }

    }

    // 2. Define the Map Component (TypeAIChat.FormatCompound)
    public class FormatMapDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")]
        public ViewMapDto Data { get; set; } = new();
    }


    /// <summary>
    /// An answer traced through the product's ontology: headline, the path with a count at every step (KPI cards),
    /// ranking, explanation, the evidence graph and the SQL of every step ("Show how").
    /// </summary>
    public class FormatInvestigationDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("productId")]
        public string ProductId { get; set; } = "";

        [JsonPropertyName("productName")]
        public string? ProductName { get; set; }

        [JsonPropertyName("data")]
        public ValuePulse.Backend.Models.API.Semantic.InvestigationResult Data { get; set; } = new();
    }
}

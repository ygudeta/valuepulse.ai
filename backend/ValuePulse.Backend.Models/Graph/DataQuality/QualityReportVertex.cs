using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// One quality report: a dated document of what a table looked like at a run, and how it changed. Built once per
    /// run from warehouse aggregates (whole table, not samples) and stored, so history and comparisons never re-query.
    /// Detail (histograms) is dropped after the detail retention; the summary stays for the summary retention.
    /// </summary>
    public class QualityReportVertex : ArangoVertex
    {
        /// <summary>The report definition (a QualityProfileRun with Status "Active").</summary>
        public string DefinitionKey { get; set; } = "";
        public string TableId { get; set; } = "";
        public string? TableName { get; set; }
        /// <summary>The run record (QualityProfileRun) this report was built from.</summary>
        public string? RunKey { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>completed | failed</summary>
        public string Status { get; set; } = "completed";
        public string? Error { get; set; }

        public ReportVolume Volume { get; set; } = new();
        public ReportFreshness? Freshness { get; set; }
        public List<ReportSchemaColumn> Schema { get; set; } = new();
        public List<string> SchemaChanges { get; set; } = new();
        public List<ReportColumn> Columns { get; set; } = new();
        public ReportChecks Checks { get; set; } = new();
        /// <summary>What moved: each against the last report and the 28-day baseline.</summary>
        public List<ReportDrift> Drift { get; set; } = new();
        /// <summary>The AI's read, on top of the report.</summary>
        public ReportBottomLine BottomLine { get; set; } = new();

        /// <summary>When the detail (histograms) is dropped; the summary is kept until <see cref="ExpiresAt"/>.</summary>
        public DateTime DetailUntil { get; set; }
        public DateTime ExpiresAt { get; set; }
        public bool DetailDropped { get; set; }
    }

    public class ReportVolume
    {
        public long Rows { get; set; }
        public long? PreviousRows { get; set; }
        /// <summary>Median rows of the reports in the 28 days before this one.</summary>
        public double? BaselineRows { get; set; }
    }

    public class ReportFreshness
    {
        public string Column { get; set; } = "";
        public DateTime? Newest { get; set; }
        public double? AgeHours { get; set; }
    }

    public class ReportSchemaColumn
    {
        public string Name { get; set; } = "";
        public string? Type { get; set; }
    }

    public class ReportColumn
    {
        public string Name { get; set; } = "";
        /// <summary>category | measure | identifier | datetime | text | flag | location</summary>
        public string? Kind { get; set; }
        public string? Unit { get; set; }
        public long Blanks { get; set; }
        public double BlankPct { get; set; }
        public long? Distinct { get; set; }
        /// <summary>Value shares for categories (top 20, then "(other)").</summary>
        public List<ReportValueShare>? Values { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public double? Mean { get; set; }
        /// <summary>p5, p25, p50, p75, p95</summary>
        public double?[]? Quantiles { get; set; }
        /// <summary>Fixed bin edges (kept on the report definition so every run is comparable) and counts; the first and last count values below/above the edges.</summary>
        public double[]? HistogramEdges { get; set; }
        public long[]? HistogramCounts { get; set; }
        public string? MinText { get; set; }
        public string? MaxText { get; set; }
    }

    public class ReportValueShare
    {
        public string Value { get; set; } = "";
        public long Rows { get; set; }
        public double Pct { get; set; }
    }

    public class ReportChecks
    {
        public int Passed { get; set; }
        public int Failed { get; set; }
        public int BlockingFailed { get; set; }
        public int Accepted { get; set; }
        public int Errors { get; set; }
        public List<ReportCheckResult> Results { get; set; } = new();
    }

    public class ReportCheckResult
    {
        public string RuleKey { get; set; } = "";
        public string Column { get; set; } = "";
        public string Type { get; set; } = "";
        public string Severity { get; set; } = "warning";
        public string Status { get; set; } = "";
        public long? FailingRows { get; set; }
        public string? Detail { get; set; }
    }

    public class ReportDrift
    {
        /// <summary>volume | freshness | schema | mix | shape | blanks | values</summary>
        public string Kind { get; set; } = "";
        public string? Column { get; set; }
        /// <summary>last (vs the previous report) | baseline (vs the 28-day baseline)</summary>
        public string Against { get; set; } = "last";
        /// <summary>The measure: PSI for mix/shape, % change for volume, points for blanks.</summary>
        public double Score { get; set; }
        /// <summary>stable | shifting | drifted</summary>
        public string Level { get; set; } = "stable";
        public string Text { get; set; } = "";
    }

    public class ReportBottomLine
    {
        /// <summary>usable | caution | stop</summary>
        public string Verdict { get; set; } = "usable";
        public string Text { get; set; } = "";
        public List<ReportFinding> Findings { get; set; } = new();
        /// <summary>ai | rules (the AI couldn't be reached)</summary>
        public string Source { get; set; } = "rules";
    }

    public class ReportFinding
    {
        public string Title { get; set; } = "";
        public string Detail { get; set; } = "";
        /// <summary>info | warning | critical</summary>
        public string Level { get; set; } = "info";
    }

    /// <summary>A column's reporting choices on a report definition (step 2 of the wizard).</summary>
    public class ReportColumnConfig
    {
        public string Name { get; set; } = "";
        /// <summary>Skip the column entirely (e.g. system columns).</summary>
        public bool Skip { get; set; }
        /// <summary>Value shares (categories)</summary>
        public bool Distribution { get; set; } = true;
        /// <summary>Percentiles and histogram (numbers)</summary>
        public bool Shape { get; set; } = true;
        /// <summary>Fixed histogram edges, set at the first report.</summary>
        public double[]? HistogramEdges { get; set; }
    }

    /// <summary>How long a report's parts are kept.</summary>
    public class ReportRetention
    {
        public int SummaryDays { get; set; } = 395;
        public int DetailDays { get; set; } = 90;
        public int RawDays { get; set; } = 30;
    }
}

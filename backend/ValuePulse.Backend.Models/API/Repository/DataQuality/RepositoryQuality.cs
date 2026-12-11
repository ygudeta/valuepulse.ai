using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    public class RepositoryQuality
    {
        [JsonPropertyName("summary")]
        public string? Summary { get; set; }

        [JsonPropertyName("integrity")]
        public IntegrityMetrics Integrity { get; set; } = new();

        [JsonPropertyName("counts")]
        public CountMetric Counts { get; set; } = new();

        [JsonPropertyName("rows")]
        public List<RowHistoryEntry> Rows { get; set; } = new();

        [JsonPropertyName("analyzed")]
        public List<AnalyzedMetric> Analyzed { get; set; } = new();

        [JsonPropertyName("rules")]
        public List<RuleSummary> Rules { get; set; } = new();

        [JsonPropertyName("definitions")]
        public List<DefinitionQuality> Definitions { get; set; } = new();

        /// <summary>The latest run: when, whether it completed, and its counts (a failed run says why).</summary>
        public QualityRunInfo? LastRun { get; set; }

        /// <summary>The last runs, oldest first: when, completed or failed, and their counts (the history strip).</summary>
        public List<QualityRunInfo> History { get; set; } = new();

        /// <summary>Every check of the latest completed run, worst first, in plain words.</summary>
        public List<QualityCheckResult> Checks { get; set; } = new();
    }

    public class QualityRunInfo
    {
        public DateTime At { get; set; }
        /// <summary>completed | failed</summary>
        public string Status { get; set; } = "completed";
        public string? Error { get; set; }
        public int Passed { get; set; }
        public int Failed { get; set; }
        public int BlockingFailed { get; set; }
        public int Accepted { get; set; }
        public int Errors { get; set; }
        public int Unsupported { get; set; }
        public int Skipped { get; set; }
        public long Rows { get; set; }
    }

    public class QualityCheckResult
    {
        public string RuleId { get; set; } = "";
        public string Column { get; set; } = "";
        /// <summary>completeness, uniqueness, plausibility …</summary>
        public string Type { get; set; } = "";
        /// <summary>blocking | warning</summary>
        public string Severity { get; set; } = "warning";
        /// <summary>Success | Failed | Skipped | Error | Unsupported</summary>
        public string Status { get; set; } = "";
        public long? FailingRows { get; set; }
        public string? Detail { get; set; }
        /// <summary>The column's key (for investigating or updating the check).</summary>
        public string? ColumnId { get; set; }
        /// <summary>The check's open issue: who owns it, or that it's accepted (and until when).</summary>
        public QualityIssueInfo? Issue { get; set; }
        /// <summary>The check's settings as saved (e.g. minValue/maxValue, allowedValues).</summary>
        public Dictionary<string, System.Text.Json.JsonElement>? Conditions { get; set; }
    }

    public class IntegrityMetrics
    {
        [JsonPropertyName("dates")]
        public List<string> Dates { get; set; } = new();

        [JsonPropertyName("freshness")]
        public List<double> Freshness { get; set; } = new();

        [JsonPropertyName("deviation")]
        public List<double> Deviation { get; set; } = new();

        [JsonPropertyName("stability")]
        public List<double> Stability { get; set; } = new();
    }

    public class CountMetric
    {
        [JsonPropertyName("label")]
        public string Label { get; set; } = "rows";

        [JsonPropertyName("data")]
        public List<TimeSeriesValue> Data { get; set; } = new();
    }

    public class TimeSeriesValue
    {
        [JsonPropertyName("date")]
        public DateTime Date { get; set; }

        [JsonPropertyName("value")]
        public double Value { get; set; }
    }

    public class RowHistoryEntry
    {
        [JsonPropertyName("date")]
        public DateTime Date { get; set; }

        [JsonPropertyName("count")]
        public long Count { get; set; }
    }

    public class AnalyzedMetric
    {
        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("value")]
        public string Value { get; set; }
    }

    public class RuleSummary
    {
        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("result")]
        public AggregatedResult Result { get; set; } = new();
    }

    /// <summary>
    /// Represents quality metrics for a specific definition (column).
    /// Extends Definition (from your existing code).
    /// </summary>
    public class DefinitionQuality : Definition
    {
        [JsonPropertyName("minimum")]
        public double? Minimum { get; set; }

        [JsonPropertyName("maximum")]
        public double? Maximum { get; set; }

        [JsonPropertyName("mean")]
        public double? Mean { get; set; }

        [JsonPropertyName("median")]
        public double? Median { get; set; }

        /// <summary>Earliest / latest value as text, for dates and text (numbers use Minimum/Maximum).</summary>
        public string? MinLabel { get; set; }
        public string? MaxLabel { get; set; }

        [JsonPropertyName("unique")]
        public QualityStats Unique { get; set; } = new();

        [JsonPropertyName("missing")]
        public QualityStats Missing { get; set; } = new();

        [JsonPropertyName("nulls")]
        public QualityStats Nulls { get; set; } = new();
    }

    public class QualityStats
    {
        [JsonPropertyName("count")]
        public string Count { get; set; } = "0";

        [JsonPropertyName("percentage")]
        public double Percentage { get; set; } // 0 to 100
    }

    public class QualityIssueInfo
    {
        public string Key { get; set; } = "";
        /// <summary>Open | Accepted</summary>
        public string Status { get; set; } = "Open";
        public DateTime Since { get; set; }
        public long? OwnerId { get; set; }
        public string? OwnerName { get; set; }
        public DateTime? AcceptedUntil { get; set; }
        public string? AcceptReason { get; set; }
        public string? AcceptedBy { get; set; }
    }
}

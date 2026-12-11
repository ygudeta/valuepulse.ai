using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    public class QualityProfileRunVertex : ArangoVertex
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        public string Note { get; set; }

        [JsonPropertyName("createdAt")]
        public DateTime CreatedAt { get; set; }

        [JsonPropertyName("targetTableId")]
        public string TargetTableId { get; set; }

        [JsonPropertyName("schedule")]
        public Schedule Schedule { get; set; }

        /// <summary>Every schedule of the report; when missing, the single schedule above is the only one</summary>
        [JsonPropertyName("schedules")]
        public System.Collections.Generic.List<Schedule>? Schedules { get; set; }

        // Aggregated results calculated at the end of the job
        [JsonPropertyName("passedCount")]
        public int PassedCount { get; set; }

        [JsonPropertyName("failedCount")]
        public int FailedCount { get; set; }

        [JsonPropertyName("warningCount")]
        public int WarningCount { get; set; }

        [JsonPropertyName("skippedCount")]
        public int SkippedCount { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; }

        /// <summary>Why a run failed ("completed" runs have none).</summary>
        public string? Error { get; set; }
        /// <summary>Checks that could not be evaluated because of an error.</summary>
        public int ErrorCount { get; set; }
        /// <summary>Checks of a kind that is not evaluated automatically (e.g. consistency across systems).</summary>
        public int UnsupportedCount { get; set; }
        /// <summary>Failed checks whose severity is blocking.</summary>
        public int BlockingFailedCount { get; set; }
        /// <summary>Failing checks accepted as expected (they don't count as failures).</summary>
        public int AcceptedCount { get; set; }

        /// <summary>What the report is for, and who reads it (sets the tone of the AI note).</summary>
        public string? Purpose { get; set; }
        public string? Audience { get; set; }
        /// <summary>Per-column reporting choices (step 2); columns not listed use defaults from their classification.</summary>
        public List<ReportColumnConfig>? ReportColumns { get; set; }
        /// <summary>How long reports are kept.</summary>
        public ReportRetention? Retention { get; set; }

        /// <summary>Who owns the profile (new issues go to them).</summary>
        public long? OwnerId { get; set; }
        public string? OwnerName { get; set; }


        [JsonPropertyName("lastScheduledRunAt")]
        public DateTime? LastScheduledRunAt { get; set; }

        [JsonPropertyName("lastExecutionRunId")] // Link to the most recent run result
        public string LastExecutionRunId { get; set; }

        /// <summary>Shared with <see cref="ColumnProfileSnapshotVertex.ExecutionBatchId"/> for one profiling execution.</summary>
        [JsonPropertyName("executionBatchId")]
        public string? ExecutionBatchId { get; set; }

        public long RowCount { get; set; }


    }
}

using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// A log entry representing a single execution of a DQRule on a data asset.
    /// This is created for every run, whether it passes or fails, providing a complete audit trail.
    /// </summary>
    public class DQExecutionVertex : ArangoVertex
    {
        public DateTime ExecutedAt { get; set; }
        public string Status { get; set; } // "Success", "Failed", "Warning"
        public double? MeasuredValue { get; set; } // The actual value found, e.g., null percentage was 15.2
        public long? FailingRowCount { get; set; }
        public string? ResultDetailsJson { get; set; } // JSON blob with sample failing rows or other context
    }


}

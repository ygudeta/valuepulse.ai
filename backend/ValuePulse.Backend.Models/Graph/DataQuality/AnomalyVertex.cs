using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    // Represents an incident detected by automated, ML-based monitoring of profiling data.
    /// Similar to a DQViolation, but triggered by unexpected changes rather than fixed rules.
    /// </summary>
    public class AnomalyVertex : ArangoVertex
    {
        public string AnomalyType { get; set; } // "VolumeSpike", "NullPercentageIncrease", "CardinalityDrop"
        public string Description { get; set; } // e.g., "Row count dropped by 80% from the daily average."
        public DateTime DetectedAt { get; set; }
        public string Severity { get; set; } // "Critical", "Warning", "Info"
        public string Status { get; set; } // "Open", "Acknowledged", "Resolved"
        public double MeasuredValue { get; set; }
        public double ExpectedValue { get; set; } // The value expected by the model
    }

}

 

using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// Represents a single execution of a metadata ingestion pipeline.
    /// This vertex acts as a temporal anchor, linking all metadata
    /// snapshots captured during a specific run.
    /// </summary>
    public class IngestionRunVertex : ArangoVertex
    {
        public DateTime StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public string Status { get; set; } // e.g., "Running", "Completed", "Failed"
        public string SourceSystem { get; set; } // e.g., "Databricks Connector", "Snowflake Connector"
        public string TriggeredBy { get; set; } // e.g., "Scheduled", "Manual"
        public string? SummaryJson { get; set; } // JSON blob with stats like tables processed, errors encountered
    }


}

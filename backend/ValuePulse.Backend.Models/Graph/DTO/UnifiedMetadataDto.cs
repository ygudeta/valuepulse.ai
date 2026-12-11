using ValuePulse.Backend.Models.Graph.DataQuality;

namespace ValuePulse.Backend.Models.Graph.DTO
{
    /// <summary>
    /// A unified, type-safe DTO for deserializing various metadata vertices 
    /// from a single polymorphic AQL query. Only one of the entity properties 
    /// (Database, Table, ColumnProfile, etc.) will be populated for each instance.
    /// </summary>
    public class UnifiedMetadataDto
    {
        public string CollectionName { get; set; }

        // Core Metadata Vertices
        public DatabaseVertex Database { get; set; }
        public TableVertex Table { get; set; }
        public ColumnVertex Column { get; set; }
        public TableStatsVertex TableStats { get; set; }

        // Column Profile Vertex
        public ColumnProfileSnapshotVertex ColumnProfile { get; set; }

        // Data Quality Vertices
        public DQRuleVertex DQRule { get; set; }
        public DQExecutionVertex DQExecution { get; set; }
        public DQViolationVertex DQViolation { get; set; }
    }


}

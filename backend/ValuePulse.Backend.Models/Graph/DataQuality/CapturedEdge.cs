using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// Represents the edge connecting a snapshot (like a profile or stats)
    /// to the IngestionRun that created it.
    /// (IngestionRun) -[CAPTURED]-> (ColumnProfileSnapshot)
    /// </summary>
    public class CapturedEdge : ArangoEdge
    {
    }
}

using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// Represents a directional link from a data asset (like a Table)
    /// to its documentation (a GlossaryVertex).
    /// </summary>
    public class DescribedByEdge : ArangoEdge
    {
        // You can add properties specific to this relationship here in the future.
        // For example:
        // public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        // public string DescriptionType { get; set; } // e.g., "Automated", "Manual"
    }
}

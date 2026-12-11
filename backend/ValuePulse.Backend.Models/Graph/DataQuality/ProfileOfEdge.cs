using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.DataQuality
{
    /// <summary>
    /// Represents the edge connecting a ColumnProfileSnapshot to the Column it describes.
    /// (ColumnProfileSnapshot) -[PROFILE_OF]-> (Column)
    /// </summary>
    public class ProfileOfEdge : ArangoEdge
    {
    }

}

using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.Models.Graph.DTO
{
    /// <summary>
    /// A Data Transfer Object that bundles a semantic view with its
    /// corresponding list of column statistical profiles.
    /// </summary>
    public class SemanticViewWithProfilesDto
    {
        public SemanticViewVertex View { get; set; }
        public List<ColumnProfileSnapshotVertex> Profiles { get; set; }
    }


}

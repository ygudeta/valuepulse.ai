using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Workflow
{
    /// <summary>
    /// Represents a full, detailed view of a workflow request.
    /// (Renamed from Full)
    /// </summary>
    public class WorkflowFull : WorkflowLight
    {
        [JsonPropertyName("grants")]
        public List<ResourceGrantDto> Grants { get; set; } = new();

        public new RoiPayload Roi { get; set; } // The object version for Full view
        public SavingPayload Saving { get; set; }
        public WorkflowApprovalOperation? Approval { get; set; }
        public WorkflowOperation? Rejection { get; set; }
    }
}

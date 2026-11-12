using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Workflow
{
    /// <summary>
    /// Represents a lightweight view of a workflow request.
    /// (Renamed from Light)
    /// </summary>
    public class WorkflowLight
    {
        public string Id { get; set; }
        public string Status { get; set; }
        public DateTime Created { get; set; }
        public string Expected { get; set; } = "roi"; // Matches JSON
        public string Initiative { get; set; }
        public string Justification { get; set; }
        public string Roi { get; set; } // The string version for Light view
        public string Efficacy { get; set; }
        public double Escalated { get; set; }
        public UserLight Owner { get; set; } // Will now include Role/Dept
        public ProductBaseLight Product { get; set; }

        [JsonPropertyName("permissions")]
        public List<GovernancePermissionItemDto> Permissions { get; set; } = new();
    }
}

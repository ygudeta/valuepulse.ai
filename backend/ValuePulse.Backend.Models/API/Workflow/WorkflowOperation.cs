using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Workflow
{
    /// <summary>
    /// Represents a generic operation within a workflow, like an approval or rejection.
    /// (Renamed from Operation)
    /// </summary>
    public class WorkflowOperation
    {
        public DateTime Created { get; set; }
        public string? Note { get; set; }
        public UserLight Owner { get; set; }
    }
}

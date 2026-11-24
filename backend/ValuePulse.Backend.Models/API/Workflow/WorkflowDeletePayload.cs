namespace ValuePulse.Backend.Models.API.Workflow
{
    /// <summary>
    /// Represents the payload for deleting one or more workflows.
    /// While workflows are often archived rather than deleted, this class
    /// provides the structure if deletion is a required feature.
    /// </summary>
    public class WorkflowDeletePayload
    {
        public List<string> Workflows { get; set; }
    }
}

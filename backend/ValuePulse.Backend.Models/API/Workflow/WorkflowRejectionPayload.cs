namespace ValuePulse.Backend.Models.API.Workflow
{
    /// <summary>
    /// Represents the payload to reject a pending workflow request.
    /// This would likely target an endpoint like /workflows/{id}/reject.
    /// </summary>
    public class WorkflowRejectionPayload
        {
            /// <summary>
            /// A required note explaining the reason for rejection.
            /// </summary>
            public string Note { get; set; }
        }
}

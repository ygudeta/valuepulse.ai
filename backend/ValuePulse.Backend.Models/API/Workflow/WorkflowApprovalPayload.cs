namespace ValuePulse.Backend.Models.API.Workflow
{
    /// <summary>
    /// Represents the payload to approve a pending workflow request.
    /// This would likely target an endpoint like /workflows/{id}/approve.
    /// </summary>
    public class WorkflowApprovalPayload
        {
            /// <summary>
            /// Optional note from the approver.
            /// </summary>
            public string? Note { get; set; }

            /// <summary>
            /// The date when access to the product will expire.
            /// </summary>
            public DateTime? Expiry { get; set; }
        }
}

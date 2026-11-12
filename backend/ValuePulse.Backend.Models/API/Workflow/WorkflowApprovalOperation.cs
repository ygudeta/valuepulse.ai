namespace ValuePulse.Backend.Models.API.Workflow
{
    /// <summary>
    /// Represents an approval operation with an expiry date.
    /// (Renamed from ApprovalOperation)
    /// </summary>
    public class WorkflowApprovalOperation : WorkflowOperation
    {
        public DateTime? Expiry { get; set; }
    }
}

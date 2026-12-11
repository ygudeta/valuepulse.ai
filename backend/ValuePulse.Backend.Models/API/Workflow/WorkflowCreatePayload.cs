using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Products;

namespace ValuePulse.Backend.Models.API.Workflow
{
    /// <summary>
    /// Represents the payload for creating a new workflow (a data access request).
    /// Inferred from the structure of TypeWorkflows.Full.
    /// </summary>
    public class WorkflowCreatePayload
    {
        public string Product { get; set; }
        public string Initiative { get; set; }
        public string Justification { get; set; }
        public string Efficacy { get; set; }
        public RoiPayload Roi { get; set; }
        public SavingPayload Saving { get; set; } // Added missing property
    }

    // RoiPayload.cs
    public class RoiPayload
    {
        public RoiDetail Time { get; set; }
        public RoiDetail Money { get; set; }
    }
    public class RoiDetail
    {
        public string Unit { get; set; } // e.g., VPTypeEnums.TimeInterval / Currency
        public double Value { get; set; }
    }

    // SavingPayload.cs
    public class SavingPayload
    {
        public RoiDetail Time { get; set; }
        public string Frequency { get; set; } // VPTypeEnums.TimeInterval
        public int People { get; set; }
    }
}

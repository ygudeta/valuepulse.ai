namespace ValuePulse.Backend.API.Configuration;

public sealed class WorkflowSampleSeedOptions
{
    public const string SectionName = "WorkflowSampleSeed";

    public long CompanyId { get; set; } = 6;

    public long ApproverUserId { get; set; } = 28;
}

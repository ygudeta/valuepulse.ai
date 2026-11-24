namespace ValuePulse.Backend.API.Configuration;

public sealed class DQProfileSeedOptions
{
    public const string SectionName = "DQProfileSeed";

    public long DefaultCompanyId { get; set; } = 6;
}

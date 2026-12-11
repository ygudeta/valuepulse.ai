namespace ValuePulse.Backend.API.Configuration
{
    /// <summary>HTTP Basic auth for the Hangfire dashboard (browser cannot send API Bearer tokens).</summary>
    public sealed class HangfireDashboardOptions
    {
        public const string SectionName = "HangfireDashboard";

        public string? User { get; set; }
        public string? Password { get; set; }
    }
}

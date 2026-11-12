namespace ValuePulse.Backend.API.Configuration;

/// <summary>Bound from the "OriginGate" configuration section.</summary>
public sealed class OriginGateOptions
{
    public const string SectionName = "OriginGate";

    /// <summary>When false, the middleware is a no-op (typical for local development).</summary>
    public bool Enabled { get; set; }

    /// <summary>Request path prefixes that skip origin validation (e.g. Hangfire dashboard, OpenAPI, static HTML under wwwroot).</summary>
    public string[] ExemptPathPrefixes { get; set; } = ["/hangfire", "/openapi", "/Page"];
}

namespace ValuePulse.Backend.API.Configuration;

/// <summary>Bound from the "Cors" configuration section.</summary>
public sealed class AppCorsOptions
{
    public const string SectionName = "Cors";

    /// <summary>SPA / platform origins (default CORS policy + Origin gate).</summary>
    public string[] PlatformOrigins { get; set; } = [];

    /// <summary>Marketing sites allowed only for <c>/api/Email</c> (CORS policy "Email" + Origin gate).</summary>
    public string[] EmailOrigins { get; set; } = [];

    /// <summary>Legacy name; used only when <see cref="PlatformOrigins"/> is empty.</summary>
    public string[] AllowedOrigins { get; set; } = [];
}

namespace ValuePulse.Backend.API.Configuration
{
    /// <summary>Google Sign-In: one or more OAuth 2.0 client IDs (Web, iOS, Android) allowed as ID token audiences.</summary>
    public sealed class GoogleAuthOptions
    {
        public const string SectionName = "Authentication:Google";

        public string[] ClientIds { get; set; } = [];
    }
}

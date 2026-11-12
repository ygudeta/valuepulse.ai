using System.Text.Json.Serialization;

public class Schedule
{
    [JsonPropertyName("cron")]
    public string Cron { get; set; }

    [JsonPropertyName("timezone")]
    public string? Timezone { get; set; }

    [JsonPropertyName("mode")]
    public string Mode { get; set; } // "simple", "advanced", or "syntax"
}

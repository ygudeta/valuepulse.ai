using System.Text.Json.Serialization;

public class Schedule
{
    /// <summary>Which of an item's schedules this is ("main" for the first/legacy one); part of its recurring job id</summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    /// <summary>5-field cron (kept while the schedule is paused)</summary>
    [JsonPropertyName("cron")]
    public string? Cron { get; set; }

    [JsonPropertyName("timezone")]
    public string? Timezone { get; set; }

    [JsonPropertyName("mode")]
    public string? Mode { get; set; } // "simple" or "syntax" (custom cron)

    /// <summary>Paused: nothing runs on its own until it is resumed; manual runs still work</summary>
    [JsonPropertyName("paused")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Paused { get; set; }
}

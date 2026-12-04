using System.Text.Json.Serialization;
/// <summary>
/// Payload for creating/applying a new quality profile. The root object is a list of these.
/// Maps to POST /repository/{id}/profiles
/// </summary>
public class QualityProfileCreatePayload
{
    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("note")]
    public string Note { get; set; }

    [JsonPropertyName("schedule")]
    public Schedule Schedule { get; set; } // You will need to create this class based on TypeJobs.Schedule

    /// <summary>Every schedule of the report (wins over the single schedule when sent)</summary>
    [JsonPropertyName("schedules")]
    public System.Collections.Generic.List<Schedule>? Schedules { get; set; }

    [JsonPropertyName("checks")]
    public List<ProfileCheckPayload> Checks { get; set; } = new();

    /// <summary>Step 1: what the report is for and who reads it.</summary>
    [JsonPropertyName("purpose")]
    public string? Purpose { get; set; }
    [JsonPropertyName("audience")]
    public string? Audience { get; set; }

    /// <summary>Step 2: per-column reporting choices (null: unchanged).</summary>
    [JsonPropertyName("reportColumns")]
    public List<ValuePulse.Backend.Models.Graph.DataQuality.ReportColumnConfig>? ReportColumns { get; set; }

    /// <summary>Step 3: how long reports are kept (null: defaults).</summary>
    [JsonPropertyName("retention")]
    public ValuePulse.Backend.Models.Graph.DataQuality.ReportRetention? Retention { get; set; }
}

public class ProfileCheckPayload
{
    [JsonPropertyName("id")]
    public string Id { get; set; } // ID of the Definition (e.g., column)

    [JsonPropertyName("rules")]
    public List<ProfileRulePayload> Rules { get; set; } = new();
}

public class ProfileRulePayload
{
    [JsonPropertyName("id")]
    public string Id { get; set; } // ID of the rule (e.g., "accuracy")

    /// <summary>The saved rule's key when editing it (null: a new check).</summary>
    [JsonPropertyName("ruleId")]
    public string? RuleId { get; set; }

    [JsonPropertyName("conditions")]
    public List<ProfileConditionPayload> Conditions { get; set; } = new();

    /// <summary>blocking | warning</summary>
    [JsonPropertyName("severity")]
    public string? Severity { get; set; }
}

public class ProfileConditionPayload
{
    [JsonPropertyName("id")]
    public string Id { get; set; } // ID of the condition (e.g., "minScore")

    [JsonPropertyName("value")]
    public object Value { get; set; } // The value for the condition
}

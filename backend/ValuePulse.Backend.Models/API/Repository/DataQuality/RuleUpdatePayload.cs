using System.Text.Json.Serialization;
/// <summary>
/// Represents a single rule with its selected conditions to be applied to a column.
/// This is used within the RepositoryUpdatePayload.
/// </summary>
public class RuleUpdatePayload
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("conditions")]
    public List<ConditionUpdatePayload> Conditions { get; set; } = new();

    /// <summary>blocking | warning (null: warning, or unchanged on update)</summary>
    [JsonPropertyName("severity")]
    public string? Severity { get; set; }
}

public class ConditionUpdatePayload
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("value")]
    public object? Value { get; set; }
}

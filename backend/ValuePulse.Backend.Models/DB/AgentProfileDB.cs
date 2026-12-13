using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// What an AI agent is for, keyed by its account. Credentials, role, status, picture and the responsible person stay
/// where they are for every service principal; only these words are kept in the graph store (no schema migration).
/// </summary>
public sealed class AgentProfileDoc : ArangoVertex
{
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("userId")] public long UserId { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("responsibilities")] public string Responsibilities { get; set; } = "";
    /// <summary>Preferred narration voice, or null.</summary>
    [JsonPropertyName("voice")] public string? Voice { get; set; }
    /// <summary>The id an external agent factory knows it by (unique per company).</summary>
    [JsonPropertyName("externalId")] public string? ExternalId { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

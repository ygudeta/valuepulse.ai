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
    /// <summary>Who it reports to (a person or another agent); null = its responsible person.</summary>
    [JsonPropertyName("managerId")] public long? ManagerId { get; set; }
    /// <summary>Id of one of the company's departments (Settings › Departments).</summary>
    [JsonPropertyName("departmentId")] public string? DepartmentId { get; set; }
    /// <summary>USD of AI cost per UTC day; null = no budget, 0 = no AI requests.</summary>
    [JsonPropertyName("dailyBudgetUsd")] public decimal? DailyBudgetUsd { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

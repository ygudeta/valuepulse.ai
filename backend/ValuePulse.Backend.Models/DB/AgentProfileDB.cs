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
    /// <summary>The stable skills JSON (work assignment reads it). Descriptive only: it grants nothing.</summary>
    [JsonPropertyName("skills")] public AgentSkillProfile? Skills { get; set; }
    [JsonPropertyName("catalogKey")] public string? CatalogKey { get; set; }
    [JsonPropertyName("charter")] public string? Charter { get; set; }
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("triggers")] public List<string> Triggers { get; set; } = new();
    [JsonPropertyName("platformWork")] public string? PlatformWork { get; set; }
    [JsonPropertyName("trendTopics")] public List<string> TrendTopics { get; set; } = new();
    [JsonPropertyName("trendSources")] public List<string> TrendSources { get; set; } = new();
    /// <summary>Source text of an import that has no field of its own, kept verbatim.</summary>
    [JsonPropertyName("source")] public Dictionary<string, string> Source { get; set; } = new();
    /// <summary>What the last import wrote, per field: a different value in the product is an admin edit and is kept.</summary>
    [JsonPropertyName("imported")] public Dictionary<string, string> Imported { get; set; } = new();
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public AgentProfileDoc Copy() =>
        System.Text.Json.JsonSerializer.Deserialize<AgentProfileDoc>(System.Text.Json.JsonSerializer.Serialize(this))!;
}

public sealed record AgentSkill(string Name, string Level);
public sealed record AgentArea(string Area, string Part);
public sealed record AgentSideRole(string Title, string Work, string StartsFrom);

public sealed class AgentLimitsText
{
    public string ResponsibleFor { get; set; } = "";
    public List<string> Can { get; set; } = new();
    public List<string> Cannot { get; set; } = new();
}

public sealed class AgentSkillProfile
{
    public string Seniority { get; set; } = "Senior";
    public List<string> Expertise { get; set; } = new();
    public List<AgentSkill> Skills { get; set; } = new();
    public List<string> Languages { get; set; } = new();
    public List<string> CanDesign { get; set; } = new();
    public List<string> Tools { get; set; } = new();
    public List<string> TicketKinds { get; set; } = new();
    public List<AgentArea> Areas { get; set; } = new();
    public string Owns { get; set; } = "";
    public List<AgentSideRole> AlsoResponsibleFor { get; set; } = new();
    public string WorkingStyle { get; set; } = "";
    public AgentLimitsText Limits { get; set; } = new();
}

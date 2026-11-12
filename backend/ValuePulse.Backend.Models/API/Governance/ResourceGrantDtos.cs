using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Governance;

/// <summary>API payload for per-resource grants (GET /products/.../permissions and similar).</summary>
public sealed class ResourceGrantDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("note")]
    public string? Note { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "active";

    [JsonPropertyName("created")]
    public DateTime Created { get; set; }

    [JsonPropertyName("expiry")]
    public DateTime? Expiry { get; set; }

    /// <summary>Last time this grant let someone open the resource; null = never.</summary>
    [JsonPropertyName("lastUsed")]
    public DateTime? LastUsed { get; set; }

    /// <summary>"read" or "elevated" (update, certify, manage permissions...); set for data products.</summary>
    [JsonPropertyName("access")]
    public string? Access { get; set; }

    [JsonPropertyName("owner")]
    public UserLight Owner { get; set; } = null!;

    [JsonPropertyName("permissions")]
    public List<GrantPermissionEntryDto> Permissions { get; set; } = [];

    [JsonPropertyName("principals")]
    public List<GrantPrincipalDto> Principals { get; set; } = [];
}

public sealed class GrantPermissionEntryDto
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = "";

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";
}

/// <summary>Matches <c>{ "from": "user"|"role"|"department", "entity": … }</c>.</summary>
public sealed class GrantPrincipalDto
{
    [JsonPropertyName("from")]
    public string From { get; set; } = "";

    [JsonPropertyName("entity")]
    public object Entity { get; set; } = null!;
}

public sealed class ResourceGrantWritePayload
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("note")]
    public string? Note { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "active";

    [JsonPropertyName("expiry")]
    public string? Expiry { get; set; }

    [JsonPropertyName("permissions")]
    public List<string> Permissions { get; set; } = [];

    [JsonPropertyName("principals")]
    public List<GrantPrincipalInputDto> Principals { get; set; } = [];
}

public sealed class GrantPrincipalInputDto
{
    [JsonPropertyName("from")]
    public string From { get; set; } = "";

    /// <summary>User, role, or department id.</summary>
    [JsonPropertyName("entity")]
    public string Entity { get; set; } = "";
}

/// <summary>Role shape embedded under grant principal (subset of full role).</summary>
public sealed class GrantRoleEntityDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("created")]
    public DateTime Created { get; set; }

    [JsonPropertyName("note")]
    public string? Note { get; set; }
}

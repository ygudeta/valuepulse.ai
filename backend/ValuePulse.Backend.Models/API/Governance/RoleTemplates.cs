using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Governance;

/// <summary>A ready-made role: a starting set of permissions an admin can adjust before saving.</summary>
public sealed class RoleTemplateDto
{
    [JsonPropertyName("key"), JsonProperty("key")]
    public string Key { get; init; } = "";

    [JsonPropertyName("label"), JsonProperty("label")]
    public string Label { get; init; } = "";

    [JsonPropertyName("description"), JsonProperty("description")]
    public string Description { get; init; } = "";

    [JsonPropertyName("technical"), JsonProperty("technical")]
    public bool Technical { get; init; }

    [JsonPropertyName("scopes"), JsonProperty("scopes")]
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Scopes { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
}

/// <summary>Whether a role reaches raw data (the technical layer), and through which areas.</summary>
public sealed class RoleAccessDto
{
    [JsonPropertyName("technical"), JsonProperty("technical")]
    public bool Technical { get; init; }

    /// <summary>The technical areas the role reaches, e.g. "Repositories", "Connections".</summary>
    [JsonPropertyName("areas"), JsonProperty("areas")]
    public IReadOnlyList<string> Areas { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Business users consume data through data products and boards; technical users also reach the tables, connections,
/// raw queries and jobs underneath. A role is technical as soon as it carries any permission in a technical area.
/// </summary>
public static class RoleTemplates
{
    /// <summary>Areas that reach raw data. Any permission in one of them makes a role technical.</summary>
    public static readonly IReadOnlyDictionary<string, string> TechnicalScopes = new Dictionary<string, string>
    {
        ["repositories"] = "Tables",
        ["connections"] = "Connections",
        ["explorer"] = "Raw queries",
        ["jobs"] = "Jobs",
    };

    public static RoleAccessDto AccessFor(IReadOnlyDictionary<string, List<string>>? scopes)
    {
        var areas = (scopes ?? new Dictionary<string, List<string>>())
            .Where(s => s.Value is { Count: > 0 } && TechnicalScopes.ContainsKey(s.Key))
            .Select(s => TechnicalScopes[s.Key])
            .ToList();
        return new RoleAccessDto { Technical = areas.Count > 0, Areas = areas };
    }

    public static bool IsTechnical(string scopeKey) => TechnicalScopes.ContainsKey(scopeKey);

    private static readonly string[] BusinessProducts =
    {
        "productsList", "productDetailsRead", "productInsightsRead", "productSemanticsRead", "productAIChat",
        "productQuery", "productLineageRead", "productOntologyRead", "productGlossaryRead", "productRequest",
    };
    private static readonly string[] BusinessBi =
    {
        "biBoardsList", "biBoardDetailsRead", "biBoardAIChat", "biWidgetAIChat", "biBoardShare", "biBoardCreate", "biBoardUpdate",
    };
    /// <summary>WorkIQ for everyone: create, upload, share, PulseIQ, wiki spaces, desktop sync (no public links, no admin).</summary>
    internal static readonly string[] BusinessWorkIq =
    {
        "workiqAccess", "workiqFileCreate", "workiqFileUpload", "workiqFileShare", "workiqAIAssist", "workiqWikiSpaceCreate", "workiqComputerSync",
    };
    private static readonly string[] BusinessThreads =
    {
        "threadsList", "threadDetailsRead", "threadShare", "threadUpdate", "threadContinue", "threadDelete",
    };

    private static readonly Lazy<IReadOnlyList<RoleTemplateDto>> All = new(() =>
    {
        var business = new Dictionary<string, IReadOnlyList<string>>
        {
            ["products"] = BusinessProducts,
            ["bi"] = BusinessBi,
            ["threads"] = BusinessThreads,
            ["workflows"] = new[] { "workflowsList", "workflowDetailsRead" },
            ["workiq"] = BusinessWorkIq,
        };

        var steward = new Dictionary<string, IReadOnlyList<string>>(business)
        {
            ["products"] = BusinessProducts.Concat(new[]
            {
                "productAuditRead", "productGlossaryUpdate", "productGlossaryGenerate", "productCertify", "productDraft",
                "productUpdate", "productPermissionsList",
            }).ToArray(),
            ["bi"] = BusinessBi.Concat(new[] { "biBoardAuditRead", "biBoardPermissionsList" }).ToArray(),
            ["workflows"] = new[] { "workflowsList", "workflowDetailsRead", "workflowAuditRead", "workflowApprove", "workflowReject" },
            ["governance"] = new[] { "governancePage" },
            ["workiq"] = BusinessWorkIq.Concat(new[] { "workiqPublicLink" }).ToArray(),
        };

        var engineer = new Dictionary<string, IReadOnlyList<string>>(steward)
        {
            ["products"] = ((string[])steward["products"]).Concat(new[] { "productCreate", "productFormGenerate", "productArchive" }).ToArray(),
            ["repositories"] = new[]
            {
                "repositoriesList", "repositoryDetailsRead", "repositoryPreviewRead", "repositorySemanticsRead",
                "repositoryQualityRead", "repositoryQualityProfilesList", "repositoryQualityProfileCreate",
                "repositoryQualityFormGenerate", "repositoryAuditRead", "repositoryQuery", "repositoryAIChat",
                "repositoryLineageRead", "repositoryDetailsUpdate", "repositoryDetailsGenerate", "repositoryPermissionsList", "repositoryWriteBack",
            },
            ["connections"] = new[]
            {
                "connectionsList", "connectionDetailsRead", "connectionRepositoryRead", "connectionAuditRead",
                "connectionLineageRead", "connectionQuery", "connectionAIChat",
            },
            ["explorer"] = new[] { "explorerPage", "queriesList", "queryExecute", "queryAuditRead", "querySave", "queryDelete", "queryFormGenerate" },
            ["jobs"] = new[] { "jobsList", "jobDetailsRead", "jobAuditRead", "jobAIChat", "jobRun", "jobUpdate" },
        };

        return new[]
        {
            new RoleTemplateDto
            {
                Key = "business", Label = "Business user", Technical = false, Scopes = business,
                Description = "Uses data products, boards and AI chat. Never sees the raw tables underneath.",
            },
            new RoleTemplateDto
            {
                Key = "steward", Label = "Data steward", Technical = false, Scopes = steward,
                Description = "A business user who also owns the meaning of data: writes and certifies glossaries, approves requests.",
            },
            new RoleTemplateDto
            {
                Key = "engineer", Label = "Data engineer", Technical = true, Scopes = engineer,
                Description = "Builds and maintains data: tables, quality checks, raw queries, connections and jobs.",
            },
        };
    });

    public static IReadOnlyList<RoleTemplateDto> List() => All.Value;
}

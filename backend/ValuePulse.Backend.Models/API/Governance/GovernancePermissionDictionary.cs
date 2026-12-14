using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Governance;

/// <summary>One scope group in the governance catalog (serialized as one element of the <c>GET /enums/permissions</c> JSON array).</summary>
public sealed class GovernancePermissionScopeDto
{
    [JsonPropertyName("key"), JsonProperty("key")]
    public string Key { get; init; } = "";

    [JsonPropertyName("label"), JsonProperty("label")]
    public string Label { get; init; } = "";

    [JsonPropertyName("permissions"), JsonProperty("permissions")]
    public IReadOnlyList<GovernancePermissionItemDto> Permissions { get; init; } = Array.Empty<GovernancePermissionItemDto>();
}

public sealed class GovernancePermissionItemDto
{
    [JsonPropertyName("key"), JsonProperty("key")]
    public string Key { get; init; } = "";

    [JsonPropertyName("label"), JsonProperty("label")]
    public string Label { get; init; } = "";

    /// <summary>When true, serialized as <c>list</c> (optional in API).</summary>
    [JsonPropertyName("list"), JsonProperty("list", NullValueHandling = NullValueHandling.Ignore)]
    public bool? List { get; init; }
}

/// <summary>
/// Permission matrix + fast lookup by scope/permission key.
/// Used by <c>EnumsController.GetPermissions</c> (returns a JSON array of <see cref="GovernancePermissionScopeDto"/>).
/// </summary>
public static class GovernancePermissionDictionary
{
    private static readonly Lazy<IReadOnlyList<GovernancePermissionScopeDto>> ScopesLazy =
        new(() => BuildScopes().ToArray());

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> LookupLazy =
        new(() => ScopesLazy.Value.ToDictionary(
            s => s.Key,
            s => (IReadOnlyDictionary<string, string>)s.Permissions.ToDictionary(p => p.Key, p => p.Label)));

    /// <summary>Ordered scopes for API serialization.</summary>
    public static IReadOnlyList<GovernancePermissionScopeDto> CreateScopes() => ScopesLazy.Value;

    /// <summary><c>scopeKey → (permissionKey → label)</c> for handlers and tooling — governance keys only.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> AsScopePermissionLookup() => LookupLazy.Value;

    /// <summary>Resolve a permission label; returns <paramref name="permissionKey"/> if unknown.</summary>
    public static string GetPermissionLabelOrKey(string scopeKey, string permissionKey)
    {
        if (LookupLazy.Value.TryGetValue(scopeKey, out var inner) &&
            inner.TryGetValue(permissionKey, out var label) &&
            !string.IsNullOrEmpty(label))
            return label;
        return permissionKey;
    }

    /// <summary>Catalog <c>list</c> flag for a permission, if defined.</summary>
    public static bool? GetListFlag(string scopeKey, string permissionKey)
    {
        foreach (var s in ScopesLazy.Value)
        {
            if (s.Key != scopeKey) continue;
            foreach (var p in s.Permissions)
            {
                if (p.Key == permissionKey)
                    return p.List;
            }
        }

        return null;
    }

    private static IEnumerable<GovernancePermissionScopeDto> BuildScopes()
    {
        yield return Scope("products", "Products",
            PermList("productsList", "Products List"),
            Perm("productDetailsRead", "Product Details Read"),
            Perm("productInsightsRead", "Product Insights Read"),
            Perm("productSemanticsRead", "Product Semantics Read"),
            Perm("productAuditRead", "Product Audit Read"),
            Perm("productAIChat", "Product AI Chat"),
            Perm("productQuery", "Product Query"),
            Perm("productLineageRead", "Product Lineage Read"),
            Perm("productOntologyRead", "Product Ontology Read"),
            Perm("productGlossaryRead", "Product Glossary Read"),
            Perm("productGlossaryUpdate", "Product Glossary Update"),
            Perm("productGlossaryGenerate", "Product Glossary Generate"),
            Perm("productRequest", "Product Request"),
            Perm("productCertify", "Product Certify"),
            Perm("productDraft", "Product Draft"),
            Perm("productArchive", "Product Archive"),
            Perm("productCreate", "Product Create"),
            Perm("productUpdate", "Product Update"),
            Perm("productDelete", "Product Delete"),
            PermList("productsBulkDelete", "Products Bulk Delete"),
            Perm("productFormGenerate", "Product Form Generate"),
            Perm("productPermissionsList", "Product Permissions List"),
            Perm("productPermissionCreate", "Product Permission Create"),
            Perm("productPermissionUpdate", "Product Permission Update"),
            Perm("productPermissionDelete", "Product Permission Delete"));

        yield return Scope("workiq", "WorkIQ",
            Perm("workiqAccess", "WorkIQ Access"),
            Perm("workiqFileCreate", "WorkIQ File Create"),
            Perm("workiqFileUpload", "WorkIQ File Upload"),
            Perm("workiqFileShare", "WorkIQ File Share"),
            Perm("workiqPublicLink", "WorkIQ Public Link"),
            Perm("workiqAIAssist", "WorkIQ AI Assist"),
            Perm("workiqWikiSpaceCreate", "WorkIQ Wiki Space Create"),
            Perm("workiqComputerSync", "WorkIQ Computer Sync"),
            Perm("workiqTemplateManage", "WorkIQ Template Manage"),
            Perm("workiqStorageManage", "WorkIQ Storage Manage"));

        yield return Scope("pulseiq", "PulseIQ",
            Perm("pulseiqAccess", "PulseIQ Access"),
            Perm("pulseiqWeb", "PulseIQ Web Search"),
            Perm("pulseiqConnectors", "PulseIQ Connected Apps"));

        yield return Scope("collabiq", "CollabIQ",
            Perm("collabAccess", "CollabIQ Access"),
            Perm("collabCompanion", "CollabIQ Companion"));

        yield return Scope("approvals", "Approvals",
            Perm("request", "Ask for approval"),
            Perm("decide", "Approve agent requests"));
        yield return Scope("work", "Work tracker",
            Perm("read", "Work Read"),
            Perm("write", "Work Write"),
            Perm("admin", "Work Admin"));

        yield return Scope("workflows", "Workflows",
            PermList("workflowsList", "Workflows List"),
            Perm("workflowDetailsRead", "Workflow Details Read"),
            Perm("workflowAuditRead", "Workflow Audit Read"),
            Perm("workflowAIChat", "Workflow AI Chat"),
            Perm("workflowApprove", "Workflow Approve"),
            Perm("workflowReject", "Workflow Reject"),
            Perm("workflowPermissionsList", "Workflow Permissions List"),
            Perm("workflowPermissionCreate", "Workflow Permission Create"),
            Perm("workflowPermissionUpdate", "Workflow Permission Update"),
            Perm("workflowPermissionDelete", "Workflow Permission Delete"));

        yield return Scope("bi", "BI",
            PermList("biBoardsList", "BI Boards List"),
            Perm("biBoardDetailsRead", "BI Board Details Read"),
            Perm("biBoardAuditRead", "BI Board Audit Read"),
            Perm("biBoardAIChat", "BI Board AI Chat"),
            Perm("biWidgetAIChat", "BI Widget AI Chat"),
            Perm("biBoardShare", "BI Board Share"),
            Perm("biBoardCreate", "BI Board Create"),
            Perm("biBoardUpdate", "BI Board Update"),
            Perm("biBoardDelete", "BI Board Delete"),
            PermList("biBoardBulkDelete", "BI Board Bulk Delete"),
            Perm("biBoardPermissionsList", "BI Board Permissions List"),
            Perm("biBoardPermissionCreate", "BI Board Permission Create"),
            Perm("biBoardPermissionUpdate", "BI Board Permission Update"),
            Perm("biBoardPermissionDelete", "BI Board Permission Delete"));

        yield return Scope("explorer", "Explorer",
            Perm("explorerPage", "Explorer Page"),
            Perm("queriesList", "Queries List"),
            Perm("queryExecute", "Query Execute"),
            Perm("queryAuditRead", "Query Audit Read"),
            Perm("querySave", "Query Save"),
            Perm("queryDelete", "Query Delete"),
            Perm("queryFormGenerate", "Query Form Generate"),
            Perm("queryPermissionsList", "Query Permissions List"),
            Perm("queryPermissionCreate", "Query Permission Create"),
            Perm("queryPermissionUpdate", "Query Permission Update"),
            Perm("queryPermissionDelete", "Query Permission Delete"));

        yield return Scope("repositories", "Repositories",
            PermList("repositoriesList", "Repositories List"),
            Perm("repositoryDetailsRead", "Repository Details Read"),
            Perm("repositoryPreviewRead", "Repository Preview Read"),
            Perm("repositorySemanticsRead", "Repository Semantics Read"),
            Perm("repositoryQualityRead", "Repository Quality Read"),
            Perm("repositoryQualityProfilesList", "Repository Quality Profiles List"),
            Perm("repositoryQualityProfileCreate", "Repository Quality Profile Create"),
            Perm("repositoryQualityFormGenerate", "Repository Quality Form Generate"),
            Perm("repositoryAuditRead", "Repository Audit Read"),
            Perm("repositoryQuery", "Repository Query"),
            Perm("repositoryWriteBack", "Repository Write Back (save results to the source as a view or table)"),
            Perm("repositoryAIChat", "Repository AI Chat"),
            Perm("repositoryLineageRead", "Repository Lineage Read"),
            Perm("repositoryDetailsUpdate", "Repository Details Update"),
            Perm("repositoryDetailsGenerate", "Repository Details Generate"),
            Perm("repositoryPermissionsList", "Repository Permissions List"),
            Perm("repositoryPermissionCreate", "Repository Permission Create"),
            Perm("repositoryPermissionUpdate", "Repository Permission Update"),
            Perm("repositoryPermissionDelete", "Repository Permission Delete"));

        yield return Scope("jobs", "Jobs",
            PermList("jobsList", "Jobs List"),
            Perm("jobDetailsRead", "Job Details Read"),
            Perm("jobAuditRead", "Job Audit Read"),
            Perm("jobAIChat", "Job AI Chat"),
            Perm("jobRun", "Job Run"),
            Perm("jobUpdate", "Job Update"),
            Perm("jobDelete", "Job Delete"),
            PermList("jobsBulkDelete", "Jobs Bulk Delete"),
            Perm("jobPermissionsList", "Job Permissions List"),
            Perm("jobPermissionCreate", "Job Permission Create"),
            Perm("jobPermissionUpdate", "Job Permission Update"),
            Perm("jobPermissionDelete", "Job Permission Delete"));

        yield return Scope("connections", "Connections",
            PermList("connectionsList", "Connections List"),
            Perm("connectionDetailsRead", "Connection Details Read"),
            Perm("connectionRepositoryRead", "Connection Repository Read"),
            Perm("connectionAuditRead", "Connection Audit Read"),
            Perm("connectionLineageRead", "Connection Lineage Read"),
            Perm("connectionQuery", "Connection Query"),
            Perm("connectionAIChat", "Connection AI Chat"),
            Perm("connectionCreate", "Connection Create"),
            Perm("connectionUpdate", "Connection Update"),
            Perm("connectionDelete", "Connection Delete"),
            PermList("connectionBulkDelete", "Connection Bulk Delete"),
            Perm("connectionPermissionsList", "Connection Permissions List"),
            Perm("connectionPermissionCreate", "Connection Permission Create"),
            Perm("connectionPermissionUpdate", "Connection Permission Update"),
            Perm("connectionPermissionDelete", "Connection Permission Delete"));

        yield return Scope("users", "Users",
            PermList("usersList", "Users List"),
            Perm("userDetailsRead", "User Details Read"),
            Perm("userAuditRead", "User Audit Read"),
            Perm("userCreate", "User Create"),
            Perm("userUpdate", "User Update"),
            Perm("userDelete", "User Delete"),
            PermList("usersBulkDelete", "Users Bulk Delete"),
            Perm("userPermissionsList", "User Permissions List"),
            Perm("userPermissionCreate", "User Permission Create"),
            Perm("userPermissionUpdate", "User Permission Update"),
            Perm("userPermissionDelete", "User Permission Delete"));

        yield return Scope("roles", "Roles",
            PermList("rolesList", "Roles List"),
            Perm("roleDetailsRead", "Role Details Read"),
            Perm("roleAuditRead", "Role Audit Read"),
            Perm("roleCreate", "Role Create"),
            Perm("roleUpdate", "Role Update"),
            Perm("roleDelete", "Role Delete"),
            PermList("rolesBulkDelete", "Roles Bulk Delete"),
            Perm("roleMembersList", "Role Members List"),
            Perm("roleMemberCreate", "Role Member Create"),
            Perm("roleMemberDelete", "Role Member Delete"),
            Perm("rolePermissionsList", "Role Permissions List"),
            Perm("rolePermissionCreate", "Role Permission Create"),
            Perm("rolePermissionUpdate", "Role Permission Update"),
            Perm("rolePermissionDelete", "Role Permission Delete"));

        yield return Scope("threads", "Threads",
            PermList("threadsList", "Threads List"),
            Perm("threadDetailsRead", "Thread Details Read"),
            Perm("threadShare", "Thread Share"),
            Perm("threadAuditRead", "Thread Audit Read"),
            Perm("threadUpdate", "Thread Update"),
            Perm("threadDelete", "Thread Delete"),
            Perm("threadContinue", "Thread Continue"),
            PermList("threadsBulkDelete", "Threads Bulk Delete"),
            Perm("threadPermissionsList", "Thread Permissions List"),
            Perm("threadPermissionCreate", "Thread Permission Create"),
            Perm("threadPermissionUpdate", "Thread Permission Update"),
            Perm("threadPermissionDelete", "Thread Permission Delete"));

        yield return Scope("company", "Company",
            Perm("companyDetailsRead", "Company Details Read"),
            Perm("companyUpdate", "Company Update"),
            Perm("systemStatsRead", "System Stats Read"));

        yield return Scope("aimodels", "AI Models",
            PermList("aimodelsList", "AI Models List"),
            Perm("aimodelUpdate", "AI Model Update"));

        yield return Scope("efficiency", "Efficiency",
            Perm("efficiencyPage", "Efficiency Page"));

        yield return Scope("governance", "Governance",
            Perm("governancePage", "Governance Page"));

        yield return Scope("sandboxes", "Sandboxes",
            Perm("sandboxUse", "Use sandboxes"),
            Perm("sandboxManage", "Manage sandboxes"));
    }

    private static GovernancePermissionScopeDto Scope(string key, string label, params GovernancePermissionItemDto[] permissions) =>
        new() { Key = key, Label = label, Permissions = permissions };

    private static GovernancePermissionItemDto Perm(string key, string label) =>
        new() { Key = key, Label = label, List = null };

    private static GovernancePermissionItemDto PermList(string key, string label) =>
        new() { Key = key, Label = label, List = true };
}

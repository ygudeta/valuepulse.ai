namespace ValuePulse.Backend.Models.API.LegacyPermissions;

/// <summary>One permission entry in the <strong>legacy</strong> catalog (pre-governance UI / existing role rows).</summary>
public sealed class LegacyPermissionEntry
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
}

/// <summary>One scope section in the <strong>legacy</strong> catalog.</summary>
public sealed class LegacyScopeSection
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public List<LegacyPermissionEntry> Permissions { get; set; } = [];
}

/// <summary>
/// Pre-governance matrix kept for migration reference (mapping old role JSON to current keys).
/// <c>GET /roles</c> and <c>GET /enums/permissions</c> use <see cref="ValuePulse.Backend.Models.API.Governance.GovernancePermissionDictionary"/> only.
/// </summary>
public static class LegacyScopePermissionCatalog
{
    public static List<LegacyScopeSection> CreateSections() => Build().ToList();

    private static IEnumerable<LegacyScopeSection> Build()
    {
        yield return Sec("products", "Products",
            P("productsRead", "See products"),
            P("productsCreate", "Create products"),
            P("productsUpdate", "Edit products"),
            P("productsRequest", "Request products"),
            P("productsApprove", "Approve products"),
            P("productsArchive", "Archive products"),
            P("productsDelete", "Delete products"));

        yield return Sec("efficiency", "Efficiency",
            P("clevelRead", "See C-Level dashboard"),
            P("seniorRead", "See Senior dashboard"),
            P("adminRead", "See Admin dashboard"),
            P("dashboardExport", "Export dashboard"),
            P("dashboardShare", "Share dashboard"));

        yield return Sec("threads", "Threads",
            P("threadsCreate", "Chat with AI"),
            P("threadsUpdate", "Edit conversations"),
            P("threadsDelete", "Delete conversations"),
            P("threadsCollect", "Create collections"),
            P("threadsDisperse", "Disperse collections"),
            P("threadsShare", "Share conversations"));

        yield return Sec("jobs", "Jobs",
            P("jobsRead", "See jobs"),
            P("jobsCreate", "Create jobs"),
            P("jobsUpdate", "Edit jobs"),
            P("jobsDelete", "Delete jobs"),
            P("jobsRun", "Run jobs"));

        yield return Sec("resources", "Resources",
            P("connectionsRead", "See connections"),
            P("connectionsCreate", "Create connections"),
            P("connectionsUpdate", "Edit connections"),
            P("connectionsDelete", "Delete connections"),
            P("modelsRead", "See models"),
            P("modelsCreate", "Create models"),
            P("modelsUpdate", "Edit models"),
            P("modelsTrain", "Train models"),
            P("modelsDelete", "Delete models"));

        yield return Sec("settings", "Settings",
            P("companyUpdate", "Edit company"),
            P("rolesRead", "See roles"),
            P("rolesCreate", "Create roles"),
            P("rolesUpdate", "Edit roles"),
            P("rolesDelete", "Delete roles"),
            P("usersRead", "See users"),
            P("usersCreate", "Create users"),
            P("usersUpdate", "Edit users"),
            P("usersDelete", "Delete users"));
    }

    private static LegacyScopeSection Sec(string key, string label, params LegacyPermissionEntry[] permissions) =>
        new()
        {
            Key = key,
            Label = label,
            Permissions = [..permissions]
        };

    private static LegacyPermissionEntry P(string key, string label) =>
        new() { Key = key, Label = label };
}

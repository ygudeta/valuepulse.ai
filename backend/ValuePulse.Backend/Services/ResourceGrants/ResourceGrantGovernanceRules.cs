namespace ValuePulse.Backend.API.Services.ResourceGrants;

using ValuePulse.Backend.Models.API.Governance;

/// <summary>Maps resource grant kind to governance scope keys and validates permission keys.</summary>
public static class ResourceGrantGovernanceRules
{
    /// <summary>Primary governance scope used for label lookup and JWT for a ResourceKind.</summary>
    public static string GetGovernanceScopeKey(string resourceKind) => resourceKind switch
    {
        ResourceGrantKinds.Product => "products",
        ResourceGrantKinds.Explorer => "explorer",
        ResourceGrantKinds.Workflow => "workflows",
        ResourceGrantKinds.Connection => "connections",
        ResourceGrantKinds.Job => "jobs",
        ResourceGrantKinds.Repository => "repositories",
        ResourceGrantKinds.BiBoard => "bi",
        ResourceGrantKinds.UserDelegate => "users",
        ResourceGrantKinds.RoleDelegate => "roles",
        _ => throw new ArgumentOutOfRangeException(nameof(resourceKind), resourceKind, null)
    };

    public static IReadOnlySet<string> GetAllowedPermissionKeys(string resourceKind)
    {
        var lookup = GovernancePermissionDictionary.AsScopePermissionLookup();

        if (resourceKind is ResourceGrantKinds.UserDelegate)
            return UsersScopeKeys;

        if (resourceKind is ResourceGrantKinds.RoleDelegate)
            return RolesScopeKeys;

        var scope = GetGovernanceScopeKey(resourceKind);
        if (!lookup.TryGetValue(scope, out var map))
            return new HashSet<string>();

        return map.Keys.ToHashSet();
    }

    public static void ValidatePayloadKeys(string resourceKind, IEnumerable<string> keys)
    {
        var allowed = GetAllowedPermissionKeys(resourceKind);
        foreach (var k in keys)
        {
            if (string.IsNullOrWhiteSpace(k) || !allowed.Contains(k))
                throw new InvalidOperationException($"Permission '{k}' is not allowed for resource kind '{resourceKind}'.");
        }
    }

    private static readonly Lazy<HashSet<string>> UsersScopeKeysLazy = new(() =>
        GovernancePermissionDictionary.CreateScopes()
            .First(s => s.Key == "users").Permissions.Select(p => p.Key).ToHashSet());

    private static readonly Lazy<HashSet<string>> RolesScopeKeysLazy = new(() =>
        GovernancePermissionDictionary.CreateScopes()
            .First(s => s.Key == "roles").Permissions.Select(p => p.Key).ToHashSet());

    private static HashSet<string> UsersScopeKeys => UsersScopeKeysLazy.Value;
    private static HashSet<string> RolesScopeKeys => RolesScopeKeysLazy.Value;
}

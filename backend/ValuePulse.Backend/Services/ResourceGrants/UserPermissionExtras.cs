using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// Platform permissions added to one person on top of their role ("Bea also needs Explorer for this project"),
/// optionally until a date, with who added it and why. Kept in the graph store (no schema migration). Merged into the
/// person's sign-in (cookie and bearer) wherever the role's permissions are, so every check sees them.
/// </summary>
public sealed class UserPermissionExtrasDoc : ArangoVertex
{
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("userId")] public long UserId { get; set; }
    [JsonPropertyName("items")] public List<UserPermissionExtra> Items { get; set; } = new();
    /// <summary>roles held on top of the primary role (Users.RoleId)</summary>
    [JsonPropertyName("roleIds")] public List<long> RoleIds { get; set; } = new();
}

public sealed class UserPermissionExtra
{
    [JsonPropertyName("scope")] public string Scope { get; set; } = "";
    [JsonPropertyName("permission")] public string Permission { get; set; } = "";
    [JsonPropertyName("expiresAt")] public DateTime? ExpiresAt { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("at")] public DateTime At { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public bool Live => ExpiresAt == null || ExpiresAt > DateTime.UtcNow;
}

public sealed class UserPermissionExtrasService
{
    public const string Collection = "UserPermissionExtras";
    private static readonly ConcurrentDictionary<long, (UserPermissionExtrasDoc Doc, DateTime At)> Cache = new();
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private static bool _ready;
    private readonly ArangoGraphService _arango;
    private readonly ILogger<UserPermissionExtrasService> _log;

    public UserPermissionExtrasService(ArangoGraphService arango, ILogger<UserPermissionExtrasService> log) { _arango = arango; _log = log; }

    private async Task EnsureAsync()
    {
        if (_ready) return;
        try { await _arango.CreateCollectionAsync(Collection); }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
        _ready = true;
    }

    private async Task<UserPermissionExtrasDoc> DocAsync(long userId)
    {
        if (Cache.TryGetValue(userId, out var hit) && DateTime.UtcNow - hit.At < Ttl) return hit.Doc;
        try
        {
            await EnsureAsync();
            var doc = (await _arango.QueryAsync<UserPermissionExtrasDoc>("FOR d IN @@c FILTER d._key == @k RETURN d",
                new Dictionary<string, object> { { "@c", Collection }, { "k", $"u{userId}" } })).FirstOrDefault()
                ?? new UserPermissionExtrasDoc { Key = $"u{userId}", UserId = userId };
            Cache[userId] = (doc, DateTime.UtcNow);
            return doc;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // never widen access on failure: nothing added
            _log.LogWarning(ex, "Added permissions unavailable for user {User}", userId);
            return hit.Doc ?? new UserPermissionExtrasDoc { Key = $"u{userId}", UserId = userId };
        }
    }

    /// <summary>Everything added to the person (live and expired).</summary>
    public async Task<List<UserPermissionExtra>> GetAsync(long userId) => (await DocAsync(userId)).Items;

    /// <summary>Roles held on top of the primary one.</summary>
    public async Task<List<long>> GetRolesAsync(long userId) => (await DocAsync(userId)).RoleIds;

    public async Task SaveRolesAsync(long companyId, long userId, List<long> roleIds)
    {
        var doc = await DocAsync(userId);
        await EnsureAsync();
        var next = new UserPermissionExtrasDoc { Key = $"u{userId}", CompanyId = companyId, UserId = userId, Items = doc.Items, RoleIds = roleIds.Distinct().ToList() };
        await _arango.UpsertVertexAsync(Collection, next.Key, next);
        Cache[userId] = (next, DateTime.UtcNow);
        ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(userId);
    }

    /// <summary>Who holds this role as an additional role.</summary>
    public async Task<List<long>> HoldersOfRoleAsync(long companyId, long roleId)
    {
        await EnsureAsync();
        return await _arango.QueryAsync<long>("FOR d IN @@c FILTER d.companyId == @co AND @r IN (d.roleIds || []) RETURN d.userId",
            new Dictionary<string, object> { { "@c", Collection }, { "co", companyId }, { "r", roleId } });
    }

    /// <summary>The live ones as scope → permissions (what the sign-in adds to the role's).</summary>
    public async Task<Dictionary<string, List<string>>> LiveScopesAsync(long userId) =>
        (await GetAsync(userId)).Where(x => x.Live).GroupBy(x => x.Scope).ToDictionary(g => g.Key, g => g.Select(x => x.Permission).Distinct().ToList());

    public async Task SaveAsync(long companyId, long userId, List<UserPermissionExtra> items)
    {
        var current = await DocAsync(userId);
        await EnsureAsync();
        var doc = new UserPermissionExtrasDoc { Key = $"u{userId}", CompanyId = companyId, UserId = userId, Items = items, RoleIds = current.RoleIds };
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        Cache[userId] = (doc, DateTime.UtcNow);
        ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(userId);
    }

    /// <summary>
    /// For the authentication handlers: everything the person holds beyond the primary role (additional roles, teams
    /// with what they inherit, permissions added for them).
    /// </summary>
    public static async Task<Dictionary<string, List<string>>> LiveScopesAsync(IServiceProvider services, long userId)
    {
        var ea = await services.GetRequiredService<EffectiveAccessService>().ForUserAsync(userId);
        return ea?.Scopes() ?? new Dictionary<string, List<string>>();
    }
}

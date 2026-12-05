using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

public sealed class WhoHasAccessDto
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("resourceId")] public string ResourceId { get; set; } = "";
    /// <summary>
    /// True when only the owner, stewards and grantees get in; false = open to everyone whose role allows this kind.
    /// Data products: their General access is Restricted. Other resources: at least one grant exists.
    /// </summary>
    [JsonPropertyName("restricted")] public bool Restricted { get; set; }
    /// <summary>Data products only: "company" | "restricted" (grants only add access on top).</summary>
    [JsonPropertyName("generalAccess")] public string? GeneralAccess { get; set; }
    [JsonPropertyName("owner")] public AccessPersonDto? Owner { get; set; }
    [JsonPropertyName("custodians")] public List<AccessPersonDto> Custodians { get; set; } = new();
    [JsonPropertyName("grants")] public List<WhoGrantDto> Grants { get; set; } = new();
    /// <summary>Roles whose permissions reach this kind of resource.</summary>
    [JsonPropertyName("roles")] public List<WhoRoleDto> Roles { get; set; } = new();
    /// <summary>Time-bound access policy for this kind; null when the kind isn't time-bound.</summary>
    [JsonPropertyName("policy")] public TimeBoundAccessOptions? Policy { get; set; }
}

public sealed class AccessPersonDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("email")] public string? Email { get; set; }
}

public sealed class WhoGrantDto
{
    [JsonPropertyName("grantId")] public string GrantId { get; set; } = "";
    [JsonPropertyName("grantName")] public string GrantName { get; set; } = "";
    [JsonPropertyName("principal")] public AccessIdentityDto Principal { get; set; } = new();
    /// <summary>read | elevated (time-bound kinds); null otherwise.</summary>
    [JsonPropertyName("access")] public string? Access { get; set; }
    [JsonPropertyName("permissions")] public List<string> Permissions { get; set; } = new();
    [JsonPropertyName("expiry")] public DateTime? Expiry { get; set; }
    [JsonPropertyName("lastUsed")] public DateTime? LastUsed { get; set; }
    /// <summary>Active and not expired: it currently gives access.</summary>
    [JsonPropertyName("live")] public bool Live { get; set; }
}

public sealed class WhoRoleDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("members")] public int Members { get; set; }
    /// <summary>The role allows viewing this kind of resource (effective only while the resource is open).</summary>
    [JsonPropertyName("canView")] public bool CanView { get; set; }
    /// <summary>The role can manage who has access to resources of this kind (always effective).</summary>
    [JsonPropertyName("canManage")] public bool CanManage { get; set; }
    /// <summary>The role's permission keys for this kind of resource.</summary>
    [JsonPropertyName("permissions")] public List<string> Permissions { get; set; } = new();
    /// <summary>read | elevated (time-bound kinds); null otherwise.</summary>
    [JsonPropertyName("access")] public string? Access { get; set; }
}

/// <summary>
/// Everyone who can reach one resource, computed with the same rules the access check uses:
/// the owner (and product custodians) always; grantees while their grant is live; and — only while the resource
/// has no grants at all — everyone whose role allows that kind of resource. Roles that can manage permissions
/// for the kind are listed because they can change who has access.
/// </summary>
public sealed class WhoHasAccessService
{
    private static readonly Dictionary<string, (string Scope, string Prefix)> Kinds = new()
    {
        [ResourceGrantKinds.Product] = ("products", "product"),
        [ResourceGrantKinds.Connection] = ("connections", "connection"),
        [ResourceGrantKinds.Workflow] = ("workflows", "workflow"),
        [ResourceGrantKinds.Explorer] = ("explorer", "explorer"),
    };

    public static bool Supports(string kind) => Kinds.ContainsKey(kind);

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    private readonly IResourceGrantService _grants;
    private readonly TimeBoundAccessPolicy _policy;
    private readonly GeneralAccessService? _general;

    public WhoHasAccessService(AppDbContext db, ICurrentUserContext current, IResourceGrantService grants, TimeBoundAccessPolicy policy, GeneralAccessService? general = null)
    {
        _general = general;
        _policy = policy;
        _db = db;
        _current = current;
        _grants = grants;
    }

    public async Task<WhoHasAccessDto> GetAsync(string kind, string resourceId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        // Same authorization (and existence check) as listing the resource's grants.
        await _grants.ListAsync(kind, resourceId, user, ct);

        var (scope, prefix) = Kinds[kind];
        var company = _current.CompanyId;
        var id = long.TryParse(resourceId, out var n) ? n : -1;
        var dto = new WhoHasAccessDto
        {
            Kind = kind,
            ResourceId = resourceId,
            Policy = TimeBoundAccessPolicy.IsTimeBound(kind) ? _policy.For(kind) : null,
        };

        // ---- owner / custodians
        long? ownerId = null;
        var custodianIds = new List<long>();
        switch (kind)
        {
            case ResourceGrantKinds.Product:
                var p = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company, ct);
                ownerId = p?.OwnerId;
                foreach (var c in p?.Custodians ?? new())
                    if (long.TryParse(c.Id, out var cid) && cid != ownerId) custodianIds.Add(cid);
                break;
            case ResourceGrantKinds.Connection:
                ownerId = await _db.Connections.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company).Select(x => x.OwnerId).FirstOrDefaultAsync(ct);
                break;
            case ResourceGrantKinds.Workflow:
                ownerId = await _db.Workflows.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company).Select(x => (long?)x.OwnerId).FirstOrDefaultAsync(ct);
                break;
            case ResourceGrantKinds.Explorer:
                ownerId = await _db.Explorers.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company).Select(x => x.OwnerId).FirstOrDefaultAsync(ct);
                break;
        }

        // ---- grants
        var grants = await _db.ResourceGrants.AsNoTracking()
            .Include(g => g.Permissions).Include(g => g.Principals)
            .Where(g => g.CompanyId == company && g.ResourceKind == kind && g.ResourceId == resourceId)
            .ToListAsync(ct);
        dto.Restricted = grants.Count > 0;
        if (kind == ResourceGrantKinds.Product && _general != null && await _general.GetAsync(id, ct) is { } ga)
        {
            // grants only add access to a data product: its General access says whether roles open it
            dto.GeneralAccess = ga.Value;
            dto.Restricted = ga.Value == ResourceGrants.GeneralAccess.Restricted;
        }

        var userIds = grants.SelectMany(g => g.Principals).Where(x => x.PrincipalKind == "user").Select(x => x.PrincipalId)
            .Concat(custodianIds).Concat(ownerId is long o ? new[] { o } : Array.Empty<long>()).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == company && userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Name, u.Email }).ToDictionaryAsync(u => u.Id, ct);
        AccessPersonDto? Person(long uid) => users.TryGetValue(uid, out var u) ? new AccessPersonDto { Id = u.Id.ToString(), Name = u.Name ?? u.Email ?? $"User {u.Id}", Email = u.Email } : null;
        dto.Owner = ownerId is long oid ? Person(oid) : null;
        dto.Custodians = custodianIds.Select(Person).Where(x => x != null).ToList()!;

        // ---- roles: who can view this kind (when open) and who can manage access to it
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == company).ToListAsync(ct);
        var members = await _db.Users.AsNoTracking().Where(u => u.CompanyId == company)
            .GroupBy(u => u.RoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var viewKey = $"{prefix}DetailsRead";
        var manageKey = $"{prefix}PermissionCreate";
        foreach (var r in roles)
        {
            var keys = r.Scopes != null && r.Scopes.TryGetValue(scope, out var list) ? list : new List<string>();
            var canView = keys.Contains(viewKey);
            var canManage = keys.Contains(manageKey);
            if (!canView && !canManage) continue;
            // Only keys about a single resource: drop platform-wide ones (list all, create new, bulk delete).
            var platformWide = new HashSet<string>(StringComparer.Ordinal) { $"{prefix}sList", $"{prefix}Create", $"{prefix}sBulkDelete", $"{prefix}BulkDelete" };
            var resourceKeys = keys.Where(k => !platformWide.Contains(k)).ToList();
            dto.Roles.Add(new WhoRoleDto
            {
                Id = r.Id.ToString(), Name = r.Name, Members = members.TryGetValue(r.Id, out var m) ? m : 0,
                CanView = canView, CanManage = canManage, Permissions = resourceKeys,
                Access = TimeBoundAccessPolicy.IsTimeBound(kind) ? (TimeBoundAccessPolicy.IsElevated(kind, resourceKeys) ? "elevated" : "read") : null,
            });
        }
        var roleNames = roles.ToDictionary(r => r.Id, r => r.Name);

        var now = DateTime.UtcNow;
        foreach (var g in grants)
        {
            var keys = g.Permissions.Select(x => x.PermissionKey).ToList();
            foreach (var pr in g.Principals)
            {
                var principal = pr.PrincipalKind switch
                {
                    "user" => Person(pr.PrincipalId) is { } u
                        ? new AccessIdentityDto { Kind = "user", Id = u.Id, Name = u.Name, Detail = u.Email }
                        : new AccessIdentityDto { Kind = "user", Id = pr.PrincipalId.ToString(), Name = $"User {pr.PrincipalId}" },
                    "role" => new AccessIdentityDto
                    {
                        Kind = "role", Id = pr.PrincipalId.ToString(),
                        Name = roleNames.TryGetValue(pr.PrincipalId, out var rn) ? rn : $"Role {pr.PrincipalId}",
                        Detail = (members.TryGetValue(pr.PrincipalId, out var mc) ? mc : 0) == 1 ? "Role · 1 member" : $"Role · {(members.TryGetValue(pr.PrincipalId, out var mc2) ? mc2 : 0)} members",
                    },
                    _ => new AccessIdentityDto { Kind = pr.PrincipalKind, Id = pr.PrincipalId.ToString(), Name = $"{pr.PrincipalKind} {pr.PrincipalId}" },
                };
                dto.Grants.Add(new WhoGrantDto
                {
                    GrantId = g.Id.ToString(),
                    GrantName = g.Name,
                    Principal = principal,
                    Access = TimeBoundAccessPolicy.IsTimeBound(kind) ? (TimeBoundAccessPolicy.IsElevated(kind, keys) ? "elevated" : "read") : null,
                    Permissions = keys,
                    Expiry = g.Expiry,
                    LastUsed = g.LastUsedUtc,
                    Live = ResourceAccessEvaluator.IsLive(g, now),
                });
            }
        }
        dto.Grants = dto.Grants.OrderByDescending(x => x.Live).ThenBy(x => x.Principal.Name).ToList();
        return dto;
    }
}

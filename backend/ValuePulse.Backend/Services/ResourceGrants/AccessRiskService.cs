using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

// ---------------------------------------------------------------- contracts

public sealed class AccessRiskSummaryDto
{
    [JsonPropertyName("generated")] public DateTime Generated { get; set; }
    /// <summary>Data product policy (kept for older clients).</summary>
    [JsonPropertyName("policy")] public TimeBoundAccessOptions Policy { get; set; } = new();
    /// <summary>Policy per resource kind: product, connection.</summary>
    [JsonPropertyName("policies")] public Dictionary<string, TimeBoundAccessOptions> Policies { get; set; } = new();
    [JsonPropertyName("cards")] public List<AccessRiskCardDto> Cards { get; set; } = new();
    [JsonPropertyName("suggestions")] public List<AccessRiskSuggestionDto> Suggestions { get; set; } = new();
    [JsonPropertyName("grants")] public List<AccessGrantRowDto> Grants { get; set; } = new();
}

public sealed class AccessRiskCardDto
{
    /// <summary>permanent | unused | elevated | expiring</summary>
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("hint")] public string Hint { get; set; } = "";
    [JsonPropertyName("count")] public int Count { get; set; }
    /// <summary>Daily values over the last 30 days (oldest first); null when history can't be reconstructed.</summary>
    [JsonPropertyName("series")] public List<int>? Series { get; set; }
    /// <summary>Change against 30 days ago, in percent; null when unknown or 0 → n.</summary>
    [JsonPropertyName("change")] public double? Change { get; set; }
}

public sealed class AccessRiskSuggestionDto
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
    /// <summary>expire | revoke | review</summary>
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    /// <summary>For expire: days to set.</summary>
    [JsonPropertyName("days")] public int? Days { get; set; }
    [JsonPropertyName("grantIds")] public List<string> GrantIds { get; set; } = new();
}

public sealed class AccessGrantRowDto
{
    [JsonPropertyName("grantId")] public string GrantId { get; set; } = "";
    [JsonPropertyName("grantName")] public string GrantName { get; set; } = "";
    [JsonPropertyName("identity")] public AccessIdentityDto Identity { get; set; } = new();
    [JsonPropertyName("resource")] public AccessResourceDto Resource { get; set; } = new();
    /// <summary>read | elevated</summary>
    [JsonPropertyName("access")] public string Access { get; set; } = "read";
    [JsonPropertyName("permissions")] public List<string> Permissions { get; set; } = new();
    [JsonPropertyName("expiry")] public DateTime? Expiry { get; set; }
    [JsonPropertyName("firstGranted")] public DateTime FirstGranted { get; set; }
    [JsonPropertyName("lastUsed")] public DateTime? LastUsed { get; set; }
    /// <summary>Owner or custodian of the product: standing access is allowed.</summary>
    [JsonPropertyName("steward")] public bool Steward { get; set; }
    /// <summary>permanent, unused, elevated, expiring, expired</summary>
    [JsonPropertyName("risks")] public List<string> Risks { get; set; } = new();
}

public sealed class AccessIdentityDto
{
    /// <summary>user | role | department</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("detail")] public string? Detail { get; set; }
}

public sealed class AccessResourceDto
{
    /// <summary>product | connection</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "product";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>Products: asset | 360. Connections: the platform (databricks, snowflake...).</summary>
    [JsonPropertyName("kit")] public string Kit { get; set; } = "";
}

// ---------------------------------------------------------------- service

/// <summary>
/// Company-wide access risk for data products (asset and 360) and connections: standing access that should be
/// time-bound, access nobody uses, elevated access to non-stewards, and access about to lapse — with one-click fixes.
/// </summary>
public sealed class AccessRiskService
{
    private const int TrendDays = 30;
    private const int ExpiringWithinDays = 7;

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    private readonly TimeBoundAccessPolicy _policy;
    private readonly UserPermissionExtrasService _extras;

    public AccessRiskService(AppDbContext db, ICurrentUserContext current, TimeBoundAccessPolicy policy, UserPermissionExtrasService extras)
    {
        _extras = extras;
        _db = db;
        _current = current;
        _policy = policy;
    }

    public async Task<AccessRiskSummaryDto> GetAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var company = _current.CompanyId;
        var kinds = new[] { ResourceGrantKinds.Product, ResourceGrantKinds.Connection };

        var grants = await _db.ResourceGrants.AsNoTracking()
            .Include(g => g.Permissions)
            .Include(g => g.Principals)
            .Where(g => g.CompanyId == company && kinds.Contains(g.ResourceKind))
            .ToListAsync(ct).ConfigureAwait(false);

        long Num(string id) => long.TryParse(id, out var n) ? n : -1;
        var productIds = grants.Where(g => g.ResourceKind == ResourceGrantKinds.Product).Select(g => Num(g.ResourceId)).Where(i => i > 0).Distinct().ToList();
        var connectionIds = grants.Where(g => g.ResourceKind == ResourceGrantKinds.Connection).Select(g => Num(g.ResourceId)).Where(i => i > 0).Distinct().ToList();
        var products = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == company && productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct).ConfigureAwait(false);
        var connections = await _db.Connections.AsNoTracking()
            .Where(c => c.CompanyId == company && connectionIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name, c.PlatformName, c.OwnerId })
            .ToDictionaryAsync(c => c.Id, ct).ConfigureAwait(false);

        var userIds = grants.SelectMany(g => g.Principals).Where(p => p.PrincipalKind == "user").Select(p => p.PrincipalId).Distinct().ToList();
        var roleIds = grants.SelectMany(g => g.Principals).Where(p => p.PrincipalKind == "role").Select(p => p.PrincipalId).Distinct().ToList();
        var deptIds = grants.SelectMany(g => g.Principals).Where(p => p.PrincipalKind == "department").Select(p => p.PrincipalId).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == company && userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Name, u.Email }).ToDictionaryAsync(u => u.Id, ct).ConfigureAwait(false);
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == company && roleIds.Contains(r.Id))
            .Select(r => new { r.Id, r.Name }).ToDictionaryAsync(r => r.Id, ct).ConfigureAwait(false);
        var depts = await _db.Departments.AsNoTracking().Where(d => d.CompanyId == company && deptIds.Contains(d.Id))
            .Select(d => new { d.Id, d.Name }).ToDictionaryAsync(d => d.Id, ct).ConfigureAwait(false);
        // members = people holding the role as their primary role or as an additional one (as the Roles list counts them)
        var primaryHolders = await _db.Users.AsNoTracking().Where(u => u.CompanyId == company && roleIds.Contains(u.RoleId))
            .Select(u => new { u.Id, u.RoleId }).ToListAsync(ct).ConfigureAwait(false);
        var roleMembers = new Dictionary<long, int>();
        foreach (var rid in roleIds)
        {
            var holders = primaryHolders.Where(u => u.RoleId == rid).Select(u => u.Id).ToHashSet();
            try { holders.UnionWith(await _extras.HoldersOfRoleAsync(company, rid).ConfigureAwait(false)); } catch { /* additional roles are a refinement */ }
            roleMembers[rid] = holders.Count;
        }

        var rows = new List<AccessGrantRowDto>();
        foreach (var g in grants)
        {
            var id = Num(g.ResourceId);
            AccessResourceDto resource;
            Func<ResourceGrantPrincipalDb, bool> isSteward;
            if (g.ResourceKind == ResourceGrantKinds.Product && products.TryGetValue(id, out var product))
            {
                resource = new AccessResourceDto { Kind = g.ResourceKind, Id = product.Id.ToString(), Name = product.Name, Kit = product.Kit };
                isSteward = pr => pr.PrincipalKind == "user" && (product.OwnerId == pr.PrincipalId || (product.Custodians ?? new()).Any(c => c.Id == pr.PrincipalId.ToString()));
            }
            else if (g.ResourceKind == ResourceGrantKinds.Connection && connections.TryGetValue(id, out var connection))
            {
                resource = new AccessResourceDto { Kind = g.ResourceKind, Id = connection.Id.ToString(), Name = connection.Name, Kit = connection.PlatformName ?? "" };
                isSteward = pr => pr.PrincipalKind == "user" && connection.OwnerId == pr.PrincipalId;
            }
            else continue;

            var kindOpts = _policy.For(g.ResourceKind);
            var keys = g.Permissions.Select(p => p.PermissionKey).ToList();
            var elevated = TimeBoundAccessPolicy.IsElevated(g.ResourceKind, keys);
            foreach (var pr in g.Principals)
            {
                var steward = isSteward(pr);
                var identity = pr.PrincipalKind switch
                {
                    "user" when users.TryGetValue(pr.PrincipalId, out var u) => new AccessIdentityDto { Kind = "user", Id = u.Id.ToString(), Name = u.Name ?? u.Email ?? $"User {u.Id}", Detail = u.Email },
                    "role" when roles.TryGetValue(pr.PrincipalId, out var r) => new AccessIdentityDto { Kind = "role", Id = r.Id.ToString(), Name = r.Name, Detail = (roleMembers.TryGetValue(r.Id, out var n) ? n : 0) == 1 ? "Role · 1 member" : $"Role · {(roleMembers.TryGetValue(r.Id, out var n2) ? n2 : 0)} members" },
                    "department" when depts.TryGetValue(pr.PrincipalId, out var d) => new AccessIdentityDto { Kind = "department", Id = d.Id.ToString(), Name = d.Name, Detail = "Department" },
                    _ => new AccessIdentityDto { Kind = pr.PrincipalKind, Id = pr.PrincipalId.ToString(), Name = $"{pr.PrincipalKind} {pr.PrincipalId}" },
                };

                var risks = new List<string>();
                var isExpired = g.Expiry != null && g.Expiry <= now;
                if (isExpired) risks.Add("expired");
                else
                {
                    if (g.Expiry == null && !steward) risks.Add("permanent");
                    if (g.Expiry != null && g.Expiry <= now.AddDays(ExpiringWithinDays)) risks.Add("expiring");
                    if (elevated && !steward) risks.Add("elevated");
                    var lastActivity = g.LastUsedUtc ?? g.CreatedUtc;
                    if (now - lastActivity > TimeSpan.FromDays(kindOpts.UnusedAfterDays)) risks.Add("unused");
                }

                rows.Add(new AccessGrantRowDto
                {
                    GrantId = g.Id.ToString(),
                    GrantName = g.Name,
                    Identity = identity,
                    Resource = resource,
                    Access = elevated ? "elevated" : "read",
                    Permissions = keys,
                    Expiry = g.Expiry,
                    FirstGranted = g.CreatedUtc,
                    LastUsed = g.LastUsedUtc,
                    Steward = steward,
                    Risks = risks,
                });
            }
        }

        // Riskiest first: permanent+elevated, then by number of risks, then oldest grant.
        rows = rows
            .OrderByDescending(r => (r.Risks.Contains("permanent") ? 4 : 0) + (r.Risks.Contains("elevated") ? 2 : 0) + r.Risks.Count)
            .ThenBy(r => r.FirstGranted)
            .ToList();

        var summary = new AccessRiskSummaryDto
        {
            Generated = now,
            Policy = _policy.Options.DataProducts,
            Policies = new() { [ResourceGrantKinds.Product] = _policy.Options.DataProducts, [ResourceGrantKinds.Connection] = _policy.Options.Connections },
            Grants = rows,
        };
        var opts = _policy.Options.DataProducts; // shared wording for suggestions

        // ---- cards (counted per grant x identity, like the table)
        int Count(string risk) => rows.Count(r => r.Risks.Contains(risk));
        List<int> Series(Func<ResourceGrantDb, DateTime, bool> activeOn)
        {
            var list = new List<int>();
            for (var d = TrendDays - 1; d >= 0; d--)
            {
                var day = now.Date.AddDays(-d).AddDays(1).AddSeconds(-1);
                list.Add(grants.Where(g => g.CreatedUtc <= day && activeOn(g, day)).Sum(g => g.Principals.Count));
            }
            return list;
        }
        double? Change(List<int> s) => s.Count == 0 || s[0] == 0 ? null : Math.Round((s[^1] - s[0]) * 100.0 / s[0], 1);

        var permanentSeries = Series((g, day) => g.Expiry == null);
        var elevatedSeries = Series((g, day) => (g.Expiry == null || g.Expiry > day) && TimeBoundAccessPolicy.IsElevated(g.ResourceKind, g.Permissions.Select(p => p.PermissionKey)));
        var expiringSeries = Series((g, day) => g.Expiry != null && g.Expiry > day && g.Expiry <= day.AddDays(ExpiringWithinDays));

        summary.Cards.Add(new AccessRiskCardDto { Key = "permanent", Label = "Permanent access", Hint = "No expiry, held by people who don't own the resource", Count = Count("permanent"), Series = permanentSeries, Change = Change(permanentSeries) });
        summary.Cards.Add(new AccessRiskCardDto { Key = "unused", Label = "Unused access", Hint = $"Not used in {opts.UnusedAfterDays} days", Count = Count("unused") });
        summary.Cards.Add(new AccessRiskCardDto { Key = "elevated", Label = "Elevated access", Hint = "Can change or share a product or connection they don't own", Count = Count("elevated"), Series = elevatedSeries, Change = Change(elevatedSeries) });
        summary.Cards.Add(new AccessRiskCardDto { Key = "expiring", Label = "Expiring soon", Hint = $"Lapses within {ExpiringWithinDays} days", Count = Count("expiring"), Series = expiringSeries, Change = Change(expiringSeries) });

        // ---- suggestions (one-click fixes)
        List<string> Ids(string risk, Func<AccessGrantRowDto, bool>? extra = null) =>
            rows.Where(r => r.Risks.Contains(risk) && (extra?.Invoke(r) ?? true)).Select(r => r.GrantId).Distinct().ToList();

        var permanentRead = Ids("permanent", r => r.Access == "read");
        if (permanentRead.Count > 0)
            summary.Suggestions.Add(new AccessRiskSuggestionDto
            {
                Key = "time-bound-read", Action = "expire", Days = opts.DefaultReadDays, GrantIds = permanentRead,
                Title = $"Make {permanentRead.Count} read-only grant{(permanentRead.Count == 1 ? "" : "s")} time-bound",
                Detail = $"Permanent read access to data products or connections. Set it to expire in {opts.DefaultReadDays} days; people can request again when needed.",
            });
        var elevatedLong = rows.Where(r => r.Risks.Contains("elevated") && (r.Expiry == null || r.Expiry > summary.Generated.AddDays(_policy.For(r.Resource.Kind).MaxElevatedDays)))
            .Select(r => r.GrantId).Distinct().ToList();
        var shortestElevated = Math.Min(_policy.Options.DataProducts.DefaultElevatedDays, _policy.Options.Connections.DefaultElevatedDays);
        if (elevatedLong.Count > 0)
            summary.Suggestions.Add(new AccessRiskSuggestionDto
            {
                Key = "shorten-elevated", Action = "expire", Days = shortestElevated, GrantIds = elevatedLong,
                Title = $"Shorten {elevatedLong.Count} elevated grant{(elevatedLong.Count == 1 ? "" : "s")} to {shortestElevated} days",
                Detail = "People who don't own these resources can change, certify, re-credential or share them. Keep that access short-lived.",
            });
        var unused = Ids("unused");
        if (unused.Count > 0)
            summary.Suggestions.Add(new AccessRiskSuggestionDto
            {
                Key = "revoke-unused", Action = "revoke", GrantIds = unused,
                Title = $"Revoke {unused.Count} unused grant{(unused.Count == 1 ? "" : "s")}",
                Detail = $"Not used in {opts.UnusedAfterDays} days. Removing them shrinks who can see your data without blocking anyone's work.",
            });
        var expired = Ids("expired");
        if (expired.Count > 0)
            summary.Suggestions.Add(new AccessRiskSuggestionDto
            {
                Key = "clean-expired", Action = "revoke", GrantIds = expired,
                Title = $"Clean up {expired.Count} expired grant{(expired.Count == 1 ? "" : "s")}",
                Detail = "They no longer give access but still clutter permission lists.",
            });
        var expiring = Ids("expiring");
        if (expiring.Count > 0)
            summary.Suggestions.Add(new AccessRiskSuggestionDto
            {
                Key = "review-expiring", Action = "review", GrantIds = expiring,
                Title = $"Review {expiring.Count} grant{(expiring.Count == 1 ? "" : "s")} expiring this week",
                Detail = "Extend only the ones still needed; the rest will lapse on their own.",
            });

        return summary;
    }
}

using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

public interface IResourceAccessEvaluator
{
    Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);

    /// <summary>
    /// Batch evaluation. Returns, per resource id, a map of <c>permissionKey -&gt; allowed</c>.
    /// Every requested id is guaranteed a key in the result (empty map if none allowed).
    /// Uses a single batched grant query + single batched ownership query per request.
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(
        string resourceKind, IReadOnlyCollection<string> resourceIds, IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default);
}

/// <summary>
/// Requires JWT scope plus either no grants on the resource, resource ownership, or a matching grant principal.
/// Data products differ: their General access (Company / Restricted) decides what roles open, and grants only add
/// access (<see cref="GeneralAccess.OpenByRole"/>).
/// The instance is scoped (per HTTP request) and memoizes the current user, loaded grants, resolved
/// access context and computed permission flags so repeated checks within one request do not re-query.
/// </summary>
public sealed class ResourceAccessEvaluator : IResourceAccessEvaluator
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;

    private readonly Dictionary<(string Kind, string Id), (bool Exists, bool IsOwner)> _accessContextCache = new();
    private readonly Dictionary<(string Kind, string Id), List<ResourceGrantDb>> _grantCache = new();
    private readonly Dictionary<(string Kind, string Id, string Key), bool> _flagCache = new();
    private UserDB? _cachedUser;
    private readonly HashSet<Guid> _usedGrantIds = new();
    /// <summary>Find and read the docs of a data product (no data).</summary>
    public static readonly IReadOnlySet<string> ProductDocsKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "productsList", "productDetailsRead", "productSemanticsRead", "productLineageRead", "productGlossaryRead",
        "productOntologyRead", "productRequest",
    };
    /// <summary>Docs plus reading its data (insights, PulseIQ, queries).</summary>
    public static readonly IReadOnlySet<string> ProductDataReadKeys = new HashSet<string>(
        ProductDocsKeys.Concat(new[] { "productInsightsRead", "productAIChat", "productQuery" }), StringComparer.Ordinal);

    /// <summary>A data product's access policy for the caller (see <see cref="ProductPolicyAsync"/>).</summary>
    /// <remarks><c>GeneralAccess</c> is the product's own setting (null = never set; see <see cref="ResourceGrants.GeneralAccess"/>).</remarks>
    public readonly record struct ProductPolicy(bool Restricted, bool Confidential, string Sensitivity, IReadOnlySet<string> DepartmentKeys, string? DepartmentLevel, string? GeneralAccess = null);

    private Dictionary<string, (string? Audience, string? Sensitivity, string? Department, string? GeneralAccess)>? _products;
    private List<DepartmentGroupDb>? _departmentGroups;
    private (HashSet<long> Roles, HashSet<string> Teams)? _myGroups;
    private static readonly IReadOnlySet<string> NoKeys = new HashSet<string>();

    /// <summary>
    /// What a data product's labels mean for the caller: restricted (audience or sensitivity) = closed for every key;
    /// confidential = its data closed (docs open); and the keys the caller's department groups give on it ("find" =
    /// docs; "read" = docs and data, on Internal products only). Loaded once per request.
    /// </summary>
    public async Task<ProductPolicy> ProductPolicyAsync(string resourceId, CancellationToken ct)
    {
        _products ??= (await _db.Products.AsNoTracking().Where(p => p.CompanyId == _current.CompanyId)
                .Select(p => new { p.Id, p.Audience, p.Sensitivity, p.Department, p.GeneralAccess }).ToListAsync(ct).ConfigureAwait(false))
            .ToDictionary(p => p.Id.ToString(CultureInfo.InvariantCulture), p => (p.Audience, p.Sensitivity, p.Department, p.GeneralAccess));
        if (!_products.TryGetValue(resourceId, out var meta)) return new ProductPolicy(false, false, "internal", NoKeys, null);
        var sensitivity = meta.Sensitivity ?? "internal";
        var restricted = meta.Audience == "restricted" || sensitivity == "restricted";
        string? level = null;
        if (!string.IsNullOrEmpty(meta.Department))
        {
            _departmentGroups ??= await _db.DepartmentGroups.AsNoTracking().Where(d => d.CompanyId == _current.CompanyId).ToListAsync(ct).ConfigureAwait(false);
            var tags = _departmentGroups.Where(d => d.DepartmentId == meta.Department).ToList();
            if (tags.Count > 0)
            {
                var (roles, teams) = await MyGroupsAsync().ConfigureAwait(false);
                foreach (var t in tags)
                    if ((t.GroupKind == "role" && long.TryParse(t.GroupId, out var rid) && roles.Contains(rid)) || (t.GroupKind == "team" && teams.Contains(t.GroupId)))
                        level = level == "read" || t.Level == "read" ? "read" : "find";
            }
        }
        var keys = level == "read" && sensitivity == "internal" ? ProductDataReadKeys : level != null ? ProductDocsKeys : NoKeys;
        return new ProductPolicy(restricted, sensitivity == "confidential", sensitivity, keys, level, meta.GeneralAccess);
    }

    /// <summary>The caller's roles (primary and additional) and teams (with the teams they inherit from).</summary>
    private async Task<(HashSet<long> Roles, HashSet<string> Teams)> MyGroupsAsync()
    {
        if (_myGroups is { } g) return g;
        var roles = new HashSet<long>();
        var teams = new HashSet<string>();
        try
        {
            var svc = _services?.GetService(typeof(EffectiveAccessService)) as EffectiveAccessService;
            var me = svc == null ? null : await svc.ForUserAsync(_current.UserId).ConfigureAwait(false);
            if (me != null)
            {
                foreach (var (role, _) in me.Roles) roles.Add(role.Id);
                foreach (var (team, _, _) in me.Teams) teams.Add(team.Key);
            }
            else
            {
                var u = await MeAsync(CancellationToken.None).ConfigureAwait(false);
                if (u != null) roles.Add(u.RoleId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine("Access: department groups unavailable: " + ex.Message);   // never widen access on failure
        }
        _myGroups = (roles, teams);
        return _myGroups.Value;
    }

    /// <summary>
    /// Data products: whether the role alone opens this key (General access, labels, company default — see
    /// <see cref="GeneralAccess.OpenByRole"/>). Grants never close a product: they only add access.
    /// </summary>
    private static bool ProductOpenByRole(ProductPolicy p, List<ResourceGrantDb> grants, string key, ClaimsPrincipal user, bool companyClosed) =>
        GeneralAccess.OpenByRole(p.GeneralAccess, grants.Any(g => !IsRequestGrant(g)), key, p.Restricted, p.Confidential, companyClosed,
            ManagesAccess(ResourceGrantKinds.Product, user));

    /// <summary>The caller manages access to this kind of resource (stewards, admins).</summary>
    private static bool ManagesAccess(string kind, ClaimsPrincipal user) =>
        ResourceGrantManageAuthorization.TryGetJwtRequirement(kind, ResourceGrantManageAuthorization.Operation.Create, out var sk, out var pk)
        && JwtScopeClaims.HasScope(user, sk, pk);
    private static readonly TimeSpan UsageWriteThrottle = TimeSpan.FromMinutes(15);

    /// <summary>
    /// A grant only gives access while it is active and not past its expiry. Expired or disabled grants
    /// still count as "this resource is restricted" (see callers) so expiry never opens a resource up.
    /// </summary>
    public static bool IsLive(ResourceGrantDb g, DateTime nowUtc) =>
        (g.Expiry == null || g.Expiry.Value > nowUtc) &&
        !string.Equals(g.Status, "inactive", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(g.Status, "disabled", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(g.Status, "revoked", StringComparison.OrdinalIgnoreCase);

    private readonly AccessEventLog? _events;
    private readonly GovernanceSettingsService? _settings;
    private bool? _closed;

    private readonly IServiceProvider? _services;

    private Dictionary<string, string>? _boardLevels;

    /// <summary>Dashboards shared with the whole company give these permissions to everyone in it, whatever their role.</summary>
    private async Task<bool> CompanyWideBoardAsync(string boardId, string key)
    {
        if (_services == null || _current.CompanyId <= 0) return false;
        _boardLevels ??= await _services.GetRequiredService<BoardAccessService>().LevelsAsync(_current.CompanyId).ConfigureAwait(false);
        return _boardLevels.TryGetValue(boardId, out var level) && BoardAccessService.KeysFor(level).Contains(key);
    }

    /// <summary>Owners of dashboards (kept in the graph store as owner.id), for the ids asked about.</summary>
    private async Task<HashSet<string>> OwnedBoardsAsync(IEnumerable<string> ids)
    {
        var list = ids.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().ToList();
        if (_services == null || list.Count == 0) return new HashSet<string>();
        try
        {
            var arango = _services.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
            var rows = await arango.QueryAsync<string>("FOR b IN Board FILTER b._key IN @k AND b.companyId == @co AND TO_STRING(b.owner.id) == @me RETURN b._key",
                new Dictionary<string, object> { { "k", list }, { "co", _current.CompanyId }, { "me", _current.UserId.ToString() } }).ConfigureAwait(false);
            return rows.ToHashSet();
        }
        catch { return new HashSet<string>(); }
    }

    private async Task<bool> BoardInTenantAsync(string boardKey)
    {
        if (string.IsNullOrWhiteSpace(boardKey) || _services == null) return false;
        try
        {
            var arango = _services.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
            var rows = await arango.QueryAsync<string>("FOR b IN Board FILTER b._key == @k AND b.companyId == @co LIMIT 1 RETURN b._key",
                new Dictionary<string, object> { { "k", boardKey }, { "co", _current.CompanyId } }).ConfigureAwait(false);
            return rows.Count > 0;
        }
        catch { return false; }
    }

    public ResourceAccessEvaluator(AppDbContext db, ICurrentUserContext current, AccessEventLog? events = null, GovernanceSettingsService? settings = null, IServiceProvider? services = null)
    {
        _services = services;
        _db = db;
        _current = current;
        _events = events;
        _settings = settings;
    }

    /// <summary>The company chose "closed by default": a resource nobody has restricted yet is not open to every role.</summary>
    private async Task<bool> ClosedAsync()
    {
        if (_closed is { } c) return c;
        _closed = _settings != null && _current.CompanyId > 0 && (await _settings.GetAsync(_current.CompanyId).ConfigureAwait(false)).AccessDefault == "closed";
        return _closed.Value;
    }

    /// <summary>
    /// With no grant on a resource: open to every role holding the area's permission, unless the company is closed by
    /// default — then only the people who manage access for that kind of resource (stewards, admins) keep it, so they
    /// can still find it and grant it.
    /// </summary>
    private static bool OpenWithoutGrants(string kind, ClaimsPrincipal user, bool closed) => !closed || ManagesAccess(kind, user);

    /// <summary>Kinds whose single-resource accesses are recorded for the Audit tab.</summary>
    /// <summary>Kinds whose single-resource checks are recorded (collapsed for 5 minutes per person and action); list views aren't.</summary>
    private static bool Audited(string kind) => kind is ResourceGrantKinds.Product or ResourceGrantKinds.Connection
        or ResourceGrantKinds.Repository or ResourceGrantKinds.BiBoard or ResourceGrantKinds.Explorer;

    public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
        EvaluateOneAsync(ResourceGrantKinds.Product, productId.ToString(CultureInfo.InvariantCulture), permissionKey, user, ct);

    public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
        EvaluateOneAsync(ResourceGrantKinds.Explorer, explorerId.ToString(CultureInfo.InvariantCulture), permissionKey, user, ct);

    public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
        EvaluateOneAsync(ResourceGrantKinds.Workflow, workflowId.ToString(CultureInfo.InvariantCulture), permissionKey, user, ct);

    public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
        EvaluateOneAsync(ResourceGrantKinds.Connection, connectionId.ToString(CultureInfo.InvariantCulture), permissionKey, user, ct);

    public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
        EvaluateOneAsync(ResourceGrantKinds.Job, jobExecutionId.ToString(CultureInfo.InvariantCulture), permissionKey, user, ct);

    public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
        EvaluateOneAsync(ResourceGrantKinds.Repository, repositoryResourceId?.Trim() ?? string.Empty, permissionKey, user, ct);

    public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
        EvaluateOneAsync(ResourceGrantKinds.BiBoard, boardId?.Trim() ?? string.Empty, permissionKey, user, ct);

    public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
        EvaluateOneAsync(ResourceGrantKinds.UserDelegate, userId.ToString(CultureInfo.InvariantCulture), permissionKey, user, ct);

    public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
        EvaluateOneAsync(ResourceGrantKinds.RoleDelegate, roleId.ToString(CultureInfo.InvariantCulture), permissionKey, user, ct);

    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(
        string resourceKind, IReadOnlyCollection<string> resourceIds, IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var ids = resourceIds
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var result = new Dictionary<string, IReadOnlyDictionary<string, bool>>(StringComparer.Ordinal);
        foreach (var id in ids)
            result[id] = new Dictionary<string, bool>();

        if (ids.Count == 0)
            return result;

        var scopeKey = ResourceGrantGovernanceRules.GetGovernanceScopeKey(resourceKind);

        // 1. Resolve (exists, isOwner) for every id with at most one batched query per resource kind.
        await ResolveAccessContextBatchAsync(resourceKind, ids, ct).ConfigureAwait(false);

        // 2. Load ALL grants for the batch in one query; cache per id (absent => empty list).
        var cachedSnapshot = await _db.ResourceGrants
            .AsNoTracking()
            .Include(g => g.Permissions)
            .Include(g => g.Principals)
            .Where(g => g.CompanyId == _current.CompanyId
                && g.ResourceKind == resourceKind
                && ids.Contains(g.ResourceId))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var grantsById = cachedSnapshot
            .GroupBy(g => g.ResourceId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        foreach (var id in ids)
            _grantCache.TryAdd((resourceKind, id), grantsById.TryGetValue(id, out var g) ? g : new List<ResourceGrantDb>());

        // 3. Current user once (only if at least one resource actually has grants).
        UserDB? me = null;
        var needsUser = ids.Any(id => _grantCache[(resourceKind, id)].Count > 0);
        if (needsUser)
            me = await MeAsync(ct).ConfigureAwait(false);

        // 4. Evaluate every (id, key) in memory.
        var closed = await ClosedAsync().ConfigureAwait(false);
        foreach (var id in ids)
        {
            var ctx = _accessContextCache[(resourceKind, id)];
            var grants = _grantCache[(resourceKind, id)];
            var perKey = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var key in permissionKeys)
            {
                var ck = (resourceKind, id, key);
                if (_flagCache.TryGetValue(ck, out var cachedFlag))
                {
                    perKey[key] = cachedFlag;
                    continue;
                }

                var policy = resourceKind == ResourceGrantKinds.Product ? await ProductPolicyAsync(id, ct).ConfigureAwait(false) : (ProductPolicy?)null;
                var flag = (resourceKind == ResourceGrantKinds.BiBoard && ctx.Exists && await CompanyWideBoardAsync(id, key).ConfigureAwait(false))
                           || (policy is { } dp && ctx.Exists && dp.DepartmentKeys.Contains(key))
                           || (policy is { } pp
                               ? Decide(resourceKind, scopeKey, ctx, grants, key, user, me, ProductOpenByRole(pp, grants, key, user, closed), grantsOnlyAdd: true).Flag
                               : ComputeFlag(resourceKind, scopeKey, ctx, grants, key, user, me, OpenWithoutGrants(resourceKind, user, closed)));
                _flagCache[ck] = flag;
                perKey[key] = flag;
            }

            result[id] = perKey;
        }

        return result;
    }

    private async Task<bool> EvaluateOneAsync(string kind, string resourceId, string key, ClaimsPrincipal user, CancellationToken ct)
    {
        var ck = (kind, resourceId, key);
        if (_flagCache.TryGetValue(ck, out var cached))
            return cached;

        var ctx = await ResolveAccessContextAsync(kind, resourceId, ct).ConfigureAwait(false);
        var scopeKey = ResourceGrantGovernanceRules.GetGovernanceScopeKey(kind);

        bool flag;
        string? via = null;
        Guid? viaGrant = null;
        if (kind == ResourceGrantKinds.BiBoard && ctx.Exists && await CompanyWideBoardAsync(resourceId, key).ConfigureAwait(false))
        {
            flag = true;
            via = "company";
        }
        else
        {
            var grants = await LoadGrantsCachedAsync(kind, resourceId, ct).ConfigureAwait(false);
            var me = grants.Count > 0 ? await MeAsync(ct).ConfigureAwait(false) : null;
            ResourceGrantDb? used = null;
            var companyClosed = await ClosedAsync().ConfigureAwait(false);
            var policy = kind == ResourceGrantKinds.Product ? await ProductPolicyAsync(resourceId, ct).ConfigureAwait(false) : (ProductPolicy?)null;
            if (policy is { } dp && ctx.Exists && dp.DepartmentKeys.Contains(key))
            {
                // a group tagged to the product's department (additive, like an approved request)
                flag = true;
                via = "department";
            }
            else
            {
                // data products: General access + labels decide what roles open; grants only add (GeneralAccess.OpenByRole).
                // Other resources: open to roles until their first grant (or closed by the company default).
                (flag, via, used) = policy is { } pp
                    ? Decide(kind, scopeKey, ctx, grants, key, user, me, ProductOpenByRole(pp, grants, key, user, companyClosed), grantsOnlyAdd: true)
                    : Decide(kind, scopeKey, ctx, grants, key, user, me, grants.All(IsRequestGrant) ? OpenWithoutGrants(kind, user, companyClosed) : false);
                viaGrant = used?.Id;
                if (used != null) await RecordUsageAsync(used, DateTime.UtcNow, ct).ConfigureAwait(false);
            }
        }

        // Audit trail: one event per (user, resource, action, outcome) per few minutes. Never fails the check.
        if (_events != null && via != null && Audited(kind))
            await _events.WriteAsync(_current.CompanyId, kind, resourceId, _current.UserId, key, flag, via, viaGrant, ct: ct).ConfigureAwait(false);

        _flagCache[ck] = flag;
        return flag;
    }

    private static bool ComputeFlag(string kind, string scopeKey, (bool Exists, bool IsOwner) ctx, List<ResourceGrantDb> grants, string key, ClaimsPrincipal user, UserDB? me, bool openWithoutGrants) =>
        Decide(kind, scopeKey, ctx, grants, key, user, me, openWithoutGrants).Flag;

    /// <summary>An approved access request's grant: additive (see <see cref="ResourceGrantDb.Source"/>).</summary>
    public static bool IsRequestGrant(ResourceGrantDb g) => g.Source == "request";

    /// <summary>
    /// The one access decision (single and batch checks use it):
    /// <list type="number">
    /// <item>a live request grant gives its principals its read-only keys on a data product, even without the role
    /// permission (that's what an approved request is for);</item>
    /// <item>otherwise the role must hold the permission; the owner gets in;</item>
    /// <item>a resource whose only grants are request grants stays as open as it was (<paramref name="openWithoutGrants"/>);</item>
    /// <item>otherwise a live grant for the person decides.</item>
    /// </list>
    /// With <paramref name="grantsOnlyAdd"/> (data products) grants never restrict: <paramref name="openWithoutGrants"/> is
    /// what the role alone opens (General access), and any live grant for the person adds to it.
    /// </summary>
    internal static (bool Flag, string Via, ResourceGrantDb? Used) Decide(string kind, string scopeKey, (bool Exists, bool IsOwner) ctx,
        List<ResourceGrantDb> grants, string key, ClaimsPrincipal user, UserDB? me, bool openWithoutGrants, bool grantsOnlyAdd = false)
    {
        if (!ctx.Exists) return (false, "missing", null);
        var now = DateTime.UtcNow;
        ResourceGrantDb? Match(Func<ResourceGrantDb, bool> which) =>
            me == null ? null : grants.FirstOrDefault(g => which(g) && IsLive(g, now) && g.Permissions.Any(p => p.PermissionKey == key) && PrincipalMatches(g, me));
        var readOnly = kind == ResourceGrantKinds.Product && TimeBoundAccessPolicy.ProductReadOnlyKeys.Contains(key);
        if (!JwtScopeClaims.HasScope(user, scopeKey, key))
        {
            var req = readOnly ? Match(IsRequestGrant) : null;
            return req != null ? (true, "request", req) : (false, "no-role-permission", null);
        }
        if (ctx.IsOwner) return (true, "owner", null);
        if (grantsOnlyAdd)
        {
            if (openWithoutGrants) return (true, "open", null);
            var any = Match(_ => true);
            return any != null ? (true, IsRequestGrant(any) ? "request" : "grant", any) : (false, "not-granted", null);
        }
        var restricting = grants.Where(g => !IsRequestGrant(g)).ToList();
        if (restricting.Count == 0)
        {
            if (openWithoutGrants) return (true, "open", null);
            var req = Match(IsRequestGrant);
            return req != null ? (true, "request", req) : (false, "closed-default", null);
        }
        var used = Match(_ => true);
        return used != null ? (true, IsRequestGrant(used) ? "request" : "grant", used) : (false, "not-granted", null);
    }

    /// <summary>
    /// Stamps "last used" on a grant that just let the user open a single resource. Throttled (one write per
    /// grant per request, and only if the stored value is older than <see cref="UsageWriteThrottle"/>), and never
    /// allowed to fail the access check itself. Batch/list evaluations don't count as use.
    /// </summary>
    private async Task RecordUsageAsync(ResourceGrantDb grant, DateTime now, CancellationToken ct)
    {
        if (!_usedGrantIds.Add(grant.Id)) return;
        if (grant.LastUsedUtc != null && now - grant.LastUsedUtc.Value < UsageWriteThrottle) return;
        try
        {
            var cutoff = now - UsageWriteThrottle;
            await _db.ResourceGrants
                .Where(g => g.Id == grant.Id && (g.LastUsedUtc == null || g.LastUsedUtc < cutoff))
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.LastUsedUtc, now), ct)
                .ConfigureAwait(false);
        }
        catch
        {
            // usage tracking is best-effort
        }
    }

    /// <summary>The current user's record; null when it no longer exists (then no grant can match: access is refused, not an error).</summary>
    private async Task<UserDB?> MeAsync(CancellationToken ct)
    {
        if (_cachedUser != null) return _cachedUser;
        _cachedUser = await _db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == _current.UserId, ct)
            .ConfigureAwait(false);
        return _cachedUser;
    }

    private async Task<(bool Exists, bool IsOwner)> ResolveAccessContextAsync(string kind, string resourceId, CancellationToken ct)
    {
        var k = (kind, resourceId);
        if (_accessContextCache.TryGetValue(k, out var cached))
            return cached;

        var ctx = await ResolveAccessContextCoreAsync(kind, resourceId, ct).ConfigureAwait(false);
        _accessContextCache[k] = ctx;
        return ctx;
    }

    private async Task<(bool Exists, bool IsOwner)> ResolveAccessContextCoreAsync(string kind, string resourceId, CancellationToken ct)
    {
        switch (kind)
        {
            case ResourceGrantKinds.Product when long.TryParse(resourceId, out var id):
                {
                    var p = await _db.Products.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                    return p == null ? (false, false) : (true, p.OwnerId == _current.UserId);
                }
            case ResourceGrantKinds.Explorer when long.TryParse(resourceId, out var id):
                {
                    var e = await _db.Explorers.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                    return e == null ? (false, false) : (true, e.OwnerId == _current.UserId);
                }
            case ResourceGrantKinds.Workflow when long.TryParse(resourceId, out var id):
                {
                    var w = await _db.Workflows.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                    return w == null ? (false, false) : (true, w.OwnerId == _current.UserId);
                }
            case ResourceGrantKinds.Connection when long.TryParse(resourceId, out var id):
                {
                    var c = await _db.Connections.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                    return c == null ? (false, false) : (true, c.OwnerId == _current.UserId);
                }
            case ResourceGrantKinds.Job when long.TryParse(resourceId, out var id):
                {
                    var inTenant = await IsJobInTenantAsync(id, ct).ConfigureAwait(false);
                    return (inTenant, false);
                }
            case ResourceGrantKinds.UserDelegate when long.TryParse(resourceId, out var id):
                {
                    var u = await _db.Users.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                    return u == null ? (false, false) : (true, u.Id == _current.UserId || u.OwnerId == _current.UserId);
                }
            case ResourceGrantKinds.RoleDelegate when long.TryParse(resourceId, out var id):
                {
                    var r = await _db.Roles.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                    return r == null ? (false, false) : (true, r.OwnerId == _current.UserId);
                }
            case ResourceGrantKinds.Repository:
                {
                    // catalog vertices belong to a company through their database's connection
                    var tenant = _services?.GetService<TenantScope>();
                    var inTenant = tenant != null && await tenant.CatalogBelongsAsync(_current.CompanyId, resourceId, ct).ConfigureAwait(false);
                    return (inTenant, false);
                }
            case ResourceGrantKinds.BiBoard:
                {
                    // a dashboard of another company (or with no company) doesn't exist for this caller;
                    // the dashboard's owner always keeps it, also after sharing it with named people
                    if (!await BoardInTenantAsync(resourceId).ConfigureAwait(false)) return (false, false);
                    return (true, (await OwnedBoardsAsync(new[] { resourceId }).ConfigureAwait(false)).Contains(resourceId));
                }
            default:
                return (false, false);
        }
    }

    private async Task<bool> IsJobInTenantAsync(long jobExecutionId, CancellationToken ct)
    {
        var job = await _db.JobExecutions
            .AsNoTracking()
            .Include(j => j.Product)
            .Include(j => j.Connection)
            .FirstOrDefaultAsync(j => j.Id == jobExecutionId, ct)
            .ConfigureAwait(false);
        if (job == null) return false;
        return (job.Product != null && job.Product.CompanyId == _current.CompanyId) ||
               (job.Connection != null && job.Connection.CompanyId == _current.CompanyId);
    }

    /// <summary>Resolves (exists, isOwner) for all ids, populating the cache. One batched query per resource kind.</summary>
    private async Task ResolveAccessContextBatchAsync(string kind, IReadOnlyList<string> ids, CancellationToken ct)
    {
        var missing = ids.Where(id => !_accessContextCache.ContainsKey((kind, id))).ToList();
        if (missing.Count == 0) return;

        var longIds = missing
            .Select(s => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0L)
            .Where(l => l > 0)
            .Distinct()
            .ToList();

        Dictionary<long, long> ownerIdById;
        switch (kind)
        {
            case ResourceGrantKinds.Product:
                ownerIdById = await LoadOwnerIdMapAsync(_db.Products.AsNoTracking().Where(p => longIds.Contains(p.Id) && p.CompanyId == _current.CompanyId).Select(p => new { p.Id, p.OwnerId }), ct).ConfigureAwait(false);
                StoreOwnedContext(ResourceGrantKinds.Product, missing, ownerIdById);
                break;
            case ResourceGrantKinds.Explorer:
                ownerIdById = await LoadOwnerIdMapAsync(_db.Explorers.AsNoTracking().Where(e => longIds.Contains(e.Id) && e.CompanyId == _current.CompanyId).Select(e => new { e.Id, e.OwnerId }), ct).ConfigureAwait(false);
                StoreOwnedContext(ResourceGrantKinds.Explorer, missing, ownerIdById);
                break;
            case ResourceGrantKinds.Workflow:
                ownerIdById = await LoadOwnerIdMapAsync(_db.Workflows.AsNoTracking().Where(w => longIds.Contains(w.Id) && w.CompanyId == _current.CompanyId).Select(w => new { w.Id, w.OwnerId }), ct).ConfigureAwait(false);
                StoreOwnedContext(ResourceGrantKinds.Workflow, missing, ownerIdById);
                break;
            case ResourceGrantKinds.Connection:
                ownerIdById = await LoadOwnerIdMapAsync(_db.Connections.AsNoTracking().Where(c => longIds.Contains(c.Id) && c.CompanyId == _current.CompanyId).Select(c => new { c.Id, c.OwnerId }), ct).ConfigureAwait(false);
                StoreOwnedContext(ResourceGrantKinds.Connection, missing, ownerIdById);
                break;
            case ResourceGrantKinds.Job:
                await StoreJobContextAsync(missing, longIds, ct).ConfigureAwait(false);
                break;
            case ResourceGrantKinds.UserDelegate:
                await StoreUserDelegateContextAsync(missing, longIds, ct).ConfigureAwait(false);
                break;
            case ResourceGrantKinds.RoleDelegate:
                ownerIdById = await LoadOwnerIdMapAsync(_db.Roles.AsNoTracking().Where(r => longIds.Contains(r.Id) && r.CompanyId == _current.CompanyId).Select(r => new { r.Id, r.OwnerId }), ct).ConfigureAwait(false);
                StoreOwnedContext(ResourceGrantKinds.RoleDelegate, missing, ownerIdById);
                break;
            case ResourceGrantKinds.Repository:
                foreach (var id in missing)
                    _accessContextCache[(kind, id)] = (!string.IsNullOrWhiteSpace(id), false);
                break;
            case ResourceGrantKinds.BiBoard:
            {
                var owned = await OwnedBoardsAsync(missing).ConfigureAwait(false);
                foreach (var id in missing)
                    _accessContextCache[(kind, id)] = (!string.IsNullOrWhiteSpace(id), owned.Contains(id));
                break;
            }
        }
    }

    private static async Task<Dictionary<long, long>> LoadOwnerIdMapAsync<T>(IQueryable<T> projection, CancellationToken ct) where T : class
    {
        var rows = await projection.ToListAsync(ct).ConfigureAwait(false);
        var map = new Dictionary<long, long>();
        var idProp = typeof(T).GetProperty("Id");
        var ownerProp = typeof(T).GetProperty("OwnerId");
        foreach (var row in rows)
        {
            var id = Convert.ToInt64(idProp!.GetValue(row), CultureInfo.InvariantCulture);
            var ownerId = Convert.ToInt64(ownerProp!.GetValue(row), CultureInfo.InvariantCulture);
            map[id] = ownerId;
        }
        return map;
    }

    private void StoreOwnedContext(string kind, IReadOnlyCollection<string> ids, IReadOnlyDictionary<long, long> ownerIdById)
    {
        foreach (var s in ids)
        {
            if (_accessContextCache.ContainsKey((kind, s))) continue;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lid) &&
                ownerIdById.TryGetValue(lid, out var ownerId))
                _accessContextCache[(kind, s)] = (true, ownerId == _current.UserId);
            else
                _accessContextCache[(kind, s)] = (false, false);
        }
    }

    private async Task StoreJobContextAsync(IReadOnlyCollection<string> ids, IReadOnlyCollection<long> longIds, CancellationToken ct)
    {
        var tenantById = new Dictionary<long, bool>();
        if (longIds.Count > 0)
        {
            var rows = await _db.JobExecutions
                .AsNoTracking()
                .Where(j => longIds.Contains(j.Id))
                .Select(j => new
                {
                    j.Id,
                    ProdCompany = j.Product != null ? (long?)j.Product.CompanyId : null,
                    ConnCompany = j.Connection != null ? (long?)j.Connection.CompanyId : null
                })
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (var r in rows)
                tenantById[r.Id] = r.ProdCompany == _current.CompanyId || r.ConnCompany == _current.CompanyId;
        }

        foreach (var s in ids)
        {
            if (_accessContextCache.ContainsKey((ResourceGrantKinds.Job, s))) continue;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lid))
                _accessContextCache[(ResourceGrantKinds.Job, s)] = (tenantById.TryGetValue(lid, out var inTenant) && inTenant, false);
            else
                _accessContextCache[(ResourceGrantKinds.Job, s)] = (false, false);
        }
    }

    private async Task StoreUserDelegateContextAsync(IReadOnlyCollection<string> ids, IReadOnlyCollection<long> longIds, CancellationToken ct)
    {
        var infoById = new Dictionary<long, (bool IsMe, long OwnerId)>();
        if (longIds.Count > 0)
        {
            var rows = await _db.Users
                .AsNoTracking()
                .Where(u => longIds.Contains(u.Id) && u.CompanyId == _current.CompanyId)
                .Select(u => new { u.Id, u.OwnerId })
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (var u in rows)
                infoById[u.Id] = (u.Id == _current.UserId, u.OwnerId ?? 0);
        }

        foreach (var s in ids)
        {
            if (_accessContextCache.ContainsKey((ResourceGrantKinds.UserDelegate, s))) continue;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lid) &&
                infoById.TryGetValue(lid, out var info))
                _accessContextCache[(ResourceGrantKinds.UserDelegate, s)] = (true, info.IsMe || info.OwnerId == _current.UserId);
            else
                _accessContextCache[(ResourceGrantKinds.UserDelegate, s)] = (false, false);
        }
    }

    private async Task<List<ResourceGrantDb>> LoadGrantsCachedAsync(string kind, string resourceId, CancellationToken ct)
    {
        var k = (kind, resourceId);
        if (_grantCache.TryGetValue(k, out var cached))
            return cached;

        var grants = await _db.ResourceGrants
            .AsNoTracking()
            .Include(g => g.Permissions)
            .Include(g => g.Principals)
            .Where(g => g.CompanyId == _current.CompanyId
                && g.ResourceKind == kind
                && g.ResourceId == resourceId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        _grantCache[k] = grants;
        return grants;
    }

    private static bool PrincipalMatches(ResourceGrantDb g, UserDB? me)
    {
        if (me == null) return false;
        foreach (var p in g.Principals)
        {
            switch (p.PrincipalKind)
            {
                case "user" when p.PrincipalId == me.Id:
                    return true;
                case "role" when p.PrincipalId == me.RoleId:
                    return true;
                case "department" when long.TryParse(me.DepartmentId, out var dep) && dep == p.PrincipalId:
                    return true;
            }
        }

        return false;
    }
}

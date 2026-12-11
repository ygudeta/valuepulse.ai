using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

public interface IResourceGrantService
{
    Task<IReadOnlyList<ResourceGrantDto>> ListAsync(string resourceKind, string resourceId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<ResourceGrantDto?> GetAsync(string resourceKind, string resourceId, Guid grantId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<ResourceGrantDto> CreateAsync(string resourceKind, string resourceId, ResourceGrantWritePayload payload, ClaimsPrincipal user, CancellationToken ct = default);
    Task<ResourceGrantDto?> UpdateAsync(string resourceKind, string resourceId, Guid grantId, ResourceGrantWritePayload payload, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> DeleteAsync(string resourceKind, string resourceId, Guid grantId, ClaimsPrincipal user, CancellationToken ct = default);
    /// <summary>Shortens or extends one grant's expiry (still subject to the data-product access policy).</summary>
    Task<ResourceGrantDto?> SetExpiryAsync(string resourceKind, string resourceId, Guid grantId, DateTime expiryUtc, ClaimsPrincipal user, CancellationToken ct = default);
}

public sealed class ResourceGrantService : IResourceGrantService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    private readonly ResourceGrantDtoMapper _mapper;
    private readonly ResourceGrantBootstrapOptions _bootstrap;
    private readonly TimeBoundAccessPolicy _policy;
    private readonly AccessEventLog _events;
    private readonly IServiceProvider _services;
    /// <summary>
    /// Set when the caller manages a board's access only through "BI Board Share" (not the board's owner, no
    /// permission-management rights): they may share at view / AI / edit / share level, and change only their own grants.
    /// </summary>
    private bool _shareOnly;

    /// <summary>What someone who can only share a board may hand out (never managing access, never delete).</summary>
    public static readonly HashSet<string> BoardShareable = new(StringComparer.Ordinal)
        { "biBoardDetailsRead", "biBoardAIChat", "biWidgetAIChat", "biBoardUpdate", "biBoardShare" };

    private async Task<string?> BoardOwnerAsync(string boardId, CancellationToken ct)
    {
        var arango = _services.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var rows = await arango.QueryAsync<Dictionary<string, object?>>("FOR b IN Board FILTER b._key == @k AND b.companyId == @co LIMIT 1 RETURN { owner: TO_STRING(b.owner.id) }",
            new Dictionary<string, object> { { "k", boardId }, { "co", _current.CompanyId } }).ConfigureAwait(false);
        return rows.FirstOrDefault()?["owner"]?.ToString();
    }

    private void EnsureShareable(string resourceKind, IEnumerable<string> permissions, ResourceGrantDb? existing)
    {
        if (!_shareOnly || resourceKind != ResourceGrantKinds.BiBoard) return;
        if (existing != null && existing.OwnerUserId != _current.UserId)
            throw new UnauthorizedAccessException("You can change only the sharing you added. Ask the dashboard's owner.");
        if (permissions.Any(p => !BoardShareable.Contains(p)))
            throw new UnauthorizedAccessException("You can share up to Can edit. Only the owner or an admin can let others manage access.");
    }

    public ResourceGrantService(
        AppDbContext db,
        ICurrentUserContext current,
        ResourceGrantDtoMapper mapper,
        IOptions<ResourceGrantBootstrapOptions> bootstrap,
        TimeBoundAccessPolicy policy,
        AccessEventLog events,
        IServiceProvider services)
    {
        _services = services;
        _policy = policy;
        _events = events;
        _db = db;
        _current = current;
        _mapper = mapper;
        _bootstrap = bootstrap.Value;
    }

    public async Task<IReadOnlyList<ResourceGrantDto>> ListAsync(string resourceKind, string resourceId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        await EnsureCanManageAsync(resourceKind, resourceId, user, ResourceGrantManageAuthorization.Operation.List, ct).ConfigureAwait(false);
        await EnsureResourceExistsAsync(resourceKind, resourceId, ct).ConfigureAwait(false);

        var list = await _db.ResourceGrants
            .AsNoTracking()
            .Include(g => g.Permissions)
            .Include(g => g.Principals)
            .Include(g => g.OwnerUser)
            .Where(g => g.CompanyId == _current.CompanyId && g.ResourceKind == resourceKind && g.ResourceId == resourceId)
            .OrderByDescending(g => g.CreatedUtc)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var dtos = new List<ResourceGrantDto>();
        foreach (var g in list)
            dtos.Add(await _mapper.MapAsync(g, ct).ConfigureAwait(false));
        return dtos;
    }

    public async Task<ResourceGrantDto?> GetAsync(string resourceKind, string resourceId, Guid grantId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        await EnsureCanManageAsync(resourceKind, resourceId, user, ResourceGrantManageAuthorization.Operation.List, ct).ConfigureAwait(false);
        var g = await _db.ResourceGrants
            .AsNoTracking()
            .Include(x => x.Permissions)
            .Include(x => x.Principals)
            .Include(x => x.OwnerUser)
            .FirstOrDefaultAsync(x => x.Id == grantId && x.CompanyId == _current.CompanyId && x.ResourceKind == resourceKind && x.ResourceId == resourceId, ct)
            .ConfigureAwait(false);
        return g == null ? null : await _mapper.MapAsync(g, ct).ConfigureAwait(false);
    }

    public async Task<ResourceGrantDto> CreateAsync(string resourceKind, string resourceId, ResourceGrantWritePayload payload, ClaimsPrincipal user, CancellationToken ct = default)
    {
        await EnsureCanManageAsync(resourceKind, resourceId, user, ResourceGrantManageAuthorization.Operation.Create, ct).ConfigureAwait(false);
        EnsureShareable(resourceKind, payload.Permissions, null);
        await EnsureResourceExistsAsync(resourceKind, resourceId, ct).ConfigureAwait(false);
        ResourceGrantGovernanceRules.ValidatePayloadKeys(resourceKind, payload.Permissions);
        await PinGeneralAccessAsync(resourceKind, resourceId, ct).ConfigureAwait(false);

        var grant = new ResourceGrantDb
        {
            Id = Guid.NewGuid(),
            CompanyId = _current.CompanyId,
            ResourceKind = resourceKind,
            ResourceId = resourceId,
            Name = payload.Name,
            Note = payload.Note,
            Status = string.IsNullOrWhiteSpace(payload.Status) ? "active" : payload.Status,
            OwnerUserId = _current.UserId,
            CreatedUtc = DateTime.UtcNow,
            Expiry = await ResolveExpiryAsync(resourceKind, resourceId, payload, ct).ConfigureAwait(false)
        };

        foreach (var k in payload.Permissions.Distinct())
            grant.Permissions.Add(new ResourceGrantPermissionDb { GrantId = grant.Id, PermissionKey = k });

        foreach (var p in payload.Principals)
            await AddPrincipalAsync(grant, p, ct).ConfigureAwait(false);

        _db.ResourceGrants.Add(grant);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        var created = await _db.ResourceGrants
            .AsNoTracking()
            .Include(x => x.Permissions)
            .Include(x => x.Principals)
            .Include(x => x.OwnerUser)
            .FirstAsync(x => x.Id == grant.Id, ct)
            .ConfigureAwait(false);
        var dto = await _mapper.MapAsync(created, ct).ConfigureAwait(false);
        await LogChangeAsync(resourceKind, resourceId, "grant.create", grant.Id, Describe(dto), ct);
        return dto;
    }

    public async Task<ResourceGrantDto?> UpdateAsync(string resourceKind, string resourceId, Guid grantId, ResourceGrantWritePayload payload, ClaimsPrincipal user, CancellationToken ct = default)
    {
        await EnsureCanManageAsync(resourceKind, resourceId, user, ResourceGrantManageAuthorization.Operation.Update, ct).ConfigureAwait(false);
        ResourceGrantGovernanceRules.ValidatePayloadKeys(resourceKind, payload.Permissions);

        var grant = await _db.ResourceGrants
            .Include(x => x.Permissions)
            .Include(x => x.Principals)
            .FirstOrDefaultAsync(x => x.Id == grantId && x.CompanyId == _current.CompanyId && x.ResourceKind == resourceKind && x.ResourceId == resourceId, ct)
            .ConfigureAwait(false);
        if (grant == null) return null;
        EnsureShareable(resourceKind, payload.Permissions, grant);
        await PinGeneralAccessAsync(resourceKind, resourceId, ct).ConfigureAwait(false);

        grant.Name = payload.Name;
        grant.Note = payload.Note;
        grant.Status = string.IsNullOrWhiteSpace(payload.Status) ? grant.Status : payload.Status;
        grant.Expiry = await ResolveExpiryAsync(resourceKind, resourceId, payload, ct).ConfigureAwait(false);

        _db.ResourceGrantPermissions.RemoveRange(grant.Permissions);
        grant.Permissions.Clear();
        foreach (var k in payload.Permissions.Distinct())
            grant.Permissions.Add(new ResourceGrantPermissionDb { GrantId = grant.Id, PermissionKey = k });

        _db.ResourceGrantPrincipals.RemoveRange(grant.Principals);
        grant.Principals.Clear();
        foreach (var p in payload.Principals)
            await AddPrincipalAsync(grant, p, ct).ConfigureAwait(false);

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        var updated = await _db.ResourceGrants
            .AsNoTracking()
            .Include(x => x.Permissions)
            .Include(x => x.Principals)
            .Include(x => x.OwnerUser)
            .FirstAsync(x => x.Id == grant.Id, ct)
            .ConfigureAwait(false);
        var dto = await _mapper.MapAsync(updated, ct).ConfigureAwait(false);
        await LogChangeAsync(resourceKind, resourceId, "grant.update", grant.Id, Describe(dto), ct);
        return dto;
    }

    public async Task<bool> DeleteAsync(string resourceKind, string resourceId, Guid grantId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        await EnsureCanManageAsync(resourceKind, resourceId, user, ResourceGrantManageAuthorization.Operation.Delete, ct).ConfigureAwait(false);
        var grant = await _db.ResourceGrants
            .FirstOrDefaultAsync(x => x.Id == grantId && x.CompanyId == _current.CompanyId && x.ResourceKind == resourceKind && x.ResourceId == resourceId, ct)
            .ConfigureAwait(false);
        if (grant == null) return false;
        EnsureShareable(resourceKind, Array.Empty<string>(), grant);
        await PinGeneralAccessAsync(resourceKind, resourceId, ct).ConfigureAwait(false);
        var name = grant.Name;
        _db.ResourceGrants.Remove(grant);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        await LogChangeAsync(resourceKind, resourceId, "grant.revoke", grantId, name, ct);
        return true;
    }

    private async Task AddPrincipalAsync(ResourceGrantDb grant, GrantPrincipalInputDto p, CancellationToken ct)
    {
        if (!long.TryParse(p.Entity, out var entityId))
            throw new InvalidOperationException("Invalid principal entity id.");

        var kind = p.From.ToLowerInvariant() switch
        {
            "user" => "user",
            "role" => "role",
            "department" => "department",
            _ => throw new InvalidOperationException($"Unknown principal kind '{p.From}'.")
        };

        await ValidatePrincipalExistsAsync(kind, entityId, ct).ConfigureAwait(false);
        grant.Principals.Add(new ResourceGrantPrincipalDb
        {
            GrantId = grant.Id,
            PrincipalKind = kind,
            PrincipalId = entityId
        });
    }

    private async Task ValidatePrincipalExistsAsync(string kind, long id, CancellationToken ct)
    {
        switch (kind)
        {
            case "user":
                if (!await _db.Users.AnyAsync(u => u.Id == id && u.CompanyId == _current.CompanyId, ct))
                    throw new InvalidOperationException("User principal not found in tenant.");
                return;
            case "role":
                if (!await _db.Roles.AnyAsync(r => r.Id == id && r.CompanyId == _current.CompanyId, ct))
                    throw new InvalidOperationException("Role principal not found in tenant.");
                return;
            case "department":
                if (!await _db.Departments.AnyAsync(d => d.Id == id && d.CompanyId == _current.CompanyId, ct))
                    throw new InvalidOperationException("Department principal not found in tenant.");
                return;
        }
    }

    private async Task EnsureResourceExistsAsync(string resourceKind, string resourceId, CancellationToken ct)
    {
        switch (resourceKind)
        {
            case ResourceGrantKinds.Product:
                if (!long.TryParse(resourceId, out var pid) ||
                    !await _db.Products.AnyAsync(p => p.Id == pid && p.CompanyId == _current.CompanyId, ct))
                    throw new KeyNotFoundException("Product not found.");
                return;
            case ResourceGrantKinds.Explorer:
                if (!long.TryParse(resourceId, out var eid) ||
                    !await _db.Explorers.AnyAsync(e => e.Id == eid && e.CompanyId == _current.CompanyId, ct))
                    throw new KeyNotFoundException("Explorer not found.");
                return;
            case ResourceGrantKinds.Workflow:
                if (!long.TryParse(resourceId, out var wid) ||
                    !await _db.Workflows.AnyAsync(w => w.Id == wid && w.CompanyId == _current.CompanyId, ct))
                    throw new KeyNotFoundException("Workflow not found.");
                return;
            case ResourceGrantKinds.Connection:
                if (!long.TryParse(resourceId, out var cid) ||
                    !await _db.Connections.AnyAsync(c => c.Id == cid && c.CompanyId == _current.CompanyId, ct))
                    throw new KeyNotFoundException("Connection not found.");
                return;
            case ResourceGrantKinds.Job:
                if (!long.TryParse(resourceId, out var jid))
                    throw new KeyNotFoundException("Job not found.");
                var job = await _db.JobExecutions
                    .Include(j => j.Connection)
                    .Include(j => j.Product)
                    .FirstOrDefaultAsync(j => j.Id == jid, ct)
                    .ConfigureAwait(false);
                if (job == null) throw new KeyNotFoundException("Job not found.");
                var inTenant = (job.Product != null && job.Product.CompanyId == _current.CompanyId) ||
                               (job.Connection != null && job.Connection.CompanyId == _current.CompanyId);
                if (!inTenant)
                    throw new KeyNotFoundException("Job not found.");
                return;
            case ResourceGrantKinds.Repository:
                if (string.IsNullOrWhiteSpace(resourceId))
                    throw new KeyNotFoundException("Repository not found.");
                return;
            case ResourceGrantKinds.BiBoard:
                if (string.IsNullOrWhiteSpace(resourceId))
                    throw new KeyNotFoundException("Board not found.");
                return;
            case ResourceGrantKinds.UserDelegate:
                if (!long.TryParse(resourceId, out var uid) ||
                    !await _db.Users.AnyAsync(u => u.Id == uid && u.CompanyId == _current.CompanyId, ct))
                    throw new KeyNotFoundException("User not found.");
                return;
            case ResourceGrantKinds.RoleDelegate:
                if (!long.TryParse(resourceId, out var rid) ||
                    !await _db.Roles.AnyAsync(r => r.Id == rid && r.CompanyId == _current.CompanyId, ct))
                    throw new KeyNotFoundException("Role not found.");
                return;
        }
    }

    /// <summary>Resource row owner, bootstrap shortcut (user/role delegate), optional lowest-user fallback, or matching JWT grant-management scope.</summary>
    private async Task EnsureCanManageAsync(string resourceKind, string resourceId, ClaimsPrincipal user, ResourceGrantManageAuthorization.Operation operation, CancellationToken ct)
    {
        switch (resourceKind)
        {
            case ResourceGrantKinds.Product:
                if (!long.TryParse(resourceId, out var pid))
                    throw new UnauthorizedAccessException();
                var p = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                if (p == null) throw new KeyNotFoundException();
                if (p.OwnerId == _current.UserId) return;
                if (JwtAllowsGrantManage(user, resourceKind, operation)) return;
                throw new UnauthorizedAccessException();
            case ResourceGrantKinds.Explorer:
                if (!long.TryParse(resourceId, out var eid))
                    throw new UnauthorizedAccessException();
                var ex = await _db.Explorers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == eid && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                if (ex == null) throw new KeyNotFoundException();
                if (ex.OwnerId == _current.UserId) return;
                if (JwtAllowsGrantManage(user, resourceKind, operation)) return;
                throw new UnauthorizedAccessException();
            case ResourceGrantKinds.Workflow:
                if (!long.TryParse(resourceId, out var wid))
                    throw new UnauthorizedAccessException();
                var w = await _db.Workflows.AsNoTracking().FirstOrDefaultAsync(x => x.Id == wid && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                if (w == null) throw new KeyNotFoundException();
                if (w.OwnerId == _current.UserId) return;
                if (JwtAllowsGrantManage(user, resourceKind, operation)) return;
                throw new UnauthorizedAccessException();
            case ResourceGrantKinds.Connection:
                if (!long.TryParse(resourceId, out var cid))
                    throw new UnauthorizedAccessException();
                var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == cid && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                if (c == null) throw new KeyNotFoundException();
                if (c.OwnerId == _current.UserId) return;
                if (JwtAllowsGrantManage(user, resourceKind, operation)) return;
                throw new UnauthorizedAccessException();
            case ResourceGrantKinds.Job:
                await EnsureResourceExistsAsync(resourceKind, resourceId, ct).ConfigureAwait(false);
                if (JwtAllowsGrantManage(user, resourceKind, operation)) return;
                throw new UnauthorizedAccessException();
            case ResourceGrantKinds.Repository:
                if (JwtAllowsGrantManage(user, resourceKind, operation)) return;
                throw new UnauthorizedAccessException();
            case ResourceGrantKinds.BiBoard:
            {
                _shareOnly = false;
                if (JwtAllowsGrantManage(user, resourceKind, operation)) return;
                var owner = await BoardOwnerAsync(resourceId, ct).ConfigureAwait(false);
                if (owner == null) throw new KeyNotFoundException();
                if (owner == _current.UserId.ToString()) return;   // the owner decides who sees their dashboard
                // people who may share dashboards can share the ones they can open (limited levels, their own grants)
                if (JwtScopeClaims.HasScope(user, "bi", "biBoardShare")
                    && await _services.GetRequiredService<IResourceAccessEvaluator>().HasBiBoardPermissionAsync(resourceId, "biBoardDetailsRead", user, ct).ConfigureAwait(false))
                {
                    _shareOnly = true;
                    return;
                }
                throw new UnauthorizedAccessException();
            }
            case ResourceGrantKinds.UserDelegate:
                if (!long.TryParse(resourceId, out var uid))
                    throw new UnauthorizedAccessException();
                var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == uid && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                if (u == null) throw new KeyNotFoundException();
                if (_bootstrap.SkipRoleUserGrantManageAuthorization) return;
                if (u.OwnerId == _current.UserId) return;
                if (JwtAllowsGrantManage(user, resourceKind, operation)) return;
                if (u.OwnerId is null && await IsCompanyLowestUserAsync(ct).ConfigureAwait(false)) return;
                throw new UnauthorizedAccessException();
            case ResourceGrantKinds.RoleDelegate:
                if (!long.TryParse(resourceId, out var rid))
                    throw new UnauthorizedAccessException();
                var r = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == rid && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
                if (r == null) throw new KeyNotFoundException();
                if (_bootstrap.SkipRoleUserGrantManageAuthorization) return;
                if (r.OwnerId == _current.UserId) return;
                if (JwtAllowsGrantManage(user, resourceKind, operation)) return;
                if (r.OwnerId is null && await IsCompanyLowestUserAsync(ct).ConfigureAwait(false)) return;
                throw new UnauthorizedAccessException();
            default:
                throw new InvalidOperationException($"Unknown resource kind {resourceKind}.");
        }
    }

    private static bool JwtAllowsGrantManage(ClaimsPrincipal user, string resourceKind, ResourceGrantManageAuthorization.Operation operation)
    {
        if (!ResourceGrantManageAuthorization.TryGetJwtRequirement(resourceKind, operation, out var scopeKey, out var permissionKey))
            return false;
        return JwtScopeClaims.HasScope(user, scopeKey, permissionKey);
    }

    /// <summary>Smallest <c>Users.Id</c> in the tenant—typically the first provisioned account, suitable for one-time bootstrap.</summary>
    private async Task<bool> IsCompanyLowestUserAsync(CancellationToken ct)
    {
        var minId = await _db.Users.AsNoTracking()
            .Where(x => x.CompanyId == _current.CompanyId)
            .MinAsync(x => x.Id, ct)
            .ConfigureAwait(false);
        return minId == _current.UserId;
    }

    public async Task<ResourceGrantDto?> SetExpiryAsync(string resourceKind, string resourceId, Guid grantId, DateTime expiryUtc, ClaimsPrincipal user, CancellationToken ct = default)
    {
        await EnsureCanManageAsync(resourceKind, resourceId, user, ResourceGrantManageAuthorization.Operation.Update, ct).ConfigureAwait(false);
        var grant = await _db.ResourceGrants
            .Include(x => x.Permissions)
            .Include(x => x.Principals)
            .FirstOrDefaultAsync(x => x.Id == grantId && x.CompanyId == _current.CompanyId && x.ResourceKind == resourceKind && x.ResourceId == resourceId, ct)
            .ConfigureAwait(false);
        if (grant == null) return null;

        if (TimeBoundAccessPolicy.IsTimeBound(resourceKind) && long.TryParse(resourceId, out var pid))
            grant.Expiry = await _policy.ResolveExpiryAsync(resourceKind, pid,
                grant.Permissions.Select(p => p.PermissionKey).ToList(),
                grant.Principals.Select(p => (p.PrincipalKind, p.PrincipalId)).ToList(),
                expiryUtc, ct).ConfigureAwait(false);
        else
        {
            if (expiryUtc <= DateTime.UtcNow) throw new InvalidOperationException("The expiry date is in the past. Choose a future date.");
            grant.Expiry = expiryUtc;
        }
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        await LogChangeAsync(resourceKind, resourceId, "grant.expire", grantId,
            $"{grant.Name}: now ends {grant.Expiry:yyyy-MM-dd}", ct);
        return await GetAsync(resourceKind, resourceId, grantId, user, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Data products: grants only add access, so before one is added, changed or removed, a product that predates
    /// General access gets its current value written down (≥1 grant → Restricted, none → Company) — otherwise the
    /// lazy rule would flip it when its first grant is added or its last one removed.
    /// </summary>
    private async Task PinGeneralAccessAsync(string resourceKind, string resourceId, CancellationToken ct)
    {
        if (resourceKind != ResourceGrantKinds.Product || !long.TryParse(resourceId, out var pid)) return;
        var svc = _services.GetService<GeneralAccessService>()
                  ?? new GeneralAccessService(_db, _current, _services.GetService<GovernanceSettingsService>(), _events, _services);
        await svc.PinAsync(pid, ct).ConfigureAwait(false);
    }

    private Task LogChangeAsync(string kind, string resourceId, string action, Guid grantId, string? detail, CancellationToken ct) =>
        _events.WriteAsync(_current.CompanyId, kind, resourceId, _current.UserId, action, true, "change", grantId, detail, collapse: false, ct: ct);

    private static string Describe(ResourceGrantDto g)
    {
        var who = string.Join(", ", g.Principals.Select(p => p.Entity switch
        {
            ValuePulse.Backend.Models.API.Settings.UserLight u => u.Name,
            _ => p.Entity?.GetType().GetProperty("Name")?.GetValue(p.Entity)?.ToString() ?? p.From,
        }));
        var until = g.Expiry is DateTime e ? $", until {e:yyyy-MM-dd}" : ", standing";
        return $"{g.Name} → {who}: {g.Permissions.Count} permission(s){(g.Access != null ? $" ({g.Access})" : "")}{until}";
    }

    /// <summary>Data products and connections get time-bound access (see <see cref="TimeBoundAccessPolicy"/>); other kinds keep the requested expiry.</summary>
    private async Task<DateTime?> ResolveExpiryAsync(string resourceKind, string resourceId, ResourceGrantWritePayload payload, CancellationToken ct)
    {
        var requested = ParseExpiry(payload.Expiry);
        if (!TimeBoundAccessPolicy.IsTimeBound(resourceKind) || !long.TryParse(resourceId, out var resourceNumericId))
            return requested;
        var principals = payload.Principals
            .Select(p => (Kind: (p.From ?? "").ToLowerInvariant(), Id: long.TryParse(p.Entity, out var id) ? id : -1))
            .ToList();
        return await _policy.ResolveExpiryAsync(resourceKind, resourceNumericId, payload.Permissions.Distinct().ToList(), principals, requested, ct).ConfigureAwait(false);
    }

    private static DateTime? ParseExpiry(string? expiry)
    {
        if (string.IsNullOrWhiteSpace(expiry))
            return null;
        if (DateTime.TryParse(expiry, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt))
            return dt;
        return null;
    }
}

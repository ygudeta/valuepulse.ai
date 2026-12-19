using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ObjectExplorer;

/// <summary>Whether another person may read a data product's ontology data: the check a set is shared against.</summary>
public interface IExplorerReadCheck
{
    Task<bool> CanReadAsync(long productId, long userId, long roleId, CancellationToken ct);
    /// <summary>The same check for another permission (for example "productQuery", which running an action needs).</summary>
    Task<bool> CanAsync(long productId, long userId, long roleId, string permission, CancellationToken ct) => CanReadAsync(productId, userId, roleId, ct);
}

/// <summary>
/// Asks the product access evaluator as that person, with the claims their own sign-in would carry (their role's scopes plus what
/// they hold beyond the role). The shared HTTP context is never touched: the evaluator is given the person directly.
/// </summary>
public sealed class ExplorerReadCheck : IExplorerReadCheck
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _caller;
    private readonly IServiceProvider _services;

    public ExplorerReadCheck(AppDbContext db, ICurrentUserContext caller, IServiceProvider services)
    {
        _db = db; _caller = caller; _services = services;
    }

    public Task<bool> CanReadAsync(long productId, long userId, long roleId, CancellationToken ct) => CanAsync(productId, userId, roleId, "productOntologyRead", ct);

    public async Task<bool> CanAsync(long productId, long userId, long roleId, string permission, CancellationToken ct)
    {
        var companyId = _caller.CompanyId;
        var person = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId, ct);
        if (person == null) return false;
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roleId, ct);
        var access = _services.GetService(typeof(EffectiveAccessService)) as EffectiveAccessService;
        var extras = access == null ? null : (await access.ForUserAsync(userId))?.Scopes();
        var principal = ApplicationSessionPrincipalFactory.Create(person, role, extras);
        var evaluator = new ResourceAccessEvaluator(_db, new FixedUser(userId, companyId, roleId), null, _services.GetService(typeof(GovernanceSettingsService)) as GovernanceSettingsService, _services);
        return await evaluator.HasProductPermissionAsync(productId, permission, principal, ct);
    }

    private sealed record FixedUser(long UserId, long CompanyId, long RoleId) : ICurrentUserContext;
}

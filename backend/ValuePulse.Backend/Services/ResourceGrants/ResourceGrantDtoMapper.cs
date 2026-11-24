using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>Maps <see cref="ResourceGrantDb"/> rows to <see cref="ResourceGrantDto"/> for API responses.</summary>
public sealed class ResourceGrantDtoMapper
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    private readonly AzureBlobStorage _blob;

    public ResourceGrantDtoMapper(AppDbContext db, ICurrentUserContext current, AzureBlobStorage blob)
    {
        _db = db;
        _current = current;
        _blob = blob;
    }

    public async Task<ResourceGrantDto> MapAsync(ResourceGrantDb g, CancellationToken ct)
    {
        var scopeKey = ResourceGrantGovernanceRules.GetGovernanceScopeKey(g.ResourceKind);
        var perms = g.Permissions.Select(p => new GrantPermissionEntryDto
        {
            Key = p.PermissionKey,
            Label = GovernancePermissionDictionary.GetPermissionLabelOrKey(scopeKey, p.PermissionKey)
        }).ToList();

        var owner = await BuildUserLightAsync(g.OwnerUserId, ct).ConfigureAwait(false);
        var principals = new List<GrantPrincipalDto>();
        foreach (var pr in g.Principals)
        {
            object entity = pr.PrincipalKind switch
            {
                "user" => await BuildUserLightAsync(pr.PrincipalId, ct).ConfigureAwait(false),
                "role" => await BuildRoleEntityAsync(pr.PrincipalId, ct).ConfigureAwait(false),
                "department" => await BuildDepartmentDtoAsync(pr.PrincipalId, ct).ConfigureAwait(false),
                _ => new { }
            };
            principals.Add(new GrantPrincipalDto { From = pr.PrincipalKind, Entity = entity });
        }

        return new ResourceGrantDto
        {
            Id = g.Id.ToString(),
            Name = g.Name,
            Note = g.Note,
            Status = g.Status,
            Created = g.CreatedUtc,
            Expiry = g.Expiry,
            LastUsed = g.LastUsedUtc,
            Access = TimeBoundAccessPolicy.IsTimeBound(g.ResourceKind)
                ? (TimeBoundAccessPolicy.IsElevated(g.ResourceKind, g.Permissions.Select(p => p.PermissionKey)) ? "elevated" : "read")
                : null,
            Owner = owner,
            Permissions = perms,
            Principals = principals
        };
    }

    private async Task<UserLight> BuildUserLightAsync(long userId, CancellationToken ct)
    {
        var u = await _db.Users
            .Include(x => x.Role)
            .Include(x => x.Company)
            .AsNoTracking()
            .FirstAsync(x => x.Id == userId && x.CompanyId == _current.CompanyId, ct)
            .ConfigureAwait(false);

        var image = !string.IsNullOrEmpty(u.Image)
            ? _blob.GetBlobUrl(u.Image, ContainerNames.maincontainer)
            : null;

        return new UserLight
        {
            Id = u.Id.ToString(),
            Name = u.Name,
            Email = u.Email,
            Status = u.Status,
            Image = image,
            Role = u.Role != null ? new RoleLight { Id = u.Role.Id.ToString(), Name = u.Role.Name } : null,
            Department = u.Company?.Departments?.FirstOrDefault(dep => dep.Id == u.DepartmentId),
            Company = u.Company != null ? new CompanyLight { Id = u.Company.Id.ToString(), Name = u.Company.Name } : null
        };
    }

    private async Task<GrantRoleEntityDto> BuildRoleEntityAsync(long roleId, CancellationToken ct)
    {
        var r = await _db.Roles.AsNoTracking().FirstAsync(x => x.Id == roleId && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
        return new GrantRoleEntityDto
        {
            Id = r.Id.ToString(),
            Name = r.Name,
            Status = r.Status,
            Created = r.CreatedDate,
            Note = r.Note
        };
    }

    private async Task<Department> BuildDepartmentDtoAsync(long departmentId, CancellationToken ct)
    {
        var d = await _db.Departments.AsNoTracking().FirstAsync(x => x.Id == departmentId && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
        return new Department
        {
            Id = d.Id.ToString(),
            Name = d.Name
        };
    }
}

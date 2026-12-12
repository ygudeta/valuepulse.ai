using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

public sealed class ResourceGrantEmbedService : IResourceGrantEmbedService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    private readonly IResourceAccessEvaluator _access;
    private readonly ResourceGrantDtoMapper _mapper;

    public ResourceGrantEmbedService(AppDbContext db, ICurrentUserContext current, IResourceAccessEvaluator access, ResourceGrantDtoMapper mapper)
    {
        _db = db;
        _current = current;
        _access = access;
        _mapper = mapper;
    }

    /// <summary>Deciding whether to show the sharing list is not something an agent tried to do: not on its trail.</summary>
    private static IDisposable? ViewerProbe() => AgentActionScope.Current != null ? AccessEventLog.Quiet() : null;

    public async Task<IReadOnlyList<ResourceGrantDto>> GetGrantsForViewerAsync(string resourceKind, string resourceId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        using var probe = ViewerProbe();
        if (!await ResourceGrantViewPolicy.CanEmbedGrantsAsync(_db, _current, _access, user, resourceKind, resourceId, ct).ConfigureAwait(false))
            return Array.Empty<ResourceGrantDto>();

        var list = await QueryGrantsForResourceIdsAsync(resourceKind, [resourceId], ct).ConfigureAwait(false);
        var dtos = new List<ResourceGrantDto>();
        foreach (var g in list)
            dtos.Add(await _mapper.MapAsync(g, ct).ConfigureAwait(false));
        return dtos;
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<ResourceGrantDto>>> GetGrantsForManyAsync(string resourceKind, IReadOnlyList<string> resourceIds, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var distinct = resourceIds.Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
        var emptyLists = distinct.ToDictionary(id => id, _ => (IReadOnlyList<ResourceGrantDto>)Array.Empty<ResourceGrantDto>(), StringComparer.Ordinal);

        if (distinct.Count == 0)
            return emptyLists;

        using var probe = ViewerProbe();
        var allowed = new List<string>();
        foreach (var id in distinct)
        {
            if (await ResourceGrantViewPolicy.CanEmbedGrantsAsync(_db, _current, _access, user, resourceKind, id, ct).ConfigureAwait(false))
                allowed.Add(id);
        }

        if (allowed.Count == 0)
            return emptyLists;

        var rows = await QueryGrantsForResourceIdsAsync(resourceKind, allowed, ct).ConfigureAwait(false);
        var grouped = rows.GroupBy(r => r.ResourceId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var result = new Dictionary<string, IReadOnlyList<ResourceGrantDto>>(StringComparer.Ordinal);
        foreach (var id in distinct)
        {
            if (!grouped.TryGetValue(id, out var group))
            {
                result[id] = Array.Empty<ResourceGrantDto>();
                continue;
            }

            var dtos = new List<ResourceGrantDto>();
            foreach (var g in group.OrderByDescending(x => x.CreatedUtc))
                dtos.Add(await _mapper.MapAsync(g, ct).ConfigureAwait(false));
            result[id] = dtos;
        }

        return result;
    }

    private async Task<List<ResourceGrantDb>> QueryGrantsForResourceIdsAsync(string resourceKind, IReadOnlyList<string> resourceIds, CancellationToken ct)
    {
        return await _db.ResourceGrants
            .AsNoTracking()
            .Include(g => g.Permissions)
            .Include(g => g.Principals)
            .Include(g => g.OwnerUser)
            .Where(g => g.CompanyId == _current.CompanyId
                && g.ResourceKind == resourceKind
                && resourceIds.Contains(g.ResourceId))
            .OrderByDescending(g => g.CreatedUtc)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }
}

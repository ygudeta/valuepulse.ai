using System.Security.Claims;
using ValuePulse.Backend.Models.API.Governance;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>Builds effective <c>{ key, label, list? }</c> permission chips for the current user on a resource row.</summary>
public interface IEffectivePermissionsService
{
    Task<IReadOnlyList<GovernancePermissionItemDto>> GetEffectiveAsync(string resourceKind, string resourceId, ClaimsPrincipal user, CancellationToken ct = default);

    /// <summary>
    /// Batch variant for list endpoints. Every requested id is guaranteed an entry in the result
    /// (empty list when the user has no effective permissions). Uses a single batched evaluation.
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<GovernancePermissionItemDto>>> GetEffectiveForManyAsync(
        string resourceKind, IReadOnlyCollection<string> resourceIds, ClaimsPrincipal user, CancellationToken ct = default);
}

public sealed class EffectivePermissionsService : IEffectivePermissionsService
{
    private readonly IResourceAccessEvaluator _access;

    public EffectivePermissionsService(IResourceAccessEvaluator access)
    {
        _access = access;
    }

    public async Task<IReadOnlyList<GovernancePermissionItemDto>> GetEffectiveAsync(string resourceKind, string resourceId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var map = await GetEffectiveForManyAsync(resourceKind, new[] { resourceId }, user, ct).ConfigureAwait(false);
        return map.TryGetValue(resourceId, out var list) ? list : Array.Empty<GovernancePermissionItemDto>();
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<GovernancePermissionItemDto>>> GetEffectiveForManyAsync(
        string resourceKind, IReadOnlyCollection<string> resourceIds, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var scopeKey = ResourceGrantGovernanceRules.GetGovernanceScopeKey(resourceKind);
        var allowed = ResourceGrantGovernanceRules.GetAllowedPermissionKeys(resourceKind);
        var scopeDto = GovernancePermissionDictionary.CreateScopes().FirstOrDefault(s => s.Key == scopeKey);
        var orderedKeys = scopeDto != null
            ? scopeDto.Permissions.Select(p => p.Key).Where(allowed.Contains).ToList()
            : allowed.OrderBy(x => x, StringComparer.Ordinal).ToList();

        var distinctIds = resourceIds
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var flags = await _access
            .EvaluatePermissionsForManyAsync(resourceKind, distinctIds, orderedKeys, user, ct)
            .ConfigureAwait(false);

        var result = new Dictionary<string, IReadOnlyList<GovernancePermissionItemDto>>(StringComparer.Ordinal);
        foreach (var id in distinctIds)
        {
            var perKey = flags.TryGetValue(id, out var f) ? f : null;
            var list = new List<GovernancePermissionItemDto>();
            if (perKey != null)
            {
                foreach (var key in orderedKeys)
                {
                    if (perKey.TryGetValue(key, out var permitted) && permitted)
                    {
                        var listFlag = GovernancePermissionDictionary.GetListFlag(scopeKey, key);
                        list.Add(new GovernancePermissionItemDto
                        {
                            Key = key,
                            Label = GovernancePermissionDictionary.GetPermissionLabelOrKey(scopeKey, key),
                            List = listFlag == true ? true : null
                        });
                    }
                }
            }

            result[id] = list;
        }

        return result;
    }
}

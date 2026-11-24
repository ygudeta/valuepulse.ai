using System.Security.Claims;
using ValuePulse.Backend.Models.API.Governance;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

public interface IResourceGrantEmbedService
{
    /// <summary>Grants visible when viewing a single entity (same shape as GET …/permissions).</summary>
    Task<IReadOnlyList<ResourceGrantDto>> GetGrantsForViewerAsync(string resourceKind, string resourceId, ClaimsPrincipal user, CancellationToken ct = default);

    /// <summary>Batch load for list endpoints. Every requested id gets a list (possibly empty).</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<ResourceGrantDto>>> GetGrantsForManyAsync(string resourceKind, IReadOnlyList<string> resourceIds, ClaimsPrincipal user, CancellationToken ct = default);
}

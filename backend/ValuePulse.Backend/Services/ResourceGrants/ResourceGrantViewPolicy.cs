using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>Decides whether embedded <see cref="ResourceGrantDto"/> rows may be returned with entity list/detail responses (read path, not grant management).</summary>
public static class ResourceGrantViewPolicy
{
    public static async Task<bool> CanEmbedGrantsAsync(
        AppDbContext db,
        ICurrentUserContext current,
        IResourceAccessEvaluator? access,
        ClaimsPrincipal user,
        string resourceKind,
        string resourceId,
        CancellationToken ct)
    {
        if (user?.Claims == null) return false;

        switch (resourceKind)
        {
            case ResourceGrantKinds.Product:
                if (access == null || !long.TryParse(resourceId, out var pid)) return false;
                return await access.HasProductPermissionAsync(pid, "productPermissionsList", user, ct).ConfigureAwait(false);

            case ResourceGrantKinds.Explorer:
                if (access == null || !long.TryParse(resourceId, out var eid)) return false;
                return await access.HasExplorerPermissionAsync(eid, "queryPermissionsList", user, ct).ConfigureAwait(false);

            case ResourceGrantKinds.Workflow:
                if (access == null || !long.TryParse(resourceId, out var wid)) return false;
                return await access.HasWorkflowPermissionAsync(wid, "workflowPermissionsList", user, ct).ConfigureAwait(false);

            case ResourceGrantKinds.Connection:
                if (access == null || !long.TryParse(resourceId, out var cid)) return false;
                return await access.HasConnectionPermissionAsync(cid, "connectionPermissionsList", user, ct).ConfigureAwait(false);

            case ResourceGrantKinds.Job:
                if (access == null || !long.TryParse(resourceId, out var jid)) return false;
                return await access.HasJobPermissionAsync(jid, "jobPermissionsList", user, ct).ConfigureAwait(false);

            case ResourceGrantKinds.Repository:
                if (access == null || string.IsNullOrWhiteSpace(resourceId)) return false;
                return await access.HasRepositoryPermissionAsync(resourceId.Trim(), "repositoryPermissionsList", user, ct).ConfigureAwait(false);

            case ResourceGrantKinds.BiBoard:
                if (access == null || string.IsNullOrWhiteSpace(resourceId)) return false;
                return await access.HasBiBoardPermissionAsync(resourceId.Trim(), "biBoardPermissionsList", user, ct).ConfigureAwait(false);

            case ResourceGrantKinds.UserDelegate:
                if (access == null || !long.TryParse(resourceId, out var uid)) return false;
                return await access.HasUserDelegatePermissionAsync(uid, "userPermissionsList", user, ct).ConfigureAwait(false);

            case ResourceGrantKinds.RoleDelegate:
                if (access == null || !long.TryParse(resourceId, out var rid)) return false;
                return await access.HasRoleDelegatePermissionAsync(rid, "rolePermissionsList", user, ct).ConfigureAwait(false);

            default:
                return false;
        }
    }
}

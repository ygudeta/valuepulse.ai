using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.Models.API.Governance;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>Shared try/catch for nested permission routes.</summary>
public static class ResourceGrantHttpResponses
{
    public static async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> List(
        IResourceGrantService svc, string kind, string resourceId, ClaimsPrincipal user)
    {
        try
        {
            return new OkObjectResult(await svc.ListAsync(kind, resourceId, user));
        }
        catch (KeyNotFoundException)
        {
            return new NotFoundResult();
        }
        catch (UnauthorizedAccessException)
        {
            return new ForbidResult();
        }
    }

    public static async Task<ActionResult<ResourceGrantDto>> Create(
        IResourceGrantService svc, string kind, string resourceId, ResourceGrantWritePayload payload, ClaimsPrincipal user,
        string listActionName, object routeValues)
    {
        try
        {
            var created = await svc.CreateAsync(kind, resourceId, payload, user);
            return new CreatedAtActionResult(listActionName, null, routeValues, created);
        }
        catch (KeyNotFoundException)
        {
            return new NotFoundResult();
        }
        catch (UnauthorizedAccessException)
        {
            return new ForbidResult();
        }
        catch (InvalidOperationException ex)
        {
            return new BadRequestObjectResult(ex.Message);
        }
    }

    public static async Task<ActionResult<ResourceGrantDto>> Update(
        IResourceGrantService svc, string kind, string resourceId, Guid grantId, ResourceGrantWritePayload payload, ClaimsPrincipal user)
    {
        try
        {
            var u = await svc.UpdateAsync(kind, resourceId, grantId, payload, user);
            return u == null ? new NotFoundResult() : new OkObjectResult(u);
        }
        catch (UnauthorizedAccessException)
        {
            return new ForbidResult();
        }
        catch (InvalidOperationException ex)
        {
            return new BadRequestObjectResult(ex.Message);
        }
    }

    public static async Task<IActionResult> Delete(
        IResourceGrantService svc, string kind, string resourceId, Guid grantId, ClaimsPrincipal user)
    {
        try
        {
            var ok = await svc.DeleteAsync(kind, resourceId, grantId, user);
            return ok ? new NoContentResult() : new NotFoundResult();
        }
        catch (UnauthorizedAccessException)
        {
            return new ForbidResult();
        }
    }
}

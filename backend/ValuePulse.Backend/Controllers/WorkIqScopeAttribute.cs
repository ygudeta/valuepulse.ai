using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Requires a WorkIQ permission from the person's role (Roles page › WorkIQ). On a controller it applies to every
/// action; on an action it adds to the controller's. Anonymous endpoints (public links, desktop sync) are skipped:
/// they authorize by token instead.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class WorkIqScopeAttribute : Attribute, IAsyncAuthorizationFilter
{
    public string Permission { get; }
    public WorkIqScopeAttribute(string permission) => Permission = permission;

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any()) return Task.CompletedTask;
        if (!JwtScopeClaims.HasScope(context.HttpContext.User, "workiq", Permission))
            context.Result = new ObjectResult(new { message = $"Your role doesn't allow this in WorkIQ ({Message(Permission)}). Ask an admin to update your role." }) { StatusCode = 403 };
        return Task.CompletedTask;
    }

    private static string Message(string p) => p switch
    {
        "workiqAccess" => "using WorkIQ",
        "workiqFileCreate" => "creating files and folders",
        "workiqFileUpload" => "uploading files",
        "workiqFileShare" => "sharing with people",
        "workiqPublicLink" => "public links",
        "workiqAIAssist" => "PulseIQ in WorkIQ",
        "workiqWikiSpaceCreate" => "creating wiki spaces",
        "workiqComputerSync" => "syncing computers",
        "workiqTemplateManage" => "managing organization templates",
        "workiqStorageManage" => "managing WorkIQ storage",
        _ => p,
    };
}


/// <summary>Requires a CollabIQ permission (Access Management › CollabIQ): mail, calendar, chat, meetings and recordings.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class CollabScopeAttribute : Attribute, IAsyncAuthorizationFilter
{
    public string Permission { get; }
    public CollabScopeAttribute(string permission) => Permission = permission;

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any()) return Task.CompletedTask;
        if (!JwtScopeClaims.HasScope(context.HttpContext.User, "collabiq", Permission))
            context.Result = new ObjectResult(new { message = "You don't have access to CollabIQ. Ask an admin to add it to your role or team." }) { StatusCode = 403 };
        return Task.CompletedTask;
    }
}

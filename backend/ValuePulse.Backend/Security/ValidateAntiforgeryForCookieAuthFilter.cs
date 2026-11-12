using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace ValuePulse.Backend.API.Security;

/// <summary>
/// Requires antiforgery validation for mutating requests when the user authenticated with the application cookie
/// (cross-site SPA + cookie session). Bearer-only requests skip validation.
/// </summary>
public sealed class ValidateAntiforgeryForCookieAuthFilter : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (context.ActionDescriptor.EndpointMetadata.Any(m => m is IAllowAnonymous || m is IgnoreAntiforgeryTokenAttribute))
        {
            await next();
            return;
        }

        var http = context.HttpContext;
        var identity = http.User.Identity;
        if (identity is not { IsAuthenticated: true } ||
            !string.Equals(identity.AuthenticationType, CookieAuthenticationDefaults.AuthenticationScheme, StringComparison.Ordinal))
        {
            await next();
            return;
        }

        var method = http.Request.Method;
        if (HttpMethods.IsGet(method) ||
            HttpMethods.IsHead(method) ||
            HttpMethods.IsOptions(method) ||
            HttpMethods.IsTrace(method))
        {
            await next();
            return;
        }

        var antiforgery = http.RequestServices.GetRequiredService<IAntiforgery>();
        try
        {
            await antiforgery.ValidateRequestAsync(http);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
            return;
        }

        await next();
    }
}

using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;

namespace ValuePulse.Backend.API.Services.Auth.Mfa;

/// <summary>
/// Stops a signed-in browser session at the second factor: until the person enters their authenticator code (or sets
/// one up, once the grace period is over), every API call and hub answers 403 <c>{ code: "mfa_required", step }</c>,
/// except sign-in/out, the MFA endpoints themselves and <c>/users/me</c>. Bearer tokens (API clients, service
/// principals) are not browser sessions and are governed by their own credentials.
/// </summary>
public sealed class MfaGateMiddleware
{
    private static readonly string[] Open = { "/auth/mfa", "/bff", "/users/me", "/hangfire", "/health", "/swagger" };
    private readonly RequestDelegate _next;
    private readonly IMemoryCache _cache;

    public MfaGateMiddleware(RequestDelegate next, IMemoryCache cache) { _next = next; _cache = cache; }

    public async Task InvokeAsync(HttpContext context)
    {
        var user = context.User;
        var path = context.Request.Path.Value ?? "";
        if (user.Identity?.IsAuthenticated != true
            || HttpMethods.IsOptions(context.Request.Method)
            // a provider support visit: the provider passed their own second factor before entering
            || ValuePulse.Backend.API.Services.Auth.SupportAccessService.IsVisit(user)
            || context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            || Open.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            || !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || !long.TryParse(user.FindFirstValue("company_id"), out var companyId))
        {
            await _next(context);
            return;
        }

        var key = $"mfagate:{userId}:{user.FindFirst(MfaService.Claim)?.Value}";
        if (!_cache.TryGetValue(key, out string? step))
        {
            var mfa = context.RequestServices.GetRequiredService<MfaService>();
            step = (await mfa.StatusAsync(user, userId, companyId)).Step ?? "";
            _cache.Set(key, step, TimeSpan.FromSeconds(20));
        }
        if (string.IsNullOrEmpty(step))
        {
            await _next(context);
            return;
        }
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new
        {
            code = "mfa_required",
            step,
            message = step == "setup" ? "Set up your authenticator app to continue." : "Enter the code from your authenticator app to continue.",
        });
    }

    /// <summary>Clears the gate's memory for a person (after verify, setup or reset).</summary>
    public static void Forget(IMemoryCache cache, long userId, string? mark)
    {
        cache.Remove($"mfagate:{userId}:{mark}");
        cache.Remove($"mfagate:{userId}:");
    }
}

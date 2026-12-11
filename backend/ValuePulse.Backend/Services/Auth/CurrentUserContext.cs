using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;

namespace ValuePulse.Backend.API.Services.Auth;

public sealed class CurrentUserContext : ICurrentUserContext
{
    /// <summary>
    /// The signed-in person of the hub call in progress (set by <see cref="HubUserFilter"/>). Hub work outlives the HTTP
    /// request it started on when SignalR falls back from WebSockets (Server-Sent Events, long polling — e.g. behind
    /// proxies that block WebSockets); background tasks of the call still need to know who asked.
    /// </summary>
    public static readonly AsyncLocal<ClaimsPrincipal?> HubUser = new();

    private readonly IHttpContextAccessor _http;

    public CurrentUserContext(IHttpContextAccessor http) => _http = http;

    public long UserId => RequireLong(ClaimTypes.NameIdentifier);

    public long CompanyId => RequireLong("company_id");

    public long RoleId => RequireLong("role_id");

    private long RequireLong(string claimType)
    {
        var v = _http.HttpContext?.User.FindFirstValue(claimType);
        if (string.IsNullOrEmpty(v)) v = HubUser.Value?.FindFirstValue(claimType);
        if (string.IsNullOrEmpty(v) || !long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            throw new InvalidOperationException($"Missing or invalid claim '{claimType}'.");
        return id;
    }
}

/// <summary>Every hub call runs with its connection's user available to <see cref="CurrentUserContext"/>, whatever the transport.</summary>
public sealed class HubUserFilter : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext ctx, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        CurrentUserContext.HubUser.Value = ctx.Context.User;
        return await next(ctx);
    }
}

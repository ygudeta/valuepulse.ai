using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace ValuePulse.Backend.API.Services.Auth;

public sealed class CurrentUserContext : ICurrentUserContext
{
    private readonly IHttpContextAccessor _http;

    public CurrentUserContext(IHttpContextAccessor http) => _http = http;

    public long UserId => RequireLong(ClaimTypes.NameIdentifier);

    public long CompanyId => RequireLong("company_id");

    public long RoleId => RequireLong("role_id");

    private long RequireLong(string claimType)
    {
        var v = _http.HttpContext?.User.FindFirstValue(claimType);
        if (string.IsNullOrEmpty(v) || !long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            throw new InvalidOperationException($"Missing or invalid claim '{claimType}'.");
        return id;
    }
}

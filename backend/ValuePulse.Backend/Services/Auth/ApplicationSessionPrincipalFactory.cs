using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Auth;

public static class ApplicationSessionPrincipalFactory
{
    /// <param name="extras">permissions added to this person on top of the role (live ones only)</param>
    public static ClaimsPrincipal Create(UserDB user, RoleDB? role, IDictionary<string, List<string>>? extras = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
            new("company_id", user.CompanyId.ToString(CultureInfo.InvariantCulture)),
            new("role_id", user.RoleId.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, user.Name),
            // people vs integrations: audit records it, and screens can tell them apart
            new("principal_type", string.Equals(user.Kind, "service", StringComparison.OrdinalIgnoreCase) ? "service"
                : string.Equals(user.Kind, "support", StringComparison.OrdinalIgnoreCase) ? "support" : "user"),
        };

        if (role != null)
        {
            claims.Add(new Claim("role_name", role.Name));
            if (role.Scopes is { Count: > 0 })
            {
                foreach (var kv in role.Scopes)
                {
                    foreach (var v in kv.Value)
                        claims.Add(new Claim("scope", $"{kv.Key}:{v}"));
                }
            }
        }

        if (extras != null)
        {
            var have = new HashSet<string>(claims.Where(c => c.Type == "scope").Select(c => c.Value));
            foreach (var kv in extras)
                foreach (var v in kv.Value)
                    if (have.Add($"{kv.Key}:{v}")) claims.Add(new Claim("scope", $"{kv.Key}:{v}"));
        }

        // least privilege for AI agents, whatever their role or extras say
        if (AgentRules.IsAgent(user))
            claims.RemoveAll(c => c.Type == "scope" && c.Value.Split(':', 2) is [var scope, var permission] && AgentRules.IsForbidden(scope, permission));

        var id = new ClaimsIdentity(
            claims,
            CookieAuthenticationDefaults.AuthenticationScheme,
            ClaimTypes.Name,
            ClaimTypes.Role);
        return new ClaimsPrincipal(id);
    }
}

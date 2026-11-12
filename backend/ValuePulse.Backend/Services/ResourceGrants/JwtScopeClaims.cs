using System.Security.Claims;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

public static class JwtScopeClaims
{
    public static bool HasScope(ClaimsPrincipal? user, string scopeKey, string permissionKey)
    {
        if (user?.Claims == null) return false;
        var expected = $"{scopeKey}:{permissionKey}";
        foreach (var c in user.Claims)
        {
            if (c.Type == "scope" && c.Value == expected)
                return true;
        }

        return false;
    }
}

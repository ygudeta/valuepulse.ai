using System.IdentityModel.Tokens.Jwt;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;

namespace ValuePulse.Backend.API.Utility
{
    /// <summary>Decodes JWT structure without validating the signature. Do not use for authorization; use JWT Bearer authentication instead.</summary>
    [Obsolete("Decode-only helpers are unsafe for access control. Use Microsoft.AspNetCore.Authentication.JwtBearer and validated claims.")]
    public static class JwtHelper
    {
        public static (IDictionary<string, object> Header, IDictionary<string, object> Payload, IEnumerable<(string Type, string Value)> Claims)? DecodeJwtFromHeader(HttpRequest request)
        {
            string authHeader = request.Headers["Authorization"];

            if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", System.StringComparison.OrdinalIgnoreCase))
            {
                string token = authHeader.Substring("Bearer ".Length).Trim();

                var handler = new JwtSecurityTokenHandler();
                var jwtToken = handler.ReadJwtToken(token);

                var header = jwtToken.Header;
                var payload = jwtToken.Payload;
                var claims = jwtToken.Claims.Select(c => (c.Type, c.Value));

                return (header, payload, claims);
            }

            return null; // Invalid or missing token
        }
    }

}

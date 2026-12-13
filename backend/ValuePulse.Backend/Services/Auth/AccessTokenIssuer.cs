using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Auth
{
    public sealed class AccessTokenIssuer : IAccessTokenIssuer
    {
        private readonly ApiJwtOptions _options;

        public AccessTokenIssuer(IOptions<ApiJwtOptions> options)
        {
            _options = options.Value;
        }

        public (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role) =>
            CreateAccessToken(user, role, Array.Empty<Claim>());

        public (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role, IEnumerable<Claim> extra)
        {
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
            var expires = DateTime.UtcNow.AddMinutes(_options.AccessTokenExpirationMinutes);
            var expiresIn = Math.Max(1, (int)(_options.AccessTokenExpirationMinutes * 60));

            var claims = new List<Claim>
            {
                new(JwtRegisteredClaimNames.Sub, user.Id.ToString(CultureInfo.InvariantCulture)),
                new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
                new("company_id", user.CompanyId.ToString(CultureInfo.InvariantCulture)),
                new("role_id", user.RoleId.ToString(CultureInfo.InvariantCulture)),
                new(ClaimTypes.Email, user.Email),
                new(ClaimTypes.Name, user.Name),
            };

            claims.AddRange(extra);
            if (string.Equals(user.Kind, "service", StringComparison.OrdinalIgnoreCase)) claims.Add(new Claim("principal_type", "service"));
            if (role != null)
            {
                claims.Add(new Claim("role_name", role.Name));
                if (role.Scopes is { Count: > 0 })
                {
                    foreach (var kv in role.Scopes)
                    {
                        foreach (var v in kv.Value)
                            if (!AgentRules.IsAgent(user) || !AgentRules.IsForbidden(kv.Key, v)) // least privilege for agents
                                claims.Add(new Claim("scope", $"{kv.Key}:{v}"));
                    }
                }
            }

            var token = new JwtSecurityToken(
                issuer: _options.Issuer,
                audience: _options.Audience,
                claims: claims,
                notBefore: DateTime.UtcNow.AddSeconds(-30),
                expires: expires,
                signingCredentials: creds);

            var jwt = new JwtSecurityTokenHandler().WriteToken(token);
            return (jwt, Math.Max(expiresIn, 1));
        }
    }
}

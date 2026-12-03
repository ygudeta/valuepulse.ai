using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Auth
{
    public interface IAccessTokenIssuer
    {
        (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role);

        /// <summary>A token with extra claims (e.g. the service principal's secret id, so revoking the secret ends it).</summary>
        (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role, IEnumerable<System.Security.Claims.Claim> extra);
    }
}

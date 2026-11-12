using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Auth
{
    public interface IAccessTokenIssuer
    {
        (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role);
    }
}

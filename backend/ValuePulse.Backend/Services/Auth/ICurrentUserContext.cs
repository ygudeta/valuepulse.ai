namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>Resolved from BFF cookie / JWT claims (<see cref="ApplicationSessionPrincipalFactory"/>).</summary>
public interface ICurrentUserContext
{
    long UserId { get; }
    long CompanyId { get; }
    long RoleId { get; }
}

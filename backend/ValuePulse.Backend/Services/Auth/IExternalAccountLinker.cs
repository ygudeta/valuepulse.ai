using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>Links an external IdP identity to <see cref="UserDB"/> / <see cref="UserExternalLoginDB"/> and returns the local user for session/JWT.</summary>
public interface IExternalAccountLinker
{
    Task<LinkedUserResult> LinkOrGetUserAsync(
        string provider,
        string providerKey,
        string email,
        string? name,
        string? picture,
        CancellationToken cancellationToken = default);
}

public sealed class LinkedUserResult
{
    public required UserDB User { get; init; }
    public RoleDB? Role { get; init; }
}

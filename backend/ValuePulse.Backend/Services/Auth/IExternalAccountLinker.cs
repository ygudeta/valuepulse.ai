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
        CancellationToken cancellationToken = default,
        IdpFacts? facts = null);
}

/// <summary>
/// What the identity provider says about the sign-in, used to decide whether an email may claim an account:
/// the Microsoft Entra tenant (tid), the Google Workspace domain (hd), and whether the provider verified the email.
/// </summary>
public sealed record IdpFacts(string? TenantId = null, string? GoogleDomain = null, bool? EmailVerified = null);

public sealed class LinkedUserResult
{
    public required UserDB User { get; init; }
    public RoleDB? Role { get; init; }
}

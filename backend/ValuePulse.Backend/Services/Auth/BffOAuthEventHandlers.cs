using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;

namespace ValuePulse.Backend.API.Services.Auth;

internal static class BffOAuthEventHandlers
{
    public static Task OnGoogleCreatingTicket(OAuthCreatingTicketContext context) =>
        FinishOAuthTicketAsync(context, remote: context.Principal!, AuthProviders.Google);

    public static Task OnGitHubCreatingTicket(OAuthCreatingTicketContext context) =>
        FinishGitHubTicketAsync(context);

    public static Task OnMicrosoftTokenValidated(TokenValidatedContext context) =>
        FinishOpenIdTicketAsync(context, context.Principal!, AuthProviders.Microsoft);

    public static Task OnMicrosoftMessageReceivedAsync(MessageReceivedContext context)
    {
        var diagnostics = context.HttpContext.RequestServices.GetService<IBffAuthDiagnostics>();
        diagnostics?.LogMicrosoftMessageReceived(context);
        return Task.CompletedTask;
    }

    public static async Task OnMicrosoftRemoteFailureAsync(RemoteFailureContext context)
    {
        var diagnostics = context.HttpContext.RequestServices.GetService<IBffAuthDiagnostics>();
        diagnostics?.LogMicrosoftRemoteFailure(context);
        context.Response.Redirect($"/auth-error?provider=microsoft&message={Uri.EscapeDataString(context.Failure?.Message ?? "Unknown error")}");
        await Task.CompletedTask;
    }

    public static async Task OnMicrosoftAccessDeniedAsync(AccessDeniedContext context)
    {
        var diagnostics = context.HttpContext.RequestServices.GetService<IBffAuthDiagnostics>();
        diagnostics?.LogMicrosoftAccessDenied(context);
        context.Response.Redirect("/auth-error?provider=microsoft&message=access_denied");
        await Task.CompletedTask;
    }

    public static Task OnGitHubRedirectToAuthorizationEndpointAsync(RedirectContext<OAuthOptions> context)
    {
        var diagnostics = context.HttpContext.RequestServices.GetService<IBffAuthDiagnostics>();
        diagnostics?.LogGitHubRedirectToAuthorizationEndpoint(context);
        return Task.CompletedTask;
    }

    public static async Task OnGitHubRemoteFailureAsync(RemoteFailureContext context)
    {
        var diagnostics = context.HttpContext.RequestServices.GetService<IBffAuthDiagnostics>();
        diagnostics?.LogGitHubRemoteFailure(context);
        context.Response.Redirect($"/auth-error?provider=github&message={Uri.EscapeDataString(context.Failure?.Message ?? "Unknown error")}");
        await Task.CompletedTask;
    }

    public static async Task OnGitHubAccessDeniedAsync(AccessDeniedContext context)
    {
        var diagnostics = context.HttpContext.RequestServices.GetService<IBffAuthDiagnostics>();
        diagnostics?.LogGitHubAccessDenied(context);
        context.Response.Redirect("/auth-error?provider=github&message=access_denied");
        await Task.CompletedTask;
    }

    private static async Task FinishGitHubTicketAsync(OAuthCreatingTicketContext context)
    {
        var diagnostics = context.HttpContext.RequestServices.GetService<IBffAuthDiagnostics>();
        diagnostics?.LogGitHubCreatingTicket(context);

        var accessToken = context.AccessToken;
        if (string.IsNullOrEmpty(accessToken))
        {
            context.Fail("GitHub access token was not available.");
            return;
        }

        var remote = context.Principal!;
        var id = remote.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(id))
        {
            context.Fail("GitHub did not return a user id.");
            return;
        }

        var email = remote.FindFirstValue(ClaimTypes.Email);
        if (string.IsNullOrEmpty(email))
            email = await ResolveGitHubPrimaryEmailAsync(context.HttpContext, accessToken, context.HttpContext.RequestAborted);

        if (string.IsNullOrEmpty(email))
        {
            context.Fail("GitHub did not expose a verified email. Ensure the app requests the user:email scope.");
            return;
        }

        var name = remote.FindFirstValue(ClaimTypes.Name);
        var picture = remote.FindFirstValue("urn:github:avatar") ?? remote.FindFirstValue("avatar_url");

        await FinishWithLinkerAsync(context, id, email, name, picture, AuthProviders.GitHub);
    }

    private static async Task<string?> ResolveGitHubPrimaryEmailAsync(HttpContext http, string accessToken, CancellationToken ct)
    {
        var factory = http.RequestServices.GetRequiredService<IHttpClientFactory>();
        var ghOpts = http.RequestServices.GetRequiredService<IOptions<GitHubAuthOptions>>().Value;
        var client = factory.CreateClient("github-auth");
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user/emails");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (!string.IsNullOrWhiteSpace(ghOpts.UserAgent))
            request.Headers.UserAgent.ParseAdd(ghOpts.UserAgent);

        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            return null;

        var json = await response.Content.ReadAsStringAsync(ct);
        var emails = JsonSerializer.Deserialize<List<GithubEmailRow>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (emails is null)
            return null;

        foreach (var e in emails.Where(e => e.Verified && e.Primary))
        {
            if (!string.IsNullOrEmpty(e.Email))
                return e.Email;
        }

        foreach (var e in emails.Where(e => e.Verified))
        {
            if (!string.IsNullOrEmpty(e.Email))
                return e.Email;
        }

        return null;
    }

    private static async Task FinishOAuthTicketAsync(OAuthCreatingTicketContext context, ClaimsPrincipal remote, string provider)
    {
        var providerKey = TryGetProviderKey(remote, provider);
        if (string.IsNullOrEmpty(providerKey))
        {
            context.Fail($"Could not read a stable id from {provider} claims.");
            return;
        }

        var email = TryGetEmail(remote, provider);
        if (string.IsNullOrEmpty(email))
        {
            context.Fail("A verified email is required to sign in.");
            return;
        }

        var name = remote.Identity?.Name
            ?? remote.FindFirstValue(ClaimTypes.Name)
            ?? remote.FindFirstValue("name");
        var picture = remote.FindFirstValue("picture")
            ?? remote.FindFirstValue("image")
            ?? remote.FindFirstValue("avatar_url");

        await FinishWithLinkerAsync(context, providerKey, email, name, picture, provider);
    }

    private static async Task FinishOpenIdTicketAsync(TokenValidatedContext context, ClaimsPrincipal remote, string provider)
    {
        var diagnostics = context.HttpContext.RequestServices.GetService<IBffAuthDiagnostics>();
        diagnostics?.LogMicrosoftTokenValidated(context);

        var providerKey = TryGetProviderKey(remote, provider);
        if (string.IsNullOrEmpty(providerKey))
        {
            context.Fail($"Could not read a stable id from {provider} claims.");
            return;
        }

        var email = TryGetEmail(remote, provider);
        if (string.IsNullOrEmpty(email))
        {
            context.Fail("A verified email is required to sign in.");
            return;
        }

        var name = remote.Identity?.Name
            ?? remote.FindFirstValue(ClaimTypes.Name)
            ?? remote.FindFirstValue("name");
        var picture = remote.FindFirstValue("picture");

        await FinishWithLinkerAsync(context, providerKey, email, name, picture, provider);
    }

    private static async Task FinishWithLinkerAsync(
        ResultContext<OAuthOptions> context,
        string providerKey,
        string email,
        string? name,
        string? picture,
        string provider)
    {
        try
        {
            var linker = context.HttpContext.RequestServices.GetRequiredService<IExternalAccountLinker>();
            var linked = await linker.LinkOrGetUserAsync(provider, providerKey, email, name, picture, context.HttpContext.RequestAborted);
            context.Principal = ApplicationSessionPrincipalFactory.Create(linked.User, linked.Role);
        }
        catch (UnauthorizedAccessException ex)
        {
            context.Fail(ex);
        }
        catch (InvalidOperationException ex)
        {
            context.Fail(ex);
        }
    }

    private static async Task FinishWithLinkerAsync(
        TokenValidatedContext context,
        string providerKey,
        string email,
        string? name,
        string? picture,
        string provider)
    {
        try
        {
            // Microsoft reports how the person signed in (amr); "mfa" means it already asked for a second factor
            var idpMfa = context.Principal?.Claims.Any(c =>
                (c.Type == "amr" || c.Type == "http://schemas.microsoft.com/claims/authnmethodsreferences") && c.Value == "mfa") == true;
            var linker = context.HttpContext.RequestServices.GetRequiredService<IExternalAccountLinker>();
            var linked = await linker.LinkOrGetUserAsync(provider, providerKey, email, name, picture, context.HttpContext.RequestAborted);
            context.Principal = ApplicationSessionPrincipalFactory.Create(linked.User, linked.Role);
            if (idpMfa && context.Principal.Identity is ClaimsIdentity mid)
                mid.AddClaim(new Claim(Mfa.MfaService.Claim, "idp:microsoft"));
        }
        catch (UnauthorizedAccessException ex)
        {
            context.Fail(ex);
        }
        catch (InvalidOperationException ex)
        {
            context.Fail(ex);
        }
    }

    private static string? TryGetProviderKey(ClaimsPrincipal remote, string provider)
    {
        return provider switch
        {
            AuthProviders.Google => remote.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? remote.FindFirstValue("sub"),
            AuthProviders.Microsoft => remote.FindFirstValue("http://schemas.microsoft.com/identity/claims/objectidentifier")
                ?? remote.FindFirstValue("oid")
                ?? remote.FindFirstValue(ClaimTypes.NameIdentifier),
            _ => remote.FindFirstValue(ClaimTypes.NameIdentifier) ?? remote.FindFirstValue("sub"),
        };
    }

    private static string? TryGetEmail(ClaimsPrincipal remote, string provider)
    {
        _ = provider;
        var email = remote.FindFirstValue(ClaimTypes.Email)
            ?? remote.FindFirstValue("email")
            ?? remote.FindFirstValue(ClaimTypes.Upn);
        if (!string.IsNullOrEmpty(email) && email.Contains('@', StringComparison.Ordinal))
            return email;

        var preferred = remote.FindFirstValue("preferred_username");
        if (!string.IsNullOrEmpty(preferred) && preferred.Contains('@', StringComparison.Ordinal))
            return preferred;

        return null;
    }

    private sealed record GithubEmailRow(string? Email, bool Primary, bool Verified);
}

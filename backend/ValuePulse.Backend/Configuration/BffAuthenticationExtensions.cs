using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Configuration;

    public static class BffAuthenticationExtensions
    {
        /// <summary>HttpContext item set when a session is refused because its person is deactivated (the 401 then says so).</summary>
        public const string AccountDeactivatedItem = "vp.account_deactivated";
        /// <summary>
        /// Short-lived marker cookie set when a deactivated person's session is ended. The session cookie is deleted on
        /// the first refused request, which may be a background call (hub, poll) the app never reads; every later 401
        /// (the app-start /users/me after a reload) still says "account_deactivated" while this marker lives.
        /// </summary>
        public const string AccountDeactivatedCookie = "vp.deactivated";

        public static IServiceCollection AddValuePulseBffAuthentication(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<BffAuthenticationOptions>(configuration.GetSection(BffAuthenticationOptions.SectionName));
            services.TryAddSingleton<IBffReturnUrlValidator, BffReturnUrlValidator>();
            services.TryAddScoped<IExternalAccountLinker, ExternalAccountLinker>();

            services.AddSingleton<IValidateOptions<ApiJwtOptions>, ApiJwtOptionsValidator>();
            services.AddOptions<ApiJwtOptions>().Bind(configuration.GetSection(ApiJwtOptions.SectionName)).ValidateOnStart();

            services.AddSingleton<IBffAuthDiagnostics, BffAuthDiagnostics>();

        var bff = configuration.GetSection(BffAuthenticationOptions.SectionName).Get<BffAuthenticationOptions>() ?? new();

        var authenticationBuilder = services.AddAuthentication(options =>
        {
            options.DefaultScheme = ValuePulseAuthSchemes.CookieOrBearer;
            options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = ValuePulseAuthSchemes.CookieOrBearer;
        })
        .AddPolicyScheme(ValuePulseAuthSchemes.CookieOrBearer, "Cookie or Bearer", options =>
        {
            options.ForwardDefaultSelector = context =>
            {
                var auth = context.Request.Headers.Authorization.ToString();
                if (!string.IsNullOrEmpty(auth) &&
                    auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    return JwtBearerDefaults.AuthenticationScheme;
                // browsers can't put headers on a WebSocket: token clients send ?access_token= to the hubs, which the
                // JwtBearer handler reads (OnMessageReceived); without this they fell to cookies and got 401
                var path = context.Request.Path;
                if (!string.IsNullOrEmpty(context.Request.Query["access_token"]) &&
                    (path.StartsWithSegments("/hub") || path.StartsWithSegments("/hubs")))
                    return JwtBearerDefaults.AuthenticationScheme;
                return CookieAuthenticationDefaults.AuthenticationScheme;
            };
        })
        .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, cookie =>
        {
            var c = bff.Cookie;
            cookie.Cookie.Name = c.CookieName;
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            cookie.Cookie.SameSite = SameSiteMode.Lax;
            cookie.ExpireTimeSpan = TimeSpan.FromMinutes(Math.Max(1, c.ExpireMinutes));
            cookie.SlidingExpiration = true;
            // API-first backend: never redirect unauthenticated requests to a login page (SPA/clients expect 401).
            // OAuth/BFF flows use Challenge(...) to external IdPs or /bff/login — they do not rely on this redirect.
            cookie.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                // a session refused because the person was deactivated: say so, so the sign-in page can explain it
                // instead of silently showing the login buttons again
                if (context.HttpContext.Items.ContainsKey(AccountDeactivatedItem) || context.Request.Cookies.ContainsKey(AccountDeactivatedCookie))
                    return context.Response.WriteAsJsonAsync(new { code = "account_deactivated", message = "Your account is deactivated. Ask your administrator to reactivate it." });
                return Task.CompletedTask;
            };
            cookie.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
            // Role and status changes reach signed-in people within a minute: the session's scopes are rebuilt from the
            // user and role (they used to be fixed at sign-in, so new or removed permissions waited for the next login).
            cookie.Events.OnValidatePrincipal = async context =>
            {
                const string Key = ".vp.claims_at";
                var now = DateTimeOffset.UtcNow;
                var idText = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                if (!long.TryParse(idText, out var userId)) return;
                // re-read at most once a minute, but at once when an admin changed this person since (deactivation,
                // role or permission change): a deactivated person's open session used to keep working for ~50 s
                if (context.Properties.Items.TryGetValue(Key, out var at) && DateTimeOffset.TryParse(at, out var last) && now - last < TimeSpan.FromSeconds(60)
                    && !CurrentPrincipalCache.ChangedSince(userId, last))
                    return;
                var db = context.HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
                if (user == null || !string.Equals(user.Status, "active", StringComparison.OrdinalIgnoreCase))
                {
                    if (user != null)
                    {
                        context.HttpContext.Items[AccountDeactivatedItem] = true;
                        context.Response.Cookies.Append(AccountDeactivatedCookie, "1", new CookieOptions
                        {
                            HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = context.Request.IsHttps, MaxAge = TimeSpan.FromMinutes(10),
                        });
                    }
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }
                // an active session again (reactivated and signed in): a later 401 must not claim deactivation
                if (context.Request.Cookies.ContainsKey(AccountDeactivatedCookie)) context.Response.Cookies.Delete(AccountDeactivatedCookie);
                var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId);
                var extras = await ValuePulse.Backend.API.Services.ResourceGrants.UserPermissionExtrasService.LiveScopesAsync(context.HttpContext.RequestServices, user.Id);
                var rebuilt = ValuePulse.Backend.API.Services.Auth.ApplicationSessionPrincipalFactory.Create(user, role, extras);
                // keep what the sign-in established: the second-factor mark (the MFA gate checks it is still current) and
                // how the person signed in (vp_idp*)
                if (rebuilt.Identity is System.Security.Claims.ClaimsIdentity rid && context.Principal != null)
                    foreach (var c in context.Principal.Claims.Where(c => c.Type.StartsWith("vp_", StringComparison.Ordinal)).ToList())
                        rid.AddClaim(new System.Security.Claims.Claim(c.Type, c.Value));
                context.ReplacePrincipal(rebuilt);
                context.Properties.Items[Key] = now.ToString("O");
                context.ShouldRenew = true;
            };
        });

        if (!string.IsNullOrWhiteSpace(bff.Google.ClientId))
        {
            authenticationBuilder.AddGoogle(GoogleDefaults.AuthenticationScheme, google =>
            {
                google.ClientId = bff.Google.ClientId;
                google.ClientSecret = bff.Google.ClientSecret;
                google.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                google.CallbackPath = "/signin-google";
                google.SaveTokens = false;
                // Workspace domain and email verification decide whether a sign-in may join or claim an account
                google.ClaimActions.MapJsonKey("hd", "hd");
                google.ClaimActions.MapJsonKey("email_verified", "email_verified");
                google.ClaimActions.MapJsonKey("verified_email", "verified_email");
                google.Events.OnCreatingTicket = BffOAuthEventHandlers.OnGoogleCreatingTicket;
            });
        }

        if (!string.IsNullOrWhiteSpace(bff.Microsoft.ClientId))
        {
            authenticationBuilder.AddOpenIdConnect(ValuePulseAuthSchemes.Microsoft, oidc =>
            {
                var tenant = string.IsNullOrWhiteSpace(bff.Microsoft.TenantId)
                    ? "common"
                    : bff.Microsoft.TenantId.Trim();
                oidc.Authority = $"https://login.microsoftonline.com/{tenant}/v2.0";
                oidc.ClientId = bff.Microsoft.ClientId;
                oidc.ClientSecret = bff.Microsoft.ClientSecret;
                oidc.GetClaimsFromUserInfoEndpoint = true;
                oidc.ResponseType = OpenIdConnectResponseType.Code;
                oidc.CallbackPath = "/signin-microsoft";
                oidc.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                oidc.SaveTokens = false;
                oidc.Scope.Add("openid");
                oidc.Scope.Add("profile");
                oidc.Scope.Add("email");
                // Multi-tenant ("organizations"/"common"): the discovery document reports a templated
                // issuer (.../{tenantid}/v2.0), so the default literal-equality issuer check fails (IDX10205).
                // Validate the issuer against the token's own tenant instead — accepts any Entra tenant while
                // ensuring the issuer and tid claim agree. Tighten to an allowlist in ValidateAadIssuer if needed.
                oidc.TokenValidationParameters.IssuerValidator = ValidateAadIssuer;
                oidc.Events.OnMessageReceived = context => BffOAuthEventHandlers.OnMicrosoftMessageReceivedAsync(context);
                oidc.Events.OnTokenValidated = BffOAuthEventHandlers.OnMicrosoftTokenValidated;
                oidc.Events.OnRemoteFailure = context => BffOAuthEventHandlers.OnMicrosoftRemoteFailureAsync(context);
                oidc.Events.OnAccessDenied = context => BffOAuthEventHandlers.OnMicrosoftAccessDeniedAsync(context);
            });
            services.PostConfigure<OpenIdConnectOptions>(ValuePulseAuthSchemes.Microsoft, options =>
            {
                options.CorrelationCookie.SameSite = SameSiteMode.None;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
                options.CorrelationCookie.HttpOnly = true;
            });
        }

        var gitHub = bff.UseProductionGitHub ? bff.GitHubProduction : bff.GitHub;
        if (!string.IsNullOrWhiteSpace(gitHub.ClientId))
        {
            authenticationBuilder.AddOAuth(ValuePulseAuthSchemes.GitHub, options =>
            {
                options.ClientId = gitHub.ClientId;
                options.ClientSecret = gitHub.ClientSecret;
                options.AuthorizationEndpoint = "https://github.com/login/oauth/authorize";
                options.TokenEndpoint = "https://github.com/login/oauth/access_token";
                options.UserInformationEndpoint = "https://api.github.com/user";
                options.CallbackPath = "/signin-github";
                options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.SaveTokens = true;
                options.Scope.Add("read:user");
                options.Scope.Add("user:email");
                options.ClaimActions.MapJsonKey(ClaimTypes.NameIdentifier, "id");
                options.ClaimActions.MapJsonKey(ClaimTypes.Name, "login");
                options.ClaimActions.MapJsonKey(ClaimTypes.Email, "email");
                options.ClaimActions.MapJsonKey("avatar_url", "avatar_url");
                options.CorrelationCookie.SameSite = SameSiteMode.None;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
                options.CorrelationCookie.HttpOnly = true;
                options.Events.OnRedirectToAuthorizationEndpoint = context => BffOAuthEventHandlers.OnGitHubRedirectToAuthorizationEndpointAsync(context);
                options.Events.OnCreatingTicket = BffOAuthEventHandlers.OnGitHubCreatingTicket;
                options.Events.OnRemoteFailure = context => BffOAuthEventHandlers.OnGitHubRemoteFailureAsync(context);
                options.Events.OnAccessDenied = context => BffOAuthEventHandlers.OnGitHubAccessDeniedAsync(context);
            });
        }

        authenticationBuilder.AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, _ => { });

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<ApiJwtOptions>>((options, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(2),
                    NameClaimType = System.Security.Claims.ClaimTypes.NameIdentifier,
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"];
                        var path = context.HttpContext.Request.Path;
                        if (!string.IsNullOrEmpty(accessToken) &&
                            (path.StartsWithSegments("/hub") || path.StartsWithSegments("/hubs")))
                            context.Token = accessToken;
                        return Task.CompletedTask;
                    },
                    // A token's permissions follow the person's current role and status (cached 30 s): a role change or
                    // deactivation applies within half a minute instead of when the token expires (up to an hour).
                    OnTokenValidated = async context =>
                    {
                        var idText = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                                     ?? context.Principal?.FindFirst("sub")?.Value;
                        if (!long.TryParse(idText, out var userId)) return;
                        // an integration's token lives only as long as the secret it was issued with (revoking it ends the token)
                        var secretId = context.Principal?.FindFirst(ValuePulse.Backend.API.Services.Auth.ServicePrincipalService.SecretClaim)?.Value;
                        if (secretId != null)
                        {
                            var sp = context.HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Auth.ServicePrincipalService>();
                            if (!await sp.SecretStillValidAsync(secretId, userId)) { context.Fail("This integration's secret was revoked or expired."); return; }
                        }
                        var principal = await CurrentPrincipalCache.GetAsync(userId, context.HttpContext.RequestServices);
                        if (principal == null) { context.Fail("This account is no longer active."); return; }
                        if (secretId != null && principal.Identity is System.Security.Claims.ClaimsIdentity pid && pid.FindFirst(ValuePulse.Backend.API.Services.Auth.ServicePrincipalService.SecretClaim) == null)
                        {
                            // the cached principal is shared across requests: give this request its own copy with the secret id
                            var copy = principal.Clone();
                            ((System.Security.Claims.ClaimsIdentity)copy.Identity!).AddClaim(new System.Security.Claims.Claim(ValuePulse.Backend.API.Services.Auth.ServicePrincipalService.SecretClaim, secretId));
                            principal = copy;
                        }
                        context.Principal = principal;
                    },
                };
            });

        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-XSRF-TOKEN";
            options.Cookie.Name = "ValuePulse.AntiForgery";
            // the SPA gets the request token from GET /bff/antiforgery (JSON) and sends it in X-XSRF-TOKEN; this cookie
            // holds only the paired cookie token, which script never needs to read
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });

        return services;
    }

    /// <summary>
    /// Issuer validator for a multi-tenant Entra app. The OIDC metadata issuer is templated
    /// (<c>https://login.microsoftonline.com/{tenantid}/v2.0</c>), so the built-in equality check
    /// cannot match a concrete issuer. Accept any Entra tenant, but require the issuer to name the
    /// same tenant as the token's <c>tid</c> claim. To restrict to specific customer tenants, add an
    /// allowlist check on <c>tid</c> here.
    /// </summary>
    private static string ValidateAadIssuer(string issuer, SecurityToken securityToken, TokenValidationParameters parameters)
    {
        var tid = GetTenantId(securityToken);
        if (string.IsNullOrWhiteSpace(tid))
            throw new SecurityTokenInvalidIssuerException("Token is missing the 'tid' (tenant id) claim.");

        var expected = $"https://login.microsoftonline.com/{tid}/v2.0";
        if (!string.Equals(issuer, expected, StringComparison.OrdinalIgnoreCase))
            throw new SecurityTokenInvalidIssuerException(
                $"Issuer '{issuer}' does not match the token tenant '{tid}'.");

        return issuer;
    }

    private static string? GetTenantId(SecurityToken securityToken) => securityToken switch
    {
        Microsoft.IdentityModel.JsonWebTokens.JsonWebToken jwt
            when jwt.TryGetPayloadValue<string>("tid", out var tid) => tid,
        System.IdentityModel.Tokens.Jwt.JwtSecurityToken legacy =>
            legacy.Claims.FirstOrDefault(c => c.Type == "tid")?.Value,
        _ => null,
    };
}

/// <summary>The signed-in person as they are now (user + role from the database), for bearer tokens; 30-second cache.</summary>
public static class CurrentPrincipalCache
{
    // an agent paused because its responsible person was stopped loses its cached permissions at once
    static CurrentPrincipalCache() => ValuePulse.Backend.Repository.AppDbContext.AgentPaused += Invalidate;

    /// <summary>A change to the person's permissions applies on their next request, not after the cache expires.</summary>
    public static void Invalidate(long userId)
    {
        Cache.TryRemove(userId, out _);
        Changed[userId] = DateTimeOffset.UtcNow;
    }
    /// <summary>A team change can touch many people at once.</summary>
    public static void InvalidateAll()
    {
        Cache.Clear();
        AllChangedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Whether this person was changed (status, role, permissions) after <paramref name="since"/>: cookie sessions
    /// re-read the person at once instead of waiting out their one-minute refresh. In-process only, like the cache.
    /// </summary>
    public static bool ChangedSince(long userId, DateTimeOffset since) =>
        AllChangedAt > since || (Changed.TryGetValue(userId, out var at) && at > since);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTimeOffset> Changed = new();
    private static DateTimeOffset AllChangedAt = DateTimeOffset.MinValue;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (System.Security.Claims.ClaimsPrincipal? Principal, DateTime At)> Cache = new();
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    public static async Task<System.Security.Claims.ClaimsPrincipal?> GetAsync(long userId, IServiceProvider services)
    {
        if (Cache.TryGetValue(userId, out var hit) && DateTime.UtcNow - hit.At < Ttl) return hit.Principal;
        var db = services.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        System.Security.Claims.ClaimsPrincipal? principal = null;
        if (user != null && string.Equals(user.Status, "active", StringComparison.OrdinalIgnoreCase)
            && !await ValuePulse.Backend.API.Services.Auth.AgentRules.LacksResponsibleAsync(db, user))
        {
            var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId && r.CompanyId == user.CompanyId);
            var extras = await ValuePulse.Backend.API.Services.ResourceGrants.UserPermissionExtrasService.LiveScopesAsync(services, user.Id);
            principal = ValuePulse.Backend.API.Services.Auth.ApplicationSessionPrincipalFactory.Create(user, role, extras);
        }
        Cache[userId] = (principal, DateTime.UtcNow);
        return principal;
    }
}

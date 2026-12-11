using System.Collections.Frozen;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Security;

/// <summary>
/// Cross-site request forgery defence by Origin checking (OWASP "verifying origin with standard headers").
/// A browser attaches the sign-in cookie to requests a foreign page triggers; this refuses those that could change
/// something: POST/PUT/PATCH/DELETE and hub (WebSocket) connections that carry the session cookie must come from an
/// allowed origin (Cors:PlatformOrigins, this API's own origin, Cors:EmailOrigins for /api/Email, and localhost in
/// Development). Requests with a bearer token or without the session cookie can't ride on someone's session and pass.
/// </summary>
public sealed class OriginGateMiddleware
{
    private readonly RequestDelegate _next;
    private readonly OriginGateOptions _gate;
    private readonly FrozenSet<string> _platformOrigins;
    private readonly FrozenSet<string> _emailOrigins;
    private readonly bool _allowLoopback;
    private readonly string _cookieName;
    private readonly ILogger<OriginGateMiddleware> _log;

    public OriginGateMiddleware(
        RequestDelegate next,
        IOptions<OriginGateOptions> gateOptions,
        IOptions<AppCorsOptions> corsOptions,
        IOptionsMonitor<CookieAuthenticationOptions> cookieOptions,
        IHostEnvironment env,
        ILogger<OriginGateMiddleware> log)
    {
        _next = next;
        _gate = gateOptions.Value;
        var cors = corsOptions.Value;
        var platform = cors.PlatformOrigins is { Length: > 0 } ? cors.PlatformOrigins : cors.AllowedOrigins ?? [];
        _platformOrigins = ToOriginSet(platform);
        _emailOrigins = ToOriginSet(cors.EmailOrigins ?? []);
        _allowLoopback = env.IsDevelopment();
        _cookieName = cookieOptions.Get(CookieAuthenticationDefaults.AuthenticationScheme).Cookie.Name ?? ".AspNetCore.Cookies";
        _log = log;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_gate.Enabled || !NeedsCheck(context))
        {
            await _next(context);
            return;
        }

        var origin = RequestOrigin(context);
        if (Allowed(context, origin))
        {
            await _next(context);
            return;
        }

        _log.LogWarning("Origin gate refused {Method} {Path} from origin {Origin}", LogSafe.Clean(context.Request.Method), LogSafe.Clean(context.Request.Path), origin ?? "(none)");
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { code = "origin_not_allowed", message = "This request came from a site that isn't allowed to act on your ValuePulse session." });
    }

    private bool NeedsCheck(HttpContext context)
    {
        var req = context.Request;
        var method = req.Method;
        var changes = !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method));
        var socket = context.WebSockets.IsWebSocketRequest;
        if (!changes && !socket) return false;
        if (req.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        if (!req.Cookies.Keys.Any(k => k.StartsWith(_cookieName, StringComparison.Ordinal))) return false; // chunked cookies: name, nameC1…
        var path = req.Path.Value ?? "";
        return !_gate.ExemptPathPrefixes.Any(p => p.Length > 0 && path.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The Origin header, or the origin of the Referer when a browser left Origin out.</summary>
    private static string? RequestOrigin(HttpContext context)
    {
        var origin = NormalizeOrigin(context.Request.Headers.Origin.ToString());
        if (origin.Length > 0 && origin != "null") return origin;
        var referer = context.Request.Headers.Referer.ToString();
        return Uri.TryCreate(referer, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Authority}".ToLowerInvariant() : null;
    }

    private bool Allowed(HttpContext context, string? origin)
    {
        if (string.IsNullOrEmpty(origin)) return false;
        if (_platformOrigins.Contains(origin)) return true;
        if (_allowLoopback && CorsLoopback.IsLoopbackHttpOrigin(origin)) return true;
        var self = $"{context.Request.Scheme}://{context.Request.Host}".ToLowerInvariant();
        if (string.Equals(origin, self, StringComparison.OrdinalIgnoreCase)) return true;
        return context.Request.Path.StartsWithSegments("/api/Email", StringComparison.OrdinalIgnoreCase) && _emailOrigins.Contains(origin);
    }

    private static FrozenSet<string> ToOriginSet(IEnumerable<string> origins) =>
        origins.Select(NormalizeOrigin).Where(o => o.Length > 0).ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static string NormalizeOrigin(string? origin) =>
        string.IsNullOrWhiteSpace(origin) ? string.Empty : origin.Trim().TrimEnd('/').ToLowerInvariant();
}

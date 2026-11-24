using System.Collections.Frozen;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;

namespace ValuePulse.Backend.API.Security;

public sealed class OriginGateMiddleware
{
    private readonly RequestDelegate _next;
    private readonly OriginGateOptions _gate;
    private readonly FrozenSet<string> _platformOrigins;
    private readonly FrozenSet<string> _emailOrigins;

    public OriginGateMiddleware(
        RequestDelegate next,
        IOptions<OriginGateOptions> gateOptions,
        IOptions<AppCorsOptions> corsOptions)
    {
        _next = next;
        _gate = gateOptions.Value;
        var cors = corsOptions.Value;
        var platform = cors.PlatformOrigins is { Length: > 0 }
            ? cors.PlatformOrigins
            : cors.AllowedOrigins ?? [];
        _platformOrigins = ToOriginSet(platform);
        _emailOrigins = ToOriginSet(cors.EmailOrigins ?? []);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_gate.Enabled)
        {
            await _next(context);
            return;
        }

        if (HttpMethods.IsOptions(context.Request.Method))
        {
            await _next(context);
            return;
        }

        var path = context.Request.Path;
        var pathStr = path.Value ?? string.Empty;
        if (IsExempt(pathStr))
        {
            await _next(context);
            return;
        }

        var originRaw = context.Request.Headers.Origin.ToString();
        var origin = NormalizeOrigin(originRaw);
        if (string.IsNullOrEmpty(origin))
        {
            await DenyAsync(context);
            return;
        }

        if (CorsLoopback.IsLoopbackHttpOrigin(origin))
        {
            await _next(context);
            return;
        }

        if (IsEmailSubmissionPath(path))
        {
            if (_platformOrigins.Contains(origin) || _emailOrigins.Contains(origin))
            {
                await _next(context);
                return;
            }

            await DenyAsync(context);
            return;
        }

        if (_platformOrigins.Contains(origin))
        {
            await _next(context);
            return;
        }

        await DenyAsync(context);
    }

    private bool IsExempt(string path)
    {
        foreach (var prefix in _gate.ExemptPathPrefixes)
        {
            if (prefix.Length == 0)
                continue;
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsEmailSubmissionPath(PathString path) =>
        path.StartsWithSegments("/api/Email", StringComparison.OrdinalIgnoreCase);

    private static Task DenyAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "text/plain";
        return context.Response.WriteAsync("Forbidden: origin not allowed.");
    }

    private static FrozenSet<string> ToOriginSet(IEnumerable<string> origins)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in origins)
        {
            var n = NormalizeOrigin(o);
            if (n.Length > 0)
                set.Add(n);
        }

        return set.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Trim and strip trailing slashes; aligned with default CORS policy allowlist normalization.</summary>
    private static string NormalizeOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
            return string.Empty;
        return origin.Trim().TrimEnd('/');
    }
}

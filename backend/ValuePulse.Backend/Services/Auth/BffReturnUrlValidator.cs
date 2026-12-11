using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;

namespace ValuePulse.Backend.API.Services.Auth;

public interface IBffReturnUrlValidator
{
    /// <summary>Returns a safe absolute URL for post-login redirect, or null if none could be resolved.</summary>
    string? GetSafeReturnUrl(string? returnUrl);

    /// <summary>
    /// True when the URL may be redirected to as is: a local path (<c>/x</c>, not <c>//host</c> or <c>/\host</c>) or an
    /// absolute http(s) URL on an allowlisted host (platform origins, <c>AllowedReturnUrlHosts</c>, loopback).
    /// </summary>
    bool IsAllowed(string? url);
}

public sealed class BffReturnUrlValidator : IBffReturnUrlValidator
{
    private readonly BffAuthenticationOptions _bff;
    private readonly AppCorsOptions _cors;

    public BffReturnUrlValidator(IOptions<BffAuthenticationOptions> bff, IOptions<AppCorsOptions> cors)
    {
        _bff = bff.Value;
        _cors = cors.Value;
    }

    public string? GetSafeReturnUrl(string? returnUrl)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && TryValidate(returnUrl.Trim(), out var safe))
            return safe;

        if (!string.IsNullOrWhiteSpace(_bff.DefaultReturnUrl) &&
            TryValidate(_bff.DefaultReturnUrl.Trim(), out var def))
            return def;

        var platform = _cors.PlatformOrigins is { Length: > 0 }
            ? _cors.PlatformOrigins
            : _cors.AllowedOrigins;
        if (platform is { Length: > 0 })
        {
            foreach (var origin in platform)
            {
                if (Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var u))
                    return u.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/";
            }
        }

        return null;
    }

    public bool IsAllowed(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var u = url.Trim();
        // a path on this site; "//evil.com" and "/\\evil.com" are protocol-relative URLs to another host in browsers
        if (u.StartsWith('/'))
            return u.Length == 1 || (u[1] != '/' && u[1] != '\\');
        return TryValidate(u, out _);
    }

    private bool TryValidate(string candidate, out string absoluteUrl)
    {
        absoluteUrl = string.Empty;

        if (candidate.StartsWith("//", StringComparison.Ordinal))
            return false;

        if (candidate.StartsWith('/'))
        {
            if (candidate.Length > 1 && candidate[1] == '/')
                return false;
            if (!PathPrefixAllowed(candidate))
                return false;

            var baseUrl = FirstAllowedOriginBase();
            if (baseUrl is null)
                return false;
            absoluteUrl = baseUrl.TrimEnd('/') + candidate;
            return true;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        var host = uri.IdnHost;
        var port = uri.IsDefaultPort ? null : (int?)uri.Port;
        var hostPort = port is null ? host : $"{host}:{port}";

        if (!HostAllowed(hostPort) && !HostAllowed(host))
            return false;
        if (!PathPrefixAllowed(uri.AbsolutePath))
            return false;

        absoluteUrl = uri.GetLeftPart(UriPartial.Path);
        if (!string.IsNullOrEmpty(uri.Query))
            absoluteUrl += uri.Query;
        return true;
    }

    private string? FirstAllowedOriginBase()
    {
        foreach (var origin in EnumerateOrigins())
        {
            if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                return uri.GetLeftPart(UriPartial.Authority);
        }
        return null;
    }

    private bool HostAllowed(string hostOrHostPort)
    {
        if (IsLoopbackAuthorityCandidate(hostOrHostPort))
            return true;

        foreach (var h in AllowedHosts())
        {
            if (string.Equals(h, hostOrHostPort, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Allow <c>localhost</c> / loopback with any port for BFF return URLs (matches CORS any-port loopback).</summary>
    private static bool IsLoopbackAuthorityCandidate(string hostOrHostPort)
    {
        var t = hostOrHostPort.Trim();
        if (t.Length == 0)
            return false;
        foreach (var prefix in new[] { "http://", "https://" })
        {
            if (!Uri.TryCreate(prefix + t, UriKind.Absolute, out var uri))
                continue;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                continue;
            var origin = $"{uri.Scheme}://{uri.Authority}";
            if (CorsLoopback.IsLoopbackHttpOrigin(origin))
                return true;
        }

        return false;
    }

    private IEnumerable<string> AllowedHosts()
    {
        foreach (var h in _bff.AllowedReturnUrlHosts)
        {
            if (!string.IsNullOrWhiteSpace(h))
                yield return h.Trim();
        }

        foreach (var origin in EnumerateOrigins())
        {
            if (Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var uri))
            {
                var host = uri.IdnHost;
                if (uri.IsDefaultPort)
                    yield return host;
                else
                    yield return $"{host}:{uri.Port}";
            }
        }
    }

    private IEnumerable<string> EnumerateOrigins()
    {
        if (_cors.PlatformOrigins is { Length: > 0 })
        {
            foreach (var o in _cors.PlatformOrigins)
            {
                if (!string.IsNullOrWhiteSpace(o))
                    yield return o.Trim();
            }
        }
        else if (_cors.AllowedOrigins is { Length: > 0 })
        {
            foreach (var o in _cors.AllowedOrigins)
            {
                if (!string.IsNullOrWhiteSpace(o))
                    yield return o.Trim();
            }
        }
    }

    private bool PathPrefixAllowed(string absolutePath)
    {
        var prefixes = _bff.AllowedReturnUrlPathPrefixes;
        if (prefixes is not { Length: > 0 })
            return true;
        foreach (var p in prefixes)
        {
            if (string.IsNullOrEmpty(p))
                continue;
            var prefix = p.StartsWith('/') ? p : "/" + p;
            if (absolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}

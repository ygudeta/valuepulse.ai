using System.Net;

namespace ValuePulse.Backend.API.Configuration;

/// <summary>Detects browser <c>Origin</c> values that target the local machine on any port (dev / local tooling).</summary>
public static class CorsLoopback
{
    /// <summary>True for <c>http://</c> or <c>https://</c> origins whose host is <c>localhost</c> or a loopback IP (e.g. <c>127.0.0.1</c>, <c>::1</c>).</summary>
    public static bool IsLoopbackHttpOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
            return false;
        if (!Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        return IsLoopbackUriHost(uri);
    }

    private static bool IsLoopbackUriHost(Uri uri)
    {
        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        var host = uri.Host;
        if (host.StartsWith('[') && host.EndsWith(']'))
            host = host[1..^1];

        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }
}

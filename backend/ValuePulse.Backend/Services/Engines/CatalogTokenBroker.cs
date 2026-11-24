using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Engines;

/// <summary>
/// Mints short-lived Iceberg REST catalog tokens from a ValuePulse connection's own credentials:
/// <list type="bullet">
/// <item>Databricks (Unity Catalog): the connection's personal access token, used as the bearer token.</item>
/// <item>Snowflake (Horizon): key-pair JWT exchanged at /polaris/api/catalog/v1/oauth/tokens for a 1-hour token scoped to the connection's role.</item>
/// <item>BigQuery (BigLake metastore): service-account OAuth access token (cloud-platform scope).</item>
/// </list>
/// Tokens are cached until five minutes before they expire.
/// </summary>
public sealed class CatalogTokenBroker
{
    private static readonly Dictionary<string, (string Token, DateTime Until)> Cache = new();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly IHttpClientFactory _http;

    public CatalogTokenBroker(IHttpClientFactory http) => _http = http;

    public static string KindFor(string? platform) => (platform ?? "").ToLowerInvariant() switch
    {
        "databricks" => "unity",
        "snowflake" => "snowflake-horizon",
        "bigquery" or "gcs" => "biglake",
        _ => throw new EngineException(400, $"{platform} connections have no Iceberg REST catalog ValuePulse can use (Databricks, Snowflake and BigQuery do)."),
    };

    public static string DefaultUri(string kind, ConnectionDB c) => kind switch
    {
        "unity" => $"https://{Host(c.Resource?.Host)}/api/2.1/unity-catalog/iceberg-rest",
        "snowflake-horizon" => $"https://{(c.Resource?.Account ?? "").ToLowerInvariant()}.snowflakecomputing.com/polaris/api/catalog",
        "biglake" => "https://biglake.googleapis.com/iceberg/v1/restcatalog",
        _ => "",
    };

    private static string Host(string? h) => (h ?? "").Replace("https://", "").Replace("http://", "").TrimEnd('/');

    public async Task<string> TokenAsync(string kind, ConnectionDB c, CancellationToken ct)
    {
        var key = $"{kind}:{c.Id}";
        await Gate.WaitAsync(ct);
        try
        {
            if (Cache.TryGetValue(key, out var hit) && hit.Until > DateTime.UtcNow.AddMinutes(5)) return hit.Token;
            var (token, until) = kind switch
            {
                "unity" => (c.Auth?.Credentials?.Password ?? throw new EngineException(400, $"Connection {c.Name} has no access token."), DateTime.UtcNow.AddHours(12)),
                "snowflake-horizon" => await SnowflakeAsync(c, ct),
                "biglake" => await GoogleAsync(c, ct),
                _ => throw new EngineException(400, $"Unknown catalog kind '{kind}'."),
            };
            Cache[key] = (token, until);
            return token;
        }
        finally
        {
            Gate.Release();
        }
    }

    // ------------------------------------------------------------------ Snowflake key-pair → Horizon token

    private async Task<(string, DateTime)> SnowflakeAsync(ConnectionDB c, CancellationToken ct)
    {
        var account = (c.Resource?.Account ?? "").ToUpperInvariant();
        var user = (c.Auth?.Credentials?.Username ?? "").ToUpperInvariant();
        var pem = Extra(c, "privateKey") ?? throw new EngineException(400, $"Snowflake connection {c.Name} has no private key (key-pair auth is needed for Horizon).");
        var role = c.Resource?.Role ?? "PUBLIC";
        var jwt = SnowflakeJwt(account, user, pem);
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["scope"] = $"session:role:{role}",
            ["client_secret"] = jwt,
        });
        var uri = DefaultUri("snowflake-horizon", c) + "/v1/oauth/tokens";
        using var resp = await _http.CreateClient().PostAsync(uri, form, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new EngineException(502, $"Snowflake Horizon refused the token request: {Trim(body)}");
        using var doc = JsonDocument.Parse(body);
        var token = doc.RootElement.GetProperty("access_token").GetString()!;
        var secs = doc.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
        return (token, DateTime.UtcNow.AddSeconds(secs));
    }

    /// <summary>Snowflake key-pair JWT: iss = ACCOUNT.USER.SHA256:&lt;public key fingerprint&gt;, sub = ACCOUNT.USER, 1 hour.</summary>
    public static string SnowflakeJwt(string account, string user, string pem)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(pem.Replace("\\n", "\n"));
        var fp = "SHA256:" + Convert.ToBase64String(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo()));
        var acct = account.Contains('.') ? account.Split('.')[0] : account;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var header = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var payload = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["iss"] = $"{acct}.{user}.{fp}", ["sub"] = $"{acct}.{user}", ["iat"] = now, ["exp"] = now + 3540,
        }));
        var sig = rsa.SignData(Encoding.ASCII.GetBytes($"{header}.{payload}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{header}.{payload}.{B64(sig)}";
    }

    // ------------------------------------------------------------------ Google service account → access token

    private static async Task<(string, DateTime)> GoogleAsync(ConnectionDB c, CancellationToken ct)
    {
        var json = ServiceAccountJson(c);
#pragma warning disable CS0618 // FromJson is what the BigQuery connectors use too
        var cred = GoogleCredential.FromJson(json).CreateScoped("https://www.googleapis.com/auth/cloud-platform");
#pragma warning restore CS0618
        var token = await ((ITokenAccess)cred).GetAccessTokenForRequestAsync(null, ct);
        return (token, DateTime.UtcNow.AddMinutes(50));
    }

    /// <summary>The service-account key JSON stored in a BigQuery/GCS connection's credentials.</summary>
    public static string ServiceAccountJson(ConnectionDB c)
    {
        var map = new Dictionary<string, object?>();
        foreach (var (k, v) in c.Auth?.Credentials?.ExtensionData ?? new())
            map[k] = v.ValueKind == JsonValueKind.String ? v.GetString() : JsonSerializer.Deserialize<object>(v.GetRawText());
        map.TryAdd("type", "service_account");
        if (!map.ContainsKey("private_key") || !map.ContainsKey("client_email"))
            throw new EngineException(400, $"Connection {c.Name} has no service-account key.");
        return JsonSerializer.Serialize(map);
    }

    public static string? Extra(ConnectionDB c, string key) =>
        c.Auth?.Credentials?.ExtensionData != null && c.Auth.Credentials.ExtensionData.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static string Trim(string s) => s.Length <= 300 ? s : s[..300] + "…";
}

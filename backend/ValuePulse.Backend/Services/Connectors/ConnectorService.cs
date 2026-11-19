using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Connectors;

public sealed record ConnectorKind(
    string Key, string Name, string Description, string Group,
    string Auth, string? ServerUrl = null, string? Scopes = null, string? TokenHelp = null);

/// <summary>
/// PulseIQ connectors: a person connects their own apps, and PulseIQ can search and read them while answering
/// (read-only). Google Workspace and Microsoft 365 use the company's existing sign-in apps with extra read scopes;
/// hosted MCP servers use MCP's OAuth (dynamic client registration + PKCE) or a personal token; any other MCP server
/// can be added by URL.
/// </summary>
public sealed class ConnectorService
{
    public static readonly ConnectorKind[] Catalog =
    {
        new("gmail", "Gmail", "Search and read your email.", "Google Workspace", "google", Scopes: "openid email https://www.googleapis.com/auth/gmail.readonly"),
        new("google-drive", "Google Drive", "Search and read your Docs, Sheets, Slides and files.", "Google Workspace", "google", Scopes: "openid email https://www.googleapis.com/auth/drive.readonly"),
        new("google-calendar", "Google Calendar", "See your meetings and events.", "Google Workspace", "google", Scopes: "openid email https://www.googleapis.com/auth/calendar.readonly"),
        new("microsoft-365", "Microsoft 365", "Outlook mail, OneDrive and SharePoint files, and your calendar.", "Microsoft 365", "microsoft", Scopes: "openid email offline_access User.Read Mail.Read Files.Read.All Calendars.Read"),
        new("atlassian", "Atlassian", "Jira issues and Confluence pages (MCP).", "Work tools", "mcp-oauth", ServerUrl: "https://mcp.atlassian.com/v1/mcp"),
        new("notion", "Notion", "Pages and databases in your workspace (MCP).", "Work tools", "mcp-oauth", ServerUrl: "https://mcp.notion.com/mcp"),
        new("linear", "Linear", "Issues, projects and cycles (MCP).", "Work tools", "mcp-oauth", ServerUrl: "https://mcp.linear.app/mcp"),
        new("github", "GitHub", "Repositories, issues and pull requests (MCP).", "Work tools", "mcp-token", ServerUrl: "https://api.githubcopilot.com/mcp/",
            TokenHelp: "Create a fine-grained personal access token with read-only access to the repositories you want, then paste it here."),
        new("custom", "Custom MCP server", "Any MCP server by URL (Streamable HTTP).", "Custom", "custom"),
    };

    private sealed record Pending(long CompanyId, long UserId, string Provider, string Verifier, string Redirect, string ReturnUrl,
        string TokenEndpoint, string ClientId, string? ClientSecret, string? ServerUrl, string? Name, DateTime Created);

    private static readonly ConcurrentDictionary<string, Pending> Flows = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly IDataProtector _protector;
    private readonly ILogger<ConnectorService> _log;

    public ConnectorService(AppDbContext db, IConfiguration config, IDataProtectionProvider protection, ILogger<ConnectorService> log)
    {
        _db = db; _config = config; _log = log;
        _protector = protection.CreateProtector("PulseIQ.Connectors.v1");
    }

    public static ConnectorKind? Kind(string key) => Catalog.FirstOrDefault(k => k.Key == key);

    private (string? Id, string? Secret) App(string auth) => auth switch
    {
        "google" => (_config["Authentication:Bff:Google:ClientId"], _config["Authentication:Bff:Google:ClientSecret"]),
        "microsoft" => (_config["Authentication:Bff:Microsoft:ClientId"], _config["Authentication:Bff:Microsoft:ClientSecret"]),
        _ => (null, null),
    };

    /// <summary>can this kind be connected on this server (Google / Microsoft need the sign-in app configured)</summary>
    public bool Available(ConnectorKind k) => k.Auth is "google" or "microsoft" ? !string.IsNullOrEmpty(App(k.Auth).Id) && !string.IsNullOrEmpty(App(k.Auth).Secret) : true;

    public Task<List<UserConnectorDB>> MineAsync(long companyId, long userId, CancellationToken ct) =>
        _db.UserConnectors.Where(c => c.CompanyId == companyId && c.UserId == userId).OrderBy(c => c.CreatedDate).ToListAsync(ct);

    private string? Protect(string? s) => string.IsNullOrEmpty(s) ? null : _protector.Protect(s);
    private string? Unprotect(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        try { return _protector.Unprotect(s); } catch { return null; }
    }

    private static string Pkce(out string challenge)
    {
        var verifier = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return verifier;
    }

    /// <summary>
    /// Starts a connection. Returns the URL to send the person to (OAuth), or null when it connected right away
    /// (a token, or an MCP server that needs no sign-in).
    /// </summary>
    public async Task<string?> ConnectAsync(long companyId, long userId, string provider, string redirect, string returnUrl,
        string? serverUrl, string? token, string? name, CancellationToken ct)
    {
        foreach (var old in Flows.Where(f => f.Value.Created < DateTime.UtcNow.AddMinutes(-15)).Select(f => f.Key).ToList()) Flows.TryRemove(old, out _);
        var k = Kind(provider) ?? throw new InvalidOperationException("Unknown connector.");
        if (!Available(k)) throw new InvalidOperationException($"{k.Name} isn't set up on this server yet. An admin needs to add the sign-in app first.");
        var state = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var verifier = Pkce(out var challenge);

        if (k.Auth is "google" or "microsoft")
        {
            var (id, secret) = App(k.Auth);
            string authorize, tokenEndpoint;
            if (k.Auth == "google")
            {
                authorize = "https://accounts.google.com/o/oauth2/v2/auth";
                tokenEndpoint = "https://oauth2.googleapis.com/token";
            }
            else
            {
                var tenant = _config["Authentication:Bff:Microsoft:TenantId"] ?? "common";
                authorize = $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/authorize";
                tokenEndpoint = $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/token";
            }
            Flows[state] = new Pending(companyId, userId, provider, verifier, redirect, returnUrl, tokenEndpoint, id!, secret, null, null, DateTime.UtcNow);
            var q = new Dictionary<string, string>
            {
                ["client_id"] = id!, ["redirect_uri"] = redirect, ["response_type"] = "code", ["scope"] = k.Scopes!, ["state"] = state,
                ["code_challenge"] = challenge, ["code_challenge_method"] = "S256",
            };
            if (k.Auth == "google") { q["access_type"] = "offline"; q["prompt"] = "consent"; q["include_granted_scopes"] = "true"; }
            else q["prompt"] = "select_account";
            return authorize + "?" + string.Join("&", q.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        }

        // MCP: a token, no sign-in, or the server's OAuth
        var url = (k.ServerUrl ?? serverUrl ?? "").Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http"))
            throw new InvalidOperationException("Enter the MCP server's URL (https://…).");
        var display = k.Key == "custom" ? (string.IsNullOrWhiteSpace(name) ? u.Host : name!.Trim()) : k.Name;

        if (!string.IsNullOrWhiteSpace(token) || k.Auth == "mcp-token")
        {
            if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException(k.TokenHelp ?? "A token is required.");
            await SaveAsync(companyId, userId, provider, display, url, "token", token!.Trim(), null, null, null, null, null, ct);
            return null;
        }

        // try without sign-in first; a 401 starts MCP authorization
        try
        {
            var probe = new McpClient(url, null);
            await probe.InitializeAsync(ct);
            await SaveAsync(companyId, userId, provider, display, url, "none", null, null, null, null, null, null, ct);
            return null;
        }
        catch (McpAuthRequiredException auth)
        {
            var (authorize, tokenEndpoint, registration, scopes) = await DiscoverAsync(url, auth.ResourceMetadataUrl, ct);
            if (registration == null) throw new InvalidOperationException("This MCP server needs a sign-in that can't be set up automatically. Add it with a token instead.");
            var reg = await PostJsonAsync(registration, new JsonObject
            {
                ["client_name"] = "ValuePulse PulseIQ",
                ["redirect_uris"] = new JsonArray(redirect),
                ["grant_types"] = new JsonArray("authorization_code", "refresh_token"),
                ["response_types"] = new JsonArray("code"),
                ["token_endpoint_auth_method"] = "none",
            }, ct);
            var clientId = reg?["client_id"]?.ToString() ?? throw new InvalidOperationException("The MCP server didn't register PulseIQ.");
            var clientSecret = reg?["client_secret"]?.ToString();
            Flows[state] = new Pending(companyId, userId, provider, verifier, redirect, returnUrl, tokenEndpoint, clientId, clientSecret, url, display, DateTime.UtcNow);
            var q = new Dictionary<string, string>
            {
                ["client_id"] = clientId, ["redirect_uri"] = redirect, ["response_type"] = "code", ["state"] = state,
                ["code_challenge"] = challenge, ["code_challenge_method"] = "S256", ["resource"] = url,
            };
            if (!string.IsNullOrEmpty(scopes)) q["scope"] = scopes;
            return authorize + (authorize.Contains('?') ? "&" : "?") + string.Join("&", q.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        }
    }

    /// <summary>MCP authorization discovery: protected-resource metadata → authorization-server metadata.</summary>
    private static async Task<(string Authorize, string Token, string? Registration, string? Scopes)> DiscoverAsync(string serverUrl, string? resourceMetadata, CancellationToken ct)
    {
        var u = new Uri(serverUrl);
        var origin = $"{u.Scheme}://{u.Authority}";
        JsonNode? prm = null;
        foreach (var candidate in new[] { resourceMetadata, $"{origin}/.well-known/oauth-protected-resource{u.AbsolutePath.TrimEnd('/')}", $"{origin}/.well-known/oauth-protected-resource" }.Where(x => !string.IsNullOrEmpty(x)))
        {
            prm = await GetJsonAsync(candidate!, ct);
            if (prm != null) break;
        }
        var issuer = prm?["authorization_servers"]?[0]?.ToString() ?? origin;
        var iu = new Uri(issuer);
        var iorigin = $"{iu.Scheme}://{iu.Authority}";
        var path = iu.AbsolutePath.TrimEnd('/');
        JsonNode? meta = null;
        foreach (var candidate in new[] { $"{iorigin}/.well-known/oauth-authorization-server{path}", $"{iorigin}/.well-known/openid-configuration{path}", $"{issuer.TrimEnd('/')}/.well-known/openid-configuration", $"{iorigin}/.well-known/oauth-authorization-server" })
        {
            meta = await GetJsonAsync(candidate, ct);
            if (meta?["authorization_endpoint"] != null) break;
        }
        if (meta?["authorization_endpoint"] == null) throw new InvalidOperationException("The MCP server's sign-in couldn't be discovered.");
        var scopes = prm?["scopes_supported"]?.AsArray().Select(s => s?.ToString()).Where(s => !string.IsNullOrEmpty(s)).ToList();
        return (meta["authorization_endpoint"]!.ToString(), meta["token_endpoint"]!.ToString(), meta["registration_endpoint"]?.ToString(),
            scopes?.Count > 0 ? string.Join(' ', scopes) : null);
    }

    private static async Task<JsonNode?> GetJsonAsync(string url, CancellationToken ct)
    {
        try
        {
            using var res = await Http.GetAsync(url, ct);
            return res.IsSuccessStatusCode ? JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) : null;
        }
        catch { return null; }
    }

    private static async Task<JsonNode?> PostJsonAsync(string url, JsonObject body, CancellationToken ct)
    {
        using var res = await Http.PostAsync(url, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Registration failed ({(int)res.StatusCode}): {BuiltInConnectors.Clip(text, 200)}");
        return JsonNode.Parse(text);
    }

    private static async Task<JsonNode> TokenAsync(string endpoint, Dictionary<string, string> form, CancellationToken ct)
    {
        using var res = await Http.PostAsync(endpoint, new FormUrlEncodedContent(form), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Sign-in failed ({(int)res.StatusCode}): {BuiltInConnectors.Clip(text, 240)}");
        return JsonNode.Parse(text)!;
    }

    /// <summary>The OAuth redirect: exchanges the code, saves the connection. Returns where to send the browser.</summary>
    public async Task<string> CompleteAsync(string state, string? code, string? error, CancellationToken ct)
    {
        if (!Flows.TryRemove(state ?? "", out var f)) return "/?connector=error&message=" + Uri.EscapeDataString("The sign-in expired. Try connecting again.");
        string Back(string status, string? message = null) =>
            f.ReturnUrl + (f.ReturnUrl.Contains('?') ? "&" : "?") + $"connector={Uri.EscapeDataString(f.Provider)}&status={status}" + (message != null ? "&message=" + Uri.EscapeDataString(message) : "");
        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code)) return Back("error", error == "access_denied" ? "You cancelled the sign-in." : error ?? "No code was returned.");
        try
        {
            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code!, ["redirect_uri"] = f.Redirect, ["client_id"] = f.ClientId, ["code_verifier"] = f.Verifier,
            };
            if (!string.IsNullOrEmpty(f.ClientSecret)) form["client_secret"] = f.ClientSecret!;
            if (f.ServerUrl != null) form["resource"] = f.ServerUrl;
            var t = await TokenAsync(f.TokenEndpoint, form, ct);
            var access = t["access_token"]!.ToString();
            var k = Kind(f.Provider)!;
            var account = k.Auth is "google" or "microsoft" ? await BuiltInConnectors.AccountAsync(f.Provider, access, ct) : null;
            await SaveAsync(f.CompanyId, f.UserId, f.Provider, f.Name ?? k.Name, f.ServerUrl, "oauth", access, t["refresh_token"]?.ToString(),
                int.TryParse(t["expires_in"]?.ToString(), out var s) ? DateTime.UtcNow.AddSeconds(s) : null, f.TokenEndpoint,
                f.ServerUrl != null ? f.ClientId : null, f.ServerUrl != null ? f.ClientSecret : null, ct, account);
            return Back("connected");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Connector sign-in failed for {Provider}", f.Provider);
            return Back("error", ex.Message);
        }
    }

    private async Task SaveAsync(long companyId, long userId, string provider, string name, string? serverUrl, string authKind, string? access, string? refresh,
        DateTime? expires, string? tokenEndpoint, string? clientId, string? clientSecret, CancellationToken ct, string? account = null)
    {
        // one connection per app (a custom MCP server: per URL)
        var row = await _db.UserConnectors.FirstOrDefaultAsync(c => c.CompanyId == companyId && c.UserId == userId && c.Provider == provider
            && (provider != "custom" || c.ServerUrl == serverUrl), ct);
        if (row == null) _db.UserConnectors.Add(row = new UserConnectorDB { CompanyId = companyId, UserId = userId, Provider = provider });
        row.Name = name;
        row.ServerUrl = serverUrl;
        row.AuthKind = authKind;
        row.AccessTokenProtected = Protect(access);
        row.RefreshTokenProtected = Protect(refresh) ?? row.RefreshTokenProtected;
        row.ExpiresAt = expires;
        row.TokenEndpoint = tokenEndpoint;
        row.ClientId = clientId;
        row.ClientSecretProtected = Protect(clientSecret);
        row.Account = account ?? row.Account;
        row.Status = "connected";
        row.LastError = null;
        await _db.SaveChangesAsync(ct);
        // the tool list, so the agent knows what it can do; the account it's connected as, when the server can say
        try
        {
            var tools = await ToolsAsync(row, refresh: true, ct);
            if (row.Account == null && tools.Any(t => t.Name == "get_me"))
            {
                var me = await CallAsync(row, "get_me", new JsonObject(), ct);
                var login = System.Text.RegularExpressions.Regex.Match(me, "\"login\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
                if (login != "") { row.Account = login; await _db.SaveChangesAsync(ct); }
            }
        }
        catch (Exception ex) { row.LastError = BuiltInConnectors.Clip(ex.Message, 400); await _db.SaveChangesAsync(ct); }
    }

    /// <summary>a valid access token (refreshed when it's about to expire)</summary>
    private async Task<string?> TokenOfAsync(UserConnectorDB c, CancellationToken ct)
    {
        var access = Unprotect(c.AccessTokenProtected);
        if (c.AuthKind != "oauth" || c.ExpiresAt == null || c.ExpiresAt > DateTime.UtcNow.AddMinutes(1)) return access;
        var refresh = Unprotect(c.RefreshTokenProtected);
        if (string.IsNullOrEmpty(refresh) || string.IsNullOrEmpty(c.TokenEndpoint)) return access;
        var k = Kind(c.Provider)!;
        var (id, secret) = k.Auth is "google" or "microsoft" ? App(k.Auth) : (c.ClientId, Unprotect(c.ClientSecretProtected));
        var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh!, ["client_id"] = id ?? "" };
        if (!string.IsNullOrEmpty(secret)) form["client_secret"] = secret!;
        if (c.ServerUrl != null) form["resource"] = c.ServerUrl;
        try
        {
            var t = await TokenAsync(c.TokenEndpoint!, form, ct);
            access = t["access_token"]!.ToString();
            c.AccessTokenProtected = Protect(access);
            if (t["refresh_token"] != null) c.RefreshTokenProtected = Protect(t["refresh_token"]!.ToString());
            c.ExpiresAt = int.TryParse(t["expires_in"]?.ToString(), out var s) ? DateTime.UtcNow.AddSeconds(s) : null;
            c.Status = "connected";
            await _db.SaveChangesAsync(ct);
            return access;
        }
        catch (Exception ex)
        {
            c.Status = "needs-auth";
            c.LastError = "Sign in again: " + BuiltInConnectors.Clip(ex.Message, 200);
            await _db.SaveChangesAsync(ct);
            return null;
        }
    }

    public async Task<List<ConnectorTool>> ToolsAsync(UserConnectorDB c, bool refresh, CancellationToken ct)
    {
        if (!refresh && !string.IsNullOrEmpty(c.ToolsJson))
            return JsonSerializer.Deserialize<List<ConnectorTool>>(c.ToolsJson) ?? new();
        var k = Kind(c.Provider);
        List<ConnectorTool> tools;
        if (k?.Auth is "google" or "microsoft") tools = BuiltInConnectors.Tools(c.Provider);
        else
        {
            var client = new McpClient(c.ServerUrl!, await TokenOfAsync(c, ct));
            await client.InitializeAsync(ct);
            tools = await client.ListToolsAsync(ct);
        }
        c.ToolsJson = JsonSerializer.Serialize(tools);
        await _db.SaveChangesAsync(ct);
        return tools;
    }

    public async Task<string> CallAsync(UserConnectorDB c, string tool, JsonObject args, CancellationToken ct)
    {
        var token = await TokenOfAsync(c, ct);
        c.LastUsedAt = DateTime.UtcNow;
        var k = Kind(c.Provider);
        try
        {
            string result;
            if (k?.Auth is "google" or "microsoft")
            {
                if (string.IsNullOrEmpty(token)) return $"TOOL ERROR: {c.Name} needs you to sign in again.";
                result = await BuiltInConnectors.CallAsync(c.Provider, tool, args, token!, ct);
            }
            else
            {
                var client = new McpClient(c.ServerUrl!, token);
                await client.InitializeAsync(ct);
                result = await client.CallToolAsync(tool, args, ct);
            }
            await _db.SaveChangesAsync(ct);
            return result;
        }
        catch (McpAuthRequiredException)
        {
            c.Status = "needs-auth";
            await _db.SaveChangesAsync(ct);
            return $"TOOL ERROR: {c.Name} needs you to sign in again.";
        }
        catch (Exception ex)
        {
            return $"TOOL ERROR: {BuiltInConnectors.Clip(ex.Message, 300)}";
        }
    }

    public async Task<bool> RemoveAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        var row = await _db.UserConnectors.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId && c.UserId == userId, ct);
        if (row == null) return false;
        _db.UserConnectors.Remove(row);
        await _db.SaveChangesAsync(ct);
        return true;
    }
}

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
    string Auth, string? ServerUrl = null, string? Scopes = null, string? TokenHelp = null,
    /// <summary>"mcp-app": how to create the vendor app whose client ID and secret the person pastes</summary>
    string? AppHelp = null,
    /// <summary>the server URL can be changed (a Salesforce org's own MCP server)</summary>
    bool EditableUrl = false);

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
        new("google-drive", "Google Drive", "Search and read your files, and save decks, reports and workbooks from PulseIQ to your Drive.", "Google Workspace", "google", Scopes: "openid email https://www.googleapis.com/auth/drive.readonly https://www.googleapis.com/auth/drive.file"),
        new("google-docs", "Google Docs", "Find, read, create and add to your Google Docs.", "Google Workspace", "google", Scopes: "openid email https://www.googleapis.com/auth/drive.readonly https://www.googleapis.com/auth/drive.file https://www.googleapis.com/auth/documents"),
        new("google-sheets", "Google Sheets", "Read, create and update your spreadsheets.", "Google Workspace", "google", Scopes: "openid email https://www.googleapis.com/auth/drive.readonly https://www.googleapis.com/auth/drive.file https://www.googleapis.com/auth/spreadsheets"),
        new("google-calendar", "Google Calendar", "See your meetings and events.", "Google Workspace", "google", Scopes: "openid email https://www.googleapis.com/auth/calendar.readonly"),
        new("microsoft-365", "Microsoft 365", "Outlook mail and calendar, OneDrive and SharePoint files; drafts Outlook replies when you ask.", "Microsoft 365", "microsoft", Scopes: "openid email offline_access User.Read Mail.Read Mail.ReadWrite Files.Read.All Calendars.Read"),
        new("teams", "Microsoft Teams", "Your chats and team channels; posts a message only when you ask.", "Microsoft 365", "microsoft",
            Scopes: "openid email offline_access User.Read Chat.ReadBasic ChatMessage.Read Team.ReadBasic.All Channel.ReadBasic.All ChannelMessage.Read.All ChatMessage.Send ChannelMessage.Send"),
        // writing needs its own consent (SharePoint usually needs an admin's), so it's a separate connection
        new("sharepoint", "OneDrive & SharePoint", "Create Word docs and save decks, reports and workbooks to your OneDrive or a SharePoint site.", "Microsoft 365", "microsoft",
            Scopes: "openid email offline_access User.Read Files.ReadWrite.All Sites.ReadWrite.All"),
        new("atlassian", "Atlassian", "Jira issues and Confluence pages (MCP).", "Work tools", "mcp-oauth", ServerUrl: "https://mcp.atlassian.com/v1/mcp"),
        new("notion", "Notion", "Pages and databases in your workspace (MCP).", "Work tools", "mcp-oauth", ServerUrl: "https://mcp.notion.com/mcp"),
        new("linear", "Linear", "Issues, projects and cycles (MCP).", "Work tools", "mcp-oauth", ServerUrl: "https://mcp.linear.app/mcp"),
        new("github", "GitHub", "Repositories, issues and pull requests (MCP).", "Work tools", "mcp-token", ServerUrl: "https://api.githubcopilot.com/mcp/",
            TokenHelp: "Create a fine-grained personal access token with read-only access to the repositories you want, then paste it here."),
        // hosted MCP servers that register PulseIQ themselves (one click)
        new("canva", "Canva", "Search, create and export Canva designs (MCP).", "Design", "mcp-oauth", ServerUrl: "https://mcp.canva.com/mcp"),
        new("figma", "Figma", "Read Figma files, frames and design context (MCP).", "Design", "mcp-oauth", ServerUrl: "https://mcp.figma.com/mcp"),
        new("airtable", "Airtable", "Bases, tables and records (MCP).", "Work tools", "mcp-oauth", ServerUrl: "https://mcp.airtable.com/mcp"),
        new("monday", "monday.com", "Boards, items and updates (MCP).", "Work tools", "mcp-oauth", ServerUrl: "https://mcp.monday.com/mcp"),
        new("clickup", "ClickUp", "Tasks, lists and docs (MCP).", "Work tools", "mcp-oauth", ServerUrl: "https://mcp.clickup.com/mcp"),
        new("intercom", "Intercom", "Conversations, contacts and help articles (MCP).", "Customers", "mcp-oauth", ServerUrl: "https://mcp.intercom.com/mcp"),
        new("stripe", "Stripe", "Customers, payments, invoices and subscriptions (MCP).", "Customers", "mcp-oauth", ServerUrl: "https://mcp.stripe.com"),
        new("zapier", "Zapier", "Run your Zapier actions across thousands of apps (MCP).", "Automation", "mcp-oauth", ServerUrl: "https://mcp.zapier.com/api/mcp/mcp"),
        new("supabase", "Supabase", "Projects, databases and storage (MCP).", "Developer", "mcp-oauth", ServerUrl: "https://mcp.supabase.com/mcp"),
        new("sentry", "Sentry", "Issues, errors and releases (MCP).", "Developer", "mcp-oauth", ServerUrl: "https://mcp.sentry.dev/mcp"),
        new("vercel", "Vercel", "Projects, deployments and logs (MCP).", "Developer", "mcp-oauth", ServerUrl: "https://mcp.vercel.com"),
        // hosted MCP servers that need the company's own app (client ID and secret)
        new("slack", "Slack", "Search messages and channels, read threads (MCP).", "Communication", "mcp-app", ServerUrl: "https://mcp.slack.com/mcp",
            // read-only user scopes (the Slack app must list the same ones under User Token Scopes)
            Scopes: "search:read.public search:read.private search:read.im search:read.mpim search:read.files search:read.users channels:history groups:history im:history mpim:history channels:read groups:read im:read mpim:read users:read users:read.email files:read canvases:read",
            AppHelp: "Slack's MCP server needs a Slack app of your own (an internal app is fine): at api.slack.com/apps create one, turn on Slack MCP access under Agents & AI Apps, and under OAuth & Permissions add the redirect URL below and these User Token Scopes: search:read.public, search:read.private, search:read.im, search:read.mpim, search:read.files, search:read.users, channels:history, groups:history, im:history, mpim:history, channels:read, groups:read, im:read, mpim:read, users:read, users:read.email, files:read, canvases:read. Then paste the Client ID and Client Secret from Basic Information."),
        new("salesforce", "Salesforce", "Accounts, opportunities, cases and reports from your org (MCP).", "Customers", "mcp-app", ServerUrl: "https://api.salesforce.com/platform/mcp/v1/platform/sobject-reads", EditableUrl: true,
            AppHelp: "Salesforce hosted MCP servers sign in through an External Client App: in Setup create one with the OAuth scopes mcp_api and refresh_token, add the callback URL below, then paste its Consumer Key and Secret. Use your org's MCP server URL (sandboxes add /sandbox before the server name)."),
        new("hubspot", "HubSpot", "Contacts, companies, deals and tickets (MCP).", "Customers", "mcp-app", ServerUrl: "https://mcp.hubspot.com/",
            AppHelp: "HubSpot's MCP server needs an MCP auth app from your HubSpot developer account: add the redirect URL below, then paste its Client ID and Client Secret."),
        new("asana", "Asana", "Projects, tasks and goals (MCP).", "Work tools", "mcp-app", ServerUrl: "https://mcp.asana.com/v2/mcp",
            AppHelp: "Asana's MCP server needs an app from the Asana developer console with MCP access: add the redirect URL below, then paste its Client ID and Client Secret."),
        new("box", "Box", "Search and read files in Box (MCP).", "Work tools", "mcp-app", ServerUrl: "https://mcp.box.com",
            AppHelp: "Box's MCP server needs a Box Platform app (OAuth 2.0 with user authentication): add the redirect URL below, then paste its Client ID and Client Secret."),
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
    private static readonly Dictionary<string, string> GoogleScopeNames = new()
    {
        ["https://www.googleapis.com/auth/drive.file"] = "save files to your Drive",
        ["https://www.googleapis.com/auth/documents"] = "create and edit Google Docs",
        ["https://www.googleapis.com/auth/spreadsheets"] = "create and edit Google Sheets",
        ["https://www.googleapis.com/auth/drive.readonly"] = "read your Drive",
        ["https://www.googleapis.com/auth/gmail.readonly"] = "read your mail",
        ["https://www.googleapis.com/auth/calendar.readonly"] = "read your calendar",
    };

    /// <summary>what the app asks for that Google didn't grant, in plain words (empty when the grant is unknown)</summary>
    public static List<string> Missing(ConnectorKind k, string? granted)
    {
        if (k.Auth != "google" || string.IsNullOrWhiteSpace(granted) || string.IsNullOrEmpty(k.Scopes)) return new();
        var have = granted.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        return k.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(sc => sc.StartsWith("https://") && !have.Contains(sc))
            .Select(sc => GoogleScopeNames.TryGetValue(sc, out var n) ? n : sc.Split('/').Last()).ToList();
    }

    public bool AppConfigured(ConnectorKind k) => !string.IsNullOrWhiteSpace(_config[$"Connectors:Apps:{k.Key}:ClientId"]);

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
        string? serverUrl, string? token, string? name, CancellationToken ct, string? clientId = null, string? clientSecret = null)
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
        var url = ((k.EditableUrl && !string.IsNullOrWhiteSpace(serverUrl) ? serverUrl : k.ServerUrl) ?? serverUrl ?? "").Trim();
        // a vendor app's credentials: the company's (configured on the server), else the ones pasted in the dialog
        var appId = _config[$"Connectors:Apps:{k.Key}:ClientId"] ?? clientId?.Trim();
        var appSecret = _config[$"Connectors:Apps:{k.Key}:ClientSecret"] ?? clientSecret?.Trim();
        if (k.Auth == "mcp-app" && string.IsNullOrWhiteSpace(appId))
            throw new InvalidOperationException($"{k.Name} needs your app's Client ID. " + (k.AppHelp ?? ""));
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
            string clientIdUsed;
            string? clientSecretUsed;
            if (!string.IsNullOrWhiteSpace(appId))
            {
                // the vendor app the company registered (Slack, Salesforce, HubSpot …)
                clientIdUsed = appId!;
                clientSecretUsed = string.IsNullOrWhiteSpace(appSecret) ? null : appSecret;
            }
            else
            {
                if (registration == null) throw new InvalidOperationException("This MCP server needs a sign-in that can't be set up automatically. Add it with a token instead.");
                var reg = await PostJsonAsync(registration, new JsonObject
                {
                    ["client_name"] = "ValuePulse PulseIQ",
                    ["redirect_uris"] = new JsonArray(redirect),
                    ["grant_types"] = new JsonArray("authorization_code", "refresh_token"),
                    ["response_types"] = new JsonArray("code"),
                    ["token_endpoint_auth_method"] = "none",
                }, ct);
                clientIdUsed = reg?["client_id"]?.ToString() ?? throw new InvalidOperationException("The MCP server didn't register PulseIQ.");
                clientSecretUsed = reg?["client_secret"]?.ToString();
            }
            if (k.Key == "salesforce" && string.IsNullOrEmpty(scopes)) scopes = "mcp_api refresh_token";
            // an app that names its scopes asks for those, not everything the server supports
            if (k.Auth == "mcp-app" && !string.IsNullOrEmpty(k.Scopes)) scopes = k.Scopes;
            Flows[state] = new Pending(companyId, userId, provider, verifier, redirect, returnUrl, tokenEndpoint, clientIdUsed, clientSecretUsed, url, display, DateTime.UtcNow);
            var q = new Dictionary<string, string>
            {
                ["client_id"] = clientIdUsed, ["redirect_uri"] = redirect, ["response_type"] = "code", ["state"] = state,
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
        var t = JsonNode.Parse(text)!;
        // Slack answers 200 with {"ok": false, "error": "..."}; its user token can sit under authed_user
        if (t["ok"]?.GetValueKind() == System.Text.Json.JsonValueKind.False)
            throw new InvalidOperationException($"Sign-in failed: {t["error"]}{(t["needed"] != null ? $" (needs {t["needed"]})" : "")}");
        if (t["access_token"] == null && t["authed_user"]?["access_token"] is { } user)
        {
            var o = t["authed_user"]!.AsObject();
            foreach (var key in new[] { "access_token", "refresh_token", "expires_in", "scope" })
                if (o[key] != null && t[key] == null) t[key] = o[key]!.DeepClone();
        }
        return t;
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
                f.ServerUrl != null ? f.ClientId : null, f.ServerUrl != null ? f.ClientSecret : null, ct, account, t["scope"]?.ToString());
            // Google lets the person untick permissions: say which ones are missing, rather than "connected"
            if (k.Auth == "google" && Missing(k, t["scope"]?.ToString()) is { Count: > 0 } missing)
                return Back("partial", $"{k.Name} is connected without permission to {string.Join(" or ", missing)}. Click the refresh icon on {k.Name} and tick every box on Google's screen.");
            return Back("connected");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Connector sign-in failed for {Provider}", f.Provider);
            return Back("error", ex.Message);
        }
    }

    private async Task SaveAsync(long companyId, long userId, string provider, string name, string? serverUrl, string authKind, string? access, string? refresh,
        DateTime? expires, string? tokenEndpoint, string? clientId, string? clientSecret, CancellationToken ct, string? account = null, string? scopes = null)
    {
        AttentionService.Forget(userId); // "Needs your attention" looks at the app again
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
        if (!string.IsNullOrEmpty(scopes)) row.Scopes = scopes;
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

    /// <summary>
    /// A Google access token that can create files in the person's Drive (drive.file), from any of their Google
    /// connections that was granted it; null when none was (connect or reconnect Google Drive).
    /// </summary>
    public async Task<string?> GoogleWriteTokenAsync(long companyId, long userId, CancellationToken ct)
    {
        var rows = await _db.UserConnectors.Where(c => c.CompanyId == companyId && c.UserId == userId && c.Status == "connected"
            && (c.Provider == "google-drive" || c.Provider == "google-docs" || c.Provider == "google-sheets")).ToListAsync(ct);
        foreach (var c in rows.Where(c => (c.Scopes ?? "").Contains("drive.file") || (c.Scopes ?? "").Contains("auth/drive ")))
            if (await TokenOfAsync(c, ct) is { Length: > 0 } t) return t;
        return null;
    }

    /// <summary>A Microsoft Graph token that can write files (the OneDrive & SharePoint connection); null when there's none.</summary>
    public async Task<string?> MicrosoftWriteTokenAsync(long companyId, long userId, CancellationToken ct)
    {
        var row = await _db.UserConnectors.FirstOrDefaultAsync(c => c.CompanyId == companyId && c.UserId == userId && c.Status == "connected" && c.Provider == "sharepoint", ct);
        return row == null ? null : await TokenOfAsync(row, ct);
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
        c.LastError = null; // the server answered: an earlier error no longer applies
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
        AttentionService.Forget(userId);
        await _db.SaveChangesAsync(ct);
        return true;
    }
}

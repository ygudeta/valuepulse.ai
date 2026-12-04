using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;

namespace ValuePulse.Backend.API.Services.EntraId;

/// <summary>A user in Google Workspace (Directory API <c>user</c>). <see cref="Id"/> is the same as the Google sign-in <c>sub</c>.</summary>
public sealed record GoogleUser(string Id, string Name, string Email, bool Suspended = false, bool Archived = false, string? CustomerId = null, bool IsAdmin = false, string? Title = null)
{
    public bool Active => !Suspended && !Archived;
}

/// <summary>A group in Google Workspace.</summary>
public sealed record GoogleGroup(string Id, string Name, string Email, string? Description = null, int? DirectMembers = null);

/// <summary>A group's members at any depth (Directory API <c>includeDerivedMembership</c>): the people, and the groups nested in it.</summary>
public sealed record GoogleGroupMembers(IReadOnlyList<GoogleUser> Users, IReadOnlyList<string> NestedGroupIds);

/// <summary>The result of the administrator's Google sign-in: the refresh token (encrypted) and who they are.</summary>
public sealed record GoogleDirectoryGrant(string RefreshTokenProtected, GoogleUser Admin, string Domain);

public sealed class GoogleDirectoryException : Exception
{
    public GoogleDirectoryException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Read-only access to a company's Google Workspace directory (Admin SDK Directory API) with the refresh token a
/// Workspace administrator granted (scopes admin.directory.user.readonly and admin.directory.group.readonly).
/// Uses the existing Google sign-in app (<c>Authentication:Bff:Google</c>).
/// </summary>
public interface IGoogleWorkspaceDirectory
{
    bool Configured { get; }
    /// <summary>The Google consent URL an administrator opens to connect the directory.</summary>
    string ConsentUrl(string redirectUri, string state, string? loginHint = null);
    /// <summary>Exchanges the code from the consent redirect; checks the person is a Workspace administrator.</summary>
    Task<GoogleDirectoryGrant> ExchangeAsync(string code, string redirectUri, CancellationToken ct = default);
    Task<IReadOnlyList<GoogleUser>> SearchUsersAsync(string token, string customerId, string query, int top = 10, CancellationToken ct = default);
    Task<IReadOnlyList<GoogleGroup>> SearchGroupsAsync(string token, string customerId, string query, int top = 10, CancellationToken ct = default);
    /// <returns>null when the user doesn't exist (deleted, or not in this Workspace).</returns>
    Task<GoogleUser?> GetUserAsync(string token, string userId, CancellationToken ct = default);
    Task<GoogleGroup?> GetGroupAsync(string token, string groupId, CancellationToken ct = default);
    /// <summary>Everyone in the group, nested groups included.</summary>
    Task<GoogleGroupMembers> MembersAsync(string token, string groupId, CancellationToken ct = default);
    /// <summary>Is the user in the group, directly or through nested groups?</summary>
    Task<bool> HasMemberAsync(string token, string groupId, string userId, CancellationToken ct = default);
    /// <summary>Every user of the Workspace account with their status (for suspended / deleted accounts).</summary>
    Task<IReadOnlyList<GoogleUser>> AllUsersAsync(string token, string customerId, CancellationToken ct = default);
}

public sealed partial class GoogleWorkspaceDirectory : IGoogleWorkspaceDirectory
{
    private const string Api = "https://admin.googleapis.com/admin/directory/v1";
    public const string Scopes = "openid email https://www.googleapis.com/auth/admin.directory.user.readonly https://www.googleapis.com/auth/admin.directory.group.readonly";
    private static readonly ConcurrentDictionary<string, (string Token, DateTime Expires)> Tokens = new();
    private readonly HttpClient _http;
    private readonly BffAuthenticationOptions.BffGoogleOAuthOptions _app;
    private readonly IDataProtector _protector;
    private readonly ILogger<GoogleWorkspaceDirectory> _log;

    public GoogleWorkspaceDirectory(HttpClient http, IOptions<BffAuthenticationOptions> bff, IDataProtectionProvider protection, ILogger<GoogleWorkspaceDirectory> log)
    {
        _http = http;
        _app = bff.Value.Google;
        _protector = protection.CreateProtector("ValuePulse.GoogleDirectory.v1");
        _log = log;
    }

    public bool Configured => !string.IsNullOrWhiteSpace(_app.ClientId) && !string.IsNullOrWhiteSpace(_app.ClientSecret);

    public string ConsentUrl(string redirectUri, string state, string? loginHint = null) =>
        "https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent" +
        $"&client_id={Uri.EscapeDataString(_app.ClientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
        $"&scope={Uri.EscapeDataString(Scopes)}&state={Uri.EscapeDataString(state)}" +
        (string.IsNullOrWhiteSpace(loginHint) ? "" : $"&login_hint={Uri.EscapeDataString(loginHint)}");

    [GeneratedRegex("^[0-9]{5,30}$")] private static partial Regex UserIdRx();
    [GeneratedRegex("^[A-Za-z0-9]{4,40}$")] private static partial Regex GroupIdRx();

    private static string UserId(string id) => UserIdRx().IsMatch(id) ? id : throw new GoogleDirectoryException("Not a Google Workspace user id.");
    private static string GroupId(string id) => GroupIdRx().IsMatch(id) ? id : throw new GoogleDirectoryException("Not a Google Workspace group id.");

    private async Task<JsonDocument> TokenRequestAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = _app.ClientId;
        form["client_secret"] = _app.ClientSecret;
        using var res = await _http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), ct);
        var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        if (res.IsSuccessStatusCode && doc.RootElement.TryGetProperty("access_token", out _)) return doc;
        var code = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : res.StatusCode.ToString();
        doc.Dispose();
        // never log the response body
        _log.LogWarning("Google token request failed: {Code}", code);
        throw new GoogleDirectoryException(code == "invalid_grant"
            ? "Google refused the saved connection (it was revoked, or the administrator who connected it lost admin rights). Connect the directory again."
            : code is "invalid_client" or "unauthorized_client"
                ? "ValuePulse couldn't sign in to Google: the app's credentials were refused."
                : "ValuePulse couldn't get access to the Google directory.");
    }

    /// <summary>An access token for the stored (encrypted) refresh token; cached until shortly before it expires.</summary>
    private async Task<string> AccessTokenAsync(string refreshTokenProtected, CancellationToken ct)
    {
        var cacheKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshTokenProtected)))[..24];
        if (Tokens.TryGetValue(cacheKey, out var t) && t.Expires > DateTime.UtcNow.AddMinutes(5)) return t.Token;
        if (!Configured) throw new GoogleDirectoryException("Google sign-in isn't configured on this server (Authentication:Bff:Google).");
        string refresh;
        try { refresh = _protector.Unprotect(refreshTokenProtected); }
        catch (CryptographicException) { throw new GoogleDirectoryException("The saved Google connection can't be read on this server. Connect the directory again."); }
        using var doc = await TokenRequestAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, ct);
        var at = doc.RootElement.GetProperty("access_token").GetString()!;
        var expires = DateTime.UtcNow.AddSeconds(doc.RootElement.TryGetProperty("expires_in", out var ei) && ei.TryGetInt32(out var s) ? s : 3600);
        Tokens[cacheKey] = (at, expires);
        return at;
    }

    private async Task<JsonDocument?> GetAsync(string token, string url, CancellationToken ct, bool allowNotFound = false, string? bearer = null)
    {
        var access = bearer ?? await AccessTokenAsync(token, ct);
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Api + url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.NotFound && allowNotFound) return null;
            if ((res.StatusCode == (HttpStatusCode)429 || res.StatusCode == HttpStatusCode.ServiceUnavailable) && attempt < 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(2 << attempt), ct);
                continue;
            }
            var body = await res.Content.ReadAsStringAsync(ct);
            if (res.IsSuccessStatusCode) return JsonDocument.Parse(body);
            string? reason = null;
            try { using var e = JsonDocument.Parse(body); reason = e.RootElement.GetProperty("error").GetProperty("errors")[0].GetProperty("reason").GetString(); } catch { }
            if (res.StatusCode == HttpStatusCode.Unauthorized && bearer == null)
                foreach (var k in Tokens.Where(kv => kv.Value.Token == access).Select(kv => kv.Key).ToList()) Tokens.TryRemove(k, out _);
            _log.LogWarning("Google Directory {Status} {Reason}", (int)res.StatusCode, reason);
            throw new GoogleDirectoryException(res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized
                ? "Google refused the request: the account that connected the directory must be a Workspace administrator who can read users and groups, and the Admin SDK API must be enabled for the Google Cloud project."
                : $"The Google directory didn't answer ({(int)res.StatusCode}{(reason != null ? " " + reason : "")}).");
        }
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static GoogleUser ToUser(JsonElement e)
    {
        var name = e.TryGetProperty("name", out var n) ? Str(n, "fullName") : null;
        string? title = null;
        if (e.TryGetProperty("organizations", out var orgs) && orgs.ValueKind == JsonValueKind.Array)
            title = orgs.EnumerateArray().Select(o => Str(o, "title")).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        var email = Str(e, "primaryEmail") ?? "";
        return new GoogleUser(Str(e, "id") ?? "", string.IsNullOrWhiteSpace(name) ? email : name!, email,
            Bool(e, "suspended"), Bool(e, "archived"), Str(e, "customerId"), Bool(e, "isAdmin"), title);
    }

    private static GoogleGroup ToGroup(JsonElement e) => new(Str(e, "id") ?? "", Str(e, "name") ?? Str(e, "email") ?? "", Str(e, "email") ?? "",
        Str(e, "description"), e.TryGetProperty("directMembersCount", out var c) && int.TryParse(c.ToString(), out var k) ? k : null);

    /// <summary>Directory query terms: letters, digits and . _ - @ only (no quotes or operators from what people type).</summary>
    private static string Term(string q) => new string(q.Trim().Where(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '@').ToArray());

    public async Task<GoogleDirectoryGrant> ExchangeAsync(string code, string redirectUri, CancellationToken ct = default)
    {
        if (!Configured) throw new GoogleDirectoryException("Google sign-in isn't configured on this server.");
        using var doc = await TokenRequestAsync(new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirectUri }, ct);
        var refresh = Str(doc.RootElement, "refresh_token") ?? throw new GoogleDirectoryException("Google didn't grant offline access. Connect again and accept every permission.");
        var access = doc.RootElement.GetProperty("access_token").GetString()!;
        var granted = Str(doc.RootElement, "scope") ?? "";
        if (!granted.Contains("admin.directory.user.readonly") || !granted.Contains("admin.directory.group.readonly"))
            throw new GoogleDirectoryException("ValuePulse needs both permissions (read users and read groups). Connect again and leave both boxes ticked.");
        // the id token came straight from Google's token endpoint over TLS: its email claim identifies the administrator
        var idToken = Str(doc.RootElement, "id_token") ?? throw new GoogleDirectoryException("Google didn't say who signed in.");
        var payload = idToken.Split('.') is { Length: 3 } parts ? parts[1] : throw new GoogleDirectoryException("Google didn't say who signed in.");
        using var claims = JsonDocument.Parse(Convert.FromBase64String(payload.Replace('-', '+').Replace('_', '/').PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=')));
        var email = Str(claims.RootElement, "email") ?? throw new GoogleDirectoryException("Google didn't share the administrator's email.");
        var hd = Str(claims.RootElement, "hd");
        if (string.IsNullOrWhiteSpace(hd)) throw new GoogleDirectoryException("Sign in with a Google Workspace administrator account (personal Gmail accounts have no directory).");
        using var me = await GetAsync("", $"/users/{Uri.EscapeDataString(email)}?projection=basic", ct, allowNotFound: true, bearer: access)
                       ?? throw new GoogleDirectoryException("The account isn't in a Google Workspace directory.");
        var admin = ToUser(me.RootElement);
        if (string.IsNullOrWhiteSpace(admin.CustomerId)) throw new GoogleDirectoryException("Google didn't return the Workspace account id.");
        // proves the group permission works too
        using var _ = await GetAsync("", $"/groups?customer={Uri.EscapeDataString(admin.CustomerId)}&maxResults=1", ct, bearer: access);
        return new GoogleDirectoryGrant(_protector.Protect(refresh), admin, hd.ToLowerInvariant());
    }

    public async Task<IReadOnlyList<GoogleUser>> SearchUsersAsync(string token, string customerId, string query, int top = 10, CancellationToken ct = default)
    {
        var q = Term(query);
        if (q.Length < 2) return Array.Empty<GoogleUser>();
        var found = new Dictionary<string, GoogleUser>();
        // the Directory API has no OR: prefix searches on email, given name and family name, merged
        foreach (var field in new[] { "email", "givenName", "familyName" })
        {
            using var doc = await GetAsync(token, $"/users?customer={Uri.EscapeDataString(customerId)}&maxResults={Math.Clamp(top, 1, 50)}&projection=full&viewType=admin_view&query={Uri.EscapeDataString($"{field}:{q}*")}", ct);
            if (doc!.RootElement.TryGetProperty("users", out var users))
                foreach (var u in users.EnumerateArray().Select(ToUser)) found.TryAdd(u.Id, u);
            if (found.Count >= top) break;
        }
        return found.Values.Take(top).ToList();
    }

    public async Task<IReadOnlyList<GoogleGroup>> SearchGroupsAsync(string token, string customerId, string query, int top = 10, CancellationToken ct = default)
    {
        var q = Term(query);
        if (q.Length < 2) return Array.Empty<GoogleGroup>();
        var found = new Dictionary<string, GoogleGroup>();
        foreach (var expr in new[] { $"name:{q}*", $"email:{q}*" })
        {
            using var doc = await GetAsync(token, $"/groups?customer={Uri.EscapeDataString(customerId)}&maxResults={Math.Clamp(top, 1, 50)}&query={Uri.EscapeDataString(expr)}", ct);
            if (doc!.RootElement.TryGetProperty("groups", out var groups))
                foreach (var g in groups.EnumerateArray().Select(ToGroup)) found.TryAdd(g.Id, g);
        }
        return found.Values.Take(top).ToList();
    }

    public async Task<GoogleUser?> GetUserAsync(string token, string userId, CancellationToken ct = default)
    {
        using var doc = await GetAsync(token, $"/users/{UserId(userId)}?projection=full&viewType=admin_view", ct, allowNotFound: true);
        return doc == null ? null : ToUser(doc.RootElement);
    }

    public async Task<GoogleGroup?> GetGroupAsync(string token, string groupId, CancellationToken ct = default)
    {
        using var doc = await GetAsync(token, $"/groups/{GroupId(groupId)}", ct, allowNotFound: true);
        return doc == null ? null : ToGroup(doc.RootElement);
    }

    public async Task<GoogleGroupMembers> MembersAsync(string token, string groupId, CancellationToken ct = default)
    {
        var users = new Dictionary<string, GoogleUser>();
        var groups = new HashSet<string>();
        string? page = null;
        var pages = 0;
        do
        {
            using var doc = await GetAsync(token, $"/groups/{GroupId(groupId)}/members?includeDerivedMembership=true&maxResults=200" +
                                                  (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : ""), ct);
            if (doc!.RootElement.TryGetProperty("members", out var members))
                foreach (var m in members.EnumerateArray())
                {
                    var id = Str(m, "id");
                    if (string.IsNullOrEmpty(id)) continue;
                    var type = Str(m, "type");
                    if (type == "USER" && (Str(m, "status") ?? "ACTIVE") == "ACTIVE") users.TryAdd(id, new GoogleUser(id, Str(m, "email") ?? "", Str(m, "email") ?? ""));
                    else if (type == "GROUP" && id != groupId) groups.Add(id);
                }
            page = Str(doc.RootElement, "nextPageToken");
        } while (page != null && ++pages < 500);
        return new GoogleGroupMembers(users.Values.ToList(), groups.ToList());
    }

    public async Task<bool> HasMemberAsync(string token, string groupId, string userId, CancellationToken ct = default)
    {
        try
        {
            using var doc = await GetAsync(token, $"/groups/{GroupId(groupId)}/hasMember/{UserId(userId)}", ct, allowNotFound: true);
            return doc != null && Bool(doc.RootElement, "isMember");
        }
        catch (GoogleDirectoryException ex) when (ex.Message.Contains("(400")) { return false; }   // not a member of this Workspace
    }

    public async Task<IReadOnlyList<GoogleUser>> AllUsersAsync(string token, string customerId, CancellationToken ct = default)
    {
        var all = new List<GoogleUser>();
        string? page = null;
        var pages = 0;
        do
        {
            using var doc = await GetAsync(token, $"/users?customer={Uri.EscapeDataString(customerId)}&maxResults=500&projection=basic&viewType=admin_view" +
                                                  "&fields=" + Uri.EscapeDataString("users(id,primaryEmail,suspended,archived),nextPageToken") +
                                                  (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : ""), ct);
            if (doc!.RootElement.TryGetProperty("users", out var users)) all.AddRange(users.EnumerateArray().Select(ToUser));
            page = Str(doc.RootElement, "nextPageToken");
        } while (page != null && ++pages < 400);
        return all;
    }
}

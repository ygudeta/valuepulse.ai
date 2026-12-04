using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;

namespace ValuePulse.Backend.API.Services.EntraId;

/// <summary>A user in Microsoft Entra ID (Graph <c>user</c>).</summary>
public sealed record EntraUser(string Id, string DisplayName, string? Mail, string? UserPrincipalName, bool? AccountEnabled = true, string? UserType = null, string? JobTitle = null)
{
    public bool Guest => string.Equals(UserType, "Guest", StringComparison.OrdinalIgnoreCase);

    /// <summary>The address the ValuePulse account gets: the mailbox when there is one, else the UPN (guests' UPNs are #EXT# aliases).</summary>
    public string? Email => !string.IsNullOrWhiteSpace(Mail) ? Mail!.Trim() : UserPrincipalName?.Contains("#EXT#", StringComparison.OrdinalIgnoreCase) == true ? null : UserPrincipalName?.Trim();
}

/// <summary>A group in Microsoft Entra ID (Graph <c>group</c>).</summary>
public sealed record EntraGroup(string Id, string DisplayName, string? Description = null, string? Mail = null);

/// <summary>A group's members at any depth: the people, and the groups nested in it.</summary>
public sealed record EntraGroupMembers(IReadOnlyList<EntraUser> Users, IReadOnlyList<string> NestedGroupIds);

/// <summary>One change from a Graph delta query.</summary>
public sealed record EntraGroupChange(string Id, string? DisplayName, bool Removed);
public sealed record EntraGroupDelta(IReadOnlyList<EntraGroupChange> Changes, string? DeltaLink);
public sealed record EntraUserChange(string Id, bool? AccountEnabled, bool Removed);
public sealed record EntraUserDelta(IReadOnlyList<EntraUserChange> Changes, string? DeltaLink);

public class EntraDirectoryException : Exception
{
    public EntraDirectoryException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Graph said the delta link is no longer valid: start a new delta round.</summary>
public sealed class EntraDeltaExpiredException : EntraDirectoryException
{
    public EntraDeltaExpiredException() : base("The directory change feed expired; a full sync is needed.") { }
}

/// <summary>
/// Read-only access to a company's Microsoft Entra directory with the app's application permissions
/// (User.Read.All, GroupMember.Read.All). Every call names the tenant: a company only ever reads its own.
/// </summary>
public interface IEntraDirectory
{
    /// <summary>The app's client id and secret are configured (otherwise nothing can be read).</summary>
    bool Configured { get; }
    /// <summary>The app's client id (for the admin-consent URL).</summary>
    string? ClientId { get; }
    Task<IReadOnlyList<EntraUser>> SearchUsersAsync(string tenantId, string query, int top = 10, CancellationToken ct = default);
    Task<IReadOnlyList<EntraGroup>> SearchGroupsAsync(string tenantId, string query, int top = 10, CancellationToken ct = default);
    /// <returns>null when the user doesn't exist (deleted).</returns>
    Task<EntraUser?> GetUserAsync(string tenantId, string userId, CancellationToken ct = default);
    Task<EntraGroup?> GetGroupAsync(string tenantId, string groupId, CancellationToken ct = default);
    /// <returns>null when the user doesn't exist.</returns>
    Task<bool?> IsAccountEnabledAsync(string tenantId, string userId, CancellationToken ct = default);
    /// <summary>Every group the user is in, directly or through nested groups.</summary>
    Task<IReadOnlyList<string>> TransitiveGroupsOfUserAsync(string tenantId, string userId, CancellationToken ct = default);
    /// <summary>Everyone in the group, nested groups included.</summary>
    Task<EntraGroupMembers> TransitiveMembersAsync(string tenantId, string groupId, CancellationToken ct = default);
    /// <summary>What changed in these groups (membership or name) since <paramref name="deltaLink"/>; without one, every group counts as changed.</summary>
    Task<EntraGroupDelta> GroupDeltaAsync(string tenantId, IReadOnlyCollection<string> groupIds, string? deltaLink, CancellationToken ct = default);
    /// <summary>Users whose account was enabled / disabled or deleted since <paramref name="deltaLink"/>; without one, every user.</summary>
    Task<EntraUserDelta> UserDeltaAsync(string tenantId, string? deltaLink, CancellationToken ct = default);
    /// <summary>Gets a token for the tenant and reads one user: proves the consent is in place.</summary>
    Task VerifyAsync(string tenantId, CancellationToken ct = default);
}

/// <summary>
/// <see cref="IEntraDirectory"/> over Microsoft Graph v1.0 with an app-only token (client credentials) from the
/// existing Microsoft sign-in app (<c>Authentication:Bff:Microsoft</c> client id + secret).
/// </summary>
public sealed class EntraGraphDirectory : IEntraDirectory
{
    private const string Graph = "https://graph.microsoft.com/v1.0";
    private const string UserSelect = "id,displayName,mail,userPrincipalName,accountEnabled,userType,jobTitle";
    private static readonly ConcurrentDictionary<string, (string Token, DateTime Expires)> Tokens = new();
    private readonly HttpClient _http;
    private readonly BffAuthenticationOptions.BffMicrosoftOAuthOptions _app;
    private readonly ILogger<EntraGraphDirectory> _log;

    public EntraGraphDirectory(HttpClient http, IOptions<BffAuthenticationOptions> bff, ILogger<EntraGraphDirectory> log)
    {
        _http = http;
        _app = bff.Value.Microsoft;
        _log = log;
    }

    public bool Configured => !string.IsNullOrWhiteSpace(_app.ClientId) && !string.IsNullOrWhiteSpace(_app.ClientSecret);
    public string? ClientId => string.IsNullOrWhiteSpace(_app.ClientId) ? null : _app.ClientId;

    private static string Tenant(string tenantId) =>
        Guid.TryParse(tenantId, out var g) ? g.ToString() : throw new EntraDirectoryException("The directory tenant id is not valid.");

    private static string Id(string id) =>
        Guid.TryParse(id, out var g) ? g.ToString() : throw new EntraDirectoryException("Not a directory object id.");

    private async Task<string> TokenAsync(string tenantId, CancellationToken ct)
    {
        var tenant = Tenant(tenantId);
        if (Tokens.TryGetValue(tenant, out var t) && t.Expires > DateTime.UtcNow.AddMinutes(5)) return t.Token;
        if (!Configured) throw new EntraDirectoryException("The Microsoft app isn't configured on this server (Authentication:Bff:Microsoft).");
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = _app.ClientId,
                ["client_secret"] = _app.ClientSecret,
                ["scope"] = "https://graph.microsoft.com/.default",
                ["grant_type"] = "client_credentials",
            }),
        };
        using var res = await _http.SendAsync(req, ct);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        if (!res.IsSuccessStatusCode || !doc.RootElement.TryGetProperty("access_token", out var at))
        {
            var code = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : res.StatusCode.ToString();
            // never log the response body: it can echo request details
            _log.LogWarning("Entra token request for tenant {Tenant} failed: {Code}", tenant, code);
            throw new EntraDirectoryException(code is "invalid_client" or "unauthorized_client"
                ? "ValuePulse couldn't sign in to the directory: the app's credentials were refused."
                : "ValuePulse couldn't get access to the directory. An Entra administrator may need to grant consent again.");
        }
        var expires = DateTime.UtcNow.AddSeconds(doc.RootElement.TryGetProperty("expires_in", out var ei) && ei.TryGetInt32(out var s) ? s : 3600);
        Tokens[tenant] = (at.GetString()!, expires);
        return at.GetString()!;
    }

    private async Task<JsonDocument?> GetAsync(string tenantId, string url, CancellationToken ct, bool eventual = false, bool allowNotFound = false)
    {
        // next/delta links come back from Graph: the token is only ever sent to Graph itself
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://graph.microsoft.com/", StringComparison.OrdinalIgnoreCase))
            throw new EntraDirectoryException("Unexpected directory link.");
        var token = await TokenAsync(tenantId, ct);
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url.StartsWith("https://", StringComparison.Ordinal) ? url : Graph + url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (eventual) req.Headers.Add("ConsistencyLevel", "eventual");
            req.Headers.Add("Prefer", "odata.maxpagesize=999");
            using var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.NotFound && allowNotFound) return null;
            if ((res.StatusCode == (HttpStatusCode)429 || res.StatusCode == HttpStatusCode.ServiceUnavailable) && attempt < 3)
            {
                var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt);
                await Task.Delay(wait > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait, ct);
                continue;
            }
            var body = await res.Content.ReadAsStringAsync(ct);
            if (res.IsSuccessStatusCode) return JsonDocument.Parse(body);
            string? code = null;
            try { using var e = JsonDocument.Parse(body); code = e.RootElement.GetProperty("error").GetProperty("code").GetString(); } catch { }
            if (res.StatusCode == HttpStatusCode.Gone || code is "syncStateNotFound" or "resyncRequired" or "SyncStateNotFound")
                throw new EntraDeltaExpiredException();
            if (res.StatusCode == HttpStatusCode.Unauthorized) Tokens.TryRemove(Tenant(tenantId), out _);
            _log.LogWarning("Graph {Status} {Code} for tenant {Tenant}", (int)res.StatusCode, code, Tenant(tenantId));
            throw new EntraDirectoryException(res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized
                ? "The directory refused the request: ask an Entra administrator to grant ValuePulse User.Read.All and GroupMember.Read.All (admin consent)."
                : $"The directory didn't answer ({(int)res.StatusCode}{(code != null ? " " + code : "")}).");
        }
    }

    /// <summary>All pages of a collection.</summary>
    private async IAsyncEnumerable<JsonElement> PagesAsync(string tenantId, string url, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct, bool eventual = false)
    {
        string? next = url;
        var pages = 0;
        while (next != null && pages++ < 2000)
        {
            using var doc = await GetAsync(tenantId, next, ct, eventual);
            if (doc == null) yield break;
            foreach (var v in doc.RootElement.GetProperty("value").EnumerateArray()) yield return v.Clone();
            next = doc.RootElement.TryGetProperty("@odata.nextLink", out var n) ? n.GetString() : null;
        }
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool? Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    private static EntraUser ToUser(JsonElement e) => new(
        Str(e, "id")!.ToLowerInvariant(), Str(e, "displayName") ?? Str(e, "userPrincipalName") ?? "", Str(e, "mail"), Str(e, "userPrincipalName"),
        Bool(e, "accountEnabled"), Str(e, "userType"), Str(e, "jobTitle"));

    private static EntraGroup ToGroup(JsonElement e) => new(Str(e, "id")!.ToLowerInvariant(), Str(e, "displayName") ?? "", Str(e, "description"), Str(e, "mail"));

    /// <summary>Graph $search terms are quoted; quotes and backslashes in what people type are dropped.</summary>
    private static string Term(string q) => new string(q.Where(c => c != '"' && c != '\\').ToArray()).Trim();

    public async Task<IReadOnlyList<EntraUser>> SearchUsersAsync(string tenantId, string query, int top = 10, CancellationToken ct = default)
    {
        var q = Term(query);
        if (q.Length < 2) return Array.Empty<EntraUser>();
        var search = Uri.EscapeDataString($"\"displayName:{q}\" OR \"mail:{q}\" OR \"userPrincipalName:{q}\"");
        using var doc = await GetAsync(tenantId, $"/users?$search={search}&$select={UserSelect}&$top={Math.Clamp(top, 1, 50)}", ct, eventual: true);
        return doc!.RootElement.GetProperty("value").EnumerateArray().Select(ToUser).ToList();
    }

    public async Task<IReadOnlyList<EntraGroup>> SearchGroupsAsync(string tenantId, string query, int top = 10, CancellationToken ct = default)
    {
        var q = Term(query);
        if (q.Length < 2) return Array.Empty<EntraGroup>();
        var search = Uri.EscapeDataString($"\"displayName:{q}\" OR \"mail:{q}\"");
        using var doc = await GetAsync(tenantId, $"/groups?$search={search}&$select=id,displayName,description,mail&$top={Math.Clamp(top, 1, 50)}", ct, eventual: true);
        return doc!.RootElement.GetProperty("value").EnumerateArray().Select(ToGroup).ToList();
    }

    public async Task<EntraUser?> GetUserAsync(string tenantId, string userId, CancellationToken ct = default)
    {
        using var doc = await GetAsync(tenantId, $"/users/{Id(userId)}?$select={UserSelect}", ct, allowNotFound: true);
        return doc == null ? null : ToUser(doc.RootElement);
    }

    public async Task<EntraGroup?> GetGroupAsync(string tenantId, string groupId, CancellationToken ct = default)
    {
        using var doc = await GetAsync(tenantId, $"/groups/{Id(groupId)}?$select=id,displayName,description,mail", ct, allowNotFound: true);
        return doc == null ? null : ToGroup(doc.RootElement);
    }

    public async Task<bool?> IsAccountEnabledAsync(string tenantId, string userId, CancellationToken ct = default)
    {
        var u = await GetUserAsync(tenantId, userId, ct);
        return u == null ? null : u.AccountEnabled ?? true;
    }

    public async Task<IReadOnlyList<string>> TransitiveGroupsOfUserAsync(string tenantId, string userId, CancellationToken ct = default)
    {
        var ids = new List<string>();
        await foreach (var g in PagesAsync(tenantId, $"/users/{Id(userId)}/transitiveMemberOf/microsoft.graph.group?$select=id&$top=999", ct))
            if (Str(g, "id") is { } id) ids.Add(id.ToLowerInvariant());
        return ids;
    }

    public async Task<EntraGroupMembers> TransitiveMembersAsync(string tenantId, string groupId, CancellationToken ct = default)
    {
        var users = new List<EntraUser>();
        var groups = new List<string>();
        await foreach (var e in PagesAsync(tenantId, $"/groups/{Id(groupId)}/transitiveMembers?$select={UserSelect}&$top=999", ct))
        {
            var type = Str(e, "@odata.type");
            if (type == "#microsoft.graph.user") users.Add(ToUser(e));
            else if (type == "#microsoft.graph.group" && Str(e, "id") is { } gid) groups.Add(gid.ToLowerInvariant());
        }
        return new EntraGroupMembers(users, groups);
    }

    public async Task<EntraGroupDelta> GroupDeltaAsync(string tenantId, IReadOnlyCollection<string> groupIds, string? deltaLink, CancellationToken ct = default)
    {
        if (groupIds.Count == 0) return new EntraGroupDelta(Array.Empty<EntraGroupChange>(), null);
        // Graph filters a group delta by at most 50 ids: more than that, report everything changed (full recompute)
        if (groupIds.Count > 50) return new EntraGroupDelta(groupIds.Select(g => new EntraGroupChange(g, null, false)).ToList(), null);
        var url = deltaLink ?? "/groups/delta?$select=id,displayName,members&$filter=" +
            Uri.EscapeDataString(string.Join(" or ", groupIds.Select(g => $"id eq '{Id(g)}'")));
        var changes = new List<EntraGroupChange>();
        string? next = url, link = null;
        var pages = 0;
        while (next != null && pages++ < 2000)
        {
            using var doc = await GetAsync(tenantId, next, ct);
            foreach (var e in doc!.RootElement.GetProperty("value").EnumerateArray())
                if (Str(e, "id") is { } id) changes.Add(new EntraGroupChange(id.ToLowerInvariant(), Str(e, "displayName"), e.TryGetProperty("@removed", out _)));
            next = doc.RootElement.TryGetProperty("@odata.nextLink", out var n) ? n.GetString() : null;
            if (doc.RootElement.TryGetProperty("@odata.deltaLink", out var d)) link = d.GetString();
        }
        return new EntraGroupDelta(changes, link);
    }

    public async Task<EntraUserDelta> UserDeltaAsync(string tenantId, string? deltaLink, CancellationToken ct = default)
    {
        var changes = new List<EntraUserChange>();
        string? next = deltaLink ?? "/users/delta?$select=id,accountEnabled", link = null;
        var pages = 0;
        while (next != null && pages++ < 5000)
        {
            using var doc = await GetAsync(tenantId, next, ct);
            foreach (var e in doc!.RootElement.GetProperty("value").EnumerateArray())
                if (Str(e, "id") is { } id) changes.Add(new EntraUserChange(id.ToLowerInvariant(), Bool(e, "accountEnabled"), e.TryGetProperty("@removed", out _)));
            next = doc.RootElement.TryGetProperty("@odata.nextLink", out var n) ? n.GetString() : null;
            if (doc.RootElement.TryGetProperty("@odata.deltaLink", out var d)) link = d.GetString();
        }
        return new EntraUserDelta(changes, link);
    }

    public async Task VerifyAsync(string tenantId, CancellationToken ct = default)
    {
        using var _ = await GetAsync(tenantId, "/users?$select=id&$top=1", ct);
        using var __ = await GetAsync(tenantId, "/groups?$select=id&$top=1", ct);
    }
}

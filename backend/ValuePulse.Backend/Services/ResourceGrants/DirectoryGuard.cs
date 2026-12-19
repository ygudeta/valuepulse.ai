using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// Company-wide governance switches, kept in the graph store (no schema migration): today only whether resources
/// nobody has restricted yet are open to every role that has the area's permission ("open", the historical
/// behaviour) or closed to all but their owner and the people who manage access ("closed").
/// </summary>
public sealed class GovernanceSettingsDoc : ArangoVertex
{
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    /// <summary>open | closed</summary>
    [JsonPropertyName("accessDefault")] public string AccessDefault { get; set; } = "open";
    /// <summary>Who must use a second factor at sign-in: off | admins | everyone (the default).</summary>
    [JsonPropertyName("mfaPolicy")] public string MfaPolicy { get; set; } = "everyone";
    /// <summary>Days people who haven't set up an authenticator may keep working (with a reminder) once it is required.</summary>
    [JsonPropertyName("mfaGraceDays")] public int MfaGraceDays { get; set; } = 7;
    /// <summary>When the current policy started (the grace period counts from here, or from when the person joined).</summary>
    [JsonPropertyName("mfaSince")] public DateTime? MfaSince { get; set; }
    /// <summary>Microsoft Entra tenants (tid) whose people may claim this company's accounts by email, and join it.</summary>
    [JsonPropertyName("entraTenantIds")] public List<string> EntraTenantIds { get; set; } = new();
    /// <summary>Google Workspace domains (the hd claim) whose people may join this company.</summary>
    [JsonPropertyName("googleDomains")] public List<string> GoogleDomains { get; set; } = new();
    /// <summary>People from those tenants/domains who have no account yet join automatically, as New member.</summary>
    [JsonPropertyName("autoJoin")] public bool AutoJoin { get; set; }
    /// <summary>The connected Microsoft Entra directory (automatic identity management), or null.</summary>
    [JsonPropertyName("directory")] public EntraDirectoryState? Directory { get; set; }
    /// <summary>The connected Google Workspace directory, or null.</summary>
    [JsonPropertyName("googleDirectory")] public GoogleDirectoryState? GoogleDirectory { get; set; }
    /// <summary>PulseIQ "Certified sources only" company default: off | on | choose. Null = never set (configuration fallback, then off).</summary>
    [JsonPropertyName("certifiedSourcesMode")] public string? CertifiedSourcesMode { get; set; }
    [JsonPropertyName("updatedBy")] public string? UpdatedBy { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// A company's Microsoft Entra directory connection: ValuePulse reads users and groups from it on demand with the
/// app's own (application) permissions, granted once by an Entra admin (admin consent). No SCIM app.
/// </summary>
public sealed class EntraDirectoryState
{
    /// <summary>pending (waiting for the admin consent) | connected | error | disconnected</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "disconnected";
    [JsonPropertyName("tenantId")] public string? TenantId { get; set; }
    /// <summary>One-time value carried through the admin-consent round trip (identifies the company on return).</summary>
    [JsonPropertyName("consentState")] public string? ConsentState { get; set; }
    [JsonPropertyName("consentRedirectUri")] public string? ConsentRedirectUri { get; set; }
    [JsonPropertyName("consentReturnUrl")] public string? ConsentReturnUrl { get; set; }
    [JsonPropertyName("consentRequestedAt")] public DateTime? ConsentRequestedAt { get; set; }
    [JsonPropertyName("consentRequestedBy")] public long? ConsentRequestedBy { get; set; }
    [JsonPropertyName("connectedAt")] public DateTime? ConnectedAt { get; set; }
    [JsonPropertyName("connectedBy")] public string? ConnectedBy { get; set; }
    [JsonPropertyName("lastError")] public string? LastError { get; set; }
    [JsonPropertyName("lastSyncAt")] public DateTime? LastSyncAt { get; set; }
    [JsonPropertyName("lastSyncTrigger")] public string? LastSyncTrigger { get; set; }
    [JsonPropertyName("lastSync")] public DirectorySyncCounts? LastSync { get; set; }
    /// <summary>Graph delta links: users (account enabled / deleted) and the watched groups.</summary>
    [JsonPropertyName("userDeltaLink")] public string? UserDeltaLink { get; set; }
    [JsonPropertyName("groupDeltaLink")] public string? GroupDeltaLink { get; set; }
    /// <summary>Which groups <see cref="GroupDeltaLink"/> watches (a new set starts a new delta).</summary>
    [JsonPropertyName("groupDeltaKey")] public string? GroupDeltaKey { get; set; }
    /// <summary>People the directory sync deactivated (account disabled or deleted in Entra): re-enabled there, they come back.</summary>
    [JsonPropertyName("deactivatedUserIds")] public List<long> DeactivatedUserIds { get; set; } = new();

    [JsonIgnore] public bool Connected => Status == "connected" && !string.IsNullOrWhiteSpace(TenantId);
}

/// <summary>
/// A company's Google Workspace directory connection: a Workspace administrator signs in once and grants ValuePulse
/// read-only access to users and groups (Admin SDK Directory API); ValuePulse keeps the refresh token, encrypted.
/// </summary>
public sealed class GoogleDirectoryState
{
    /// <summary>pending | connected | error | disconnected</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "disconnected";
    /// <summary>The Workspace account (customer) id, e.g. C01abc23d.</summary>
    [JsonPropertyName("customerId")] public string? CustomerId { get; set; }
    /// <summary>The primary domain of the administrator who connected it.</summary>
    [JsonPropertyName("domain")] public string? Domain { get; set; }
    [JsonPropertyName("adminEmail")] public string? AdminEmail { get; set; }
    /// <summary>The OAuth refresh token, encrypted with the server's data-protection keys. Never returned by the API.</summary>
    [JsonPropertyName("refreshTokenProtected")] public string? RefreshTokenProtected { get; set; }
    [JsonPropertyName("consentState")] public string? ConsentState { get; set; }
    [JsonPropertyName("consentRedirectUri")] public string? ConsentRedirectUri { get; set; }
    [JsonPropertyName("consentReturnUrl")] public string? ConsentReturnUrl { get; set; }
    [JsonPropertyName("consentRequestedAt")] public DateTime? ConsentRequestedAt { get; set; }
    [JsonPropertyName("consentRequestedBy")] public long? ConsentRequestedBy { get; set; }
    [JsonPropertyName("connectedAt")] public DateTime? ConnectedAt { get; set; }
    [JsonPropertyName("connectedBy")] public string? ConnectedBy { get; set; }
    [JsonPropertyName("lastError")] public string? LastError { get; set; }
    [JsonPropertyName("lastSyncAt")] public DateTime? LastSyncAt { get; set; }
    [JsonPropertyName("lastSyncTrigger")] public string? LastSyncTrigger { get; set; }
    [JsonPropertyName("lastSync")] public DirectorySyncCounts? LastSync { get; set; }
    /// <summary>People the sync deactivated (suspended or deleted in Workspace): restored there, they come back.</summary>
    [JsonPropertyName("deactivatedUserIds")] public List<long> DeactivatedUserIds { get; set; } = new();

    [JsonIgnore] public bool Connected => Status == "connected" && !string.IsNullOrWhiteSpace(CustomerId) && !string.IsNullOrWhiteSpace(RefreshTokenProtected);
}

public sealed class DirectorySyncCounts
{
    [JsonPropertyName("added")] public int Added { get; set; }
    [JsonPropertyName("removed")] public int Removed { get; set; }
    [JsonPropertyName("deactivated")] public int Deactivated { get; set; }
    [JsonPropertyName("reactivated")] public int Reactivated { get; set; }
    /// <summary>Removals held back because they would leave nobody able to administer access.</summary>
    [JsonPropertyName("keptForSafety")] public int KeptForSafety { get; set; }
    /// <summary>People in linked groups who have no ValuePulse account yet (they join on first sign-in).</summary>
    [JsonPropertyName("notSignedUp")] public int NotSignedUp { get; set; }
    [JsonPropertyName("groups")] public int Groups { get; set; }
}

/// <summary>The company's governance settings could not be read, so they are not written either.</summary>
public sealed class GovernanceSettingsUnavailableException : Exception
{
    public GovernanceSettingsUnavailableException(long companyId)
        : base($"Governance settings for company {companyId} could not be read; nothing was saved.") { }
}

public sealed class GovernanceSettingsService
{
    public const string Collection = "GovernanceSettings";
    private static readonly ConcurrentDictionary<long, (GovernanceSettingsDoc Doc, DateTime At)> Cache = new();
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private static bool _ready;
    private readonly ArangoGraphService _arango;
    private readonly ILogger<GovernanceSettingsService> _log;

    public GovernanceSettingsService(ArangoGraphService arango, ILogger<GovernanceSettingsService> log) { _arango = arango; _log = log; }

    private async Task EnsureAsync()
    {
        if (_ready) return;
        try { await _arango.CreateCollectionAsync(Collection); }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
        _ready = true;
    }

    public async Task<GovernanceSettingsDoc> GetAsync(long companyId) => (await GetWithStatusAsync(companyId)).Doc;

    /// <summary>
    /// The settings, and whether they could be trusted: Readable is false only when the store failed and nothing was ever
    /// loaded for this company (a stale cached copy still counts as readable, it is the last known value).
    /// </summary>
    public async Task<(GovernanceSettingsDoc Doc, bool Readable)> GetWithStatusAsync(long companyId)
    {
        if (Cache.TryGetValue(companyId, out var hit) && DateTime.UtcNow - hit.At < Ttl) return (hit.Doc, true);
        GovernanceSettingsDoc doc;
        try
        {
            await EnsureAsync();
            doc = (await _arango.QueryAsync<GovernanceSettingsDoc>("FOR d IN @@c FILTER d._key == @k RETURN d",
                       new Dictionary<string, object> { { "@c", Collection }, { "k", $"c{companyId}" } })).FirstOrDefault()
                  ?? new GovernanceSettingsDoc { CompanyId = companyId };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // keep the last known value; with none, callers that must fail closed (Certified sources only) see Readable=false
            _log.LogWarning(ex, "Governance settings unavailable for company {Company}", companyId);
            return hit.Doc != null ? (hit.Doc, true) : (new GovernanceSettingsDoc { CompanyId = companyId }, false);
        }
        Cache[companyId] = (doc, DateTime.UtcNow);
        return (doc, true);
    }

    public async Task<GovernanceSettingsDoc> SaveAsync(long companyId, string accessDefault, string? by)
    {
        await EnsureAsync();
        Cache.TryRemove(companyId, out _);
        var doc = await GetAsync(companyId);
        doc.Key = $"c{companyId}";
        doc.AccessDefault = accessDefault == "closed" ? "closed" : "open";
        doc.UpdatedBy = by;
        doc.UpdatedAt = DateTime.UtcNow;
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        Cache[companyId] = (doc, DateTime.UtcNow);
        return doc;
    }

    /// <summary>
    /// Saves the PulseIQ "Certified sources only" company default (off | on | choose). The whole settings document is
    /// written back, so when the current one can't be read nothing is written: saving over an empty stand-in would wipe
    /// the company's sign-in and directory settings. Throws <see cref="GovernanceSettingsUnavailableException"/> then.
    /// </summary>
    public async Task<GovernanceSettingsDoc> SaveCertifiedSourcesAsync(long companyId, string mode, string? by)
    {
        await EnsureAsync();
        Cache.TryRemove(companyId, out _);
        var (doc, readable) = await GetWithStatusAsync(companyId);
        if (!readable) throw new GovernanceSettingsUnavailableException(companyId);
        doc.Key = $"c{companyId}";
        doc.CertifiedSourcesMode = mode is "on" or "choose" ? mode : "off";
        doc.UpdatedBy = by;
        doc.UpdatedAt = DateTime.UtcNow;
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        Cache[companyId] = (doc, DateTime.UtcNow);
        return doc;
    }

    /// <summary>Saves the organization sign-in settings (trusted Entra tenants, Google Workspace domains, auto-join).</summary>
    public async Task<GovernanceSettingsDoc> SaveSignInAsync(long companyId, List<string> tenants, List<string> domains, bool autoJoin, string? by)
    {
        await EnsureAsync();
        Cache.TryRemove(companyId, out _);
        var doc = await GetAsync(companyId);
        doc.Key = $"c{companyId}";
        doc.EntraTenantIds = tenants.Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0).Distinct().ToList();
        doc.GoogleDomains = domains.Select(d => d.Trim().ToLowerInvariant()).Where(d => d.Length > 0).Distinct().ToList();
        doc.AutoJoin = autoJoin;
        doc.UpdatedBy = by;
        doc.UpdatedAt = DateTime.UtcNow;
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        Cache[companyId] = (doc, DateTime.UtcNow);
        return doc;
    }

    /// <summary>Saves the company's Entra directory connection state (changed by <paramref name="change"/>).</summary>
    public async Task<GovernanceSettingsDoc> SaveDirectoryAsync(long companyId, Action<EntraDirectoryState> change, string? by = null)
    {
        await EnsureAsync();
        Cache.TryRemove(companyId, out _);
        var doc = await GetAsync(companyId);
        doc.Key = $"c{companyId}";
        doc.Directory ??= new EntraDirectoryState();
        change(doc.Directory);
        if (by != null) { doc.UpdatedBy = by; doc.UpdatedAt = DateTime.UtcNow; }
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        Cache[companyId] = (doc, DateTime.UtcNow);
        return doc;
    }

    /// <summary>Saves the company's Google Workspace directory connection state.</summary>
    public async Task<GovernanceSettingsDoc> SaveGoogleDirectoryAsync(long companyId, Action<GoogleDirectoryState> change, string? by = null)
    {
        await EnsureAsync();
        Cache.TryRemove(companyId, out _);
        var doc = await GetAsync(companyId);
        doc.Key = $"c{companyId}";
        doc.GoogleDirectory ??= new GoogleDirectoryState();
        change(doc.GoogleDirectory);
        if (by != null) { doc.UpdatedBy = by; doc.UpdatedAt = DateTime.UtcNow; }
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        Cache[companyId] = (doc, DateTime.UtcNow);
        return doc;
    }

    /// <summary>The company waiting for this Google sign-in round trip, or null.</summary>
    public async Task<GovernanceSettingsDoc?> ByGoogleConsentStateAsync(string state)
    {
        if (string.IsNullOrWhiteSpace(state)) return null;
        await EnsureAsync();
        return (await _arango.QueryAsync<GovernanceSettingsDoc>("FOR d IN @@c FILTER d.googleDirectory.consentState == @s LIMIT 1 RETURN d",
            new Dictionary<string, object> { { "@c", Collection }, { "s", state } })).FirstOrDefault();
    }

    /// <summary>Companies with a connected Google Workspace directory.</summary>
    public async Task<List<long>> GoogleDirectoryCompaniesAsync()
    {
        await EnsureAsync();
        return await _arango.QueryAsync<long>("FOR d IN @@c FILTER d.googleDirectory.status == 'connected' RETURN d.companyId",
            new Dictionary<string, object> { { "@c", Collection } });
    }

    /// <summary>The company with this Google Workspace account connected, or null.</summary>
    public async Task<GovernanceSettingsDoc?> GoogleCustomerOwnerAsync(string customerId)
    {
        await EnsureAsync();
        return (await _arango.QueryAsync<GovernanceSettingsDoc>("FOR d IN @@c FILTER d.googleDirectory.customerId == @v AND d.googleDirectory.status == 'connected' LIMIT 1 RETURN d",
            new Dictionary<string, object> { { "@c", Collection }, { "v", customerId } })).FirstOrDefault();
    }

    /// <summary>The company waiting for this admin-consent round trip, or null.</summary>
    public async Task<GovernanceSettingsDoc?> ByConsentStateAsync(string state)
    {
        if (string.IsNullOrWhiteSpace(state)) return null;
        await EnsureAsync();
        return (await _arango.QueryAsync<GovernanceSettingsDoc>("FOR d IN @@c FILTER d.directory.consentState == @s LIMIT 1 RETURN d",
            new Dictionary<string, object> { { "@c", Collection }, { "s", state } })).FirstOrDefault();
    }

    /// <summary>Companies with a connected Entra directory.</summary>
    public async Task<List<long>> DirectoryCompaniesAsync()
    {
        await EnsureAsync();
        return await _arango.QueryAsync<long>("FOR d IN @@c FILTER d.directory.status == 'connected' RETURN d.companyId",
            new Dictionary<string, object> { { "@c", Collection } });
    }

    /// <summary>The company that registered this Entra tenant or Google domain (each belongs to one company), or null.</summary>
    public async Task<GovernanceSettingsDoc?> OwnerOfAsync(string? tenantId, string? googleDomain)
    {
        if (string.IsNullOrWhiteSpace(tenantId) && string.IsNullOrWhiteSpace(googleDomain)) return null;
        await EnsureAsync();
        var aql = string.IsNullOrWhiteSpace(tenantId)
            ? "FOR d IN @@c FILTER @v IN (d.googleDomains || []) LIMIT 1 RETURN d"
            : "FOR d IN @@c FILTER @v IN (d.entraTenantIds || []) LIMIT 1 RETURN d";
        var v = (string.IsNullOrWhiteSpace(tenantId) ? googleDomain! : tenantId!).Trim().ToLowerInvariant();
        return (await _arango.QueryAsync<GovernanceSettingsDoc>(aql, new Dictionary<string, object> { { "@c", Collection }, { "v", v } })).FirstOrDefault();
    }

    /// <summary>Saves the sign-in second-factor policy; a stricter policy (or a first save) restarts the grace period.</summary>
    public async Task<GovernanceSettingsDoc> SaveMfaAsync(long companyId, string policy, int graceDays, string? by)
    {
        await EnsureAsync();
        Cache.TryRemove(companyId, out _);
        var doc = await GetAsync(companyId);
        static int Rank(string p) => p switch { "everyone" => 2, "admins" => 1, _ => 0 };
        if (doc.MfaSince == null || Rank(policy) > Rank(doc.MfaPolicy)) doc.MfaSince = DateTime.UtcNow;
        doc.Key = $"c{companyId}";
        doc.MfaPolicy = policy;
        doc.MfaGraceDays = Math.Clamp(graceDays, 0, 90);
        doc.UpdatedBy = by;
        doc.UpdatedAt = DateTime.UtcNow;
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        Cache[companyId] = (doc, DateTime.UtcNow);
        return doc;
    }
}

/// <summary>
/// Rules for the people directory (users and roles), so nobody can give themselves or others more than they hold:
/// 1. changing users and roles needs the matching users:/roles: permission;
/// 2. no escalation: a role can only be given permissions the caller holds, and a person can only be put in a role
///    whose permissions the caller holds;
/// 3. no lock-out: a change that would leave the company without an active person able to manage roles is refused.
/// </summary>
public sealed class DirectoryGuard
{
    /// <summary>What it takes to administer access: edit roles, assign people to them, edit users.</summary>
    private static readonly (string Scope, string Perm)[] AdminCore =
    {
        ("roles", "roleUpdate"), ("roles", "roleMemberCreate"), ("users", "userUpdate"),
    };

    private readonly AppDbContext _db;
    private readonly EffectiveAccessService _access;
    public DirectoryGuard(AppDbContext db, EffectiveAccessService access) { _db = db; _access = access; }

    public static bool Has(ClaimsPrincipal user, string scope, string perm) => JwtScopeClaims.HasScope(user, scope, perm);

    /// <summary>
    /// The roles every company is set up with. Sign-in, auto-join, support access and the back office find them by
    /// name, so they can't be renamed or deleted (their permissions and members can still change).
    /// </summary>
    public static readonly string[] BuiltInRoles = { "Superadmin", "Member", Auth.ExternalAccountLinker.NewMemberRole };
    public static bool IsBuiltInRole(string? name) => name != null && BuiltInRoles.Any(b => string.Equals(b, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The permissions in <paramref name="scopes"/> the caller doesn't hold (empty = fine).</summary>
    public static List<string> Missing(ClaimsPrincipal user, IDictionary<string, List<string>>? scopes) =>
        (scopes ?? new Dictionary<string, List<string>>())
        .SelectMany(kv => (kv.Value ?? new()).Select(p => (kv.Key, p)))
        .Where(x => !MayGrant(user, x.Key, x.p)
            // whoever approves what agents ask for may let them ask: "Ask for approval" starts on no role, for agent roles
            && !(x is ("approvals", "request") && Has(user, "approvals", "decide")))
        .Select(x => $"{x.Key}:{x.p}")
        .Distinct().ToList();

    /// <summary>
    /// What a caller may hand out: what they hold. Sandbox permissions are also a company administrator's to give,
    /// because no role holds them when the feature is switched on. Holding them still takes a role that has them.
    /// </summary>
    public static bool MayGrant(ClaimsPrincipal user, string scope, string perm) =>
        Has(user, scope, perm)
        || (scope == "sandboxes" && Has(user, "company", "companyUpdate") && user.FindFirst("principal_type")?.Value != "service");

    public static string EscalationMessage(List<string> missing) =>
        $"You can't hand out permissions you don't have yourself ({string.Join(", ", missing.Take(4))}{(missing.Count > 4 ? $" and {missing.Count - 4} more" : "")}).";

    /// <returns>null when the caller may put people in this role; otherwise why not.</returns>
    public async Task<string?> CanAssignRoleAsync(ClaimsPrincipal user, long companyId, long roleId)
    {
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roleId && r.CompanyId == companyId);
        if (role == null) return "That role doesn't exist in your company.";
        if (Auth.AgentRules.IsAgentRole(role.Name)) return $"\"{role.Name}\" is an agent role: only AI agents can hold it (Access management → Agents).";
        var missing = Missing(user, role.Scopes);
        return missing.Count == 0 ? null : $"You can't put people in the \"{role.Name}\" role: it has permissions you don't hold ({string.Join(", ", missing.Take(4))}{(missing.Count > 4 ? "…" : "")}).";
    }

    /// <summary>
    /// After the proposed change, is there still an active person who can administer access — counting every source
    /// (roles, teams and what they inherit, permissions added)?
    /// </summary>
    public async Task<string?> LockoutReasonAsync(long companyId,
        Func<long, (long RoleId, string? Status), (long RoleId, string? Status)?>? userChange = null,
        Func<long, Dictionary<string, List<string>>, Dictionary<string, List<string>>?>? roleChange = null,
        Func<long, List<long>, List<long>>? extraRoles = null,
        Func<List<AccessTeamDoc>, List<AccessTeamDoc>>? teams = null)
    {
        var all = await _access.ForCompanyAsync(companyId, null,
            new EffectiveAccessService.Overrides { User = userChange, Role = roleChange, ExtraRoles = extraRoles, Teams = teams }, activeOnly: true);
        return all.Values.Any(ea => AdminCore.All(x => ea.Has(x.Scope, x.Perm)))
            ? null
            : "This change would leave nobody able to manage users and roles. Give another active person an administrator role first.";
    }
}

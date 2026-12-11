using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// A team: people who share platform permissions (after MuleSoft's teams). Teams form one tree under the company's
/// "Everyone" team, which every active person belongs to; a team passes its permissions down to its child teams.
/// Maintainers may manage the team's members. Kept in the graph store.
/// </summary>
public sealed class AccessTeamDoc : ArangoVertex
{
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    /// <summary>null only for the Everyone team</summary>
    [JsonPropertyName("parentKey")] public string? ParentKey { get; set; }
    [JsonPropertyName("everyone")] public bool Everyone { get; set; }
    [JsonPropertyName("permissions")] public Dictionary<string, List<string>> Permissions { get; set; } = new();
    [JsonPropertyName("members")] public List<AccessTeamMember> Members { get; set; } = new();
    [JsonPropertyName("createdBy")] public string? CreatedBy { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>
    /// Microsoft Entra groups linked to the team (automatic identity management): their members, nested groups
    /// included, are the team's managed members (source "entra"), kept in step at sign-in and by the directory sync.
    /// </summary>
    [JsonPropertyName("entraGroups")] public List<EntraGroupLink> EntraGroups { get; set; } = new();
    /// <summary>Google Workspace groups linked to the team, the same way (managed members with source "google").</summary>
    [JsonPropertyName("googleGroups")] public List<EntraGroupLink> GoogleGroups { get; set; } = new();

    /// <summary>The linked groups of one directory ("entra" or "google").</summary>
    public List<EntraGroupLink> LinksOf(string source) => source == EntraGroupLink.GoogleSource ? (GoogleGroups ??= new()) : (EntraGroups ??= new());

    /// <summary>A deep copy (teams from the cache are shared: change a copy, then save it).</summary>
    public AccessTeamDoc Copy() => new()
    {
        Key = Key, CompanyId = CompanyId, Name = Name, Description = Description, ParentKey = ParentKey, Everyone = Everyone,
        Permissions = Permissions.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()),
        Members = Members.Select(m => m.Copy()).ToList(),
        CreatedBy = CreatedBy, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt,
        EntraGroups = (EntraGroups ?? new()).Select(g => g.Copy()).ToList(),
        GoogleGroups = (GoogleGroups ?? new()).Select(g => g.Copy()).ToList(),
    };
}

public sealed class AccessTeamMember
{
    [JsonPropertyName("userId")] public long UserId { get; set; }
    /// <summary>member | maintainer</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "member";
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("at")] public DateTime At { get; set; } = DateTime.UtcNow;
    /// <summary>null = added by hand; "entra" = managed: comes from a linked Entra group and can't be removed by hand.</summary>
    [JsonPropertyName("source")] public string? Source { get; set; }
    /// <summary>For managed members: the linked Entra group ids they are in (directly or through nested groups).</summary>
    [JsonPropertyName("groups")] public List<string>? Groups { get; set; }

    [JsonIgnore] public bool Managed => Source is EntraGroupLink.Source or EntraGroupLink.GoogleSource;

    public AccessTeamMember Copy() => new() { UserId = UserId, Type = Type, By = By, At = At, Source = Source, Groups = Groups?.ToList() };
}

/// <summary>A directory group (Microsoft Entra or Google Workspace) linked to a team.</summary>
public sealed class EntraGroupLink
{
    public const string Source = "entra";
    public const string GoogleSource = "google";
    [JsonPropertyName("groupId")] public string GroupId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("linkedBy")] public string? LinkedBy { get; set; }
    [JsonPropertyName("linkedAt")] public DateTime LinkedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Groups nested in it (any depth), watched for changes too.</summary>
    [JsonPropertyName("nestedGroupIds")] public List<string> NestedGroupIds { get; set; } = new();
    /// <summary>People in the group (nested included) at the last sync, with or without a ValuePulse account.</summary>
    [JsonPropertyName("memberCount")] public int MemberCount { get; set; }
    [JsonPropertyName("lastSyncAt")] public DateTime? LastSyncAt { get; set; }

    public EntraGroupLink Copy() => new()
    {
        GroupId = GroupId, Name = Name, LinkedBy = LinkedBy, LinkedAt = LinkedAt, NestedGroupIds = NestedGroupIds.ToList(),
        MemberCount = MemberCount, LastSyncAt = LastSyncAt,
    };
}

public sealed class AccessTeamService
{
    public const string Collection = "AccessTeam";
    private static readonly ConcurrentDictionary<long, (List<AccessTeamDoc> Teams, DateTime At)> Cache = new();
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private static bool _ready;
    private readonly ArangoGraphService _arango;
    private readonly ILogger<AccessTeamService> _log;

    public AccessTeamService(ArangoGraphService arango, ILogger<AccessTeamService> log) { _arango = arango; _log = log; }

    private async Task EnsureAsync()
    {
        if (_ready) return;
        try { await _arango.CreateCollectionAsync(Collection); }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
        _ready = true;
    }

    public static string EveryoneKey(long companyId) => $"everyone-{companyId}";

    /// <summary>
    /// What everyone starts with: the product catalog without reading any data (no insights, AI chat or queries —
    /// those come with a granted request), and WorkIQ. Admins change it on the Everyone team.
    /// </summary>
    public static Dictionary<string, List<string>> Baseline() => new()
    {
        ["products"] = new() { "productsList", "productDetailsRead", "productSemanticsRead", "productLineageRead", "productGlossaryRead", "productRequest" },
        ["workiq"] = new() { "workiqAccess" },
        // their own mail, calendar and chat
        ["collabiq"] = new() { "collabAccess" },
        // PulseBI opens, listing only dashboards they can open (shared with them or with the whole company)
        ["bi"] = new() { "biBoardsList" },
        // PulseIQ: chat, company search over what they can see, the web, their own connected apps; their chats
        ["pulseiq"] = new() { "pulseiqAccess", "pulseiqWeb", "pulseiqConnectors" },
        ["threads"] = new() { "threadsList", "threadDetailsRead", "threadUpdate", "threadDelete", "threadContinue", "threadShare" },
    };

    /// <summary>All teams of the company (the Everyone team is created on first use, with no permissions).</summary>
    public async Task<List<AccessTeamDoc>> ListAsync(long companyId, string? companyName = null)
    {
        if (Cache.TryGetValue(companyId, out var hit) && DateTime.UtcNow - hit.At < Ttl) return hit.Teams;
        try
        {
            await EnsureAsync();
            var teams = await _arango.QueryAsync<AccessTeamDoc>("FOR t IN @@c FILTER t.companyId == @co SORT t.name RETURN t",
                new Dictionary<string, object> { { "@c", Collection }, { "co", companyId } });
            if (!teams.Any(t => t.Everyone))
            {
                var everyone = new AccessTeamDoc
                {
                    Key = EveryoneKey(companyId), CompanyId = companyId, Everyone = true,
                    Name = string.IsNullOrWhiteSpace(companyName) ? "Everyone" : $"Everyone at {companyName}",
                    Description = "Every active person in the company. Only give it what everyone should have.",
                    Permissions = Baseline(),
                };
                await _arango.UpsertVertexAsync(Collection, everyone.Key, everyone);
                teams.Insert(0, everyone);
            }
            Cache[companyId] = (teams, DateTime.UtcNow);
            return teams;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Teams unavailable for company {Company}", companyId);
            return hit.Teams ?? new List<AccessTeamDoc>();   // never widen access on failure
        }
    }

    public async Task SaveAsync(AccessTeamDoc team)
    {
        ValuePulse.Backend.API.Services.WorkIq.WorkIqService.InvalidateTeams();   // file shares to teams follow membership
        await EnsureAsync();
        team.UpdatedAt = DateTime.UtcNow;
        await _arango.UpsertVertexAsync(Collection, team.Key, team);
        Cache.TryRemove(team.CompanyId, out _);
        ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.InvalidateAll();
    }

    public async Task DeleteAsync(long companyId, string key)
    {
        ValuePulse.Backend.API.Services.WorkIq.WorkIqService.InvalidateTeams();   // file shares to teams follow membership
        await EnsureAsync();
        await _arango.QueryAsync<object>("REMOVE { _key: @k } IN @@c OPTIONS { ignoreErrors: true }",
            new Dictionary<string, object> { { "@c", Collection }, { "k", key } });
        Cache.TryRemove(companyId, out _);
        ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.InvalidateAll();
    }

    /// <summary>The team and its ancestors, nearest first (cycle-safe).</summary>
    public static List<AccessTeamDoc> Lineage(AccessTeamDoc team, IReadOnlyDictionary<string, AccessTeamDoc> byKey)
    {
        var list = new List<AccessTeamDoc>();
        var seen = new HashSet<string>();
        for (var t = team; t != null && seen.Add(t.Key); t = t.ParentKey != null && byKey.TryGetValue(t.ParentKey, out var p) ? p : null)
            list.Add(t);
        return list;
    }

    /// <summary>The team's descendants (not itself).</summary>
    public static List<AccessTeamDoc> Descendants(string key, IEnumerable<AccessTeamDoc> teams)
    {
        var all = teams.ToList();
        var result = new List<AccessTeamDoc>();
        var frontier = new Queue<string>(new[] { key });
        var seen = new HashSet<string> { key };
        while (frontier.Count > 0)
        {
            var k = frontier.Dequeue();
            foreach (var c in all.Where(t => t.ParentKey == k && seen.Add(t.Key))) { result.Add(c); frontier.Enqueue(c.Key); }
        }
        return result;
    }
}

/// <summary>Where one permission of a person comes from.</summary>
public sealed class PermissionSource
{
    /// <summary>role | team | added</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>team inherited from an ancestor: the team the person is actually in</summary>
    [JsonPropertyName("via")] public string? Via { get; set; }
    [JsonPropertyName("primary")] public bool Primary { get; set; }
    [JsonPropertyName("expiresAt")] public DateTime? ExpiresAt { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
}

/// <summary>What one person can do on the platform, and why.</summary>
public sealed class EffectiveAccess
{
    public long UserId { get; init; }
    /// <summary>"scope:permission" → its sources</summary>
    public Dictionary<string, List<PermissionSource>> Permissions { get; } = new();
    public List<(RoleDB Role, bool Primary)> Roles { get; } = new();
    public List<(AccessTeamDoc Team, string Type, bool Direct)> Teams { get; } = new();

    public Dictionary<string, List<string>> Scopes() =>
        Permissions.Keys.Select(k => k.Split(':', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Select(p => p[1]).Distinct().ToList());

    public bool Has(string scope, string perm) => Permissions.ContainsKey($"{scope}:{perm}");

    internal void Add(string scope, IEnumerable<string>? perms, PermissionSource src)
    {
        foreach (var p in perms ?? Enumerable.Empty<string>())
        {
            var k = $"{scope}:{p}";
            if (!Permissions.TryGetValue(k, out var list)) Permissions[k] = list = new List<PermissionSource>();
            list.Add(src);
        }
    }
}

/// <summary>
/// One answer to "what can this person do": every role they hold (primary + additional), every team they are in plus
/// what those teams inherit from their parents (Everyone included), and the permissions added for them. Used for the
/// sign-in (cookie and bearer), the user pages, the no-escalation rules and the lock-out check.
/// </summary>
public sealed class EffectiveAccessService
{
    private readonly AppDbContext _db;
    private readonly AccessTeamService _teams;
    private readonly UserPermissionExtrasService _extras;

    public EffectiveAccessService(AppDbContext db, AccessTeamService teams, UserPermissionExtrasService extras) { _db = db; _teams = teams; _extras = extras; }

    /// <summary>What-if changes, for checks that must run before a change is saved (lock-out).</summary>
    public sealed class Overrides
    {
        public Func<long, (long RoleId, string? Status), (long RoleId, string? Status)?>? User { get; init; }
        public Func<long, List<long>, List<long>>? ExtraRoles { get; init; }
        public Func<long, Dictionary<string, List<string>>, Dictionary<string, List<string>>?>? Role { get; init; }
        public Func<List<AccessTeamDoc>, List<AccessTeamDoc>>? Teams { get; init; }
    }

    public async Task<EffectiveAccess?> ForUserAsync(long userId)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null) return null;
        var all = await ForCompanyAsync(user.CompanyId, new[] { userId });
        return all.GetValueOrDefault(userId);
    }

    /// <summary>Every person of the company (or only <paramref name="only"/>), with optional what-if changes.</summary>
    public async Task<Dictionary<long, EffectiveAccess>> ForCompanyAsync(long companyId, IEnumerable<long>? only = null, Overrides? o = null, bool activeOnly = false)
    {
        var ids = only?.ToHashSet();
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && (ids == null || ids.Contains(u.Id)))
            .Select(u => new { u.Id, u.RoleId, u.Status, u.Kind }).ToListAsync();
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == companyId).ToListAsync();
        var roleById = new Dictionary<long, (RoleDB Role, Dictionary<string, List<string>> Scopes)>();
        foreach (var r in roles)
        {
            var sc = r.Scopes ?? new Dictionary<string, List<string>>();
            var after = o?.Role != null ? o.Role(r.Id, sc) : sc;
            if (after != null) roleById[r.Id] = (r, after);
        }
        var teams = await _teams.ListAsync(companyId);
        if (o?.Teams != null) teams = o.Teams(teams.ToList());
        var byKey = teams.ToDictionary(t => t.Key);
        var everyone = teams.FirstOrDefault(t => t.Everyone);

        var result = new Dictionary<long, EffectiveAccess>();
        foreach (var u in users)
        {
            var (roleId, status) = o?.User != null ? o.User(u.Id, (u.RoleId, u.Status)) ?? (0, "deleted") : (u.RoleId, u.Status);
            var active = string.Equals(status, "active", StringComparison.OrdinalIgnoreCase);
            if (activeOnly && !active) continue;
            // the lock-out guard counts people: the provider's support account (and integrations) can't keep a company administrable
            if (activeOnly && u.Kind is "support" or "service") continue;
            var ea = new EffectiveAccess { UserId = u.Id };

            // roles: primary + additional
            var extraDoc = await _extras.GetAsync(u.Id);
            var extraRoles = (await _extras.GetRolesAsync(u.Id)).ToList();
            if (o?.ExtraRoles != null) extraRoles = o.ExtraRoles(u.Id, extraRoles);
            foreach (var (rid, primary) in new[] { (roleId, true) }.Concat(extraRoles.Where(x => x != roleId).Distinct().Select(x => (x, false))))
            {
                if (!roleById.TryGetValue(rid, out var r)) continue;
                ea.Roles.Add((r.Role, primary));
                var src = new PermissionSource { Kind = "role", Id = r.Role.Id.ToString(), Name = r.Role.Name, Primary = primary };
                foreach (var kv in r.Scopes) ea.Add(kv.Key, kv.Value, src);
            }

            // teams: Everyone (active people), the teams they are in, and what those inherit
            var direct = teams.Where(t => !t.Everyone && t.Members.Any(m => m.UserId == u.Id)).ToList();
            // integrations get their role and explicit grants only, not what every person gets
            if (active && everyone != null && u.Kind != "service") ea.Teams.Add((everyone, "member", true));
            foreach (var t in direct) ea.Teams.Add((t, t.Members.First(m => m.UserId == u.Id).Type, true));
            var counted = new HashSet<string>();
            foreach (var (t, _, _) in ea.Teams.ToList())
            {
                foreach (var a in AccessTeamService.Lineage(t, byKey))
                {
                    if (a.Key != t.Key && !ea.Teams.Any(x => x.Team.Key == a.Key)) ea.Teams.Add((a, "inherited", false));
                    if (!counted.Add($"{t.Key}>{a.Key}")) continue;
                    var src = new PermissionSource { Kind = "team", Id = a.Key, Name = a.Name, Via = a.Key == t.Key ? null : t.Name };
                    foreach (var kv in a.Permissions) ea.Add(kv.Key, kv.Value, src);
                }
            }

            // added for them (live only)
            foreach (var x in extraDoc.Where(x => x.Live))
                ea.Add(x.Scope, new[] { x.Permission }, new PermissionSource { Kind = "added", Id = $"{x.Scope}:{x.Permission}", Name = "Added", ExpiresAt = x.ExpiresAt, By = x.By, Reason = x.Reason });

            result[u.Id] = ea;
        }
        return result;
    }
}

using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.EntraId;

/// <summary>Where the directory connection and the teams are kept (the graph store in production).</summary>
public interface IDirectoryStateStore
{
    Task<EntraDirectoryState?> GetAsync(long companyId);
    Task SaveAsync(long companyId, Action<EntraDirectoryState> change, string? by = null);
    Task<List<long>> ConnectedCompaniesAsync();
    Task<List<AccessTeamDoc>> TeamsAsync(long companyId);
    Task SaveTeamAsync(AccessTeamDoc team);
}

/// <summary>Would these teams leave the company without anyone able to administer access?</summary>
public interface IDirectoryLockoutCheck
{
    Task<bool> LocksOutAsync(long companyId, List<AccessTeamDoc> teamsAfter);
}

/// <summary>The audit log, for changes the directory makes on its own (actor: system, via: entra).</summary>
public interface IDirectoryAudit
{
    Task WriteAsync(long companyId, string kind, string resourceId, string action, string? detail, long? actorUserId = null, string via = EntraGroupLink.Source);
}

public sealed class DirectoryStateStore : IDirectoryStateStore
{
    private readonly GovernanceSettingsService _settings;
    private readonly AccessTeamService _teams;
    public DirectoryStateStore(GovernanceSettingsService settings, AccessTeamService teams) { _settings = settings; _teams = teams; }
    public async Task<EntraDirectoryState?> GetAsync(long companyId) => (await _settings.GetAsync(companyId)).Directory;
    public Task SaveAsync(long companyId, Action<EntraDirectoryState> change, string? by = null) => _settings.SaveDirectoryAsync(companyId, change, by);
    public Task<List<long>> ConnectedCompaniesAsync() => _settings.DirectoryCompaniesAsync();
    public Task<List<AccessTeamDoc>> TeamsAsync(long companyId) => _teams.ListAsync(companyId);
    public Task SaveTeamAsync(AccessTeamDoc team) => _teams.SaveAsync(team);
}

public sealed class DirectoryLockoutCheck : IDirectoryLockoutCheck
{
    private readonly DirectoryGuard _guard;
    public DirectoryLockoutCheck(DirectoryGuard guard) => _guard = guard;
    public async Task<bool> LocksOutAsync(long companyId, List<AccessTeamDoc> teamsAfter) =>
        await _guard.LockoutReasonAsync(companyId, teams: _ => teamsAfter) != null;
}

public sealed class DirectoryAudit : IDirectoryAudit
{
    private readonly AccessEventLog _log;
    public DirectoryAudit(AccessEventLog log) => _log = log;
    public Task WriteAsync(long companyId, string kind, string resourceId, string action, string? detail, long? actorUserId = null, string via = EntraGroupLink.Source) =>
        _log.WriteAsync(companyId, kind, resourceId, actorUserId, action, true, via, detail: detail, collapse: false);
}

/// <summary>Membership changes of one team.</summary>
public sealed class TeamDiff
{
    public required AccessTeamDoc After { get; init; }
    public List<long> Added { get; } = new();
    public List<long> Removed { get; } = new();
    public List<long> Regrouped { get; } = new();
    /// <summary>Something besides membership changed (link name, nested groups, last sync).</summary>
    public bool Touched { get; set; }
    public bool Changed => Added.Count + Removed.Count + Regrouped.Count > 0 || Touched;
}

public sealed record DirectorySyncResult(DirectorySyncCounts Counts, string? Error);

public sealed record LinkPreview(EntraGroup Group, TeamDiff Diff, int GroupMembers, int NotSignedUp, int NestedGroups);

/// <summary>The result of checking a Microsoft sign-in against the directory.</summary>
public sealed record DirectorySignInCheck(bool Blocked, string? Message = null)
{
    public static readonly DirectorySignInCheck Ok = new(false);
}

/// <summary>
/// Automatic identity management for Microsoft Entra ID (after Azure Databricks): users and groups are read from
/// the company's directory on demand through Microsoft Graph, with no SCIM app.
/// <list type="bullet">
/// <item>Picking an Entra person anywhere ValuePulse picks people creates their account just in time (active,
/// "New member", like a first sign-in), linked to their Entra object id.</item>
/// <item>A team can link Entra groups. Their members, nested groups included, are the team's managed members
/// (source "entra"): added and removed only by the directory. Members added by hand stay as they are.</item>
/// <item>Each Microsoft sign-in from the connected tenant refreshes the person's managed memberships, and refuses
/// (and deactivates) an account that is disabled or deleted in Entra.</item>
/// <item>A periodic sync follows Graph delta queries between sign-ins (groups that changed, accounts disabled).</item>
/// <item>Removals that would leave nobody able to administer access are held back. Every change is audited.</item>
/// </list>
/// </summary>
public sealed class EntraDirectorySync
{
    public const string Actor = "Microsoft Entra";
    public const string GoogleActor = "Google Workspace";
    private readonly AppDbContext _db;
    private readonly IEntraDirectory _dir;
    private readonly IDirectoryStateStore _store;
    private readonly IDirectoryLockoutCheck _lockout;
    private readonly IDirectoryAudit _audit;
    private readonly ILogger<EntraDirectorySync> _log;

    public EntraDirectorySync(AppDbContext db, IEntraDirectory dir, IDirectoryStateStore store, IDirectoryLockoutCheck lockout, IDirectoryAudit audit, ILogger<EntraDirectorySync> log)
    {
        _db = db; _dir = dir; _store = store; _lockout = lockout; _audit = audit; _log = log;
    }

    public static string LinkKey(string tenant, string oid) => $"{tenant.Trim().ToLowerInvariant()}:{oid.Trim().ToLowerInvariant()}";
    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The connected directory's tenant for this company, or null.</summary>
    public async Task<string?> TenantAsync(long companyId) =>
        await _store.GetAsync(companyId) is { Connected: true } st ? st.TenantId!.ToLowerInvariant() : null;

    // ------------------------------------------------------------------ identities

    /// <summary>
    /// This company's people by Entra object id: those linked by a Microsoft sign-in (or a pick) from the tenant, and,
    /// for <paramref name="candidates"/> not linked yet, the unlinked person whose email is their mail or UPN.
    /// </summary>
    public async Task<Dictionary<string, long>> LocalIdsAsync(long companyId, string tenant, IEnumerable<EntraUser>? candidates = null, CancellationToken ct = default)
    {
        var prefix = tenant.Trim().ToLowerInvariant() + ":";
        var links = await _db.UserExternalLogins.AsNoTracking()
            .Where(l => l.Provider == AuthProviders.Microsoft && l.ProviderKey.StartsWith(prefix))
            .Join(_db.Users.AsNoTracking().Where(u => u.CompanyId == companyId), l => l.UserId, u => u.Id, (l, u) => new { l.ProviderKey, UserId = u.Id })
            .ToListAsync(ct);
        var map = links.GroupBy(x => x.ProviderKey[prefix.Length..].ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().UserId);
        var unmatched = (candidates ?? Enumerable.Empty<EntraUser>()).Where(c => !map.ContainsKey(c.Id)).ToList();
        if (unmatched.Count == 0) return map;
        var emails = unmatched.SelectMany(c => new[] { c.Mail, c.UserPrincipalName }).Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e!.Trim().ToLowerInvariant()).Distinct().ToList();
        var byEmail = await _db.Users.AsNoTracking()
            .Where(u => u.CompanyId == companyId && u.Kind != "service" && emails.Contains(u.Email.ToLower()))
            .Select(u => new { u.Id, u.Email }).ToListAsync(ct);
        var linked = map.Values.ToHashSet();
        foreach (var c in unmatched)
        {
            var hit = byEmail.FirstOrDefault(u => !linked.Contains(u.Id) && (Same(u.Email, c.Mail) || Same(u.Email, c.UserPrincipalName)));
            if (hit != null) map[c.Id] = hit.Id;
        }
        return map;
    }

    /// <summary>
    /// The ValuePulse account of an Entra person, created just in time when they have none (active, New member,
    /// linked to their object id so their first Microsoft sign-in lands in it).
    /// </summary>
    /// <exception cref="EntraDirectoryException">not found, disabled, or their email belongs to another company</exception>
    public async Task<(UserDB User, bool Created)> ResolveUserAsync(long companyId, string oid, long? by, CancellationToken ct = default)
    {
        var tenant = await TenantAsync(companyId) ?? throw new EntraDirectoryException("Connect your Microsoft Entra directory first.");
        oid = oid.Trim().ToLowerInvariant();
        var key = LinkKey(tenant, oid);
        var link = await _db.UserExternalLogins.AsNoTracking().FirstOrDefaultAsync(l => l.Provider == AuthProviders.Microsoft && l.ProviderKey == key, ct);
        if (link != null)
        {
            var linkedUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == link.UserId, ct);
            if (linkedUser == null || linkedUser.CompanyId != companyId) throw new EntraDirectoryException("This person belongs to another ValuePulse organization.");
            return (linkedUser, false);
        }
        var e = await _dir.GetUserAsync(tenant, oid, ct) ?? throw new EntraDirectoryException("That person isn't in your directory any more.");
        if (e.AccountEnabled == false) throw new EntraDirectoryException($"{e.DisplayName}'s account is disabled in Entra.");
        var email = e.Email ?? throw new EntraDirectoryException($"{e.DisplayName} has no email address in Entra, so ValuePulse can't create an account.");
        var mapped = await LocalIdsAsync(companyId, tenant, new[] { e }, ct);
        UserDB? user = mapped.TryGetValue(oid, out var uid) ? await _db.Users.FirstOrDefaultAsync(u => u.Id == uid && u.CompanyId == companyId, ct) : null;
        var created = false;
        if (user == null)
        {
            var lower = email.ToLowerInvariant();
            if (await _db.Users.AnyAsync(u => u.Email.ToLower() == lower, ct))
                throw new EntraDirectoryException($"{email} already has a ValuePulse account in another organization.");
            user = new UserDB
            {
                CompanyId = companyId,
                Name = string.IsNullOrWhiteSpace(e.DisplayName) ? email.Split('@')[0] : e.DisplayName,
                Email = email,
                Status = "active",
                RoleId = await ExternalAccountLinker.NewMemberRoleIdAsync(_db, companyId, ct),
                Kind = "person",
                CreatedDate = DateTime.UtcNow,
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync(ct);
            created = true;
        }
        _db.UserExternalLogins.Add(new UserExternalLoginDB { UserId = user.Id, Provider = AuthProviders.Microsoft, ProviderKey = key, CreatedDate = DateTime.UtcNow });
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(companyId, "user", user.Id.ToString(), created ? "user.create" : "user.link",
            $"{user.Name} <{user.Email}> · from Microsoft Entra{(e.Guest ? " (guest)" : "")}", by);
        return (user, created);
    }

    private async Task<bool> DeactivateAsync(long companyId, long userId, string why, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId, ct);
        if (user == null || !string.Equals(user.Status, "active", StringComparison.OrdinalIgnoreCase)) return false;
        // note the deactivation first: only a noted account is switched back on when the directory enables it again.
        // With the settings unreadable nothing is changed (the account stays as it is) and the next sync or sign-in retries.
        try { await _store.SaveAsync(companyId, s => { if (!s.DeactivatedUserIds.Contains(userId)) s.DeactivatedUserIds.Add(userId); }); }
        catch (GovernanceSettingsUnavailableException ex)
        {
            _log.LogWarning(ex, "Directory: deactivation of user {User} for company {Company} skipped, settings unreadable", userId, companyId);
            return false;
        }
        user.Status = "disabled";
        await _db.SaveChangesAsync(ct);
        Configuration.CurrentPrincipalCache.Invalidate(userId);
        await _audit.WriteAsync(companyId, "user", userId.ToString(), "user.deactivate", $"{user.Name} <{user.Email}> · account {why} in Microsoft Entra");
        return true;
    }

    private async Task<bool> ReactivateAsync(long companyId, long userId, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId, ct);
        try { await _store.SaveAsync(companyId, s => s.DeactivatedUserIds.Remove(userId)); }
        catch (GovernanceSettingsUnavailableException ex)
        {
            _log.LogWarning(ex, "Directory: reactivation of user {User} for company {Company} skipped, settings unreadable", userId, companyId);
            return false;
        }
        if (user == null || user.Status != "disabled") return false;
        user.Status = "active";
        await _db.SaveChangesAsync(ct);
        Configuration.CurrentPrincipalCache.Invalidate(userId);
        await _audit.WriteAsync(companyId, "user", userId.ToString(), "user.reactivate", $"{user.Name} <{user.Email}> · account enabled again in Microsoft Entra");
        return true;
    }

    // ------------------------------------------------------------------ membership

    /// <summary>
    /// Who should be the team's managed members (user → the linked groups they are in): for groups in
    /// <paramref name="recomputed"/> the fresh member list, for the other linked groups what was last applied.
    /// </summary>
    public static Dictionary<long, List<string>> Desired(AccessTeamDoc team, IReadOnlyDictionary<string, IReadOnlyCollection<long>> recomputed, string source = EntraGroupLink.Source)
    {
        var linked = team.LinksOf(source).Select(g => g.GroupId).ToHashSet();
        var desired = new Dictionary<long, List<string>>();
        void Add(long uid, string gid) { if (!desired.TryGetValue(uid, out var l)) desired[uid] = l = new(); if (!l.Contains(gid)) l.Add(gid); }
        foreach (var m in team.Members.Where(m => m.Source == source))
            foreach (var g in m.Groups ?? new())
                if (linked.Contains(g) && !recomputed.ContainsKey(g)) Add(m.UserId, g);
        foreach (var (gid, users) in recomputed)
            if (linked.Contains(gid))
                foreach (var uid in users) Add(uid, gid);
        return desired;
    }

    /// <summary>
    /// Brings the team's managed members to <paramref name="desired"/>: adds the missing ones as managed members,
    /// removes managed members no longer in any linked group. Members added by hand, or managed by the other
    /// directory (<paramref name="source"/> is "entra" or "google"), are never touched.
    /// </summary>
    public static TeamDiff Reconcile(AccessTeamDoc team, IReadOnlyDictionary<long, List<string>> desired, DateTime? now = null, string source = EntraGroupLink.Source)
    {
        var after = team.Copy();
        var diff = new TeamDiff { After = after };
        foreach (var m in after.Members.Where(m => m.Source == source).ToList())
            if (!desired.ContainsKey(m.UserId)) { after.Members.Remove(m); diff.Removed.Add(m.UserId); }
        foreach (var (uid, groups) in desired)
        {
            var g = groups.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            var m = after.Members.FirstOrDefault(x => x.UserId == uid);
            if (m == null)
            {
                after.Members.Add(new AccessTeamMember { UserId = uid, Type = "member", By = source == EntraGroupLink.GoogleSource ? GoogleActor : Actor, At = now ?? DateTime.UtcNow, Source = source, Groups = g });
                diff.Added.Add(uid);
            }
            else if (m.Source == source && !(m.Groups ?? new()).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(g))
            {
                m.Groups = g;
                diff.Regrouped.Add(uid);
            }
        }
        return diff;
    }

    /// <summary>Saves the changed teams; removals that would lock the company out of administration are held back.</summary>
    public async Task SaveDiffsAsync(long companyId, List<TeamDiff> diffs, DirectorySyncCounts counts, string trigger, long? actor = null, string source = EntraGroupLink.Source)
    {
        var label = source == EntraGroupLink.GoogleSource ? "Google group" : "Entra group";
        var labelIts = source == EntraGroupLink.GoogleSource ? "Google groups" : "Entra groups";
        var changed = diffs.Where(d => d.Changed).ToList();
        if (changed.Count == 0) return;
        if (changed.Any(d => d.Removed.Count > 0))
        {
            var all = await _store.TeamsAsync(companyId);
            var after = all.Select(t => changed.FirstOrDefault(d => d.After.Key == t.Key)?.After ?? t).ToList();
            if (await _lockout.LocksOutAsync(companyId, after))
            {
                foreach (var d in changed.Where(d => d.Removed.Count > 0))
                {
                    var before = all.First(t => t.Key == d.After.Key);
                    foreach (var uid in d.Removed) d.After.Members.Add(before.Members.First(m => m.UserId == uid).Copy());
                    counts.KeptForSafety += d.Removed.Count;
                    d.Removed.Clear();
                }
                _log.LogWarning("Directory sync ({Source}) for company {Company}: removals held back, they would leave nobody able to administer access", source, companyId);
            }
        }
        var ids = changed.SelectMany(d => d.Added.Concat(d.Removed)).Distinct().ToList();
        var people = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.CompanyId == companyId)
            .Select(u => new { u.Id, u.Name, u.Email }).ToDictionaryAsync(u => u.Id, u => $"{u.Name} <{u.Email}>");
        foreach (var d in changed)
        {
            await _store.SaveTeamAsync(d.After);
            var groups = d.After.LinksOf(source).ToDictionary(g => g.GroupId, g => g.Name);
            foreach (var uid in d.Added)
            {
                var via = d.After.Members.First(m => m.UserId == uid).Groups?.Select(g => groups.GetValueOrDefault(g, g)) ?? Enumerable.Empty<string>();
                await _audit.WriteAsync(companyId, "team", d.After.Key, "team.member.add",
                    $"{people.GetValueOrDefault(uid, $"#{uid}")} → {d.After.Name} · {label} {string.Join(", ", via)} · {trigger}", actor, source);
            }
            foreach (var uid in d.Removed)
                await _audit.WriteAsync(companyId, "team", d.After.Key, "team.member.remove",
                    $"{people.GetValueOrDefault(uid, $"#{uid}")} ✕ {d.After.Name} · no longer in its {labelIts} · {trigger}", actor, source);
            counts.Added += d.Added.Count;
            counts.Removed += d.Removed.Count;
        }
    }

    /// <summary>Applies one person's current Entra groups (transitive) to every team with linked groups.</summary>
    public async Task<DirectorySyncCounts> ApplyUserGroupsAsync(long companyId, long userId, IReadOnlySet<string> groups, string trigger, CancellationToken ct = default)
    {
        var counts = new DirectorySyncCounts();
        var diffs = new List<TeamDiff>();
        foreach (var team in (await _store.TeamsAsync(companyId)).Where(t => !t.Everyone && t.EntraGroups.Count > 0 && t.CompanyId == companyId))
        {
            var desired = Desired(team, new Dictionary<string, IReadOnlyCollection<long>>());
            var matched = team.EntraGroups.Select(g => g.GroupId).Where(groups.Contains).ToList();
            if (matched.Count > 0) desired[userId] = matched;
            else desired.Remove(userId);
            diffs.Add(Reconcile(team, desired));
        }
        await SaveDiffsAsync(companyId, diffs, counts, trigger);
        return counts;
    }

    // ------------------------------------------------------------------ sign-in

    /// <summary>
    /// A Microsoft sign-in from the company's connected tenant: refuse (and deactivate) a disabled or deleted Entra
    /// account, bring back one the sync deactivated that is enabled again, and refresh the person's managed team
    /// memberships from their groups (nested included). A directory that can't be reached doesn't block the sign-in.
    /// </summary>
    public async Task<DirectorySignInCheck> OnMicrosoftSignInAsync(UserDB user, string tenant, string oid, CancellationToken ct = default)
    {
        var st = await _store.GetAsync(user.CompanyId);
        if (st is not { Connected: true } || !Same(st.TenantId, tenant) || !_dir.Configured) return DirectorySignInCheck.Ok;
        oid = oid.Trim().ToLowerInvariant();
        try
        {
            var enabled = await _dir.IsAccountEnabledAsync(st.TenantId!, oid, ct);
            if (enabled != true)
            {
                await DeactivateAsync(user.CompanyId, user.Id, enabled == null ? "deleted" : "disabled", ct);
                return new DirectorySignInCheck(true, "Your Microsoft account is disabled in your organization's directory, so it can't sign in to ValuePulse.");
            }
            if (user.Status == "disabled" && st.DeactivatedUserIds.Contains(user.Id))
                await ReactivateAsync(user.CompanyId, user.Id, ct);
            var groups = await _dir.TransitiveGroupsOfUserAsync(st.TenantId!, oid, ct);
            await ApplyUserGroupsAsync(user.CompanyId, user.Id, groups.Select(g => g.ToLowerInvariant()).ToHashSet(), "sign-in", ct);
        }
        catch (EntraDirectoryException ex)
        {
            _log.LogWarning("Directory check at sign-in skipped for user {User}: {Message}", user.Id, ex.Message);
        }
        return DirectorySignInCheck.Ok;
    }

    /// <summary>Is this Entra person in one of the company's linked groups (they may then join on first sign-in)?</summary>
    public async Task<bool> InLinkedGroupAsync(long companyId, string tenant, string oid, CancellationToken ct = default)
    {
        var st = await _store.GetAsync(companyId);
        if (st is not { Connected: true } || !Same(st.TenantId, tenant) || !_dir.Configured) return false;
        var linked = (await _store.TeamsAsync(companyId)).SelectMany(t => t.EntraGroups).Select(g => g.GroupId).ToHashSet();
        if (linked.Count == 0) return false;
        try
        {
            if (await _dir.IsAccountEnabledAsync(st.TenantId!, oid, ct) != true) return false;
            return (await _dir.TransitiveGroupsOfUserAsync(st.TenantId!, oid, ct)).Any(g => linked.Contains(g.ToLowerInvariant()));
        }
        catch (EntraDirectoryException) { return false; }
    }

    // ------------------------------------------------------------------ team links

    private async Task<(EntraDirectoryState? St, AccessTeamDoc Team)> TeamAsync(long companyId, string teamKey, bool connected = true)
    {
        var st = await _store.GetAsync(companyId);
        if (connected && st is not { Connected: true }) throw new EntraDirectoryException("Connect your Microsoft Entra directory first.");
        var team = (await _store.TeamsAsync(companyId)).FirstOrDefault(t => t.Key == teamKey && t.CompanyId == companyId)
                   ?? throw new KeyNotFoundException("Team not found.");
        if (team.Everyone) throw new EntraDirectoryException("Everyone in the company is already in this team.");
        return (st, team);
    }

    /// <summary>What a group's members map to: local people (by object id) and how many have no account yet.</summary>
    private async Task<(List<long> Users, int NotSignedUp, EntraGroupMembers Members)> MembersAsync(long companyId, string tenant, string groupId, CancellationToken ct)
    {
        var members = await _dir.TransitiveMembersAsync(tenant, groupId, ct);
        var map = await LocalIdsAsync(companyId, tenant, members.Users, ct);
        var users = members.Users.Select(u => map.TryGetValue(u.Id, out var id) ? id : 0).Where(id => id > 0).Distinct().ToList();
        return (users, members.Users.Select(u => u.Id).Distinct().Count(id => !map.ContainsKey(id)), members);
    }

    /// <summary>What linking (or unlinking) this group would do to the team, without changing anything.</summary>
    public async Task<LinkPreview> PreviewAsync(long companyId, string teamKey, string groupId, bool unlink, CancellationToken ct = default)
    {
        // unlinking works without a connection too (e.g. after disconnecting)
        var (st, team) = await TeamAsync(companyId, teamKey, connected: !unlink);
        groupId = groupId.Trim().ToLowerInvariant();
        var copy = team.Copy();
        if (unlink)
        {
            var link = copy.EntraGroups.FirstOrDefault(g => g.GroupId == groupId) ?? throw new KeyNotFoundException("That group isn't linked to this team.");
            copy.EntraGroups.Remove(link);
            var diff = Reconcile(copy, Desired(copy, new Dictionary<string, IReadOnlyCollection<long>>()));
            diff.Touched = true;
            return new LinkPreview(new EntraGroup(link.GroupId, link.Name), diff, link.MemberCount, 0, link.NestedGroupIds.Count);
        }
        if (copy.EntraGroups.Any(g => g.GroupId == groupId)) throw new EntraDirectoryException("That group is already linked to this team.");
        var group = await _dir.GetGroupAsync(st!.TenantId!, groupId, ct) ?? throw new EntraDirectoryException("That group isn't in your directory.");
        var (users, notSignedUp, members) = await MembersAsync(companyId, st.TenantId!, groupId, ct);
        copy.EntraGroups.Add(new EntraGroupLink
        {
            GroupId = group.Id, Name = group.DisplayName, NestedGroupIds = members.NestedGroupIds.ToList(),
            MemberCount = members.Users.Count, LastSyncAt = DateTime.UtcNow,
        });
        var d = Reconcile(copy, Desired(copy, new Dictionary<string, IReadOnlyCollection<long>> { [group.Id] = users }));
        d.Touched = true;
        return new LinkPreview(group, d, members.Users.Count, notSignedUp, members.NestedGroupIds.Count);
    }

    /// <summary>Links the group to the team and applies its membership at once.</summary>
    public async Task<(LinkPreview Preview, DirectorySyncCounts Counts)> LinkAsync(long companyId, string teamKey, string groupId, string? by, long? actor, CancellationToken ct = default)
    {
        var p = await PreviewAsync(companyId, teamKey, groupId, unlink: false, ct);
        var link = p.Diff.After.EntraGroups.First(g => g.GroupId == p.Group.Id);
        link.LinkedBy = by;
        link.LinkedAt = DateTime.UtcNow;
        var counts = new DirectorySyncCounts { Groups = 1, NotSignedUp = p.NotSignedUp };
        await SaveDiffsAsync(companyId, new List<TeamDiff> { p.Diff }, counts, "linked", actor);
        await _audit.WriteAsync(companyId, "team", teamKey, "team.entra.link", $"{p.Diff.After.Name} ↔ Entra group {p.Group.DisplayName} ({p.Group.Id}) · +{counts.Added}", actor);
        return (p, counts);
    }

    /// <summary>Unlinks the group: the people who were in the team only through it leave.</summary>
    public async Task<DirectorySyncCounts> UnlinkAsync(long companyId, string teamKey, string groupId, long? actor, CancellationToken ct = default)
    {
        var p = await PreviewAsync(companyId, teamKey, groupId, unlink: true, ct);
        var counts = new DirectorySyncCounts();
        await SaveDiffsAsync(companyId, new List<TeamDiff> { p.Diff }, counts, "unlinked", actor);
        await _audit.WriteAsync(companyId, "team", teamKey, "team.entra.unlink", $"{p.Diff.After.Name} ✕ Entra group {p.Group.DisplayName} ({p.Group.Id}) · -{counts.Removed}", actor);
        return counts;
    }

    // ------------------------------------------------------------------ periodic sync

    private static string Hash(IEnumerable<string> ids) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(",", ids))))[..16];

    /// <summary>Every connected company (Hangfire "entra-directory-sync").</summary>
    public async Task SyncAllAsync()
    {
        foreach (var companyId in await _store.ConnectedCompaniesAsync())
        {
            try { await SyncCompanyAsync(companyId, "schedule"); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Directory sync failed for company {Company}", companyId); }
        }
    }

    /// <summary>
    /// Follows the directory between sign-ins: deactivates people whose Entra account was disabled or deleted (and
    /// brings back those enabled again), then re-reads the members of linked groups that changed — directly or in a
    /// nested group — and applies them. <paramref name="trigger"/> "manual" re-reads every linked group.
    /// </summary>
    public async Task<DirectorySyncResult?> SyncCompanyAsync(long companyId, string trigger, CancellationToken ct = default)
    {
        var st = await _store.GetAsync(companyId);
        if (st is not { Connected: true } || !_dir.Configured) return null;
        var tenant = st.TenantId!.ToLowerInvariant();
        var counts = new DirectorySyncCounts();
        try
        {
            // 1. accounts disabled / deleted / enabled again
            EntraUserDelta ud;
            try { ud = await _dir.UserDeltaAsync(tenant, st.UserDeltaLink, ct); }
            catch (EntraDeltaExpiredException) { ud = await _dir.UserDeltaAsync(tenant, null, ct); }
            var local = await LocalIdsAsync(companyId, tenant, null, ct);
            var deactivated = st.DeactivatedUserIds.ToHashSet();
            foreach (var c in ud.Changes)
            {
                if (!local.TryGetValue(c.Id, out var uid)) continue;
                if (c.Removed || c.AccountEnabled == false) { if (await DeactivateAsync(companyId, uid, c.Removed ? "deleted" : "disabled", ct)) counts.Deactivated++; }
                else if (c.AccountEnabled == true && deactivated.Contains(uid)) { if (await ReactivateAsync(companyId, uid, ct)) counts.Reactivated++; }
            }

            // 2. linked groups (and the groups nested in them) that changed
            var teams = (await _store.TeamsAsync(companyId)).Where(t => !t.Everyone && t.EntraGroups.Count > 0 && t.CompanyId == companyId).ToList();
            var watched = teams.SelectMany(t => t.EntraGroups).SelectMany(l => l.NestedGroupIds.Append(l.GroupId)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            var key = Hash(watched);
            var full = trigger == "manual" || key != st.GroupDeltaKey || st.GroupDeltaLink == null;
            EntraGroupDelta gd;
            try { gd = await _dir.GroupDeltaAsync(tenant, watched, full ? null : st.GroupDeltaLink, ct); }
            catch (EntraDeltaExpiredException) { full = true; gd = await _dir.GroupDeltaAsync(tenant, watched, null, ct); }
            var changed = gd.Changes.Select(c => c.Id).ToHashSet();
            var deleted = gd.Changes.Where(c => c.Removed).Select(c => c.Id).ToHashSet();
            var names = gd.Changes.Where(c => !string.IsNullOrEmpty(c.DisplayName)).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.Last().DisplayName!);

            var fresh = new Dictionary<string, (List<long> Users, int NotSignedUp, List<string> Nested, int Count)>();
            var notSignedUp = new HashSet<string>();
            var diffs = new List<TeamDiff>();
            foreach (var team in teams)
            {
                var copy = team.Copy();
                var recomputed = new Dictionary<string, IReadOnlyCollection<long>>();
                foreach (var link in copy.EntraGroups)
                {
                    if (!full && link.LastSyncAt != null && !changed.Contains(link.GroupId) && !link.NestedGroupIds.Any(changed.Contains)) continue;
                    if (!fresh.TryGetValue(link.GroupId, out var f))
                    {
                        if (deleted.Contains(link.GroupId)) f = (new List<long>(), 0, new List<string>(), 0);   // deleted in Entra: nobody is in it
                        else
                        {
                            var (users, missing, members) = await MembersAsync(companyId, tenant, link.GroupId, ct);
                            f = (users, missing, members.NestedGroupIds.ToList(), members.Users.Count);
                        }
                        fresh[link.GroupId] = f;
                    }
                    recomputed[link.GroupId] = f.Users;
                    link.NestedGroupIds = f.Nested;
                    link.MemberCount = f.Count;
                    link.LastSyncAt = DateTime.UtcNow;
                    if (names.TryGetValue(link.GroupId, out var n)) link.Name = n;
                }
                var diff = Reconcile(copy, Desired(copy, recomputed));
                diff.Touched = recomputed.Count > 0;
                diffs.Add(diff);
            }
            counts.Groups = fresh.Count;
            counts.NotSignedUp = fresh.Values.Sum(f => f.NotSignedUp);
            await SaveDiffsAsync(companyId, diffs, counts, trigger);

            // the nested groups found may differ from what the delta watched: then the next run starts a new delta
            var nowWatched = diffs.SelectMany(d => d.After.EntraGroups).SelectMany(l => l.NestedGroupIds.Append(l.GroupId)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            var nowKey = Hash(nowWatched);
            await _store.SaveAsync(companyId, s =>
            {
                s.UserDeltaLink = ud.DeltaLink;
                s.GroupDeltaKey = nowKey;
                s.GroupDeltaLink = nowKey == key ? gd.DeltaLink : null;
                s.LastSyncAt = DateTime.UtcNow;
                s.LastSyncTrigger = trigger;
                s.LastSync = counts;
                s.LastError = null;
            });
            if (counts.Added + counts.Removed + counts.Deactivated + counts.Reactivated > 0 || trigger == "manual")
                await _audit.WriteAsync(companyId, "company", companyId.ToString(), "directory.sync",
                    $"{trigger}: +{counts.Added} −{counts.Removed} members, {counts.Deactivated} deactivated, {counts.Reactivated} reactivated, {counts.Groups} groups read");
            return new DirectorySyncResult(counts, null);
        }
        catch (EntraDirectoryException ex)
        {
            await _store.SaveAsync(companyId, s => { s.LastError = ex.Message; s.LastSyncTrigger = trigger; });
            return new DirectorySyncResult(counts, ex.Message);
        }
    }

    /// <summary>Disconnecting: linked groups no longer manage anyone (their members leave, as in Databricks); links stay for a reconnect.</summary>
    public async Task<DirectorySyncCounts> DisconnectAsync(long companyId, string? by, long? actor)
    {
        var counts = new DirectorySyncCounts();
        var diffs = (await _store.TeamsAsync(companyId)).Where(t => t.CompanyId == companyId && t.Members.Any(m => m.Source == EntraGroupLink.Source))
            .Select(t => Reconcile(t, new Dictionary<long, List<string>>())).ToList();
        await SaveDiffsAsync(companyId, diffs, counts, "disconnected", actor);
        await _store.SaveAsync(companyId, s =>
        {
            s.Status = "disconnected";
            s.ConsentState = null;
            s.UserDeltaLink = null;
            s.GroupDeltaLink = null;
            s.GroupDeltaKey = null;
            s.LastError = null;
        }, by);
        return counts;
    }
}

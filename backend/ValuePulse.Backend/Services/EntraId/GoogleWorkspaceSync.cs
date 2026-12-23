using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.EntraId;

/// <summary>
/// Automatic identity management for Google Workspace, the same model as Microsoft Entra
/// (<see cref="EntraDirectorySync"/>): a team links Workspace groups and their members (nested included) become its
/// managed members (source "google"); picking a Workspace person creates their account just in time; each Google
/// sign-in refreshes the person's memberships and refuses a suspended or deleted account; a periodic sync follows
/// the directory in between. Google has no change feed for groups, so the sync re-reads the linked groups.
/// </summary>
public sealed class GoogleWorkspaceSync
{
    private const string Src = EntraGroupLink.GoogleSource;
    private readonly AppDbContext _db;
    private readonly IGoogleWorkspaceDirectory _dir;
    private readonly GovernanceSettingsService _settings;
    private readonly IDirectoryStateStore _store;
    private readonly IDirectoryAudit _audit;
    private readonly EntraDirectorySync _shared;
    private readonly ILogger<GoogleWorkspaceSync> _log;

    public GoogleWorkspaceSync(AppDbContext db, IGoogleWorkspaceDirectory dir, GovernanceSettingsService settings, IDirectoryStateStore store,
        IDirectoryAudit audit, EntraDirectorySync shared, ILogger<GoogleWorkspaceSync> log)
    {
        _db = db; _dir = dir; _settings = settings; _store = store; _audit = audit; _shared = shared; _log = log;
    }

    public async Task<GoogleDirectoryState?> StateAsync(long companyId) =>
        (await _settings.GetAsync(companyId)).GoogleDirectory is { Connected: true } st ? st : null;

    private async Task<GoogleDirectoryState> RequireAsync(long companyId) =>
        await StateAsync(companyId) ?? throw new GoogleDirectoryException("Connect your Google Workspace directory first.");

    // ------------------------------------------------------------------ identities

    /// <summary>This company's people by Workspace user id: linked by a Google sign-in (sub = user id), else the unlinked person with that email.</summary>
    public async Task<Dictionary<string, long>> LocalIdsAsync(long companyId, IEnumerable<GoogleUser>? candidates = null, CancellationToken ct = default)
    {
        var list = (candidates ?? Enumerable.Empty<GoogleUser>()).ToList();
        var ids = list.Select(c => c.Id).Distinct().ToList();
        var linksQuery = _db.UserExternalLogins.AsNoTracking().Where(l => l.Provider == AuthProviders.Google);
        if (candidates != null) linksQuery = linksQuery.Where(l => ids.Contains(l.ProviderKey));
        var links = await linksQuery
            .Join(_db.Users.AsNoTracking().Where(u => u.CompanyId == companyId), l => l.UserId, u => u.Id, (l, u) => new { l.ProviderKey, UserId = u.Id })
            .ToListAsync(ct);
        var map = links.GroupBy(x => x.ProviderKey).ToDictionary(g => g.Key, g => g.First().UserId);
        var unmatched = list.Where(c => !map.ContainsKey(c.Id) && !string.IsNullOrWhiteSpace(c.Email)).ToList();
        if (unmatched.Count == 0) return map;
        var emails = unmatched.Select(c => c.Email.Trim().ToLowerInvariant()).Distinct().ToList();
        var byEmail = await _db.Users.AsNoTracking()
            .Where(u => u.CompanyId == companyId && u.Kind != "service" && emails.Contains(u.Email.ToLower()))
            .Select(u => new { u.Id, u.Email }).ToListAsync(ct);
        var linked = map.Values.ToHashSet();
        foreach (var c in unmatched)
        {
            var hit = byEmail.FirstOrDefault(u => !linked.Contains(u.Id) && string.Equals(u.Email.Trim(), c.Email.Trim(), StringComparison.OrdinalIgnoreCase));
            if (hit != null) map[c.Id] = hit.Id;
        }
        return map;
    }

    /// <summary>The ValuePulse account of a Workspace person, created just in time (active, New member) when they have none.</summary>
    public async Task<(UserDB User, bool Created)> ResolveUserAsync(long companyId, string googleId, long? by, CancellationToken ct = default)
    {
        var st = await RequireAsync(companyId);
        var link = await _db.UserExternalLogins.AsNoTracking().FirstOrDefaultAsync(l => l.Provider == AuthProviders.Google && l.ProviderKey == googleId, ct);
        if (link != null)
        {
            var linkedUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == link.UserId, ct);
            if (linkedUser == null || linkedUser.CompanyId != companyId) throw new GoogleDirectoryException("This person belongs to another ValuePulse organization.");
            return (linkedUser, false);
        }
        var g = await _dir.GetUserAsync(st.RefreshTokenProtected!, googleId, ct) ?? throw new GoogleDirectoryException("That person isn't in your Google directory any more.");
        if (g.CustomerId != null && g.CustomerId != st.CustomerId) throw new GoogleDirectoryException("That person isn't in your Google Workspace.");
        if (!g.Active) throw new GoogleDirectoryException($"{g.Name}'s account is suspended in Google Workspace.");
        var mapped = await LocalIdsAsync(companyId, new[] { g }, ct);
        UserDB? user = mapped.TryGetValue(g.Id, out var uid) ? await _db.Users.FirstOrDefaultAsync(u => u.Id == uid && u.CompanyId == companyId, ct) : null;
        var created = false;
        if (user == null)
        {
            var lower = g.Email.ToLowerInvariant();
            if (await _db.Users.AnyAsync(u => u.Email.ToLower() == lower, ct))
                throw new GoogleDirectoryException($"{g.Email} already has a ValuePulse account in another organization.");
            user = new UserDB
            {
                CompanyId = companyId,
                Name = string.IsNullOrWhiteSpace(g.Name) ? g.Email.Split('@')[0] : g.Name,
                Email = g.Email,
                Status = "active",
                RoleId = await ExternalAccountLinker.NewMemberRoleIdAsync(_db, companyId, ct),
                Kind = "person",
                CreatedDate = DateTime.UtcNow,
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync(ct);
            created = true;
        }
        _db.UserExternalLogins.Add(new UserExternalLoginDB { UserId = user.Id, Provider = AuthProviders.Google, ProviderKey = g.Id, CreatedDate = DateTime.UtcNow });
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(companyId, "user", user.Id.ToString(), created ? "user.create" : "user.link", $"{user.Name} <{user.Email}> · from Google Workspace", by, Src);
        return (user, created);
    }

    private async Task<bool> DeactivateAsync(long companyId, long userId, string why, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId, ct);
        if (user == null || !string.Equals(user.Status, "active", StringComparison.OrdinalIgnoreCase)) return false;
        // note the deactivation first: only a noted account is switched back on when the directory enables it again.
        // With the settings unreadable nothing is changed (the account stays as it is) and the next sync or sign-in retries.
        try { await _settings.SaveGoogleDirectoryAsync(companyId, s => { if (!s.DeactivatedUserIds.Contains(userId)) s.DeactivatedUserIds.Add(userId); }); }
        catch (GovernanceSettingsUnavailableException ex)
        {
            _log.LogWarning(ex, "Google directory: deactivation of user {User} for company {Company} skipped, settings unreadable", userId, companyId);
            return false;
        }
        user.Status = "disabled";
        await _db.SaveChangesAsync(ct);
        Configuration.CurrentPrincipalCache.Invalidate(userId);
        await _audit.WriteAsync(companyId, "user", userId.ToString(), "user.deactivate", $"{user.Name} <{user.Email}> · account {why} in Google Workspace", null, Src);
        return true;
    }

    private async Task<bool> ReactivateAsync(long companyId, long userId, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId, ct);
        try { await _settings.SaveGoogleDirectoryAsync(companyId, s => s.DeactivatedUserIds.Remove(userId)); }
        catch (GovernanceSettingsUnavailableException ex)
        {
            _log.LogWarning(ex, "Google directory: reactivation of user {User} for company {Company} skipped, settings unreadable", userId, companyId);
            return false;
        }
        if (user == null || user.Status != "disabled") return false;
        user.Status = "active";
        await _db.SaveChangesAsync(ct);
        Configuration.CurrentPrincipalCache.Invalidate(userId);
        await _audit.WriteAsync(companyId, "user", userId.ToString(), "user.reactivate", $"{user.Name} <{user.Email}> · account restored in Google Workspace", null, Src);
        return true;
    }

    // ------------------------------------------------------------------ sign-in

    /// <summary>
    /// A Google sign-in from the connected Workspace domain: refuse (and deactivate) a suspended or deleted account,
    /// bring back one the sync deactivated, and refresh the person's managed memberships. A directory that can't be
    /// reached doesn't block the sign-in.
    /// </summary>
    public async Task<DirectorySignInCheck> OnGoogleSignInAsync(UserDB user, string sub, string? hostedDomain, CancellationToken ct = default)
    {
        var st = await StateAsync(user.CompanyId);
        if (st == null || !_dir.Configured || string.IsNullOrWhiteSpace(hostedDomain)) return DirectorySignInCheck.Ok;
        var s = await _settings.GetAsync(user.CompanyId);
        var ours = string.Equals(hostedDomain, st.Domain, StringComparison.OrdinalIgnoreCase) || s.GoogleDomains.Contains(hostedDomain.ToLowerInvariant());
        if (!ours) return DirectorySignInCheck.Ok;
        try
        {
            var g = await _dir.GetUserAsync(st.RefreshTokenProtected!, sub, ct);
            if (g != null && g.CustomerId != null && g.CustomerId != st.CustomerId) return DirectorySignInCheck.Ok;   // another Workspace
            if (g == null || !g.Active)
            {
                await DeactivateAsync(user.CompanyId, user.Id, g == null ? "deleted" : "suspended", ct);
                return new DirectorySignInCheck(true, "Your Google account is suspended in your organization's Workspace, so it can't sign in to ValuePulse.");
            }
            if (user.Status == "disabled" && st.DeactivatedUserIds.Contains(user.Id)) await ReactivateAsync(user.CompanyId, user.Id, ct);
            await ApplyUserGroupsAsync(user.CompanyId, user.Id, sub, st, "sign-in", ct);
        }
        catch (GoogleDirectoryException ex)
        {
            _log.LogWarning("Google directory check at sign-in skipped for user {User}: {Message}", user.Id, ex.Message);
        }
        return DirectorySignInCheck.Ok;
    }

    private async Task ApplyUserGroupsAsync(long companyId, long userId, string sub, GoogleDirectoryState st, string trigger, CancellationToken ct)
    {
        var teams = (await _store.TeamsAsync(companyId)).Where(t => !t.Everyone && t.GoogleGroups.Count > 0 && t.CompanyId == companyId).ToList();
        if (teams.Count == 0) return;
        var memberOf = new Dictionary<string, bool>();
        foreach (var gid in teams.SelectMany(t => t.GoogleGroups).Select(g => g.GroupId).Distinct())
            memberOf[gid] = await _dir.HasMemberAsync(st.RefreshTokenProtected!, gid, sub, ct);
        var diffs = new List<TeamDiff>();
        foreach (var team in teams)
        {
            var desired = EntraDirectorySync.Desired(team, new Dictionary<string, IReadOnlyCollection<long>>(), Src);
            var matched = team.GoogleGroups.Select(g => g.GroupId).Where(g => memberOf.GetValueOrDefault(g)).ToList();
            if (matched.Count > 0) desired[userId] = matched;
            else desired.Remove(userId);
            diffs.Add(EntraDirectorySync.Reconcile(team, desired, source: Src));
        }
        await _shared.SaveDiffsAsync(companyId, diffs, new DirectorySyncCounts(), trigger, source: Src);
    }

    /// <summary>Is this Workspace person in one of the company's linked Google groups (they may then join on first sign-in)?</summary>
    public async Task<bool> InLinkedGroupAsync(long companyId, string sub, CancellationToken ct = default)
    {
        var st = await StateAsync(companyId);
        if (st == null || !_dir.Configured) return false;
        var linked = (await _store.TeamsAsync(companyId)).SelectMany(t => t.GoogleGroups).Select(g => g.GroupId).Distinct().ToList();
        if (linked.Count == 0) return false;
        try
        {
            var g = await _dir.GetUserAsync(st.RefreshTokenProtected!, sub, ct);
            if (g == null || !g.Active || (g.CustomerId != null && g.CustomerId != st.CustomerId)) return false;
            foreach (var gid in linked)
                if (await _dir.HasMemberAsync(st.RefreshTokenProtected!, gid, sub, ct)) return true;
            return false;
        }
        catch (GoogleDirectoryException) { return false; }
    }

    // ------------------------------------------------------------------ team links

    private async Task<(GoogleDirectoryState? St, AccessTeamDoc Team)> TeamAsync(long companyId, string teamKey, bool connected = true)
    {
        var st = await StateAsync(companyId);
        if (connected && st == null) throw new GoogleDirectoryException("Connect your Google Workspace directory first.");
        var team = (await _store.TeamsAsync(companyId)).FirstOrDefault(t => t.Key == teamKey && t.CompanyId == companyId)
                   ?? throw new KeyNotFoundException("Team not found.");
        if (team.Everyone) throw new GoogleDirectoryException("Everyone in the company is already in this team.");
        return (st, team);
    }

    private async Task<(List<long> Users, int NotSignedUp, GoogleGroupMembers Members)> MembersAsync(long companyId, GoogleDirectoryState st, string groupId, CancellationToken ct)
    {
        var members = await _dir.MembersAsync(st.RefreshTokenProtected!, groupId, ct);
        var map = await LocalIdsAsync(companyId, members.Users, ct);
        var users = members.Users.Select(u => map.TryGetValue(u.Id, out var id) ? id : 0).Where(id => id > 0).Distinct().ToList();
        return (users, members.Users.Count(u => !map.ContainsKey(u.Id)), members);
    }

    public async Task<LinkPreview> PreviewAsync(long companyId, string teamKey, string groupId, bool unlink, CancellationToken ct = default)
    {
        var (st, team) = await TeamAsync(companyId, teamKey, connected: !unlink);
        var copy = team.Copy();
        if (unlink)
        {
            var link = copy.GoogleGroups.FirstOrDefault(g => g.GroupId == groupId) ?? throw new KeyNotFoundException("That group isn't linked to this team.");
            copy.GoogleGroups.Remove(link);
            var diff = EntraDirectorySync.Reconcile(copy, EntraDirectorySync.Desired(copy, new Dictionary<string, IReadOnlyCollection<long>>(), Src), source: Src);
            diff.Touched = true;
            return new LinkPreview(new EntraGroup(link.GroupId, link.Name), diff, link.MemberCount, 0, link.NestedGroupIds.Count);
        }
        if (copy.GoogleGroups.Any(g => g.GroupId == groupId)) throw new GoogleDirectoryException("That group is already linked to this team.");
        var group = await _dir.GetGroupAsync(st!.RefreshTokenProtected!, groupId, ct) ?? throw new GoogleDirectoryException("That group isn't in your Google directory.");
        var (users, notSignedUp, members) = await MembersAsync(companyId, st, group.Id, ct);
        copy.GoogleGroups.Add(new EntraGroupLink
        {
            GroupId = group.Id, Name = group.Name, NestedGroupIds = members.NestedGroupIds.ToList(), MemberCount = members.Users.Count, LastSyncAt = DateTime.UtcNow,
        });
        var d = EntraDirectorySync.Reconcile(copy, EntraDirectorySync.Desired(copy, new Dictionary<string, IReadOnlyCollection<long>> { [group.Id] = users }, Src), source: Src);
        d.Touched = true;
        return new LinkPreview(new EntraGroup(group.Id, group.Name, group.Description, group.Email), d, members.Users.Count, notSignedUp, members.NestedGroupIds.Count);
    }

    public async Task<(LinkPreview Preview, DirectorySyncCounts Counts)> LinkAsync(long companyId, string teamKey, string groupId, string? by, long? actor, CancellationToken ct = default)
    {
        var p = await PreviewAsync(companyId, teamKey, groupId, unlink: false, ct);
        var link = p.Diff.After.GoogleGroups.First(g => g.GroupId == p.Group.Id);
        link.LinkedBy = by;
        link.LinkedAt = DateTime.UtcNow;
        var counts = new DirectorySyncCounts { Groups = 1, NotSignedUp = p.NotSignedUp };
        await _shared.SaveDiffsAsync(companyId, new List<TeamDiff> { p.Diff }, counts, "linked", actor, Src);
        await _audit.WriteAsync(companyId, "team", teamKey, "team.google.link", $"{p.Diff.After.Name} ↔ Google group {p.Group.DisplayName} ({p.Group.Id}) · +{counts.Added}", actor, Src);
        return (p, counts);
    }

    public async Task<DirectorySyncCounts> UnlinkAsync(long companyId, string teamKey, string groupId, long? actor, CancellationToken ct = default)
    {
        var p = await PreviewAsync(companyId, teamKey, groupId, unlink: true, ct);
        var counts = new DirectorySyncCounts();
        await _shared.SaveDiffsAsync(companyId, new List<TeamDiff> { p.Diff }, counts, "unlinked", actor, Src);
        await _audit.WriteAsync(companyId, "team", teamKey, "team.google.unlink", $"{p.Diff.After.Name} ✕ Google group {p.Group.DisplayName} ({p.Group.Id}) · -{counts.Removed}", actor, Src);
        return counts;
    }

    // ------------------------------------------------------------------ periodic sync

    /// <summary>Every connected company (Hangfire "google-directory-sync").</summary>
    public async Task SyncAllAsync()
    {
        foreach (var companyId in await _settings.GoogleDirectoryCompaniesAsync())
        {
            try { await SyncCompanyAsync(companyId, "schedule"); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Google directory sync failed for company {Company}", companyId); }
        }
    }

    /// <summary>Deactivates people suspended or deleted in Workspace (and brings back restored ones), then re-reads every linked group.</summary>
    public async Task<DirectorySyncResult?> SyncCompanyAsync(long companyId, string trigger, CancellationToken ct = default)
    {
        var st = await StateAsync(companyId);
        if (st == null || !_dir.Configured) return null;
        var counts = new DirectorySyncCounts();
        try
        {
            // 1. suspended / deleted / restored accounts of people linked to this Workspace
            var local = await LocalIdsAsync(companyId, null, ct);
            if (local.Count > 0)
            {
                var all = (await _dir.AllUsersAsync(st.RefreshTokenProtected!, st.CustomerId!, ct)).ToDictionary(u => u.Id);
                var deactivated = st.DeactivatedUserIds.ToHashSet();
                foreach (var (gid, uid) in local)
                {
                    var found = all.TryGetValue(gid, out var g);
                    // only people whose email is in the connected domain can be judged "deleted" (others may be personal Google accounts)
                    if (!found)
                    {
                        var email = await _db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.Email).FirstOrDefaultAsync(ct);
                        if (email != null && st.Domain != null && email.EndsWith("@" + st.Domain, StringComparison.OrdinalIgnoreCase)
                            && await DeactivateAsync(companyId, uid, "deleted", ct)) counts.Deactivated++;
                    }
                    else if (!g!.Active) { if (await DeactivateAsync(companyId, uid, "suspended", ct)) counts.Deactivated++; }
                    else if (deactivated.Contains(uid) && await ReactivateAsync(companyId, uid, ct)) counts.Reactivated++;
                }
            }

            // 2. every linked group, re-read
            var teams = (await _store.TeamsAsync(companyId)).Where(t => !t.Everyone && t.GoogleGroups.Count > 0 && t.CompanyId == companyId).ToList();
            var fresh = new Dictionary<string, (List<long> Users, int NotSignedUp, List<string> Nested, int Count, string? Name)>();
            var diffs = new List<TeamDiff>();
            foreach (var team in teams)
            {
                var copy = team.Copy();
                var recomputed = new Dictionary<string, IReadOnlyCollection<long>>();
                foreach (var link in copy.GoogleGroups)
                {
                    if (!fresh.TryGetValue(link.GroupId, out var f))
                    {
                        var group = await _dir.GetGroupAsync(st.RefreshTokenProtected!, link.GroupId, ct);
                        if (group == null) f = (new List<long>(), 0, new List<string>(), 0, null);   // deleted in Workspace: nobody is in it
                        else
                        {
                            var (users, missing, members) = await MembersAsync(companyId, st, link.GroupId, ct);
                            f = (users, missing, members.NestedGroupIds.ToList(), members.Users.Count, group.Name);
                        }
                        fresh[link.GroupId] = f;
                    }
                    recomputed[link.GroupId] = f.Users;
                    link.NestedGroupIds = f.Nested;
                    link.MemberCount = f.Count;
                    link.LastSyncAt = DateTime.UtcNow;
                    if (!string.IsNullOrEmpty(f.Name)) link.Name = f.Name!;
                }
                var diff = EntraDirectorySync.Reconcile(copy, EntraDirectorySync.Desired(copy, recomputed, Src), source: Src);
                diff.Touched = recomputed.Count > 0;
                diffs.Add(diff);
            }
            counts.Groups = fresh.Count;
            counts.NotSignedUp = fresh.Values.Sum(f => f.NotSignedUp);
            await _shared.SaveDiffsAsync(companyId, diffs, counts, trigger, source: Src);
            await _settings.SaveGoogleDirectoryAsync(companyId, s =>
            {
                s.LastSyncAt = DateTime.UtcNow;
                s.LastSyncTrigger = trigger;
                s.LastSync = counts;
                s.LastError = null;
            });
            if (counts.Added + counts.Removed + counts.Deactivated + counts.Reactivated > 0 || trigger == "manual")
                await _audit.WriteAsync(companyId, "company", companyId.ToString(), "directory.sync",
                    $"Google Workspace {trigger}: +{counts.Added} −{counts.Removed} members, {counts.Deactivated} deactivated, {counts.Reactivated} reactivated, {counts.Groups} groups read", null, Src);
            return new DirectorySyncResult(counts, null);
        }
        catch (GoogleDirectoryException ex)
        {
            await _settings.SaveGoogleDirectoryAsync(companyId, s => { s.LastError = ex.Message; s.LastSyncTrigger = trigger; });
            return new DirectorySyncResult(counts, ex.Message);
        }
    }

    /// <summary>Disconnecting: linked Google groups no longer manage anyone (links stay for a reconnect); the saved token is deleted.</summary>
    public async Task<DirectorySyncCounts> DisconnectAsync(long companyId, string? by, long? actor)
    {
        var counts = new DirectorySyncCounts();
        var diffs = (await _store.TeamsAsync(companyId)).Where(t => t.CompanyId == companyId && t.Members.Any(m => m.Source == Src))
            .Select(t => EntraDirectorySync.Reconcile(t, new Dictionary<long, List<string>>(), source: Src)).ToList();
        await _shared.SaveDiffsAsync(companyId, diffs, counts, "disconnected", actor, Src);
        await _settings.SaveGoogleDirectoryAsync(companyId, s =>
        {
            s.Status = "disconnected";
            s.RefreshTokenProtected = null;
            s.ConsentState = null;
            s.LastError = null;
        }, by);
        return counts;
    }
}

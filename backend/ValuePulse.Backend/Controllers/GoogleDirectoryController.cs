using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.EntraId;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Access management → Sign-in security → Directory: automatic identity management for Google Workspace.
/// A Workspace administrator signs in with Google once and grants ValuePulse read-only access to users and groups;
/// ValuePulse keeps the refresh token encrypted and reads people and groups on demand. Scoped to the caller's company.
/// </summary>
[ApiController]
[GovernanceSettingsUnavailableFilter]
[Route("access")]
public sealed partial class GoogleDirectoryController : ControllerBase
{
    private static readonly TimeSpan ConsentWindow = TimeSpan.FromMinutes(30);
    private readonly GovernanceSettingsService _settings;
    private readonly GoogleWorkspaceSync _sync;
    private readonly IGoogleWorkspaceDirectory _dir;
    private readonly ICurrentUserContext _me;
    private readonly AccessEventLog _audit;
    private readonly AppDbContext _db;
    private readonly AccessTeamService _teams;

    public GoogleDirectoryController(GovernanceSettingsService settings, GoogleWorkspaceSync sync, IGoogleWorkspaceDirectory dir, ICurrentUserContext me,
        AccessEventLog audit, AppDbContext db, AccessTeamService teams)
    {
        _settings = settings; _sync = sync; _dir = dir; _me = me; _audit = audit; _db = db; _teams = teams;
    }

    [GeneratedRegex("^[0-9]{5,30}$")] private static partial Regex UserIdRx();
    [GeneratedRegex("^[A-Za-z0-9]{4,40}$")] private static partial Regex GroupIdRx();

    private bool Can(string scope, string perm) => DirectoryGuard.Has(User, scope, perm);
    private bool CanView => Can("users", "usersList") || Can("roles", "rolesList");
    private bool CanEdit => Can("roles", "roleUpdate");
    private bool CanSearch => Can("users", "usersList") || Can("roles", "roleMemberCreate") || Can("roles", "rolesList");
    private ObjectResult Deny(string message) => StatusCode(403, new { message });
    private string? Me => User.Identity?.Name;

    private async Task<object> ViewAsync()
    {
        var d = (await _settings.GetAsync(_me.CompanyId)).GoogleDirectory;
        var teams = (await _teams.ListAsync(_me.CompanyId)).Where(t => t.GoogleGroups.Count > 0).ToList();
        return new
        {
            configured = _dir.Configured,
            status = d?.Status ?? "disconnected",
            customerId = d?.CustomerId,
            domain = d?.Domain,
            adminEmail = d?.AdminEmail,
            connectedAt = d?.ConnectedAt,
            connectedBy = d?.ConnectedBy,
            lastSyncAt = d?.LastSyncAt,
            lastSyncTrigger = d?.LastSyncTrigger,
            lastSync = d?.LastSync,
            lastError = d?.LastError,
            deactivated = d?.DeactivatedUserIds.Count ?? 0,
            linkedTeams = teams.Count,
            linkedGroups = teams.SelectMany(t => t.GoogleGroups).Select(g => g.GroupId).Distinct().Count(),
            managedMembers = teams.Sum(t => t.Members.Count(m => m.Source == EntraGroupLink.GoogleSource)),
            canEdit = CanEdit,
            permissions = new[] { "admin.directory.user.readonly", "admin.directory.group.readonly" },
        };
    }

    [HttpGet("google-directory")]
    public async Task<IActionResult> Get() => CanView ? Ok(await ViewAsync()) : Deny("You don't have access to sign-in settings.");

    public sealed record ConnectInput(string? RedirectBase, string? ReturnPath);

    /// <summary>Starts the administrator's Google sign-in; returns the Google URL to open.</summary>
    [HttpPost("google-directory/connect")]
    public async Task<IActionResult> Connect([FromBody] ConnectInput input)
    {
        if (!CanEdit) return Deny("Only people who manage roles can connect the directory.");
        if (!_dir.Configured) return BadRequest(new { message = "Google sign-in isn't configured on this server." });
        if (!Uri.TryCreate(input.RedirectBase, UriKind.Absolute, out var b) || b.Scheme is not ("https" or "http"))
            return BadRequest(new { message = "Missing redirect base." });
        var origin = Request.Headers.Origin.FirstOrDefault();
        var site = !string.IsNullOrEmpty(origin) && Uri.TryCreate(origin, UriKind.Absolute, out var o) ? $"{o.Scheme}://{o.Authority}" : $"{b.Scheme}://{b.Authority}";
        var path = input.ReturnPath is { } p && p.StartsWith('/') && !p.StartsWith("//") ? p : "/access/security";
        var redirect = $"{input.RedirectBase!.TrimEnd('/')}/access/google-directory/callback";
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        await _settings.SaveGoogleDirectoryAsync(_me.CompanyId, d =>
        {
            if (!d.Connected) d.Status = "pending";
            d.ConsentState = state;
            d.ConsentRedirectUri = redirect;
            d.ConsentReturnUrl = site + path;
            d.ConsentRequestedAt = DateTime.UtcNow;
            d.ConsentRequestedBy = _me.UserId;
        }, Me);
        return Ok(new { url = _dir.ConsentUrl(redirect, state), redirectUri = redirect });
    }

    /// <summary>Google's redirect after the administrator's sign-in (<c>?code=…&amp;state=…</c> or <c>?error=…</c>).</summary>
    [AllowAnonymous]
    [HttpGet("google-directory/callback")]
    public async Task<IActionResult> Callback([FromQuery] string? state, [FromQuery] string? code, [FromQuery] string? error, [FromServices] IBffReturnUrlValidator returnUrls, CancellationToken ct)
    {
        var doc = await _settings.ByGoogleConsentStateAsync(state ?? "");
        if (doc?.GoogleDirectory == null)
            return Redirect("/access/security?googleDirectory=error&message=" + Uri.EscapeDataString("The sign-in link expired. Start again from Sign-in security."));
        var d = doc.GoogleDirectory;
        // the return URL was built from the admin's browser origin at connect time: follow it only to this site or an
        // allowlisted origin, never to another host (open redirect)
        var back = d.ConsentReturnUrl is { } r && returnUrls.IsAllowed(r) ? r : "/access/security";
        string Back(string status, string? message = null) =>
            back + (back.Contains('?') ? "&" : "?") + $"googleDirectory={status}" + (message != null ? "&message=" + Uri.EscapeDataString(message) : "");
        var companyId = doc.CompanyId;
        var requestedBy = d.ConsentRequestedBy;
        var redirect = d.ConsentRedirectUri;

        async Task<IActionResult> Fail(string message)
        {
            await _settings.SaveGoogleDirectoryAsync(companyId, x =>
            {
                x.ConsentState = null;
                if (!x.Connected) x.Status = "error";
                x.LastError = message;
            });
            await _audit.WriteAsync(companyId, "company", companyId.ToString(), requestedBy, "directory.connect", false, EntraGroupLink.GoogleSource, detail: message, collapse: false, ct: ct);
            return Redirect(Back("error", message));
        }

        if (d.ConsentRequestedAt == null || DateTime.UtcNow - d.ConsentRequestedAt > ConsentWindow) return await Fail("The sign-in link expired. Start again.");
        if (!string.IsNullOrEmpty(error))
            return await Fail(error == "access_denied" ? "The Google sign-in was cancelled, or the permissions were declined." : $"Google returned {error}.");
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(redirect)) return await Fail("Google didn't return a sign-in code.");
        GoogleDirectoryGrant grant;
        try { grant = await _dir.ExchangeAsync(code, redirect, ct); }
        catch (GoogleDirectoryException ex) { return await Fail(ex.Message); }
        var owner = await _settings.GoogleCustomerOwnerAsync(grant.Admin.CustomerId!);
        if (owner != null && owner.CompanyId != companyId) return await Fail("This Google Workspace is already connected to another ValuePulse company.");
        var domainOwner = await _settings.OwnerOfAsync(null, grant.Domain);
        if (domainOwner != null && domainOwner.CompanyId != companyId) return await Fail($"{grant.Domain} is registered to another ValuePulse company.");

        var who = requestedBy is long uid ? await _db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.Email).FirstOrDefaultAsync(ct) : null;
        var changedCustomer = d.CustomerId != null && d.CustomerId != grant.Admin.CustomerId;
        await _settings.SaveGoogleDirectoryAsync(companyId, x =>
        {
            x.Status = "connected";
            x.CustomerId = grant.Admin.CustomerId;
            x.Domain = grant.Domain;
            x.AdminEmail = grant.Admin.Email;
            x.RefreshTokenProtected = grant.RefreshTokenProtected;
            x.ConsentState = null;
            x.ConnectedAt = DateTime.UtcNow;
            x.ConnectedBy = who;
            x.LastError = null;
            if (changedCustomer) x.DeactivatedUserIds.Clear();
        }, who);
        // the administrator proved they run this Workspace: its people may join by their Google sign-in
        var s = await _settings.GetAsync(companyId);
        if (!s.GoogleDomains.Contains(grant.Domain))
            await _settings.SaveSignInAsync(companyId, s.EntraTenantIds, s.GoogleDomains.Append(grant.Domain).ToList(), s.AutoJoin, who);
        await _audit.WriteAsync(companyId, "company", companyId.ToString(), requestedBy, "directory.connect", true, EntraGroupLink.GoogleSource,
            detail: $"{grant.Domain} ({grant.Admin.CustomerId}) by {grant.Admin.Email}", collapse: false, ct: ct);
        return Redirect(Back("connected"));
    }

    [HttpPost("google-directory/disconnect")]
    public async Task<IActionResult> Disconnect()
    {
        if (!CanEdit) return Deny("Only people who manage roles can disconnect the directory.");
        var counts = await _sync.DisconnectAsync(_me.CompanyId, Me, _me.UserId);
        await _audit.WriteAsync(_me.CompanyId, "company", _me.CompanyId.ToString(), _me.UserId, "directory.disconnect", true, EntraGroupLink.GoogleSource,
            detail: $"−{counts.Removed} managed members{(counts.KeptForSafety > 0 ? $", {counts.KeptForSafety} kept (lock-out)" : "")}", collapse: false);
        return Ok(await ViewAsync());
    }

    [HttpPost("google-directory/sync")]
    public async Task<IActionResult> SyncNow(CancellationToken ct)
    {
        if (!CanEdit) return Deny("Only people who manage roles can sync the directory.");
        var r = await _sync.SyncCompanyAsync(_me.CompanyId, "manual", ct);
        if (r == null) return BadRequest(new { message = "Connect your Google Workspace directory first." });
        if (r.Error != null) return BadRequest(new { message = r.Error });
        return Ok(await ViewAsync());
    }

    [HttpGet("google-directory/users")]
    public async Task<IActionResult> SearchUsers([FromQuery] string? q, CancellationToken ct)
    {
        if (!CanSearch) return Deny("You can't search the directory.");
        var st = await _sync.StateAsync(_me.CompanyId);
        if (st == null || string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Ok(Array.Empty<object>());
        try
        {
            var found = await _dir.SearchUsersAsync(st.RefreshTokenProtected!, st.CustomerId!, q, 10, ct);
            var map = await _sync.LocalIdsAsync(_me.CompanyId, found, ct);
            return Ok(found.Where(u => u.Active).Select(u => new
            {
                id = u.Id, name = u.Name, email = u.Email, jobTitle = u.Title, guest = false,
                userId = map.TryGetValue(u.Id, out var uid) ? uid.ToString() : null, source = EntraGroupLink.GoogleSource,
            }));
        }
        catch (GoogleDirectoryException ex) { return StatusCode(502, new { message = ex.Message }); }
    }

    [HttpGet("google-directory/groups")]
    public async Task<IActionResult> SearchGroups([FromQuery] string? q, CancellationToken ct)
    {
        if (!CanSearch) return Deny("You can't search the directory.");
        var st = await _sync.StateAsync(_me.CompanyId);
        if (st == null || string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Ok(Array.Empty<object>());
        try
        {
            var found = await _dir.SearchGroupsAsync(st.RefreshTokenProtected!, st.CustomerId!, q, 10, ct);
            var linked = (await _teams.ListAsync(_me.CompanyId)).SelectMany(t => t.GoogleGroups.Select(g => (g.GroupId, t.Key, t.Name))).ToList();
            return Ok(found.Select(g => new
            {
                id = g.Id, name = g.Name, description = g.Description, mail = g.Email, source = EntraGroupLink.GoogleSource,
                linkedTo = linked.Where(l => l.GroupId == g.Id).Select(l => new { key = l.Key, name = l.Name }),
            }));
        }
        catch (GoogleDirectoryException ex) { return StatusCode(502, new { message = ex.Message }); }
    }

    [HttpPost("google-directory/users/{id}/resolve")]
    public async Task<IActionResult> Resolve(string id, CancellationToken ct)
    {
        if (!UserIdRx().IsMatch(id)) return BadRequest(new { message = "Not a Google Workspace user id." });
        if (!CanSearch) return Deny("You can't add people from the directory.");
        try
        {
            var (user, created) = await _sync.ResolveUserAsync(_me.CompanyId, id, _me.UserId, ct);
            return Ok(new { id = user.Id.ToString(), name = user.Name, email = user.Email, status = user.Status, created, source = EntraGroupLink.GoogleSource });
        }
        catch (GoogleDirectoryException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ------------------------------------------------------------------ team ↔ Google group links

    private async Task<(AccessTeamDoc? Team, IActionResult? Error)> EditableTeamAsync(string key)
    {
        if (!CanEdit) return (null, Deny("Only people who manage roles can link directory groups."));
        var teams = await _teams.ListAsync(_me.CompanyId);
        var byKey = teams.ToDictionary(t => t.Key);
        if (!byKey.TryGetValue(key, out var team)) return (null, NotFound());
        var grants = AccessTeamService.Lineage(team, byKey).SelectMany(t => t.Permissions.SelectMany(kv => kv.Value.Select(p => (kv.Key, p))))
            .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Select(x => x.p).Distinct().ToList());
        var missing = DirectoryGuard.Missing(User, grants);
        if (missing.Count > 0) return (null, Deny(DirectoryGuard.EscalationMessage(missing)));
        return (team, null);
    }

    private async Task<object> PreviewViewAsync(LinkPreview p)
    {
        var ids = p.Diff.Added.Concat(p.Diff.Removed).ToList();
        var people = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.CompanyId == _me.CompanyId)
            .Select(u => new { id = u.Id, name = u.Name, email = u.Email }).ToListAsync();
        return new
        {
            group = new { id = p.Group.Id, name = p.Group.DisplayName, description = p.Group.Description },
            add = people.Where(x => p.Diff.Added.Contains(x.id)).Select(x => new { id = x.id.ToString(), x.name, x.email }),
            remove = people.Where(x => p.Diff.Removed.Contains(x.id)).Select(x => new { id = x.id.ToString(), x.name, x.email }),
            wouldAdd = p.Diff.Added.Count,
            wouldRemove = p.Diff.Removed.Count,
            groupMembers = p.GroupMembers,
            notSignedUp = p.NotSignedUp,
            nestedGroups = p.NestedGroups,
        };
    }

    [HttpGet("teams/{key}/google-groups/preview")]
    public async Task<IActionResult> Preview(string key, [FromQuery] string groupId, [FromQuery] bool unlink, CancellationToken ct)
    {
        var (team, err) = await EditableTeamAsync(key);
        if (err != null) return err;
        if (!GroupIdRx().IsMatch(groupId ?? "")) return BadRequest(new { message = "Not a Google Workspace group id." });
        try { return Ok(await PreviewViewAsync(await _sync.PreviewAsync(_me.CompanyId, team!.Key, groupId!, unlink, ct))); }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (GoogleDirectoryException ex) { return BadRequest(new { message = ex.Message }); }
    }

    public sealed record LinkInput(string GroupId);

    [HttpPost("teams/{key}/google-groups")]
    public async Task<IActionResult> Link(string key, [FromBody] LinkInput input, CancellationToken ct)
    {
        var (team, err) = await EditableTeamAsync(key);
        if (err != null) return err;
        if (!GroupIdRx().IsMatch(input.GroupId ?? "")) return BadRequest(new { message = "Not a Google Workspace group id." });
        try
        {
            var (p, counts) = await _sync.LinkAsync(_me.CompanyId, team!.Key, input.GroupId!, Me, _me.UserId, ct);
            return Ok(new { applied = counts, preview = await PreviewViewAsync(p) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (GoogleDirectoryException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("teams/{key}/google-groups/{groupId}")]
    public async Task<IActionResult> Unlink(string key, string groupId, CancellationToken ct)
    {
        var (team, err) = await EditableTeamAsync(key);
        if (err != null) return err;
        try { return Ok(new { applied = await _sync.UnlinkAsync(_me.CompanyId, team!.Key, groupId, _me.UserId, ct) }); }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (GoogleDirectoryException ex) { return BadRequest(new { message = ex.Message }); }
    }
}

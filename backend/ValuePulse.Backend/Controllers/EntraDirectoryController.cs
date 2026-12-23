using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.EntraId;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Access management → Sign-in security → Directory: automatic identity management for Microsoft Entra ID.
/// An Entra administrator grants the ValuePulse app read-only application permissions (User.Read.All,
/// GroupMember.Read.All) once, by admin consent; ValuePulse then reads people and groups on demand — no SCIM app.
/// Everything is scoped to the caller's company and its one connected tenant.
/// </summary>
[ApiController]
[GovernanceSettingsUnavailableFilter]
[Route("access")]
public sealed class EntraDirectoryController : ControllerBase
{
    private static readonly TimeSpan ConsentWindow = TimeSpan.FromMinutes(30);
    private readonly GovernanceSettingsService _settings;
    private readonly EntraDirectorySync _sync;
    private readonly IEntraDirectory _dir;
    private readonly ICurrentUserContext _me;
    private readonly AccessEventLog _audit;
    private readonly AppDbContext _db;
    private readonly AccessTeamService _teams;
    private readonly ILogger<EntraDirectoryController> _log;

    public EntraDirectoryController(GovernanceSettingsService settings, EntraDirectorySync sync, IEntraDirectory dir, ICurrentUserContext me,
        AccessEventLog audit, AppDbContext db, AccessTeamService teams, ILogger<EntraDirectoryController> log)
    {
        _settings = settings; _sync = sync; _dir = dir; _me = me; _audit = audit; _db = db; _teams = teams; _log = log;
    }

    private bool Can(string scope, string perm) => DirectoryGuard.Has(User, scope, perm);
    private bool CanView => Can("users", "usersList") || Can("roles", "rolesList");
    private bool CanEdit => Can("roles", "roleUpdate");
    /// <summary>Searching the directory: whoever can pick people (share, add members).</summary>
    private bool CanSearch => Can("users", "usersList") || Can("roles", "roleMemberCreate") || Can("roles", "rolesList");
    private ObjectResult Deny(string message) => StatusCode(403, new { message });
    private string? Me => User.Identity?.Name;

    private async Task<object> ViewAsync()
    {
        var s = await _settings.GetAsync(_me.CompanyId);
        var d = s.Directory;
        var teams = (await _teams.ListAsync(_me.CompanyId)).Where(t => t.EntraGroups.Count > 0).ToList();
        return new
        {
            configured = _dir.Configured,
            status = d?.Status ?? "disconnected",
            tenantId = d?.TenantId,
            connectedAt = d?.ConnectedAt,
            connectedBy = d?.ConnectedBy,
            lastSyncAt = d?.LastSyncAt,
            lastSyncTrigger = d?.LastSyncTrigger,
            lastSync = d?.LastSync,
            lastError = d?.LastError,
            deactivated = d?.DeactivatedUserIds.Count ?? 0,
            linkedTeams = teams.Count,
            linkedGroups = teams.SelectMany(t => t.EntraGroups).Select(g => g.GroupId).Distinct().Count(),
            managedMembers = teams.Sum(t => t.Members.Count(m => m.Managed)),
            canEdit = CanEdit,
            permissions = new[] { "User.Read.All", "GroupMember.Read.All" },
            current = new { provider = User.FindFirst("vp_idp")?.Value, tenant = User.FindFirst("vp_idp_tid")?.Value },
        };
    }

    [HttpGet("directory")]
    public async Task<IActionResult> Get() => CanView ? Ok(await ViewAsync()) : Deny("You don't have access to sign-in settings.");

    public sealed record ConnectInput(string? RedirectBase, string? ReturnPath);

    /// <summary>
    /// Starts the admin consent: returns the Microsoft URL an Entra administrator opens to grant the app its
    /// read-only directory permissions. The one-time state identifies this company on the way back.
    /// </summary>
    [HttpPost("directory/connect")]
    public async Task<IActionResult> Connect([FromBody] ConnectInput input)
    {
        if (!CanEdit) return Deny("Only people who manage roles can connect the directory.");
        if (!_dir.Configured || _dir.ClientId == null) return BadRequest(new { message = "Microsoft sign-in isn't configured on this server." });
        if (!Uri.TryCreate(input.RedirectBase, UriKind.Absolute, out var b) || b.Scheme is not ("https" or "http"))
            return BadRequest(new { message = "Missing redirect base." });
        var origin = Request.Headers.Origin.FirstOrDefault();
        var site = !string.IsNullOrEmpty(origin) && Uri.TryCreate(origin, UriKind.Absolute, out var o) ? $"{o.Scheme}://{o.Authority}" : $"{b.Scheme}://{b.Authority}";
        var path = input.ReturnPath is { } p && p.StartsWith('/') && !p.StartsWith("//") ? p : "/access/security";
        var redirect = $"{input.RedirectBase!.TrimEnd('/')}/access/directory/consent";
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        // the tenant of the admin's own Microsoft sign-in when there is one; otherwise Microsoft asks which organization
        var tenant = User.FindFirst("vp_idp_tid")?.Value is { } t && Guid.TryParse(t, out var g) ? g.ToString() : "organizations";
        await _settings.SaveDirectoryAsync(_me.CompanyId, d =>
        {
            if (!d.Connected) d.Status = "pending";
            d.ConsentState = state;
            d.ConsentRedirectUri = redirect;
            d.ConsentReturnUrl = site + path;
            d.ConsentRequestedAt = DateTime.UtcNow;
            d.ConsentRequestedBy = _me.UserId;
        }, Me);
        var url = $"https://login.microsoftonline.com/{tenant}/adminconsent?client_id={Uri.EscapeDataString(_dir.ClientId)}" +
                  $"&redirect_uri={Uri.EscapeDataString(redirect)}&state={state}";
        return Ok(new { url, redirectUri = redirect });
    }

    /// <summary>
    /// Microsoft's redirect after the admin consent (<c>?admin_consent=True&amp;tenant=…&amp;state=…</c> or
    /// <c>?error=…</c>). The one-time state identifies the company, so no session is needed here.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("directory/consent")]
    public async Task<IActionResult> Consent([FromQuery] string? state, [FromQuery] string? tenant, [FromQuery(Name = "admin_consent")] string? adminConsent,
        [FromQuery] string? error, [FromQuery(Name = "error_description")] string? errorDescription, [FromServices] IBffReturnUrlValidator returnUrls, CancellationToken ct)
    {
        var doc = await _settings.ByConsentStateAsync(state ?? "");
        if (doc?.Directory == null) return Redirect("/access/security?directory=error&message=" + Uri.EscapeDataString("The consent link expired. Start again from Sign-in security."));
        var d = doc.Directory;
        // the return URL was built from the admin's browser origin at connect time: follow it only to this site or an
        // allowlisted origin, never to another host (open redirect)
        var back = d.ConsentReturnUrl is { } r && returnUrls.IsAllowed(r) ? r : "/access/security";
        string Back(string status, string? message = null) =>
            back + (back.Contains('?') ? "&" : "?") + $"directory={status}" + (message != null ? "&message=" + Uri.EscapeDataString(message) : "");
        var companyId = doc.CompanyId;
        var requestedBy = d.ConsentRequestedBy;

        async Task<IActionResult> Fail(string message)
        {
            await _settings.SaveDirectoryAsync(companyId, x =>
            {
                x.ConsentState = null;
                if (!x.Connected) x.Status = "error";
                x.LastError = message;
            });
            await _audit.WriteAsync(companyId, "company", companyId.ToString(), requestedBy, "directory.connect", false, "entra", detail: message, collapse: false, ct: ct);
            return Redirect(Back("error", message));
        }

        if (d.ConsentRequestedAt == null || DateTime.UtcNow - d.ConsentRequestedAt > ConsentWindow) return await Fail("The consent link expired. Start again.");
        if (!string.IsNullOrEmpty(error))
            return await Fail(error == "access_denied" ? "The consent was declined or cancelled. An Entra administrator (Global or Privileged Role Administrator) must accept it." : $"Microsoft returned {error}.");
        if (!string.Equals(adminConsent, "true", StringComparison.OrdinalIgnoreCase) || !Guid.TryParse(tenant, out var tid))
            return await Fail("Microsoft didn't confirm the consent.");
        var tenantId = tid.ToString();
        var owner = await _settings.OwnerOfAsync(tenantId, null);
        if (owner != null && owner.CompanyId != companyId) return await Fail("This Microsoft organization is already connected to another ValuePulse company.");
        var other = (await _settings.DirectoryCompaniesAsync()).Where(c => c != companyId).ToList();
        foreach (var c in other)
            if ((await _settings.GetAsync(c)).Directory?.TenantId == tenantId) return await Fail("This Microsoft organization is already connected to another ValuePulse company.");
        try { await _dir.VerifyAsync(tenantId, ct); }
        catch (EntraDirectoryException ex) { return await Fail(ex.Message); }

        var who = requestedBy is long uid ? await _db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.Email).FirstOrDefaultAsync(ct) : null;
        var changedTenant = d.TenantId != null && d.TenantId != tenantId;
        await _settings.SaveDirectoryAsync(companyId, x =>
        {
            x.Status = "connected";
            x.TenantId = tenantId;
            x.ConsentState = null;
            x.ConnectedAt = DateTime.UtcNow;
            x.ConnectedBy = who;
            x.LastError = null;
            if (changedTenant) { x.UserDeltaLink = null; x.GroupDeltaLink = null; x.GroupDeltaKey = null; x.DeactivatedUserIds.Clear(); }
        }, who);
        // the consenting admin proved they run this tenant: its people may claim their accounts by email
        var s = await _settings.GetAsync(companyId);
        if (!s.EntraTenantIds.Contains(tenantId))
            await _settings.SaveSignInAsync(companyId, s.EntraTenantIds.Append(tenantId).ToList(), s.GoogleDomains, s.AutoJoin, who);
        await _audit.WriteAsync(companyId, "company", companyId.ToString(), requestedBy, "directory.connect", true, "entra", detail: tenantId, collapse: false, ct: ct);
        return Redirect(Back("connected"));
    }

    [HttpPost("directory/disconnect")]
    public async Task<IActionResult> Disconnect()
    {
        if (!CanEdit) return Deny("Only people who manage roles can disconnect the directory.");
        var counts = await _sync.DisconnectAsync(_me.CompanyId, Me, _me.UserId);
        await _audit.WriteAsync(_me.CompanyId, "company", _me.CompanyId.ToString(), _me.UserId, "directory.disconnect", true, "entra",
            detail: $"−{counts.Removed} managed members{(counts.KeptForSafety > 0 ? $", {counts.KeptForSafety} kept (lock-out)" : "")}", collapse: false);
        return Ok(await ViewAsync());
    }

    [HttpPost("directory/sync")]
    public async Task<IActionResult> SyncNow(CancellationToken ct)
    {
        if (!CanEdit) return Deny("Only people who manage roles can sync the directory.");
        var r = await _sync.SyncCompanyAsync(_me.CompanyId, "manual", ct);
        if (r == null) return BadRequest(new { message = "Connect your Microsoft Entra directory first." });
        if (r.Error != null) return BadRequest(new { message = r.Error });
        return Ok(await ViewAsync());
    }

    /// <summary>People in the directory matching <paramref name="q"/>, with their ValuePulse account when they have one.</summary>
    [HttpGet("directory/users")]
    public async Task<IActionResult> SearchUsers([FromQuery] string? q, CancellationToken ct)
    {
        if (!CanSearch) return Deny("You can't search the directory.");
        var tenant = await _sync.TenantAsync(_me.CompanyId);
        if (tenant == null || string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Ok(Array.Empty<object>());
        try
        {
            var found = await _dir.SearchUsersAsync(tenant, q, 10, ct);
            var map = await _sync.LocalIdsAsync(_me.CompanyId, tenant, found, ct);
            return Ok(found.Where(u => u.AccountEnabled != false).Select(u => new
            {
                id = u.Id, name = u.DisplayName, email = u.Email ?? u.UserPrincipalName, upn = u.UserPrincipalName, jobTitle = u.JobTitle,
                guest = u.Guest, userId = map.TryGetValue(u.Id, out var uid) ? uid.ToString() : null, source = EntraGroupLink.Source,
            }));
        }
        catch (EntraDirectoryException ex) { return StatusCode(502, new { message = ex.Message }); }
    }

    [HttpGet("directory/groups")]
    public async Task<IActionResult> SearchGroups([FromQuery] string? q, CancellationToken ct)
    {
        if (!CanSearch) return Deny("You can't search the directory.");
        var tenant = await _sync.TenantAsync(_me.CompanyId);
        if (tenant == null || string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Ok(Array.Empty<object>());
        try
        {
            var found = await _dir.SearchGroupsAsync(tenant, q, 10, ct);
            var linked = (await _teams.ListAsync(_me.CompanyId)).SelectMany(t => t.EntraGroups.Select(g => (g.GroupId, t.Key, t.Name))).ToList();
            return Ok(found.Select(g => new
            {
                id = g.Id, name = g.DisplayName, description = g.Description, mail = g.Mail, source = EntraGroupLink.Source,
                linkedTo = linked.Where(l => l.GroupId == g.Id).Select(l => new { key = l.Key, name = l.Name }),
            }));
        }
        catch (EntraDirectoryException ex) { return StatusCode(502, new { message = ex.Message }); }
    }

    /// <summary>The ValuePulse account of a picked Entra person, created just in time (active, New member) when they have none.</summary>
    [HttpPost("directory/users/{oid}/resolve")]
    public async Task<IActionResult> Resolve(string oid, CancellationToken ct)
    {
        if (!Guid.TryParse(oid, out _)) return BadRequest(new { message = "Not a directory object id." });
        if (!CanSearch) return Deny("You can't add people from the directory.");
        try
        {
            var (user, created) = await _sync.ResolveUserAsync(_me.CompanyId, oid, _me.UserId, ct);
            return Ok(new { id = user.Id.ToString(), name = user.Name, email = user.Email, status = user.Status, created, source = EntraGroupLink.Source });
        }
        catch (EntraDirectoryException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ------------------------------------------------------------------ team ↔ Entra group links

    private async Task<(AccessTeamDoc? Team, IActionResult? Error)> EditableTeamAsync(string key)
    {
        if (!CanEdit) return (null, Deny("Only people who manage roles can link directory groups."));
        var teams = await _teams.ListAsync(_me.CompanyId);
        var byKey = teams.ToDictionary(t => t.Key);
        if (!byKey.TryGetValue(key, out var team)) return (null, NotFound());
        // linked groups bring people in: only who holds everything the team grants may link one (no escalation)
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

    /// <summary>What linking (or with <c>unlink=true</c>, unlinking) the group would do: "would add N, remove M".</summary>
    [HttpGet("teams/{key}/entra-groups/preview")]
    public async Task<IActionResult> Preview(string key, [FromQuery] string groupId, [FromQuery] bool unlink, CancellationToken ct)
    {
        var (team, err) = await EditableTeamAsync(key);
        if (err != null) return err;
        if (!Guid.TryParse(groupId, out _)) return BadRequest(new { message = "Not a directory group id." });
        try { return Ok(await PreviewViewAsync(await _sync.PreviewAsync(_me.CompanyId, team!.Key, groupId, unlink, ct))); }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (EntraDirectoryException ex) { return BadRequest(new { message = ex.Message }); }
    }

    public sealed record LinkInput(string GroupId);

    [HttpPost("teams/{key}/entra-groups")]
    public async Task<IActionResult> Link(string key, [FromBody] LinkInput input, CancellationToken ct)
    {
        var (team, err) = await EditableTeamAsync(key);
        if (err != null) return err;
        if (!Guid.TryParse(input.GroupId, out _)) return BadRequest(new { message = "Not a directory group id." });
        try
        {
            var (p, counts) = await _sync.LinkAsync(_me.CompanyId, team!.Key, input.GroupId, Me, _me.UserId, ct);
            return Ok(new { applied = counts, preview = await PreviewViewAsync(p) });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (EntraDirectoryException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("teams/{key}/entra-groups/{groupId}")]
    public async Task<IActionResult> Unlink(string key, string groupId, CancellationToken ct)
    {
        var (team, err) = await EditableTeamAsync(key);
        if (err != null) return err;
        try { return Ok(new { applied = await _sync.UnlinkAsync(_me.CompanyId, team!.Key, groupId, _me.UserId, ct) }); }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (EntraDirectoryException ex) { return BadRequest(new { message = ex.Message }); }
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Vault;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// The credential vault. Role administrators manage every secret and an owner manages their own; no call here but
/// <c>fetch</c> ever answers with a value. This controller must not carry [AuditChanges]: that records the arguments.
/// </summary>
[ApiController]
[Authorize]
[Route("vault")]
public sealed class VaultController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly VaultService _vault;
    private readonly ICurrentUserContext _me;

    public VaultController(AppDbContext db, VaultService vault, ICurrentUserContext me)
    {
        _db = db;
        _vault = vault;
        _me = me;
    }

    public sealed record CreatePayload(string? Name, string? Value, string? Description, long OwnerUserId);
    public sealed record UpdatePayload(string? Description, long? OwnerUserId);
    public sealed record RotatePayload(string? Value);
    public sealed record GrantPayload(long UserId, string? Purpose, DateTime? StartsAt, DateTime? EndsAt);
    public sealed record FetchPayload(string? Name);
    public sealed record RequestPayload(string? Name, string? Purpose, int Hours);

    private bool IsSupport => VaultService.IsSupport(User);
    private bool IsAdmin => !IsSupport && DirectoryGuard.Has(User, "roles", "roleUpdate");
    private static DateTime Utc(DateTime d) => VaultService.Utc(d);
    private static DateTime? Utc(DateTime? d) => d == null ? null : Utc(d.Value);

    private IActionResult Fail(VaultProblem p) => StatusCode(p.Status, new { reason = p.Reason, message = p.Message });
    private IActionResult Invalid(string message) => BadRequest(new { reason = "invalid", message });
    private IActionResult NotRecorded() =>
        StatusCode(503, new { reason = "not_recorded", message = "The change could not be recorded, so it was not made. Try again." });

    /// <summary>Saves the pending change with its audit row, in one transaction: a change is never kept without its record.</summary>
    private Task SaveRecordedAsync(Guid secretId, string action, Guid? grantId, string detail, CancellationToken ct) =>
        _vault.SaveRecordedAsync(_me.CompanyId, secretId, _me.UserId, action, true, "change", grantId, detail, ct);

    private async Task<IActionResult> DenyAsync(string action, CancellationToken ct, Guid? secretId = null)
    {
        await _vault.RecordAsync(_me.CompanyId, secretId, _me.UserId, action, false, "denied", ct: ct);
        return StatusCode(403, new { reason = "forbidden", message = "You don't have permission to do this with vault secrets." });
    }

    /// <summary>The secret, when the caller may manage it: a role administrator, or its owner.</summary>
    private async Task<VaultSecretDb?> ManagedAsync(Guid id, CancellationToken ct)
    {
        if (IsSupport || await _vault.ActiveAccountAsync(_me.CompanyId, _me.UserId, ct) == null) return null;
        var secret = await _db.VaultSecrets.FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == _me.CompanyId, ct);
        return secret != null && (IsAdmin || secret.OwnerUserId == _me.UserId) ? secret : null;
    }

    private Task<UserDB?> AccountAsync(long userId, CancellationToken ct) => _vault.ActiveAccountAsync(_me.CompanyId, userId, ct);

    /// <summary>An owner is an active person, not a service account.</summary>
    private async Task<bool> CanOwnAsync(long userId, CancellationToken ct) =>
        await AccountAsync(userId, ct) is { } u && !string.Equals(u.Kind, "service", StringComparison.OrdinalIgnoreCase);

    private async Task<Dictionary<long, UserDB>> UsersAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await _db.Users.AsNoTracking().Where(u => u.CompanyId == _me.CompanyId && list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
    }

    private static object Person(Dictionary<long, UserDB> users, long id) => users.TryGetValue(id, out var u)
        ? new { id = id.ToString(), name = u.Name, kind = AuditActors.FromAccount(u.Kind, u.Name), active = u.Status == "active" }
        : new { id = id.ToString(), name = "Removed account", kind = "user", active = false };

    [HttpGet("secrets")]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (IsSupport || await AccountAsync(_me.UserId, ct) == null) return Ok(new { secrets = Array.Empty<object>(), canCreate = false });
        var now = DateTime.UtcNow;
        var soon = now.AddDays(7);
        // a grantee sees a secret only while a grant of theirs is active: started, not ended, not revoked (an inactive
        // account was turned away above)
        var mine = await _db.VaultGrants.AsNoTracking()
            .Where(g => g.CompanyId == _me.CompanyId && g.UserId == _me.UserId && g.RevokedAt == null && g.StartsAt <= now && g.EndsAt > now).ToListAsync(ct);
        var mineIds = mine.Select(g => g.SecretId).ToList();
        var admin = IsAdmin;
        var secrets = await _db.VaultSecrets.AsNoTracking()
            .Where(s => s.CompanyId == _me.CompanyId && (admin || s.OwnerUserId == _me.UserId || (s.RevokedAt == null && mineIds.Contains(s.Id))))
            .OrderBy(s => s.Name).ToListAsync(ct);
        var ids = secrets.Select(s => s.Id).ToList();
        var grants = await _db.VaultGrants.AsNoTracking().Where(g => g.CompanyId == _me.CompanyId && ids.Contains(g.SecretId) && g.RevokedAt == null && g.EndsAt > now).ToListAsync(ct);
        var pending = await _db.VaultRequests.AsNoTracking().Where(r => r.CompanyId == _me.CompanyId && ids.Contains(r.SecretId) && r.Status == "pending").Select(r => r.SecretId).ToListAsync(ct);
        var users = await UsersAsync(secrets.Select(s => s.OwnerUserId).Concat(grants.Select(g => g.UserId)), ct);
        bool Active(long id) => users.TryGetValue(id, out var u) && u.Status == "active";

        var rows = secrets.Select(s =>
        {
            var manage = admin || s.OwnerUserId == _me.UserId;
            var live = grants.Where(g => g.SecretId == s.Id && s.RevokedAt == null).ToList();
            return new
            {
                id = s.Id,
                name = s.Name,
                description = s.Description,
                canManage = manage,
                revoked = s.RevokedAt != null,
                // only for those who manage it
                owner = manage ? Person(users, s.OwnerUserId) : null,
                version = manage ? s.Version : (int?)null,
                grants = manage ? live.Count : (int?)null,
                flags = manage ? new
                {
                    endingSoon = live.Count(g => g.StartsAt <= now && g.EndsAt <= soon),
                    neverUsed = live.Count(g => g.StartsAt <= now && g.LastReadAt == null),
                    deactivatedGrantees = live.Count(g => !Active(g.UserId)),
                    ownerDeactivated = !Active(s.OwnerUserId),
                    pendingRequests = pending.Count(p => p == s.Id),
                } : null,
                myGrants = mine.Where(g => g.SecretId == s.Id && s.RevokedAt == null).Select(g => new { purpose = g.Purpose, startsAt = Utc(g.StartsAt), endsAt = Utc(g.EndsAt) }),
            };
        });
        return Ok(new { secrets = rows, canCreate = admin });
    }

    /// <summary>Who can be picked as owner or grantee; only for people who manage a secret or may create one.</summary>
    [HttpGet("people")]
    public async Task<IActionResult> People(CancellationToken ct)
    {
        if (IsSupport || (!IsAdmin && !await _db.VaultSecrets.AnyAsync(s => s.CompanyId == _me.CompanyId && s.OwnerUserId == _me.UserId, ct)))
            return await DenyAsync("vault.people", ct);
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == _me.CompanyId && u.Status == "active" && u.Kind != "support")
            .OrderBy(u => u.Name).Select(u => new { u.Id, u.Name, u.Kind }).ToListAsync(ct);
        return Ok(users.Select(u => new { id = u.Id.ToString(), name = u.Name, kind = AuditActors.FromAccount(u.Kind, u.Name) }));
    }

    [HttpPost("secrets")]
    public async Task<IActionResult> Create([FromBody] CreatePayload p, CancellationToken ct)
    {
        if (!IsAdmin || await AccountAsync(_me.UserId, ct) == null) return await DenyAsync("vault.create", ct);
        var name = p.Name?.Trim() ?? "";
        var description = p.Description?.Trim();
        if (!VaultService.IsName(name)) return Invalid("A name is a-z, 0-9, dot, dash or underscore, up to 80 characters.");
        if (VaultService.ValueProblem(p.Value) is { } problem) return Invalid(problem);
        if (description?.Length > VaultService.MaxText) return Invalid("The description can be up to 200 characters.");
        if (!await CanOwnAsync(p.OwnerUserId, ct)) return Invalid("The owner must be an active person, not an agent or integration.");
        var taken = $"A secret named {name} already exists. Names of revoked secrets are not reused.";
        if (await _db.VaultSecrets.AnyAsync(s => s.CompanyId == _me.CompanyId && s.Name == name, ct)) return Conflict(new { reason = "exists", message = taken });

        var now = DateTime.UtcNow;
        var secret = new VaultSecretDb
        {
            Id = Guid.NewGuid(), CompanyId = _me.CompanyId, Name = name, Description = description, OwnerUserId = p.OwnerUserId,
            CreatedBy = _me.UserId, CreatedAt = now, RotatedAt = now,
        };
        _vault.Seal(secret, p.Value!);
        _db.VaultSecrets.Add(secret);
        try { await SaveRecordedAsync(secret.Id, "vault.create", null, $"v1 · {name}", ct); }
        catch (DbUpdateException) { return Conflict(new { reason = "exists", message = taken }); }
        catch (VaultNotRecordedException) { return NotRecorded(); }
        return Ok(new { id = secret.Id });
    }

    [HttpGet("secrets/{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var s = await ManagedAsync(id, ct);
        if (s == null) return await DenyAsync("vault.view", ct);
        var grants = await _db.VaultGrants.AsNoTracking().Where(g => g.SecretId == id && g.CompanyId == _me.CompanyId).OrderByDescending(g => g.CreatedAt).ToListAsync(ct);
        var requests = await _db.VaultRequests.AsNoTracking().Where(r => r.SecretId == id && r.CompanyId == _me.CompanyId && r.Status == "pending").OrderBy(r => r.CreatedAt).ToListAsync(ct);
        var users = await UsersAsync(grants.Select(g => g.UserId).Concat(requests.Select(r => r.UserId)).Append(s.OwnerUserId), ct);
        var now = DateTime.UtcNow;
        return Ok(new
        {
            id = s.Id,
            name = s.Name,
            description = s.Description,
            owner = Person(users, s.OwnerUserId),
            version = s.Version,
            createdAt = Utc(s.CreatedAt),
            rotatedAt = Utc(s.RotatedAt),
            revokedAt = Utc(s.RevokedAt),
            canChangeOwner = IsAdmin,
            grants = grants.Select(g => new
            {
                id = g.Id,
                grantee = Person(users, g.UserId),
                purpose = g.Purpose,
                startsAt = Utc(g.StartsAt),
                endsAt = Utc(g.EndsAt),
                state = g.RevokedAt != null ? "revoked" : g.EndsAt <= now ? "expired" : g.StartsAt > now ? "upcoming" : "active",
                lastReadAt = Utc(g.LastReadAt),
                lastReadVersion = g.LastReadVersion,
                read = g.LastReadVersion == null ? "never" : g.LastReadVersion == s.Version ? "current" : "older",
            }),
            requests = requests.Select(r => new { id = r.Id, requester = Person(users, r.UserId), purpose = r.Purpose, hours = r.Hours, createdAt = Utc(r.CreatedAt) }),
        });
    }

    [HttpPatch("secrets/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdatePayload p, CancellationToken ct)
    {
        var s = await ManagedAsync(id, ct);
        if (s == null || (p.OwnerUserId != null && !IsAdmin)) return await DenyAsync("vault.update", ct, s?.Id);
        if (p.Description?.Trim().Length > VaultService.MaxText) return Invalid("The description can be up to 200 characters.");
        if (p.OwnerUserId is { } owner && !await CanOwnAsync(owner, ct)) return Invalid("The owner must be an active person, not an agent or integration.");
        if (p.Description != null) s.Description = p.Description.Trim();
        var detail = "description";
        if (p.OwnerUserId is { } next && next != s.OwnerUserId)
        {
            // the owner's control moves whole: the former owner loses management with the ownership, and the access they
            // held on this secret goes with it, so nothing is left with them that the new owner did not give
            var former = s.OwnerUserId;
            s.OwnerUserId = next;
            var now = DateTime.UtcNow;
            var theirs = await _db.VaultGrants
                .Where(g => g.CompanyId == _me.CompanyId && g.SecretId == s.Id && g.UserId == former && g.RevokedAt == null && g.EndsAt > now)
                .ToListAsync(ct);
            foreach (var g in theirs) g.RevokedAt = now;
            detail = $"owner is now account {next} (was account {former}); {theirs.Count} grant(s) of the former owner revoked";
        }
        try { await SaveRecordedAsync(s.Id, "vault.update", null, detail, ct); }
        catch (VaultNotRecordedException) { return NotRecorded(); }
        return NoContent();
    }

    [HttpPost("secrets/{id:guid}/rotate")]
    public async Task<IActionResult> Rotate(Guid id, [FromBody] RotatePayload p, CancellationToken ct)
    {
        var s = await ManagedAsync(id, ct);
        if (s == null) return await DenyAsync("vault.rotate", ct);
        if (s.RevokedAt != null) return Invalid("This secret was revoked. Store a new one under another name.");
        if (VaultService.ValueProblem(p.Value) is { } problem) return Invalid(problem);
        s.Version++;
        s.RotatedAt = DateTime.UtcNow;
        _vault.Seal(s, p.Value!); // replaces the previous version's ciphertext
        try { await SaveRecordedAsync(s.Id, "vault.rotate", null, $"v{s.Version} · {s.Name}", ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(new { reason = "conflict", message = "Someone else rotated this secret. Reload and try again." }); }
        catch (VaultNotRecordedException) { return NotRecorded(); }
        return Ok(new { version = s.Version });
    }

    [HttpPost("secrets/{id:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        var s = await ManagedAsync(id, ct);
        if (s == null) return await DenyAsync("vault.revoke", ct);
        if (s.RevokedAt == null)
        {
            s.RevokedAt = DateTime.UtcNow;
            s.Ciphertext = null;
            try { await SaveRecordedAsync(s.Id, "vault.revoke", null, $"v{s.Version} · {s.Name}", ct); }
            catch (DbUpdateConcurrencyException) { return Conflict(new { reason = "conflict", message = "This secret was just changed. Revoke it again." }); }
            catch (VaultNotRecordedException) { return NotRecorded(); }
        }
        return NoContent();
    }

    private static string? GrantProblem(string purpose, DateTime starts, DateTime? ends) =>
        purpose.Length is 0 or > VaultService.MaxText ? "Say what the access is for, in up to 200 characters."
        : ends == null ? "Set when the access ends."
        : ends <= DateTime.UtcNow || ends <= starts ? "The end must be in the future and after the start."
        : ends > starts.AddYears(1) ? "A grant lasts at most 1 year." : null;

    private VaultGrantDb NewGrant(Guid secretId, long userId, string purpose, DateTime starts, DateTime ends) => new()
    {
        Id = Guid.NewGuid(), CompanyId = _me.CompanyId, SecretId = secretId, UserId = userId, Purpose = purpose,
        StartsAt = starts, EndsAt = ends, CreatedBy = _me.UserId, CreatedAt = DateTime.UtcNow,
    };

    [HttpPost("secrets/{id:guid}/grants")]
    public async Task<IActionResult> Grant(Guid id, [FromBody] GrantPayload p, CancellationToken ct)
    {
        var s = await ManagedAsync(id, ct);
        if (s == null) return await DenyAsync("vault.grant", ct);
        if (s.RevokedAt != null) return Invalid("This secret was revoked.");
        var purpose = p.Purpose?.Trim() ?? "";
        var starts = p.StartsAt?.ToUniversalTime() ?? DateTime.UtcNow;
        var ends = p.EndsAt?.ToUniversalTime();
        if (GrantProblem(purpose, starts, ends) is { } problem) return Invalid(problem);
        if (await AccountAsync(p.UserId, ct) is not { } grantee) return Invalid("Pick an active person or agent of your company.");
        var grant = NewGrant(s.Id, grantee.Id, purpose, starts, ends!.Value);
        _db.VaultGrants.Add(grant);
        try { await SaveRecordedAsync(s.Id, "vault.grant", grant.Id, $"v{s.Version} · {grantee.Name}: {purpose}", ct); }
        catch (VaultNotRecordedException) { return NotRecorded(); }
        return Ok(new { id = grant.Id });
    }

    [HttpPost("secrets/{id:guid}/grants/{grantId:guid}/revoke")]
    public async Task<IActionResult> RevokeGrant(Guid id, Guid grantId, CancellationToken ct)
    {
        var s = await ManagedAsync(id, ct);
        if (s == null) return await DenyAsync("vault.grant.revoke", ct);
        var grant = await _db.VaultGrants.FirstOrDefaultAsync(g => g.Id == grantId && g.SecretId == id && g.CompanyId == _me.CompanyId, ct);
        if (grant == null) return NotFound();
        if (grant.RevokedAt == null)
        {
            grant.RevokedAt = DateTime.UtcNow;
            try { await SaveRecordedAsync(s.Id, "vault.grant.revoke", grant.Id, $"v{s.Version} · {grant.Purpose}", ct); }
            catch (VaultNotRecordedException) { return NotRecorded(); }
        }
        return NoContent();
    }

    [HttpPost("secrets/{id:guid}/requests/{requestId:guid}/{decision:regex(^(approve|decline)$)}")]
    public async Task<IActionResult> Decide(Guid id, Guid requestId, string decision, CancellationToken ct)
    {
        var approve = string.Equals(decision, "approve", StringComparison.OrdinalIgnoreCase);
        var action = approve ? "vault.approve" : "vault.decline";
        var s = await ManagedAsync(id, ct);
        if (s == null) return await DenyAsync(action, ct);
        var request = await _db.VaultRequests.FirstOrDefaultAsync(r => r.Id == requestId && r.SecretId == id && r.CompanyId == _me.CompanyId && r.Status == "pending", ct);
        if (request == null) return NotFound(new { message = "That request has already been decided." });
        VaultGrantDb? grant = null;
        if (approve)
        {
            if (s.RevokedAt != null) return Invalid("This secret was revoked.");
            if (await AccountAsync(request.UserId, ct) == null) return Invalid("The account that asked is no longer active.");
            var now = DateTime.UtcNow;
            _db.VaultGrants.Add(grant = NewGrant(s.Id, request.UserId, request.Purpose, now, now.AddHours(request.Hours)));
        }
        (request.Status, request.DecidedBy, request.DecidedAt) = (approve ? "approved" : "declined", _me.UserId, DateTime.UtcNow);
        try { await SaveRecordedAsync(s.Id, action, grant?.Id, $"v{s.Version} · {request.Purpose}", ct); }
        catch (VaultNotRecordedException) { return NotRecorded(); }
        return NoContent();
    }

    [HttpGet("secrets/{id:guid}/log")]
    public async Task<IActionResult> Log(Guid id, CancellationToken ct)
    {
        if (await ManagedAsync(id, ct) == null) return await DenyAsync("vault.log", ct);
        var key = id.ToString();
        var events = await _db.AccessEvents.AsNoTracking()
            .Where(e => e.CompanyId == _me.CompanyId && e.ResourceKind == VaultService.Kind && e.ResourceId == key)
            .OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).Take(500).ToListAsync(ct);
        var users = await UsersAsync(events.Where(e => e.UserId != null).Select(e => e.UserId!.Value), ct);
        var grantIds = events.Where(e => e.GrantId != null).Select(e => e.GrantId!.Value).Distinct().ToList();
        var purposes = await _db.VaultGrants.AsNoTracking().Where(g => g.SecretId == id && grantIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Purpose, ct);
        return Ok(events.Select(e => new
        {
            at = Utc(e.AtUtc),
            who = e.UserId != null ? Person(users, e.UserId.Value) : null,
            action = e.Action,
            allowed = e.Allowed,
            reason = e.Via,
            address = e.Ip,
            channel = e.Channel,
            version = VersionOf(e.Detail),
            purpose = e.GrantId != null && purposes.TryGetValue(e.GrantId.Value, out var p) ? p : null,
            grantId = e.GrantId,
            detail = e.Detail,
        }));
    }

    private static int? VersionOf(string? detail) =>
        detail is ['v', ..] && int.TryParse(detail[1..].Split(' ')[0], out var v) ? v : null;

    /// <summary>The only call that answers with a value, and only to an API token.</summary>
    [HttpPost("fetch")]
    public async Task<IActionResult> Fetch([FromBody] FetchPayload p, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        // the sign-in scheme reads a bearer token when this header is there, and the cookie otherwise
        var apiToken = Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
        var (value, problem) = await _vault.FetchAsync(_me.CompanyId, _me.UserId, apiToken, IsSupport, p.Name, ct);
        return problem != null ? Fail(problem) : Ok(value);
    }

    [HttpPost("requests")]
    public async Task<IActionResult> Ask([FromBody] RequestPayload p, CancellationToken ct) =>
        await _vault.RequestAsync(_me.CompanyId, _me.UserId, IsSupport, p.Name, p.Purpose, p.Hours, ct) is { } problem
            ? Fail(problem)
            : Accepted(new { message = VaultService.RequestSent });
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Access management → Integrations: service principals of this company. Seeing them needs the users or roles list;
/// changing them needs role administration, and an integration can only be given a role whose permissions the
/// caller holds (no escalation through an integration).
/// </summary>
[ApiController]
[Route("access/integrations")]
public sealed class IntegrationsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ServicePrincipalService _sp;
    private readonly ICurrentUserContext _current;
    private readonly AccessEventLog _audit;
    private readonly AzureBlobStorage _blob;
    private const string BlobContainer = "maincontainer";
    private readonly ValuePulse.Backend.API.Services.Voice.VoiceService? _voice;

    // blob is only passed by tests (a fake store); in the app it is not registered, so the real store is used
    public IntegrationsController(AppDbContext db, ServicePrincipalService sp, ICurrentUserContext current, AccessEventLog audit, AzureBlobStorage? blob = null, ValuePulse.Backend.API.Services.Voice.VoiceService? voice = null)
    {
        _voice = voice;
        _blob = blob ?? new AzureBlobStorage(ContainerNames.maincontainer);
        _db = db;
        _sp = sp;
        _current = current;
        _audit = audit;
    }

    public sealed record CreatePayload(string Name, string? Description, long RoleId, int? SecretDays);
    public sealed record UpdatePayload(string? Name, string? Description, long? RoleId, string? Status, long? OwnerUserId = null, long? SupervisorUserId = null);
    public sealed record AvatarPayload(string? Image);
    public sealed record SecretPayload(string? Label, int? Days);

    private bool CanView => DirectoryGuard.Has(User, "users", "usersList") || DirectoryGuard.Has(User, "roles", "rolesList");
    private bool CanEdit => DirectoryGuard.Has(User, "roles", "roleUpdate");
    private IActionResult NoEdit() => StatusCode(403, new { message = "Only people who manage roles can change integrations." });

    private const string UseAgents = "AI agents are managed under Access management → Agents.";
    private IActionResult IsAgent() => BadRequest(new { message = UseAgents });

    /// <summary>The role must be this company's and hold nothing the caller lacks.</summary>
    private async Task<string?> RoleProblemAsync(long roleId)
    {
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roleId && r.CompanyId == _current.CompanyId);
        if (role == null) return "Pick one of your company's roles.";
        if (AgentRules.IsAgentRole(role.Name)) return "Agent roles are for AI agents. " + UseAgents;
        var missing = DirectoryGuard.Missing(User, role.Scopes);
        return missing.Count == 0 ? null : $"You can't give an integration permissions you don't have yourself ({string.Join(", ", missing.Take(5))}).";
    }

    private async Task<string?> AgentProblemAsync(string name, long roleId) => AgentRoles.IntegrationProblem(name,
        await _db.Roles.AsNoTracking().Where(r => r.Id == roleId && r.CompanyId == _current.CompanyId).Select(r => r.Name).FirstOrDefaultAsync());

    private async Task<object?> RowAsync(long userId)
    {
        var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId && p.CompanyId == _current.CompanyId);
        if (sp == null) return null;
        var user = await _db.Users.AsNoTracking().Include(u => u.Role).FirstAsync(u => u.Id == userId);
        var owner = sp.OwnerUserId == null ? null : await _db.Users.AsNoTracking().Where(u => u.Id == sp.OwnerUserId).Select(u => u.Name).FirstOrDefaultAsync();
        var now = DateTime.UtcNow;
        var secrets = await _db.ServicePrincipalSecrets.AsNoTracking().Where(s => s.UserId == userId).OrderByDescending(s => s.CreatedAt).ToListAsync();
        return new
        {
            id = userId.ToString(),
            clientId = sp.ClientId,
            name = user.Name,
            description = sp.Description,
            image = AvatarImage.Url(_blob, user.Image),
            status = user.Status,
            role = new { id = user.RoleId.ToString(), name = user.Role?.Name },
            owner,
            ownerId = sp.OwnerUserId?.ToString(),
            supervisorId = sp.SupervisorUserId?.ToString(),
            createdAt = sp.CreatedAt,
            lastUsedAt = sp.LastUsedAt,
            secrets = secrets.Select(s => new
            {
                id = s.Id,
                label = s.Label,
                hint = "…" + s.Hint,
                createdAt = s.CreatedAt,
                expiresAt = s.ExpiresAt,
                lastUsedAt = s.LastUsedAt,
                state = s.RevokedAt != null ? "revoked" : s.ExpiresAt <= now ? "expired" : "active",
            }),
        };
    }

    [HttpGet]
    public async Task<IActionResult> List()
    {
        if (!CanView) return StatusCode(403, new { message = "You don't have access to integrations." });
        var ids = await _db.ServicePrincipals.AsNoTracking().Where(p => p.CompanyId == _current.CompanyId).OrderByDescending(p => p.CreatedAt).Select(p => p.UserId).ToListAsync();
        var rows = new List<object>();
        foreach (var id in ids)
        {
            // removing a service account on the people screen leaves its principal behind: nothing to list
            var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
            if (user == null || user.Status == "deleted" || AgentRules.IsAgent(user)) continue;
            rows.Add((await RowAsync(id))!);
        }
        return Ok(new { integrations = rows, canEdit = CanEdit, tokenUrl = $"{Request.Scheme}://{Request.Host}/oauth/token" });
    }

    /// <summary>Creates an integration and its first secret (shown once).</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePayload p)
    {
        if (!CanEdit) return NoEdit();
        if (string.IsNullOrWhiteSpace(p.Name)) return BadRequest(new { message = "Give the integration a name." });
        if (AgentRules.IsAgentName(p.Name)) return IsAgent();
        if (await RoleProblemAsync(p.RoleId) is { } problem) return BadRequest(new { message = problem });
        if (await AgentProblemAsync(p.Name, p.RoleId) is { } mismatch) return BadRequest(new { message = mismatch });
        var created = await _sp.CreateAsync(_current.CompanyId, p.Name, p.Description, p.RoleId, _current.UserId);
        var secret = await _sp.AddSecretAsync(created.User.Id, _current.CompanyId, "First secret", p.SecretDays ?? 180, _current.UserId);
        return Ok(new { integration = await RowAsync(created.User.Id), secret = secret.Value });
    }

    [HttpPatch("{id:long}")]
    public async Task<IActionResult> Update(long id, [FromBody] UpdatePayload p)
    {
        if (!CanEdit) return NoEdit();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _current.CompanyId && u.Kind == "service" && u.Status != "deleted");
        var sp = await _db.ServicePrincipals.FirstOrDefaultAsync(x => x.UserId == id && x.CompanyId == _current.CompanyId);
        if (user == null || sp == null) return NotFound();
        if (AgentRules.IsAgent(user) || AgentRules.IsAgentName(p.Name)) return IsAgent();
        var nextName = string.IsNullOrWhiteSpace(p.Name) ? user.Name : p.Name.Trim();
        var nextRole = p.RoleId ?? user.RoleId;
        if ((nextRole != user.RoleId || AgentRoles.IsAiAgent(nextName) != AgentRoles.IsAiAgent(user.Name))
            && await AgentProblemAsync(nextName, nextRole) is { } mismatch) return BadRequest(new { message = mismatch });
        if (p.RoleId is long roleId && roleId != user.RoleId)
        {
            if (await RoleProblemAsync(roleId) is { } problem) return BadRequest(new { message = problem });
            user.RoleId = roleId;
        }
        if (!string.IsNullOrWhiteSpace(p.Name)) user.Name = p.Name.Trim();
        if (p.Description != null) sp.Description = p.Description.Trim();
        if (p.Status is "active" or "inactive") user.Status = p.Status;
        // owner and supervisor: an active person of this company; 0 clears
        foreach (var personId in new[] { p.OwnerUserId, p.SupervisorUserId })
            if (personId is > 0 && !await _db.Users.AsNoTracking().AnyAsync(u => u.Id == personId && u.CompanyId == _current.CompanyId && u.Kind == "person" && u.Status == "active"))
                return BadRequest(new { message = "Pick an active person from your company." });
        if (p.OwnerUserId is long o) sp.OwnerUserId = o > 0 ? o : null;
        if (p.SupervisorUserId is long s) sp.SupervisorUserId = s > 0 ? s : null;
        await _db.SaveChangesAsync();
        ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(id);
        await _audit.WriteAsync(_current.CompanyId, "ServicePrincipal", id.ToString(), _current.UserId, "sp.update", true, "service",
            detail: $"status {user.Status}, role {user.RoleId}, owner {sp.OwnerUserId}, supervisor {sp.SupervisorUserId}", collapse: false);
        return Ok(await RowAsync(id));
    }

    /// <summary>Sets or replaces the integration's profile picture (PNG or JPEG, up to 256 KB, checked on the bytes).</summary>
    [HttpPut("{id:long}/avatar")]
    public async Task<IActionResult> SetAvatar(long id, [FromBody] AvatarPayload? p)
    {
        if (!CanEdit) return NoEdit();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _current.CompanyId && u.Kind == "service" && u.Status != "deleted");
        if (user == null) return NotFound();
        if (AgentRules.IsAgent(user)) return IsAgent();
        if (await AvatarStore.SetAsync(_db, _blob, user, p?.Image, BlobContainer) is { } problem) return BadRequest(new { message = problem });
        await _audit.WriteAsync(_current.CompanyId, "ServicePrincipal", id.ToString(), _current.UserId, "sp.avatar.set", true, "service", collapse: false);
        return Ok(await RowAsync(id));
    }

    /// <summary>Removes the picture; lists show initials again.</summary>
    [HttpDelete("{id:long}/avatar")]
    public async Task<IActionResult> RemoveAvatar(long id)
    {
        if (!CanEdit) return NoEdit();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _current.CompanyId && u.Kind == "service" && u.Status != "deleted");
        if (user == null) return NotFound();
        if (AgentRules.IsAgent(user)) return IsAgent();
        await AvatarStore.RemoveAsync(_db, _blob, user, BlobContainer);
        await _audit.WriteAsync(_current.CompanyId, "ServicePrincipal", id.ToString(), _current.UserId, "sp.avatar.remove", true, "service", collapse: false);
        return Ok(await RowAsync(id));
    }

    /// <summary>Removes an integration: its secrets stop working and its tokens end on their next request.</summary>
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        if (!CanEdit) return NoEdit();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _current.CompanyId && u.Kind == "service");
        if (user == null) return NotFound();
        if (AgentRules.IsAgent(user)) return IsAgent(); // agents are deactivated, not deleted
        // the agent's voice profile and any reference recording go with it; if the recording cannot be confirmed gone,
        // the agent stays so the admin can retry (nothing is left behind unreferenced)
        if (_voice != null)
        {
            try { await _voice.EraseAsync(_current.CompanyId, id); }
            catch (ValuePulse.Backend.API.Services.Voice.VoiceException e) { return StatusCode(503, new { message = e.Message }); }
        }
        user.Status = "deleted";
        await _db.SaveChangesAsync();
        await _sp.RevokeAllAsync(id);
        ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(id);
        await _audit.WriteAsync(_current.CompanyId, "ServicePrincipal", id.ToString(), _current.UserId, "sp.delete", true, "service", detail: user.Name, collapse: false);
        return NoContent();
    }

    /// <summary>A new secret (for rotation): shown once; the old one keeps working until you revoke it.</summary>
    [HttpPost("{id:long}/secrets")]
    public async Task<IActionResult> AddSecret(long id, [FromBody] SecretPayload? p)
    {
        if (!CanEdit) return NoEdit();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _current.CompanyId && u.Kind == "service" && u.Status != "deleted");
        if (user == null) return NotFound();
        if (AgentRules.IsAgent(user)) return IsAgent();
        var s = await _sp.AddSecretAsync(id, _current.CompanyId, p?.Label, p?.Days ?? 180, _current.UserId);
        return Ok(new { secret = s.Value, integration = await RowAsync(id) });
    }

    [HttpDelete("{id:long}/secrets/{secretId:guid}")]
    public async Task<IActionResult> RevokeSecret(long id, Guid secretId)
    {
        if (!CanEdit) return NoEdit();
        if (await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _current.CompanyId) is { } user && AgentRules.IsAgent(user)) return IsAgent();
        return await _sp.RevokeSecretAsync(id, _current.CompanyId, secretId, _current.UserId) ? Ok(await RowAsync(id)) : NotFound();
    }
}

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Access Management (after MuleSoft Anypoint): people, teams and roles, and what each person can do with where it
/// comes from. A person's permissions = every role they hold (primary + additional) + every team they are in and what
/// those teams inherit from their parents (Everyone included) + permissions added for them.
/// Rules everywhere: you can only hand out what you hold, never to yourself, never above you, never locking the company
/// out of administration.
/// </summary>
[ApiController]
[ValuePulse.Backend.API.Services.ResourceGrants.AuditChanges("Access")]
[Route("access")]
public sealed partial class AccessManagementController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _me;
    private readonly AccessTeamService _teams;
    private readonly EffectiveAccessService _access;
    private readonly UserPermissionExtrasService _extras;
    private readonly DirectoryGuard _guard;

    public AccessManagementController(AppDbContext db, ICurrentUserContext me, AccessTeamService teams, EffectiveAccessService access,
        UserPermissionExtrasService extras, DirectoryGuard guard)
    { _db = db; _me = me; _teams = teams; _access = access; _extras = extras; _guard = guard; }

    private ObjectResult Deny(string message) => StatusCode(403, new { message, error = message });
    private bool Can(string scope, string perm) => DirectoryGuard.Has(User, scope, perm);
    /// <summary>Access Management is visible to people who manage people, roles, or governance.</summary>
    private bool CanView => Can("users", "usersList") || Can("roles", "rolesList") || Can("governance", "governancePage");
    private string? Me => User.Identity?.Name;

    // ------------------------------------------------------------------ catalog

    private static readonly Dictionary<string, string> AreaNoun = new()
    {
        ["products"] = "data products", ["workiq"] = "WorkIQ files", ["workflows"] = "workflows", ["bi"] = "dashboards",
        ["explorer"] = "saved queries in Explorer", ["repositories"] = "tables", ["jobs"] = "jobs", ["connections"] = "connections",
        ["users"] = "people", ["roles"] = "roles", ["threads"] = "PulseIQ chats", ["company"] = "company settings",
        ["aimodels"] = "AI models", ["efficiency"] = "the Efficiency page", ["governance"] = "the Governance page",
    };

    /// <summary>A plain-words explanation of a permission, for the info tip in the Add Permissions wizard.</summary>
    public static string Describe(string scope, string key, string label)
    {
        var noun = AreaNoun.GetValueOrDefault(scope, scope);
        var k = key;
        if (Regex.IsMatch(k, "PermissionsList$")) return $"See who has access to {noun}.";
        if (Regex.IsMatch(k, "PermissionCreate$")) return $"Give other people access to {noun}.";
        if (Regex.IsMatch(k, "PermissionUpdate$")) return $"Change other people's access to {noun}.";
        if (Regex.IsMatch(k, "PermissionDelete$")) return $"Remove other people's access to {noun}.";
        if (Regex.IsMatch(k, "BulkDelete$")) return $"Delete several {noun} at once.";
        if (Regex.IsMatch(k, "AuditRead$")) return $"Read the audit trail of {noun}.";
        if (k.EndsWith("List") || k.EndsWith("Page")) return $"See {noun} in lists and open their pages.";
        if (k.EndsWith("DetailsRead")) return $"Open {noun} and read their details.";
        if (k.EndsWith("Create")) return $"Create new {noun}.";
        if (k.EndsWith("Update")) return $"Edit {noun}.";
        if (k.EndsWith("Delete")) return $"Delete {noun}.";
        // "Product Insights Read" → "See insights of data products."; "Product Glossary Generate" → "Generate glossary with AI for data products."
        var words = label.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var verb = words.LastOrDefault() ?? "";
        var middle = string.Join(' ', words.Skip(1).Take(Math.Max(0, words.Count - 2))).ToLowerInvariant();
        if (middle.Length > 0)
        {
            if (verb == "Read") return $"See {middle} of {noun}.";
            if (verb == "Generate") return $"Generate {middle} with AI for {noun}.";
            if (verb is "Chat" or "Assist") return $"Use AI {(verb == "Chat" ? "chat" : "assist")} on {noun}.";
            return $"{char.ToUpper(middle[0])}{middle[1..]} {verb.ToLowerInvariant()} ({noun}).";
        }
        return label.EndsWith('.') ? label : $"{label} ({noun}).";
    }

    private static readonly Dictionary<string, string> Special = new()
    {
        ["products:productAIChat"] = "Ask PulseIQ questions about data products and get answers from their data.",
        ["products:productQuery"] = "Run queries and dashboards on data products.",
        ["products:productCertify"] = "Certify data products and their ontology (stewards).",
        ["products:productRequest"] = "Request access to data products and propose new ones.",
        ["repositories:repositoryQuery"] = "Query tables directly in Explorer (technical access).",
        ["repositories:repositoryWriteBack"] = "Write results back to source systems (save to source, publish plans).",
        ["explorer:queryExecute"] = "Run SQL in Explorer on tables they can access.",
        // the generic "…List/…Page" wording gave these two the same text
        ["explorer:explorerPage"] = "Open Explorer to browse tables and write SQL.",
        ["explorer:queriesList"] = "See the saved queries in Explorer and open them.",
        ["roles:roleMemberCreate"] = "Put people in roles. Only roles whose permissions they hold themselves.",
        ["roles:roleUpdate"] = "Edit roles and teams. Only with permissions they hold themselves.",
        ["users:userUpdate"] = "Edit people: status, department, and (with role rights) their roles.",
        ["governance:governancePage"] = "Open Governance: access risk, settings and reviews.",
        ["company:companyUpdate"] = "Edit company settings and departments.",
        ["approvals:request"] = "Ask a person to approve an action, then wait for the answer (usually given to agent roles).",
        ["approvals:decide"] = "Approve or reject what agents ask for, when named as an approver. Agents never can.",
        ["pulseiq:pulseiqAccess"] = "Use PulseIQ: chat, search the company's catalog (what they can see), keep their chat history.",
        ["pulseiq:pulseiqWeb"] = "Let PulseIQ search the public web.",
        ["pulseiq:pulseiqConnectors"] = "Connect their own apps (email, calendar, Drive…) and ask PulseIQ about them.",
        ["collabiq:collabAccess"] = "Use CollabIQ: their own mail, calendar, chat and meetings.",
        ["collabiq:collabCompanion"] = "Record meetings with the CollabIQ Companion browser extension.",
        ["aimodels:aimodelUpdate"] = "Choose AI models and keys for the company.",
        ["work:read"] = "See the work tracker: projects, work items, comments, links and their history.",
        ["work:write"] = "Create and change work items and comment on them. AI agents change only their own.",
        ["work:admin"] = "Create projects, delete work items and see all activity. Never applies to integrations.",
    };

    public static object Catalog() => GovernancePermissionDictionary.CreateScopes().Select(sc => new
    {
        key = sc.Key, label = sc.Label,
        permissions = sc.Permissions.Select(p => new
        {
            key = p.Key, label = p.Label,
            description = Special.GetValueOrDefault($"{sc.Key}:{p.Key}") ?? Describe(sc.Key, p.Key, p.Label),
        }),
    });

    [HttpGet("catalog")]
    public IActionResult GetCatalog() => Ok(Catalog());

    // ------------------------------------------------------------------ users

    [HttpGet("users")]
    public async Task<IActionResult> Users([FromQuery] string? q)
    {
        if (!CanView) return Deny("You don't have access to Access Management.");
        var users = await _db.Users.AsNoTracking().Include(u => u.Role).Where(u => u.CompanyId == _me.CompanyId && u.Kind != "service").OrderBy(u => u.Name).ToListAsync();
        if (!string.IsNullOrWhiteSpace(q))
            users = users.Where(u => (u.Name ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || (u.Email ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        var all = await _access.ForCompanyAsync(_me.CompanyId, users.Select(u => u.Id));
        return Ok(users.Select(u =>
        {
            var ea = all.GetValueOrDefault(u.Id);
            return new
            {
                // the support account shows as "ValuePulse support" even before its next visit renames it
                id = u.Id.ToString(), name = u.Kind == "support" ? SupportAccessService.PublicName : u.Name, email = u.Email, status = u.Status, image = u.Image, you = u.Id == _me.UserId,
                role = u.Role == null ? null : new { id = u.Role.Id.ToString(), name = u.Role.Name },
                roles = ea?.Roles.Select(r => new { id = r.Role.Id.ToString(), name = r.Role.Name, primary = r.Primary }) ,
                teams = ea?.Teams.Where(t => t.Direct && !t.Team.Everyone).Select(t => new { key = t.Team.Key, name = t.Team.Name, type = t.Type }),
                permissions = ea?.Permissions.Count ?? 0,
                added = ea?.Permissions.Values.Count(v => v.Any(x => x.Kind == "added")) ?? 0,
            };
        }));
    }

    [HttpGet("users/{id:long}")]
    public async Task<IActionResult> UserDetail(long id)
    {
        if (id != _me.UserId && !Can("users", "userDetailsRead")) return Deny("You don't have permission to see other people's access.");
        var user = await _db.Users.AsNoTracking().Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _me.CompanyId);
        if (user == null) return NotFound();
        var ea = await _access.ForUserAsync(id);
        if (ea == null) return NotFound();
        var aboveYou = DirectoryGuard.Missing(User, ea.Scopes()).Count > 0;
        var self = id == _me.UserId;
        string? why(bool ok, string need) => ok ? null : self ? "You can't change your own access. Ask another administrator." : aboveYou ? "They hold permissions you don't, so you can't change their access." : need;
        var canRoles = !self && !aboveYou && Can("roles", "roleMemberCreate") && Can("users", "userUpdate");
        var canPerms = canRoles;
        var canTeams = !self && !aboveYou && Can("roles", "roleMemberCreate");
        // the person's own details: a name you can fix (your own, or anyone's below you), and deactivate/reactivate
        // (never yourself; the provider's support account and integrations are managed elsewhere)
        var person = user.Kind is not ("support" or "service");
        var canRename = person && (self || (Can("users", "userUpdate") && !aboveYou));
        var canStatus = person && !self && !aboveYou && Can("users", "userUpdate");
        return Ok(new
        {
            user = new { id = user.Id.ToString(), name = user.Kind == "support" ? SupportAccessService.PublicName : user.Name, email = user.Email, status = user.Status, image = user.Image, department = user.DepartmentId, you = self, kind = user.Kind },
            canRename, canChangeStatus = canStatus,
            roles = ea.Roles.Select(r => new { id = r.Role.Id.ToString(), name = r.Role.Name, description = r.Role.Note, primary = r.Primary,
                permissions = (r.Role.Scopes ?? new()).Sum(kv => kv.Value.Count) }),
            teams = ea.Teams.Select(t => new { key = t.Team.Key, name = t.Team.Name, type = t.Type, direct = t.Direct, everyone = t.Team.Everyone,
                permissions = t.Team.Permissions.Sum(kv => kv.Value.Count) }),
            areas = GovernancePermissionDictionary.CreateScopes().Select(sc => new
            {
                key = sc.Key, label = sc.Label,
                permissions = sc.Permissions.Select(p => new
                {
                    key = p.Key, label = p.Label,
                    description = Special.GetValueOrDefault($"{sc.Key}:{p.Key}") ?? Describe(sc.Key, p.Key, p.Label),
                    sources = ea.Permissions.GetValueOrDefault($"{sc.Key}:{p.Key}") ?? new List<PermissionSource>(),
                    canGrant = DirectoryGuard.MayGrant(User, sc.Key, p.Key),
                }),
            }),
            total = ea.Permissions.Count,
            canEditRoles = canRoles, canEditPermissions = canPerms, canEditTeams = canTeams,
            whyNot = why(canRoles, "You need permission to edit people and assign roles."),
            grants = await DataGrantsAsync(id, ea.Roles.Select(r => r.Role.Id).ToList()),
        });
    }

    public sealed record RolesPayload(string? PrimaryRoleId, List<string> RoleIds);

    /// <summary>Set the person's roles: a primary one plus any additional ones.</summary>
    [HttpPut("users/{id:long}/roles")]
    public async Task<IActionResult> SetUserRoles(long id, [FromBody] RolesPayload body)
    {
        if (!Can("roles", "roleMemberCreate") || !Can("users", "userUpdate")) return Deny("You need permission to edit people and assign roles.");
        if (id == _me.UserId) return Deny("You can't change your own roles. Ask another administrator.");
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _me.CompanyId);
        if (user == null) return NotFound();
        if (ValuePulse.Backend.API.Services.Auth.AgentRules.IsAgent(user)) return Deny("An AI agent's role is set under Access management → Agents.");
        var before = await _access.ForUserAsync(id);
        if (before != null && DirectoryGuard.Missing(User, before.Scopes()).Count > 0) return Deny("They hold permissions you don't, so you can't change their roles.");
        var primary = long.TryParse(body.PrimaryRoleId, out var p) ? p : user.RoleId;
        var extras = body.RoleIds.Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0 && v != primary).Distinct().ToList();
        var currentExtras = await _extras.GetRolesAsync(id);
        foreach (var rid in extras.Append(primary).Distinct())
        {
            var roleName = await _db.Roles.Where(r => r.Id == rid && r.CompanyId == _me.CompanyId).Select(r => r.Name).FirstOrDefaultAsync();
            if (rid != user.RoleId && !currentExtras.Contains(rid) && AgentRoles.IsAgentRole(roleName)) return BadRequest(new { message = AgentRoles.PersonProblem });
            if (rid == user.RoleId || currentExtras.Contains(rid)) { if (!await _db.Roles.AnyAsync(r => r.Id == rid && r.CompanyId == _me.CompanyId)) return BadRequest(new { message = "Unknown role." }); continue; }
            var why = await _guard.CanAssignRoleAsync(User, _me.CompanyId, rid);
            if (why != null) return Deny(why);
        }
        var lockout = await _guard.LockoutReasonAsync(_me.CompanyId,
            userChange: (uid, cur) => uid == id ? (primary, cur.Status) : cur,
            extraRoles: (uid, cur) => uid == id ? extras : cur);
        if (lockout != null) return Deny(lockout);
        user.RoleId = primary;
        await _db.SaveChangesAsync();
        await _extras.SaveRolesAsync(_me.CompanyId, id, extras);
        return await UserDetail(id);
    }

    public sealed record ProfilePayload(string? Name, string? Status);

    /// <summary>
    /// Change a person's name, or deactivate / reactivate them ("disabled" ↔ "active"). A deactivated person can't sign
    /// in and their sessions end on their next request; their roles, teams and access stay for when they come back.
    /// Email isn't editable here: it is how people sign in (and how Entra / Google link them).
    /// </summary>
    [HttpPut("users/{id:long}/profile")]
    public async Task<IActionResult> SetUserProfile(long id, [FromBody] ProfilePayload body)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _me.CompanyId);
        if (user == null) return NotFound();
        if (user.Kind is "support" or "service") return Deny("This account is managed under Support access or Integrations.");
        var self = id == _me.UserId;
        var before = await _access.ForUserAsync(id);
        var aboveYou = before != null && DirectoryGuard.Missing(User, before.Scopes()).Count > 0;
        if (!self && (!Can("users", "userUpdate") || aboveYou)) return Deny(aboveYou ? "They hold permissions you don't, so you can't change them." : "You don't have permission to edit people.");

        var name = body.Name?.Trim();
        if (name != null && (name.Length < 1 || name.Length > 100)) return BadRequest(new { message = "Enter a name (up to 100 characters)." });
        var status = body.Status?.Trim().ToLowerInvariant();
        if (status != null && status != user.Status?.ToLowerInvariant())
        {
            if (status is not ("active" or "disabled")) return BadRequest(new { message = "Status must be active or disabled." });
            if (self) return Deny("You can't deactivate yourself. Ask another administrator.");
            if (!Can("users", "userUpdate")) return Deny("You don't have permission to edit people.");
            var lockout = await _guard.LockoutReasonAsync(_me.CompanyId, userChange: (uid, cur) => uid == id ? (cur.RoleId, status) : cur);
            if (lockout != null) return Deny(lockout);
            user.Status = status;
        }
        if (name != null) user.Name = name;
        await _db.SaveChangesAsync();
        ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(id);
        return await UserDetail(id);
    }

    public sealed record PermissionsPayload(List<string> Added, DateTime? ExpiresAt, string? Reason);

    /// <summary>Set the permissions added for this person on top of their roles and teams (optionally until a date).</summary>
    [HttpPut("users/{id:long}/permissions")]
    public async Task<IActionResult> SetUserPermissions(long id, [FromBody] PermissionsPayload body)
    {
        if (!Can("users", "userUpdate") || !Can("roles", "roleMemberCreate")) return Deny("You need permission to edit people and assign roles.");
        if (id == _me.UserId) return Deny("You can't change your own access. Ask another administrator.");
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _me.CompanyId);
        if (user == null) return NotFound();
        if (ValuePulse.Backend.API.Services.Auth.AgentRules.IsAgent(user)) return Deny("An AI agent has only what its agent role allows.");
        var before = await _access.ForUserAsync(id);
        if (before != null && DirectoryGuard.Missing(User, before.Scopes()).Count > 0) return Deny("They hold permissions you don't, so you can't change their access.");
        if (body.ExpiresAt is { } exp && exp <= DateTime.UtcNow) return BadRequest(new { message = "The expiry date must be in the future." });
        var (wanted, bad) = ParseKeys(body.Added);
        if (bad != null) return BadRequest(new { message = $"Unknown permission {bad}." });
        var current = await _extras.GetAsync(id);
        var next = new List<UserPermissionExtra>();
        var missing = new List<string>();
        foreach (var (scope, perm) in wanted)
        {
            var existing = current.FirstOrDefault(x => x.Scope == scope && x.Permission == perm && x.Live);
            if (existing != null) { next.Add(existing); continue; }
            if (!DirectoryGuard.MayGrant(User, scope, perm)) { missing.Add($"{scope}:{perm}"); continue; }
            next.Add(new UserPermissionExtra { Scope = scope, Permission = perm, ExpiresAt = body.ExpiresAt, Reason = body.Reason, By = Me, At = DateTime.UtcNow });
        }
        if (missing.Count > 0) return Deny(DirectoryGuard.EscalationMessage(missing));
        await _extras.SaveAsync(_me.CompanyId, id, next);
        return await UserDetail(id);
    }

    // ------------------------------------------------------------------ roles

    [HttpGet("roles")]
    public async Task<IActionResult> Roles()
    {
        if (!CanView) return Deny("You don't have access to Access Management.");
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == _me.CompanyId).OrderBy(r => r.Name).ToListAsync();
        var primaryCounts = await _db.Users.Where(u => u.CompanyId == _me.CompanyId).GroupBy(u => u.RoleId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
        var list = new List<object>();
        foreach (var r in roles)
        {
            var extra = await _extras.HoldersOfRoleAsync(_me.CompanyId, r.Id);
            list.Add(new
            {
                id = r.Id.ToString(), name = r.Name, description = r.Note, status = r.Status, builtIn = DirectoryGuard.IsBuiltInRole(r.Name),
                members = primaryCounts.GetValueOrDefault(r.Id) + extra.Count,
                permissions = (r.Scopes ?? new()).Sum(kv => kv.Value.Count),
                technical = (r.Scopes ?? new()).Any(kv => kv.Value.Count > 0 && RoleTemplates.IsTechnical(kv.Key)),
            });
        }
        return Ok(list);
    }

    [HttpGet("roles/{id:long}")]
    public async Task<IActionResult> RoleDetail(long id)
    {
        if (!CanView) return Deny("You don't have access to Access Management.");
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == _me.CompanyId);
        if (role == null) return NotFound();
        var extraHolders = await _extras.HoldersOfRoleAsync(_me.CompanyId, id);
        var members = await _db.Users.AsNoTracking().Where(u => u.CompanyId == _me.CompanyId && (u.RoleId == id || extraHolders.Contains(u.Id)))
            .OrderBy(u => u.Name).Select(u => new { id = u.Id.ToString(), name = u.Name, email = u.Email, status = u.Status, image = u.Image, primary = u.RoleId == id }).ToListAsync();
        var scopes = role.Scopes ?? new();
        var aboveYou = DirectoryGuard.Missing(User, scopes).Count > 0;
        return Ok(new
        {
            role = new { id = role.Id.ToString(), name = role.Name, description = role.Note, status = role.Status, technical = scopes.Any(kv => kv.Value.Count > 0 && RoleTemplates.IsTechnical(kv.Key)),
                builtIn = DirectoryGuard.IsBuiltInRole(role.Name) },
            members,
            permissions = scopes,
            catalog = Catalog(),
            canEdit = Can("roles", "roleUpdate") && !aboveYou,
            canManageMembers = Can("roles", "roleMemberCreate") && Can("users", "userUpdate") && !aboveYou,
            // built-in roles are found by name (sign-in, auto-join, support): never deleted or renamed
            canDelete = Can("roles", "roleDelete") && !aboveYou && !DirectoryGuard.IsBuiltInRole(role.Name),
            whyNot = aboveYou ? "This role has permissions you don't hold, so you can't change it." : null,
        });
    }

    public sealed record ScopesPayload(Dictionary<string, List<string>> Scopes);

    [HttpPut("roles/{id:long}/permissions")]
    public async Task<IActionResult> SetRolePermissions(long id, [FromBody] ScopesPayload body)
    {
        if (!Can("roles", "roleUpdate")) return Deny("You don't have permission to edit roles.");
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == _me.CompanyId);
        if (role == null) return NotFound();
        if (DirectoryGuard.Missing(User, role.Scopes).Count > 0) return Deny($"You can't edit the \"{role.Name}\" role: it has permissions you don't hold.");
        var scopes = Clean(body.Scopes, out var bad);
        if (bad != null) return BadRequest(new { message = $"Unknown permission {bad}." });
        var missing = DirectoryGuard.Missing(User, scopes);
        if (missing.Count > 0) return Deny(DirectoryGuard.EscalationMessage(missing));
        if (ValuePulse.Backend.API.Services.Auth.AgentRules.IsAgentRole(role.Name) && ValuePulse.Backend.API.Services.Auth.AgentRules.Forbidden(scopes).Count > 0)
            return Deny("Agent roles can't administer users, roles or the company.");
        var lockout = await _guard.LockoutReasonAsync(_me.CompanyId, roleChange: (rid, sc) => rid == id ? scopes : sc);
        if (lockout != null) return Deny(lockout);
        role.Scopes = scopes;
        await _db.SaveChangesAsync();
        ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.InvalidateAll();
        return await RoleDetail(id);
    }

    public sealed record MembersPayload(List<string> UserIds);

    /// <summary>Add people to a role (as an additional role; people without a role get it as their primary one).</summary>
    [HttpPost("roles/{id:long}/members")]
    public async Task<IActionResult> AddRoleMembers(long id, [FromBody] MembersPayload body)
    {
        if (!Can("roles", "roleMemberCreate") || !Can("users", "userUpdate")) return Deny("You don't have permission to change role members.");
        if (AgentRoles.IsAgentRole(await _db.Roles.Where(r => r.Id == id && r.CompanyId == _me.CompanyId).Select(r => r.Name).FirstOrDefaultAsync()))
            return BadRequest(new { message = AgentRoles.PersonProblem });
        var why = await _guard.CanAssignRoleAsync(User, _me.CompanyId, id);
        if (why != null) return Deny(why);
        var ids = body.UserIds.Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).Distinct().ToList();
        if (ids.Contains(_me.UserId)) return Deny("You can't add yourself to a role. Ask another administrator.");
        var users = await _db.Users.Where(u => u.CompanyId == _me.CompanyId && ids.Contains(u.Id)).ToListAsync();
        if (users.Count != ids.Count) return BadRequest(new { message = "One or more people were not found." });
        // the provider's support account gets its role from Support access, not from the company's role lists
        if (users.Any(u => u.Kind is "support" or "service")) return BadRequest(new { message = "The ValuePulse support account and integrations can't be added to roles here." });
        foreach (var u in users)
        {
            if (u.RoleId == id) continue;
            var extras = await _extras.GetRolesAsync(u.Id);
            if (!extras.Contains(id)) await _extras.SaveRolesAsync(_me.CompanyId, u.Id, extras.Append(id).ToList());
        }
        return await RoleDetail(id);
    }

    [HttpDelete("roles/{id:long}/members/{userId:long}")]
    public async Task<IActionResult> RemoveRoleMember(long id, long userId)
    {
        if (!Can("roles", "roleMemberDelete") && !Can("roles", "roleMemberCreate")) return Deny("You don't have permission to change role members.");
        if (userId == _me.UserId) return Deny("You can't remove yourself from a role. Ask another administrator.");
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == _me.CompanyId);
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == _me.CompanyId);
        if (role == null || user == null) return NotFound();
        if (DirectoryGuard.Missing(User, role.Scopes).Count > 0) return Deny($"You can't change the \"{role.Name}\" role: it has permissions you don't hold.");
        var extras = await _extras.GetRolesAsync(userId);
        if (user.RoleId == id)
        {
            // their primary role: another role they hold takes its place; with none, they need a primary role
            if (extras.Count == 0) return StatusCode(409, new { message = $"\"{role.Name}\" is {user.Name}'s only role. Give them another role first." });
            var next = extras[0];
            var lockout = await _guard.LockoutReasonAsync(_me.CompanyId, userChange: (uid, cur) => uid == userId ? (next, cur.Status) : cur,
                extraRoles: (uid, cur) => uid == userId ? cur.Skip(1).ToList() : cur);
            if (lockout != null) return Deny(lockout);
            user.RoleId = next;
            await _db.SaveChangesAsync();
            await _extras.SaveRolesAsync(_me.CompanyId, userId, extras.Skip(1).ToList());
        }
        else
        {
            var lockout = await _guard.LockoutReasonAsync(_me.CompanyId, extraRoles: (uid, cur) => uid == userId ? cur.Where(r => r != id).ToList() : cur);
            if (lockout != null) return Deny(lockout);
            await _extras.SaveRolesAsync(_me.CompanyId, userId, extras.Where(r => r != id).ToList());
        }
        return await RoleDetail(id);
    }

    // ------------------------------------------------------------------ teams

    private bool MaintainerOf(AccessTeamDoc team, IReadOnlyDictionary<string, AccessTeamDoc> byKey) =>
        AccessTeamService.Lineage(team, byKey).Any(t => t.Members.Any(m => m.UserId == _me.UserId && m.Type == "maintainer"));

    /// <summary>A team's permissions including what it inherits from its parents.</summary>
    private static Dictionary<string, List<string>> Inherited(AccessTeamDoc team, IReadOnlyDictionary<string, AccessTeamDoc> byKey) =>
        AccessTeamService.Lineage(team, byKey).SelectMany(t => t.Permissions.SelectMany(kv => kv.Value.Select(p => (kv.Key, p))))
            .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Select(x => x.p).Distinct().ToList());

    [HttpGet("teams")]
    public async Task<IActionResult> Teams()
    {
        var company = await _db.Companies.AsNoTracking().Where(c => c.Id == _me.CompanyId).Select(c => c.Name).FirstOrDefaultAsync();
        var teams = await _teams.ListAsync(_me.CompanyId, company);
        if (teams.FirstOrDefault(t => t.Everyone) is { Name: "Everyone" } ev && !string.IsNullOrWhiteSpace(company))
        {
            var renamed = Clone(ev); renamed.Name = $"Everyone at {company}";
            await _teams.SaveAsync(renamed);
            teams = await _teams.ListAsync(_me.CompanyId, company);
        }
        var people = await _db.Users.CountAsync(u => u.CompanyId == _me.CompanyId && u.Status == "active");
        if (!CanView && !teams.Any(t => t.Members.Any(m => m.UserId == _me.UserId))) return Deny("You don't have access to Access Management.");
        return Ok(new
        {
            teams = teams.Select(t => new
            {
                key = t.Key, name = t.Name, description = t.Description, parentKey = t.ParentKey, everyone = t.Everyone,
                members = t.Everyone ? people : t.Members.Count,
                maintainers = t.Members.Count(m => m.Type == "maintainer"),
                permissions = t.Permissions.Sum(kv => kv.Value.Count),
                children = teams.Count(c => c.ParentKey == t.Key),
                mine = t.Everyone || t.Members.Any(m => m.UserId == _me.UserId),
                linkedTo = (t.EntraGroups ?? new()).Select(g => new { id = g.GroupId, name = g.Name, source = EntraGroupLink.Source })
                    .Concat((t.GoogleGroups ?? new()).Select(g => new { id = g.GroupId, name = g.Name, source = EntraGroupLink.GoogleSource })),
            }),
            canCreate = Can("roles", "roleCreate"),
        });
    }

    public sealed record TeamPayload(string Name, string? Description, string? ParentKey);

    [HttpPost("teams")]
    public async Task<IActionResult> CreateTeam([FromBody] TeamPayload body)
    {
        if (!Can("roles", "roleCreate")) return Deny("You don't have permission to create teams.");
        var name = (body.Name ?? "").Trim();
        if (name.Length < 2) return BadRequest(new { message = "Give the team a name." });
        var teams = await _teams.ListAsync(_me.CompanyId);
        if (teams.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))) return Conflict(new { message = $"A team named \"{name}\" already exists." });
        var parent = teams.FirstOrDefault(t => t.Key == body.ParentKey) ?? teams.First(t => t.Everyone);
        var depth = AccessTeamService.Lineage(parent, teams.ToDictionary(t => t.Key)).Count + 1;
        if (depth > 10) return BadRequest(new { message = "Teams can be at most 10 levels deep." });
        // a new team inherits its parent's permissions: its future members get them, so only who holds them may create it
        var missing = DirectoryGuard.Missing(User, Inherited(parent, teams.ToDictionary(t => t.Key)));
        if (missing.Count > 0) return Deny(DirectoryGuard.EscalationMessage(missing));
        var team = new AccessTeamDoc
        {
            Key = Guid.NewGuid().ToString("N")[..16], CompanyId = _me.CompanyId, Name = name, Description = body.Description?.Trim(),
            ParentKey = parent.Key, CreatedBy = Me,
        };
        await _teams.SaveAsync(team);
        return await TeamDetail(team.Key);
    }

    [HttpGet("teams/{key}")]
    public async Task<IActionResult> TeamDetail(string key)
    {
        var teams = await _teams.ListAsync(_me.CompanyId);
        var byKey = teams.ToDictionary(t => t.Key);
        if (!byKey.TryGetValue(key, out var team)) return NotFound();
        var maintainer = MaintainerOf(team, byKey);
        if (!CanView && !maintainer && !team.Members.Any(m => m.UserId == _me.UserId) && !team.Everyone) return Deny("You don't have access to this team.");
        var ids = team.Members.Select(m => m.UserId).ToList();
        var users = team.Everyone
            ? await _db.Users.AsNoTracking().Where(u => u.CompanyId == _me.CompanyId && u.Kind != "service" && u.Kind != "support" && u.Status == "active").OrderBy(u => u.Name).ToListAsync()
            : await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync();
        var lineage = AccessTeamService.Lineage(team, byKey);
        var inherited = lineage.Skip(1).SelectMany(t => t.Permissions.SelectMany(kv => kv.Value.Select(p => new { key = $"{kv.Key}:{p}", from = t.Name, fromKey = t.Key })))
            .GroupBy(x => x.key).Select(g => g.First()).ToList();
        var effective = Inherited(team, byKey);
        var aboveYou = DirectoryGuard.Missing(User, effective).Count > 0;
        return Ok(new
        {
            team = new { key = team.Key, name = team.Name, description = team.Description, parentKey = team.ParentKey, everyone = team.Everyone, createdBy = team.CreatedBy, createdAt = team.CreatedAt },
            path = lineage.AsEnumerable().Reverse().Select(t => new { key = t.Key, name = t.Name }),
            children = teams.Where(c => c.ParentKey == key).Select(c => new { key = c.Key, name = c.Name, members = c.Members.Count }),
            members = users.Select(u => new
            {
                id = u.Id.ToString(), name = u.Name, email = u.Email, status = u.Status, image = u.Image,
                type = team.Everyone ? "member" : team.Members.First(m => m.UserId == u.Id).Type,
                addedBy = team.Everyone ? null : team.Members.First(m => m.UserId == u.Id).By,
                source = team.Everyone ? null : team.Members.First(m => m.UserId == u.Id).Source,
                groups = team.Everyone ? null : (team.Members.First(m => m.UserId == u.Id).Groups ?? new())
                    .Select(g => (team.EntraGroups ?? new()).Concat(team.GoogleGroups ?? new()).FirstOrDefault(l => l.GroupId == g)?.Name ?? g).ToList(),
            }).OrderBy(m => m.type != "maintainer").ThenBy(m => m.name),
            entraGroups = (team.EntraGroups ?? new()).Select(g => new
            {
                id = g.GroupId, name = g.Name, linkedBy = g.LinkedBy, linkedAt = g.LinkedAt, memberCount = g.MemberCount,
                nested = g.NestedGroupIds.Count, lastSyncAt = g.LastSyncAt, source = EntraGroupLink.Source,
            }).Concat((team.GoogleGroups ?? new()).Select(g => new
            {
                id = g.GroupId, name = g.Name, linkedBy = g.LinkedBy, linkedAt = g.LinkedAt, memberCount = g.MemberCount,
                nested = g.NestedGroupIds.Count, lastSyncAt = g.LastSyncAt, source = EntraGroupLink.GoogleSource,
            })),
            permissions = team.Permissions,
            inherited,
            catalog = Catalog(),
            canEdit = Can("roles", "roleUpdate") && !aboveYou,
            canManageMembers = !team.Everyone && (Can("roles", "roleMemberCreate") || maintainer) && !aboveYou,
            canDelete = !team.Everyone && Can("roles", "roleDelete") && !aboveYou,
            whyNot = team.Everyone ? "Everyone in the company is in this team." : aboveYou ? "This team grants permissions you don't hold, so you can't change it." : null,
        });
    }

    [HttpPut("teams/{key}")]
    public async Task<IActionResult> UpdateTeam(string key, [FromBody] TeamPayload body)
    {
        if (!Can("roles", "roleUpdate")) return Deny("You don't have permission to edit teams.");
        var teams = await _teams.ListAsync(_me.CompanyId);
        var byKey = teams.ToDictionary(t => t.Key);
        if (!byKey.TryGetValue(key, out var team)) return NotFound();
        if (DirectoryGuard.Missing(User, Inherited(team, byKey)).Count > 0) return Deny("This team grants permissions you don't hold, so you can't change it.");
        var name = (body.Name ?? "").Trim();
        if (name.Length < 2) return BadRequest(new { message = "Give the team a name." });
        if (teams.Any(t => t.Key != key && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))) return Conflict(new { message = $"A team named \"{name}\" already exists." });
        var copy = Clone(team);
        copy.Name = name; copy.Description = body.Description?.Trim();
        if (!team.Everyone && body.ParentKey != null && body.ParentKey != team.ParentKey)
        {
            if (!byKey.TryGetValue(body.ParentKey, out var parent)) return BadRequest(new { message = "Unknown parent team." });
            if (body.ParentKey == key || AccessTeamService.Descendants(key, teams).Any(d => d.Key == body.ParentKey))
                return BadRequest(new { message = "A team can't move under itself or one of its child teams." });
            // moving gives the team (and its subtree) the new parent's permissions
            var missing = DirectoryGuard.Missing(User, Inherited(parent, byKey));
            if (missing.Count > 0) return Deny(DirectoryGuard.EscalationMessage(missing));
            copy.ParentKey = body.ParentKey;
            var lockout = await _guard.LockoutReasonAsync(_me.CompanyId, teams: list => list.Select(t => t.Key == key ? copy : t).ToList());
            if (lockout != null) return Deny(lockout);
        }
        await _teams.SaveAsync(copy);
        return await TeamDetail(key);
    }

    [HttpDelete("teams/{key}")]
    public async Task<IActionResult> DeleteTeam(string key)
    {
        if (!Can("roles", "roleDelete")) return Deny("You don't have permission to delete teams.");
        var teams = await _teams.ListAsync(_me.CompanyId);
        var byKey = teams.ToDictionary(t => t.Key);
        if (!byKey.TryGetValue(key, out var team)) return NotFound();
        if (team.Everyone) return Deny("The Everyone team can't be deleted.");
        if (teams.Any(t => t.ParentKey == key)) return StatusCode(409, new { message = "Move or delete its child teams first." });
        if (DirectoryGuard.Missing(User, Inherited(team, byKey)).Count > 0) return Deny("This team grants permissions you don't hold, so you can't delete it.");
        var lockout = await _guard.LockoutReasonAsync(_me.CompanyId, teams: list => list.Where(t => t.Key != key).ToList());
        if (lockout != null) return Deny(lockout);
        HttpContext.Items[AuditChangesFilter.AuditNameItem] = team.Name; // the audit log names what was deleted
        await _teams.DeleteAsync(_me.CompanyId, key);
        return NoContent();
    }

    [HttpPut("teams/{key}/permissions")]
    public async Task<IActionResult> SetTeamPermissions(string key, [FromBody] ScopesPayload body)
    {
        if (!Can("roles", "roleUpdate")) return Deny("You don't have permission to edit teams.");
        var teams = await _teams.ListAsync(_me.CompanyId);
        var byKey = teams.ToDictionary(t => t.Key);
        if (!byKey.TryGetValue(key, out var team)) return NotFound();
        if (DirectoryGuard.Missing(User, Inherited(team, byKey)).Count > 0) return Deny("This team grants permissions you don't hold, so you can't change it.");
        var scopes = Clean(body.Scopes, out var bad);
        if (bad != null) return BadRequest(new { message = $"Unknown permission {bad}." });
        var missing = DirectoryGuard.Missing(User, scopes);
        if (missing.Count > 0) return Deny(DirectoryGuard.EscalationMessage(missing));
        var copy = Clone(team);
        copy.Permissions = scopes;
        var lockout = await _guard.LockoutReasonAsync(_me.CompanyId, teams: list => list.Select(t => t.Key == key ? copy : t).ToList());
        if (lockout != null) return Deny(lockout);
        await _teams.SaveAsync(copy);
        return await TeamDetail(key);
    }

    public sealed record TeamMemberInput(string UserId, string Type);
    public sealed record TeamMembersPayload(List<TeamMemberInput> Members);

    /// <summary>Set the team's members (the full list): admins with role rights, or the team's maintainers.</summary>
    [HttpPut("teams/{key}/members")]
    public async Task<IActionResult> SetTeamMembers(string key, [FromBody] TeamMembersPayload body)
    {
        var teams = await _teams.ListAsync(_me.CompanyId);
        var byKey = teams.ToDictionary(t => t.Key);
        if (!byKey.TryGetValue(key, out var team)) return NotFound();
        if (team.Everyone) return Deny("Everyone in the company is in this team.");
        if (!Can("roles", "roleMemberCreate") && !MaintainerOf(team, byKey)) return Deny("Only administrators and the team's maintainers can change its members.");
        var missing = DirectoryGuard.Missing(User, Inherited(team, byKey));
        if (missing.Count > 0) return Deny($"This team grants permissions you don't hold, so you can't add people to it ({string.Join(", ", missing.Take(3))}).");
        var wanted = body.Members.Select(m => (Id: long.TryParse(m.UserId, out var v) ? v : 0, Type: m.Type == "maintainer" ? "maintainer" : "member"))
            .Where(m => m.Id > 0).GroupBy(m => m.Id).Select(g => g.First()).ToList();
        var ids = wanted.Select(w => w.Id).ToList();
        if (await _db.Users.CountAsync(u => u.CompanyId == _me.CompanyId && ids.Contains(u.Id)) != ids.Count) return BadRequest(new { message = "One or more people were not found." });
        var before = team.Members.ToDictionary(m => m.UserId);
        var added = ids.Where(i => !before.ContainsKey(i)).ToList();
        if (added.Count > 0 && await _db.Users.AnyAsync(u => u.CompanyId == _me.CompanyId && added.Contains(u.Id) && u.Kind == "support"))
            return BadRequest(new { message = "The ValuePulse support account can't be added to teams." });
        bool touchesMe = (before.ContainsKey(_me.UserId) != ids.Contains(_me.UserId))
                         || (before.TryGetValue(_me.UserId, out var mine) && wanted.Any(w => w.Id == _me.UserId && w.Type != mine.Type));
        if (touchesMe) return Deny("You can't change your own membership. Ask another administrator or maintainer.");
        // members from a linked Entra group follow the directory: they leave when they leave the group there
        var droppedManaged = before.Values.Where(m => m.Managed && !ids.Contains(m.UserId)).ToList();
        if (droppedManaged.Count > 0)
            return BadRequest(new { message = droppedManaged.Any(m => m.Source == EntraGroupLink.GoogleSource)
                ? "People who come from a linked Google Workspace group can't be removed here. Remove them from the group in Google Workspace, or unlink the group."
                : "People who come from a linked Microsoft Entra group can't be removed here. Remove them from the group in Entra, or unlink the group." });
        var copy = Clone(team);
        copy.Members = wanted.Select(w => before.TryGetValue(w.Id, out var m)
            ? (m.Type == w.Type ? m : new AccessTeamMember { UserId = w.Id, Type = w.Type, By = Me, At = DateTime.UtcNow, Source = m.Source, Groups = m.Groups?.ToList() })
            : new AccessTeamMember { UserId = w.Id, Type = w.Type, By = Me, At = DateTime.UtcNow }).ToList();
        var lockout = await _guard.LockoutReasonAsync(_me.CompanyId, teams: list => list.Select(t => t.Key == key ? copy : t).ToList());
        if (lockout != null) return Deny(lockout);
        await _teams.SaveAsync(copy);
        return await TeamDetail(key);
    }

    // ------------------------------------------------------------------ helpers

    // a full copy: keeps the team's linked Entra groups and where each membership comes from
    private static AccessTeamDoc Clone(AccessTeamDoc t) => t.Copy();

    private static (List<(string Scope, string Perm)> Keys, string? Bad) ParseKeys(IEnumerable<string> keys)
    {
        var catalog = GovernancePermissionDictionary.AsScopePermissionLookup();
        var list = new List<(string, string)>();
        foreach (var k in keys.Distinct())
        {
            var parts = k.Split(':', 2);
            if (parts.Length != 2 || !catalog.TryGetValue(parts[0], out var perms) || !perms.ContainsKey(parts[1])) return (list, k);
            list.Add((parts[0], parts[1]));
        }
        return (list, null);
    }

    private static Dictionary<string, List<string>> Clean(Dictionary<string, List<string>>? scopes, out string? bad)
    {
        bad = null;
        var catalog = GovernancePermissionDictionary.AsScopePermissionLookup();
        var result = new Dictionary<string, List<string>>();
        foreach (var kv in scopes ?? new())
            foreach (var p in kv.Value.Distinct())
            {
                if (!catalog.TryGetValue(kv.Key, out var perms) || !perms.ContainsKey(p)) { bad = $"{kv.Key}:{p}"; return result; }
                (result.TryGetValue(kv.Key, out var l) ? l : result[kv.Key] = new List<string>()).Add(p);
            }
        return result;
    }

    /// <summary>Live data grants naming this person or one of their roles (data access is managed per product / table).</summary>
    private async Task<List<object>> DataGrantsAsync(long userId, List<long> roleIds)
    {
        var now = DateTime.UtcNow;
        var grants = await _db.ResourceGrants.AsNoTracking().Include(g => g.Permissions).Include(g => g.Principals)
            .Where(g => g.CompanyId == _me.CompanyId && g.Status != "revoked"
                        && g.Principals.Any(p => (p.PrincipalKind == "user" && p.PrincipalId == userId) || (p.PrincipalKind == "role" && roleIds.Contains(p.PrincipalId))))
            .ToListAsync();
        var productIds = grants.Where(g => g.ResourceKind == ResourceGrantKinds.Product).Select(g => long.TryParse(g.ResourceId, out var x) ? x : 0).ToList();
        var productNames = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id.ToString(), p => p.Name);
        return grants.Select(g => (object)new
        {
            id = g.Id, kind = g.ResourceKind, resourceId = g.ResourceId,
            resource = (g.ResourceKind == ResourceGrantKinds.Product ? productNames.GetValueOrDefault(g.ResourceId) : null) ?? g.Name,
            via = g.Principals.Any(p => p.PrincipalKind == "user" && p.PrincipalId == userId) ? "person" : "role",
            permissions = g.Permissions.Select(p => p.PermissionKey).ToList(),
            expiry = g.Expiry, live = ResourceAccessEvaluator.IsLive(g, now),
        }).ToList();
    }
}

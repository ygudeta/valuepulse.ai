// --- START OF FILE RolesController.cs ---
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.API.Services.ResourceGrants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Utility;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>
    /// Roles: anyone signed in can read their company's roles (share dialogs pick them); every change needs the matching
    /// roles: permission and goes through <see cref="DirectoryGuard"/> (no escalation, no lock-out).
    /// </summary>
    [ValuePulse.Backend.API.Services.ResourceGrants.AuditChanges("Role")]
    [Route("roles")]
    [ApiController]
    public class RolesController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserContext _currentUser;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IEffectivePermissionsService _effectivePermissions;
        private readonly DirectoryGuard _guard;

        private ObjectResult Deny(string message) => StatusCode(403, new { message, error = message });
        private bool Can(string perm) => DirectoryGuard.Has(User, "roles", perm);

        public RolesController(AppDbContext context, ICurrentUserContext currentUser, IResourceGrantService grantService, IResourceGrantEmbedService grantEmbed, IEffectivePermissionsService effectivePermissions, DirectoryGuard guard)
        {
            _guard = guard;
            _context = context;
            _currentUser = currentUser;
            _grantService = grantService;
            _grantEmbed = grantEmbed;
            _effectivePermissions = effectivePermissions;
        }

        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<RoleFull>>> List([FromQuery] Query? query, [FromQuery] RoleFilter? filter)
        {
            IQueryable<RoleDB> dbQuery = _context.Roles.Include(r => r.Owner)
                .Where(r => r.CompanyId == _currentUser.CompanyId);

            if (!string.IsNullOrEmpty(query?.Search))
            {
                dbQuery = dbQuery.Where(r => r.Name.ToLower().Contains(query.Search.ToLower()));
            }

            if (!string.IsNullOrEmpty(filter?.Status))
            {
                dbQuery = dbQuery.Where(r => r.Status.ToLower() == filter.Status.ToLower());
            }

            var totalCount = await dbQuery.CountAsync();

            if (!string.IsNullOrEmpty(query?.Sort))
            {
                var parameter = Expression.Parameter(typeof(RoleDB), "r");
                var property = Expression.Property(parameter, query.Sort);
                var lambda = Expression.Lambda(property, parameter);
                var methodName = (query.Order?.ToLower() == "descending") ? "OrderByDescending" : "OrderBy";
                var resultExpression = Expression.Call(typeof(Queryable), methodName, new Type[] { typeof(RoleDB), property.Type }, dbQuery.Expression, Expression.Quote(lambda));
                dbQuery = dbQuery.Provider.CreateQuery<RoleDB>(resultExpression);
            }
            else
            {
                dbQuery = dbQuery.OrderBy(r => r.Name);
            }

            var skip = query?.Skip ?? 0;
            var limit = query?.Limit ?? 10;
            var roleDbList = await dbQuery.Skip(skip).Take(limit).ToListAsync();

            var roleIds = roleDbList.Select(r => r.Id).ToList();
            var memberCounts = await _context.Users
                .Where(u => roleIds.Contains(u.RoleId) && u.CompanyId == _currentUser.CompanyId)
                .GroupBy(u => u.RoleId)
                .Select(g => new { RoleId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(k => k.RoleId, v => v.Count);

            var rolesFull = roleDbList.Select(roleDb =>
                MapRoleDbToFull(roleDb, memberCounts.GetValueOrDefault(roleDb.Id, 0))
            ).ToList();

            // SEEDING TEMP: restore after seed — per-row grants/permissions hydration
            // foreach (var rf in rolesFull)
            // {
            //     rf.Grants = (await _grantEmbed.GetGrantsForViewerAsync(ResourceGrantKinds.RoleDelegate, rf.Id, User)).ToList();
            //     rf.Permissions = (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.RoleDelegate, rf.Id, User)).ToList();
            // }

            var response = new CollectionApiResponse<RoleFull>
            {
                Meta = new MetaCollection
                {
                    Total = totalCount,
                    Limit = limit,
                    Skip = skip,
                    Search = query?.Search,
                    Sort = query?.Sort,
                    Order = query?.Order,
                    Filters = new Dictionary<string, object> { { "status", filter?.Status } }
                },
                Data = rolesFull
            };

            return Ok(response);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<DocumentApiResponse<RoleFull>>> Get(long id)
        {
            var roleDb = await _context.Roles.Include(r => r.Owner).FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId);
            if (roleDb == null) return NotFound();

            var memberCount = await _context.Users.CountAsync(u => u.RoleId == id && u.CompanyId == _currentUser.CompanyId);
            var data = MapRoleDbToFull(roleDb, memberCount);
            // SEEDING TEMP: restore after seed
            // data.Grants = (await _grantEmbed.GetGrantsForViewerAsync(ResourceGrantKinds.RoleDelegate, id.ToString(), User)).ToList();
            // data.Permissions = (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.RoleDelegate, id.ToString(), User)).ToList();
            var response = new DocumentApiResponse<RoleFull>
            {
                Meta = new MetaDocument(),
                Data = data
            };
            return Ok(response);
        }

        [HttpPost]
        public async Task<ActionResult<DocumentApiResponse<RoleFull>>> Create([FromBody] RoleCreatePayload payload)
        {
            if (!Can("roleCreate")) return Deny("You don't have permission to create roles.");
            if (DirectoryGuard.IsBuiltInRole(payload.Name)) return Deny($"\"{payload.Name!.Trim()}\" is the name of a built-in role. Choose another name.");
            var missing = DirectoryGuard.Missing(User, payload.Scopes);
            if (missing.Count > 0) return Deny(DirectoryGuard.EscalationMessage(missing));
            if (AgentRules.IsAgentRole(payload.Name) && AgentRules.Forbidden(payload.Scopes).Count > 0) return Deny(AgentRoleAdminMessage);
            var roleDb = new RoleDB
            {
                CompanyId = _currentUser.CompanyId,
                OwnerId = _currentUser.UserId,
                Name = payload.Name,
                Status = payload.Status,
                Note = payload.Note,
                Scopes = payload.Scopes,
            };

            _context.Roles.Add(roleDb);
            await _context.SaveChangesAsync();

            var response = new DocumentApiResponse<RoleFull>
            {
                Meta = new MetaDocument(),
                Data = MapRoleDbToFull(roleDb, 0)
            };

            return CreatedAtAction(nameof(Get), new { id = roleDb.Id }, response);
        }

        [HttpPut("{id}")]
        public async Task<ActionResult<DocumentApiResponse<RoleFull>>> Update(long id, [FromBody] RoleCreatePayload payload)
        {
            var roleDb = await _context.Roles.Include(r => r.Owner).FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId);
            if (roleDb == null) return NotFound();

            if (!Can("roleUpdate")) return Deny("You don't have permission to edit roles.");
            // a role above you can't be edited, and nothing you don't hold can be added
            var missingNow = DirectoryGuard.Missing(User, roleDb.Scopes);
            if (missingNow.Count > 0) return Deny($"You can't edit the \"{roleDb.Name}\" role: it has permissions you don't hold.");
            var missing = DirectoryGuard.Missing(User, payload.Scopes);
            if (missing.Count > 0) return Deny(DirectoryGuard.EscalationMessage(missing));
            if (await AgentRoleProblemAsync(roleDb, payload) is { } agentProblem) return Deny(agentProblem);
            var lockout = await _guard.LockoutReasonAsync(_currentUser.CompanyId, roleChange: (rid, sc) => rid == id ? (payload.Scopes ?? new()) : sc);
            if (lockout != null) return Deny(lockout);
            if (DirectoryGuard.IsBuiltInRole(roleDb.Name) && !string.Equals((payload.Name ?? "").Trim(), roleDb.Name, StringComparison.Ordinal))
                return Deny($"\"{roleDb.Name}\" is a built-in role and can't be renamed.");
            if (!DirectoryGuard.IsBuiltInRole(roleDb.Name) && DirectoryGuard.IsBuiltInRole(payload.Name))
                return Deny($"\"{payload.Name!.Trim()}\" is the name of a built-in role. Choose another name.");

            roleDb.Name = payload.Name;
            roleDb.Status = payload.Status;
            roleDb.Note = payload.Note;
            roleDb.Scopes = payload.Scopes;

            await _context.SaveChangesAsync();

            var memberCount = await _context.Users.CountAsync(u => u.RoleId == id && u.CompanyId == _currentUser.CompanyId);
            var response = new DocumentApiResponse<RoleFull>
            {
                Meta = new MetaDocument(),
                Data = MapRoleDbToFull(roleDb, memberCount)
            };
            return Ok(response);
        }

        private const string AgentRoleAdminMessage = "Agent roles can't administer users, roles or the company.";

        /// <summary>
        /// An agent role never administers, and a rename can't move a role across the "Agent · " line while the wrong
        /// kind of account holds it: people never hold agent roles, agents hold nothing else.
        /// </summary>
        private async Task<string?> AgentRoleProblemAsync(RoleDB role, RoleCreatePayload payload)
        {
            var becomesAgent = AgentRules.IsAgentRole(payload.Name);
            if (becomesAgent && AgentRules.Forbidden(payload.Scopes).Count > 0) return AgentRoleAdminMessage;
            if (becomesAgent == AgentRules.IsAgentRole(role.Name)) return null;

            var company = _currentUser.CompanyId;
            var holders = _context.Users.AsNoTracking().Where(u => u.CompanyId == company && u.Status != "deleted");
            bool Wrong(List<UserDB> users) => users.Any(u => AgentRules.IsAgent(u) != becomesAgent);
            var wrong = Wrong(await holders.Where(u => u.RoleId == role.Id).ToListAsync());
            if (!wrong) // people can also hold it as an additional role
            {
                var extra = await HttpContext.RequestServices.GetRequiredService<UserPermissionExtrasService>().HoldersOfRoleAsync(company, role.Id);
                wrong = Wrong(await holders.Where(u => extra.Contains(u.Id)).ToListAsync());
            }
            if (!wrong) return null;
            return becomesAgent
                ? $"\"{role.Name}\" can't become an agent role while people hold it. Move them to another role first."
                : $"\"{role.Name}\" must stay an agent role while AI agents hold it. Give them another agent role first.";
        }

        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] RoleDeletePayload payload)
        {
            if (payload.Roles == null || !payload.Roles.Any()) return BadRequest("No role IDs provided.");

            var roleIds = payload.Roles.Select(long.Parse).ToList();
            if (!Can("roleDelete") || (roleIds.Count > 1 && !Can("rolesBulkDelete"))) return Deny("You don't have permission to delete roles.");
            var rolesToDelete = await _context.Roles.Where(r => roleIds.Contains(r.Id) && r.CompanyId == _currentUser.CompanyId).ToListAsync();
            if (rolesToDelete.Count == 0) return NotFound();
            foreach (var r in rolesToDelete)
            {
                if (DirectoryGuard.IsBuiltInRole(r.Name)) return Deny($"\"{r.Name}\" is a built-in role and can't be deleted.");
                if (DirectoryGuard.Missing(User, r.Scopes).Count > 0) return Deny($"You can't delete the \"{r.Name}\" role: it has permissions you don't hold.");
                var members = await _context.Users.CountAsync(u => u.RoleId == r.Id && u.CompanyId == _currentUser.CompanyId)
                    + (await HttpContext.RequestServices.GetRequiredService<UserPermissionExtrasService>().HoldersOfRoleAsync(_currentUser.CompanyId, r.Id)).Count;
                if (members > 0) return StatusCode(409, new { message = $"\"{r.Name}\" still has {members} member{(members == 1 ? "" : "s")}. Move them to another role first." });
            }

            // name what was deleted for the audit log (the request carries only ids)
            HttpContext.Items[AuditChangesFilter.AuditIdItem] = string.Join(",", rolesToDelete.Select(r => r.Id));
            HttpContext.Items[AuditChangesFilter.AuditNameItem] = string.Join(", ", rolesToDelete.Select(r => r.Name));
            _context.Roles.RemoveRange(rolesToDelete);
            await _context.SaveChangesAsync();
            return NoContent();
        }

        [HttpGet("{id}/members")]
        public async Task<ActionResult<CollectionApiResponse<UserLight>>> GetMembers(long id)
        {
            if (!await _context.Roles.AnyAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId)) return NotFound();

            var members = await _context.Users
                .Where(u => u.RoleId == id && u.CompanyId == _currentUser.CompanyId)
                .Select(u => new UserLight { Id = u.Id.ToString(), Name = u.Name, Email = u.Email, Status = u.Status, Image = u.Image })
                .ToListAsync();

            var response = new CollectionApiResponse<UserLight>
            {
                Meta = new MetaCollection { Total = members.Count },
                Data = members
            };
            return Ok(response);
        }

        [HttpPut("{id}/members")]
        public async Task<ActionResult<CollectionApiResponse<UserLight>>> UpdateMembers(long id, [FromBody] RoleMembersUpdatePayload payload)
        {
            if (!await _context.Roles.AnyAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId)) return NotFound("Role not found.");
            if (payload.Users == null || !payload.Users.Any()) return BadRequest("User list cannot be empty.");

            if (!Can("roleMemberCreate")) return Deny("You don't have permission to change role members.");
            var assign = await _guard.CanAssignRoleAsync(User, _currentUser.CompanyId, id);
            if (assign != null) return Deny(assign);
            var userIds = payload.Users.Select(long.Parse).ToList();
            var usersToUpdate = await _context.Users.Where(u => userIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId).ToListAsync();
            if (usersToUpdate.Count != userIds.Count) return BadRequest("One or more user IDs were not found.");
            if (usersToUpdate.Any(ValuePulse.Backend.API.Services.Auth.AgentRules.IsAgent)) return Deny("An AI agent's role is set under Access management → Agents.");
            // moving someone out of a role above you is not yours to do either
            var currentRoles = usersToUpdate.Select(u => u.RoleId).Distinct().ToList();
            foreach (var cr in await _context.Roles.AsNoTracking().Where(r => currentRoles.Contains(r.Id)).ToListAsync())
                if (DirectoryGuard.Missing(User, cr.Scopes).Count > 0) return Deny($"You can't move people out of the \"{cr.Name}\" role: it has permissions you don't hold.");
            var lockout = await _guard.LockoutReasonAsync(_currentUser.CompanyId, userChange: (uid, cur) => userIds.Contains(uid) ? (id, cur.Status) : cur);
            if (lockout != null) return Deny(lockout);

            foreach (var user in usersToUpdate) { user.RoleId = id; }
            await _context.SaveChangesAsync();

            return await GetMembers(id);
        }

        /// <summary>Nested grants CRUD; authorized via governance <c>roles:*Permission*</c> JWT scopes (and row owner / optional bootstrap).</summary>
        [HttpGet("{id:long}/permissions")]
        public async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> ListRoleGrants(long id) =>
            await ResourceGrantHttpResponses.List(_grantService, ResourceGrantKinds.RoleDelegate, id.ToString(), User);

        [HttpPost("{id:long}/permissions")]
        public async Task<ActionResult<ResourceGrantDto>> CreateRoleGrant(long id, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Create(_grantService, ResourceGrantKinds.RoleDelegate, id.ToString(), payload, User, nameof(ListRoleGrants), new { id });

        [HttpPut("{id:long}/permissions/{grantId:guid}")]
        public async Task<ActionResult<ResourceGrantDto>> UpdateRoleGrant(long id, Guid grantId, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Update(_grantService, ResourceGrantKinds.RoleDelegate, id.ToString(), grantId, payload, User);

        [HttpDelete("{id:long}/permissions/{grantId:guid}")]
        public async Task<IActionResult> DeleteRoleGrant(long id, Guid grantId) =>
            await ResourceGrantHttpResponses.Delete(_grantService, ResourceGrantKinds.RoleDelegate, id.ToString(), grantId, User);

        private RoleFull MapRoleDbToFull(RoleDB roleDb, int memberCount)
        {
            var sectionsByKey = GovernancePermissionDictionary.CreateScopes().ToDictionary(s => s.Key, s => s);
            return new RoleFull
            {
                Id = roleDb.Id.ToString(),
                Name = roleDb.Name,
                Note = roleDb.Note,
                Status = roleDb.Status,
                Created = roleDb.CreatedDate,
                Owner = roleDb.Owner != null ? new UserLight { Id = roleDb.Owner.Id.ToString(), Name = roleDb.Owner.Name, Image = roleDb.Owner.Image } : null,
                Scopes = roleDb.Scopes?.Select(s =>
                {
                    sectionsByKey.TryGetValue(s.Key, out var sectionDetails);
                    return new RoleScope
                    {
                        Key = s.Key,
                        Label = sectionDetails?.Label ?? s.Key,
                        Permissions = s.Value.Select(pKey =>
                        {
                            var perm = sectionDetails?.Permissions.FirstOrDefault(pd => pd.Key == pKey);
                            var label = perm?.Label ?? GovernancePermissionDictionary.GetPermissionLabelOrKey(s.Key, pKey);
                            return new RolePermission { Key = pKey, Label = label, List = perm?.List };
                        }).ToList()
                    };
                }).ToList() ?? new List<RoleScope>(),
                Members = new List<UserLight>(),
                Access = RoleTemplates.AccessFor(roleDb.Scopes),
                Counts = new RoleCounts
                {
                    Members = memberCount,
                    Permissions = roleDb.Scopes?.Sum(s => s.Value.Count) ?? 0,
                    Scopes = roleDb.Scopes?.Count ?? 0
                }
            };
        }
    }
}
// --- END OF FILE RolesController.cs ---
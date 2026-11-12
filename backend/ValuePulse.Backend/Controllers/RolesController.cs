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
    /// <summary>SEEDING TEMP: <see cref="AllowAnonymous"/> bypasses global <c>RequireAuthenticatedUser</c>. Still pass JWT/cookie so <see cref="ICurrentUserContext"/> resolves. Revert after seed.</summary>
    [AllowAnonymous]
    [Route("roles")]
    [ApiController]
    public class RolesController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserContext _currentUser;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IEffectivePermissionsService _effectivePermissions;

        public RolesController(AppDbContext context, ICurrentUserContext currentUser, IResourceGrantService grantService, IResourceGrantEmbedService grantEmbed, IEffectivePermissionsService effectivePermissions)
        {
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

            // TODO: re-enable when JWT scopes are wired from role assignments — roles: rolesRead
            // if (!await _resourceAccess.HasRoleDelegatePermissionAsync(id, "rolesRead", User))
            //     return Forbid();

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

            // TODO: re-enable when JWT scopes are wired from role assignments — roles: rolesUpdate
            // if (!await _resourceAccess.HasRoleDelegatePermissionAsync(id, "rolesUpdate", User))
            //     return Forbid();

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

        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] RoleDeletePayload payload)
        {
            if (payload.Roles == null || !payload.Roles.Any()) return BadRequest("No role IDs provided.");

            var roleIds = payload.Roles.Select(long.Parse).ToList();
            var rolesToDelete = await _context.Roles.Where(r => roleIds.Contains(r.Id) && r.CompanyId == _currentUser.CompanyId).ToListAsync();
            if (rolesToDelete.Count == 0) return NotFound();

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

            var userIds = payload.Users.Select(long.Parse).ToList();
            var usersToUpdate = await _context.Users.Where(u => userIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId).ToListAsync();
            if (usersToUpdate.Count != userIds.Count) return BadRequest("One or more user IDs were not found.");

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
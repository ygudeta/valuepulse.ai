
using ValuePulse.Backend.API.Services.ResourceGrants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using ValuePulse.Backend.Shared;
using System.Text.Json;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>
    /// People: anyone signed in can read their company's directory (share dialogs pick people); changes need the matching
    /// users: permission and go through <see cref="DirectoryGuard"/>. Everyone may edit their own name and picture.
    /// </summary>
    [ValuePulse.Backend.API.Services.ResourceGrants.AuditChanges("User")]
    [Route("users")]
    [ApiController]
    public class UsersController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly AzureBlobStorage _azureBlob;
        private readonly ICurrentUserContext _currentUser;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IEffectivePermissionsService _effectivePermissions;
        private const string ContainerName = "maincontainer";
        private readonly DirectoryGuard _guard;

        private ObjectResult Deny(string message) => StatusCode(403, new { message, error = message });
        private bool Can(string perm) => DirectoryGuard.Has(User, "users", perm);

        /// <summary>The people being changed must not sit in a role above the caller (demoting or disabling an admin is not yours to do).</summary>
        private async Task<string?> AboveYouAsync(IEnumerable<long> roleIds)
        {
            var ids = roleIds.Distinct().ToList();
            foreach (var r in await _context.Roles.AsNoTracking().Where(r => ids.Contains(r.Id)).ToListAsync())
                if (DirectoryGuard.Missing(User, r.Scopes).Count > 0) return $"You can't change people in the \"{r.Name}\" role: it has permissions you don't hold.";
            return null;
        }

        public UsersController(AppDbContext context, ICurrentUserContext currentUser, IResourceGrantService grantService, IResourceGrantEmbedService grantEmbed, IEffectivePermissionsService effectivePermissions, DirectoryGuard guard)
        {
            _guard = guard;
            _context = context;
            _currentUser = currentUser;
            _grantService = grantService;
            _grantEmbed = grantEmbed;
            _effectivePermissions = effectivePermissions;
            _azureBlob = new AzureBlobStorage(ContainerNames.maincontainer);
        }
        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<UserLight>>> List([FromQuery] Query? query, [FromQuery(Name = "")] UserFilter? filter)
        {
            IQueryable<UserDB> dbQuery = _context.Users
                .Include(u => u.Role)
                .Include(u => u.Company)
                // integrations are listed under Access management → Integrations; the provider's support account under Support access
                .Where(u => u.CompanyId == _currentUser.CompanyId && u.Kind != "service" && u.Kind != "support");

            // 1. PRIORITY: If Specific IDs are requested, ignore all other filters
            if (filter?.Ids?.Any() == true)
            {
                var idList = filter.Ids.Select(long.Parse).ToList();
                dbQuery = dbQuery.Where(u => idList.Contains(u.Id));
            }
            else
            {
                // 2. SEARCH (Name or Email)
                if (!string.IsNullOrEmpty(query?.Search))
                {
                    var s = query.Search.ToLower();
                    dbQuery = dbQuery.Where(u => u.Name.ToLower().Contains(s) || u.Email.ToLower().Contains(s));
                }

                // 3. MULTI-VALUE FILTERS
                if (filter?.Status?.Any() == true)
                {
                    var statusList = filter.Status.Select(x => x.ToLower()).ToList();
                    dbQuery = dbQuery.Where(u => statusList.Contains(u.Status.ToLower()));
                }

                if (filter?.Role?.Any() == true)
                {
                    var roleIdList = filter.Role.Select(long.Parse).ToList();
                    dbQuery = dbQuery.Where(u => roleIdList.Contains(u.RoleId));
                }

                if (filter?.Department?.Any() == true)
                {
                    dbQuery = dbQuery.Where(u => filter.Department.Contains(u.DepartmentId));
                }

                if (filter?.Domain?.Any() == true)
                {
                    // Filters for emails ending with @domain.com
                    var predicate = PredicateBuilder.New<UserDB>(false);
                    foreach (var domain in filter.Domain)
                    {
                        var suffix = "@" + domain.ToLower();
                        predicate = predicate.Or(u => u.Email.ToLower().EndsWith(suffix));
                    }
                    dbQuery = dbQuery.Where(predicate);
                }
            }

            var totalCount = await dbQuery.CountAsync();

            // Sorting Logic
            var isDesc = query?.Order?.ToLower() == "descending";
            dbQuery = query?.Sort?.ToLower() switch
            {
                "name" => isDesc ? dbQuery.OrderByDescending(u => u.Name) : dbQuery.OrderBy(u => u.Name),
                "email" => isDesc ? dbQuery.OrderByDescending(u => u.Email) : dbQuery.OrderBy(u => u.Email),
                _ => dbQuery.OrderBy(u => u.Name)
            };

            var userDbList = await dbQuery.Skip(query?.Skip ?? 0).Take(query?.Limit ?? 10).ToListAsync();

            var boEmails = await _context.BOAdmins
                .Where(a => a.Email != null)
                .Select(a => a.Email.ToLower())
                .ToHashSetAsync();

            var data = userDbList.Select(u => MapUserDbToLight(u, boEmails)).ToList();
            // SEEDING TEMP: restore after seed
            // foreach (var u in data)
            // {
            //     if (u.Id != null)
            //         u.Permissions = (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.UserDelegate, u.Id, User)).ToList();
            // }

            return Ok(new CollectionApiResponse<UserLight>
            {
                Meta = new MetaCollection { Total = totalCount, Limit = query?.Limit ?? 10, Skip = query?.Skip ?? 0 },
                Data = data
            });
        }

        
      
        [HttpGet("{id}")]
        public async Task<ActionResult<DocumentApiResponse<UserFull>>> Get(long id)
        {
            var userDb = await _context.Users
                .Include(u => u.Role)
                .Include(u => u.Company)
                .Include(u => u.Owner)
                .FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _currentUser.CompanyId);

            if (userDb == null) return NotFound();


            var userFull = await MapUserDbToFull(userDb);
            // SEEDING TEMP: restore after seed
            // userFull.Grants = (await _grantEmbed.GetGrantsForViewerAsync(ResourceGrantKinds.UserDelegate, id.ToString(), User)).ToList();
            // userFull.Permissions = (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.UserDelegate, id.ToString(), User)).ToList();

            var response = new DocumentApiResponse<UserFull>
            {
                Meta = new MetaDocument(),
                Data = userFull
            };
            return Ok(response);
        }

        [HttpGet("me")]
        public async Task<ActionResult<DocumentApiResponse<UserFull>>> GetMe()
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Unauthorized();

            long userId;
            try
            {
                userId = _currentUser.UserId;
            }
            catch (InvalidOperationException)
            {
                return Unauthorized();
            }

            var userDb = await _context.Users
                .Include(u => u.Role)
                .Include(u => u.Company)
                .Include(u => u.Owner)
                .FirstOrDefaultAsync(u => u.Id == userId);

            if (userDb == null)
                return Unauthorized();


            var userFull = await MapUserDbToFull(userDb);
            // what the browser shows and hides follows the same permissions the server checks (role + added for this person)
            userFull.Effective = User.FindAll("scope").Select(c => c.Value).Distinct().ToList();

            var response = new DocumentApiResponse<UserFull>
            {
                Meta = new MetaDocument(),
                Data = userFull
            };
            return Ok(response);
        }

        // ------------------------------------------------------------------ a person's access

        public sealed class AccessUpdatePayload
        {
            /// <summary>The full set of permissions added for this person, "scope:permission" (what's missing is removed).</summary>
            public List<string> Added { get; set; } = new();
            /// <summary>Applies to newly added ones; null = until removed.</summary>
            public DateTime? ExpiresAt { get; set; }
            public string? Reason { get; set; }
        }

        /// <summary>
        /// What a person can do: every platform permission (ticked when held, and whether from their role or added for
        /// them) and the data they've been granted (products, tables, connections…). Yourself, or with userDetailsRead.
        /// </summary>
        [HttpGet("{id:long}/access")]
        public async Task<IActionResult> GetAccess(long id, [FromServices] UserPermissionExtrasService extras)
        {
            if (id != _currentUser.UserId && !Can("userDetailsRead")) return Deny("You don't have permission to see other people's access.");
            var user = await _context.Users.AsNoTracking().Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _currentUser.CompanyId);
            if (user == null) return NotFound();
            var roleScopes = user.Role?.Scopes ?? new Dictionary<string, List<string>>();
            var added = await extras.GetAsync(id);
            var areas = GovernancePermissionDictionary.CreateScopes().Select(sc => new
            {
                key = sc.Key,
                label = sc.Label,
                permissions = sc.Permissions.Select(pm =>
                {
                    var fromRole = roleScopes.TryGetValue(sc.Key, out var ps) && ps.Contains(pm.Key);
                    var extra = added.FirstOrDefault(x => x.Scope == sc.Key && x.Permission == pm.Key);
                    return new
                    {
                        key = pm.Key,
                        label = pm.Label,
                        has = fromRole || extra?.Live == true,
                        source = fromRole ? "role" : extra?.Live == true ? "added" : extra != null ? "expired" : null,
                        expiresAt = extra?.ExpiresAt,
                        addedBy = extra?.By,
                        addedAt = extra?.At,
                        reason = extra?.Reason,
                        canGrant = DirectoryGuard.MayGrant(User, sc.Key, pm.Key),
                    };
                }).ToList(),
            }).ToList();

            // data access: live grants naming this person or their role
            var now = DateTime.UtcNow;
            var grants = await _context.ResourceGrants.AsNoTracking().Include(g => g.Permissions).Include(g => g.Principals)
                .Where(g => g.CompanyId == _currentUser.CompanyId && g.Status != "revoked"
                            && g.Principals.Any(p => (p.PrincipalKind == "user" && p.PrincipalId == id) || (p.PrincipalKind == "role" && p.PrincipalId == user.RoleId)))
                .ToListAsync();
            var productIds = grants.Where(g => g.ResourceKind == ResourceGrantKinds.Product).Select(g => long.TryParse(g.ResourceId, out var x) ? x : 0).ToList();
            var connectionIds = grants.Where(g => g.ResourceKind == ResourceGrantKinds.Connection).Select(g => long.TryParse(g.ResourceId, out var x) ? x : 0).ToList();
            var productNames = await _context.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id.ToString(), p => p.Name);
            var connectionNames = await _context.Connections.AsNoTracking().Where(c => connectionIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id.ToString(), c => c.Name);
            var tableKeys = grants.Where(g => g.ResourceKind == ResourceGrantKinds.Repository).Select(g => g.ResourceId).Distinct().ToList();
            var tableNames = new Dictionary<string, string>();
            if (tableKeys.Count > 0)
            {
                var arango = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
                foreach (var t in await arango.QueryAsync<Dictionary<string, string>>("FOR t IN Table FILTER t._key IN @k RETURN { key: t._key, name: t.fullName || t.name }",
                             new Dictionary<string, object> { { "k", tableKeys } }))
                    tableNames[t["key"]] = t["name"];
            }
            var data = grants.Select(g => new
            {
                id = g.Id,
                kind = g.ResourceKind,
                resourceId = g.ResourceId,
                resource = g.ResourceKind switch
                {
                    ResourceGrantKinds.Product => productNames.GetValueOrDefault(g.ResourceId),
                    ResourceGrantKinds.Connection => connectionNames.GetValueOrDefault(g.ResourceId),
                    ResourceGrantKinds.Repository => tableNames.GetValueOrDefault(g.ResourceId),
                    _ => null,
                } ?? g.Name,
                grant = g.Name,
                via = g.Principals.Any(p => p.PrincipalKind == "user" && p.PrincipalId == id) ? "person" : "role",
                permissions = g.Permissions.Select(p => p.PermissionKey).ToList(),
                expiry = g.Expiry,
                live = ResourceAccessEvaluator.IsLive(g, now),
            }).OrderBy(x => x.kind).ThenBy(x => x.resource).ToList();

            var aboveYou = DirectoryGuard.Missing(User, roleScopes).Count > 0;
            var canEdit = id != _currentUser.UserId && Can("userUpdate") && DirectoryGuard.Has(User, "roles", "roleMemberCreate") && !aboveYou;
            return Ok(new
            {
                user = new { id = user.Id.ToString(), name = user.Name },
                role = user.Role == null ? null : new { id = user.Role.Id.ToString(), name = user.Role.Name },
                areas,
                grants = data,   // not "data": the client's loaders read a top-level "data" as the payload
                canEdit,
                whyNot = canEdit ? null
                    : id == _currentUser.UserId ? "You can't change your own access. Ask another administrator."
                    : aboveYou ? "Their role has permissions you don't hold, so you can't change their access."
                    : "You need permission to edit people and assign roles to change access.",
            });
        }

        /// <summary>Sets the permissions added for this person on top of their role. Same rules as assigning a role: you can
        /// only add what you hold, not for yourself, not for someone above you.</summary>
        [HttpPut("{id:long}/access")]
        public async Task<IActionResult> PutAccess(long id, [FromBody] AccessUpdatePayload payload, [FromServices] UserPermissionExtrasService extras)
        {
            if (!Can("userUpdate") || !DirectoryGuard.Has(User, "roles", "roleMemberCreate")) return Deny("You need permission to edit people and assign roles to change access.");
            if (id == _currentUser.UserId) return Deny("You can't change your own access. Ask another administrator.");
            var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _currentUser.CompanyId);
            if (user == null) return NotFound();
            if (ValuePulse.Backend.API.Services.Auth.AgentRules.IsAgent(user)) return Deny("An AI agent has only what its agent role allows.");
            var above = await AboveYouAsync(new[] { user.RoleId });
            if (above != null) return Deny(above);
            if (payload.ExpiresAt is { } exp && exp <= DateTime.UtcNow) return BadRequest(new { message = "The expiry date must be in the future." });

            var catalog = GovernancePermissionDictionary.AsScopePermissionLookup();
            var wanted = new List<(string Scope, string Perm)>();
            foreach (var k in payload.Added.Distinct())
            {
                var parts = k.Split(':', 2);
                if (parts.Length != 2 || !catalog.TryGetValue(parts[0], out var perms) || !perms.ContainsKey(parts[1]))
                    return BadRequest(new { message = $"Unknown permission {k}." });
                wanted.Add((parts[0], parts[1]));
            }
            var current = await extras.GetAsync(id);
            var next = new List<UserPermissionExtra>();
            var missing = new List<string>();
            foreach (var (scope, perm) in wanted)
            {
                var existing = current.FirstOrDefault(x => x.Scope == scope && x.Permission == perm && x.Live);
                if (existing != null) { next.Add(existing); continue; }
                if (!DirectoryGuard.MayGrant(User, scope, perm)) { missing.Add($"{scope}:{perm}"); continue; }
                next.Add(new UserPermissionExtra { Scope = scope, Permission = perm, ExpiresAt = payload.ExpiresAt, Reason = payload.Reason, By = User.Identity?.Name, At = DateTime.UtcNow });
            }
            if (missing.Count > 0) return Deny(DirectoryGuard.EscalationMessage(missing));
            await extras.SaveAsync(_currentUser.CompanyId, id, next);
            ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(id);
            return await GetAccess(id, extras);
        }

        [HttpPost]
        public async Task<ActionResult<DocumentApiResponse<UserFull>>> Create([FromBody] UserCreatePayload payload)
        {
            if (!Can("userCreate")) return Deny("You don't have permission to add people.");
            if (string.IsNullOrWhiteSpace(payload.Name)) return BadRequest(new { message = "Enter the person's name." });
            if (!System.Net.Mail.MailAddress.TryCreate((payload.Email ?? "").Trim(), out var parsedEmail) || parsedEmail.Address != (payload.Email ?? "").Trim() || !parsedEmail.Host.Contains('.'))
                return BadRequest(new { message = "Enter a valid email address." });
            if (!long.TryParse(payload.Role, out var newRole)) return BadRequest(new { message = "Pick a role." });
            var assign = await _guard.CanAssignRoleAsync(User, _currentUser.CompanyId, newRole);
            if (assign != null) return Deny(assign);
            var email = (payload.Email ?? "").Trim();
            if (await _context.Users.AnyAsync(u => u.Email.ToLower() == email.ToLower()))
                return Conflict(new { message = $"{email} already has an account." });
             
            var userDb = new UserDB
            {
                CompanyId = _currentUser.CompanyId,
                OwnerId = _currentUser.UserId,
                Name = payload.Name,
                Email = payload.Email,
                Status = payload.Status,
                DepartmentId = payload.Department,
                Image = payload.Image, // Assuming image is a direct URL or handled elsewhere
                RoleId = long.Parse(payload.Role),
                // OwnerId = GetCurrentUserId(),
                // CompanyId = GetCurrentUserCompanyId(),
            };

            _context.Users.Add(userDb);
            await _context.SaveChangesAsync();

            // Re-fetch to populate navigation properties for the response
            var createdUserDb = await _context.Users.Include(u => u.Owner).Include(u => u.Role).Include(u => u.Company).FirstAsync(u => u.Id == userDb.Id);

            var response = new DocumentApiResponse<UserFull>
            {
                Meta = new MetaDocument(),
                Data = await MapUserDbToFull(createdUserDb)
            };

            return CreatedAtAction(nameof(Get), new { id = userDb.Id }, response);
        }

        [HttpPut("{id}")]
        public async Task<ActionResult<DocumentApiResponse<UserFull>>> Update(long id, [FromBody] JsonElement payload)
        {
            var userDb = await _context.Users.FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _currentUser.CompanyId);
            if (userDb == null) return NotFound();
            if (userDb.Kind == "service") return Deny("Change integrations under Access management → Integrations.");
            if (userDb.Kind == "support") return Deny("The ValuePulse support account is managed under Access management → Support access.");

            // your own name and picture are yours; everything else (email, status, role, department) is an admin change
            var adminFields = new[] { "email", "status", "role", "department" }.Where(f => payload.TryGetProperty(f, out _)).ToList();
            var self = id == _currentUser.UserId;
            if (!self && !Can("userUpdate")) return Deny("You don't have permission to edit people.");
            if (adminFields.Count > 0)
            {
                if (!Can("userUpdate")) return Deny("You can edit your own name and picture; other changes need an administrator.");
                var above = await AboveYouAsync(new[] { userDb.RoleId });
                if (above != null) return Deny(above);
                long? newRoleId = null;
                if (payload.TryGetProperty("role", out var rr) && long.TryParse(rr.GetString(), out var parsed) && parsed != userDb.RoleId)
                {
                    if (self) return Deny("You can't change your own role. Ask another administrator.");
                    if (!DirectoryGuard.Has(User, "roles", "roleMemberCreate")) return Deny("You don't have permission to change people's roles.");
                    var assign = await _guard.CanAssignRoleAsync(User, _currentUser.CompanyId, parsed);
                    if (assign != null) return Deny(assign);
                    newRoleId = parsed;
                }
                string? newStatus = payload.TryGetProperty("status", out var ss) ? ss.GetString() : null;
                if (self && newStatus != null && !string.Equals(newStatus, userDb.Status, StringComparison.OrdinalIgnoreCase))
                    return Deny("You can't change your own status.");
                var lockout = await _guard.LockoutReasonAsync(_currentUser.CompanyId,
                    userChange: (uid, cur) => uid == id ? (newRoleId ?? cur.RoleId, newStatus ?? cur.Status) : cur);
                if (lockout != null) return Deny(lockout);
                // an email is someone's sign-in: never let two accounts share one
                if (payload.TryGetProperty("email", out var em) && em.GetString() is { } newEmail
                    && !string.Equals(newEmail.Trim(), userDb.Email, StringComparison.OrdinalIgnoreCase)
                    && await _context.Users.AnyAsync(u => u.Id != id && u.Email.ToLower() == newEmail.Trim().ToLower()))
                    return Conflict(new { message = $"{newEmail.Trim()} already has an account." });
            }

            // Standard Updates
            if (payload.TryGetProperty("name", out var n)) userDb.Name = n.GetString();
            if (payload.TryGetProperty("email", out var e)) userDb.Email = e.GetString();
            if (payload.TryGetProperty("status", out var s)) userDb.Status = s.GetString();
            if (payload.TryGetProperty("role", out var r)) userDb.RoleId = long.Parse(r.GetString());
            if (payload.TryGetProperty("department", out var d)) userDb.DepartmentId = d.GetString();

            // IMAGE LOGIC: null (no change), false (delete), string (replace)
            if (payload.TryGetProperty("image", out var imgProp))
            {
                if (imgProp.ValueKind == JsonValueKind.Null) { /* No Change */ }
                else if (imgProp.ValueKind == JsonValueKind.False || (imgProp.ValueKind == JsonValueKind.String && imgProp.GetString() == "false"))
                {
                    if (!string.IsNullOrEmpty(userDb.Image)) _azureBlob.DeleteBlob(userDb.Image, ContainerName);
                    userDb.Image = null;
                }
                else if (imgProp.ValueKind == JsonValueKind.String)
                {
                    var base64 = imgProp.GetString();
                    if (base64.Contains(",")) base64 = base64.Split(',')[1];

                    var fileName = $"user_{id}_{Guid.NewGuid().ToString().Substring(0, 8)}.png";
                    var uri = await _azureBlob.UploadBlobFromBase64Async(base64, fileName, ContainerName);
                    if (uri != null)
                    {
                        if (!string.IsNullOrEmpty(userDb.Image)) _azureBlob.DeleteBlob(userDb.Image, ContainerName);
                        userDb.Image = fileName;
                    }
                }
            }

            await _context.SaveChangesAsync();
            ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(id); // a status or role change applies on their next request
            var updatedUser = await _context.Users.Include(u => u.Role).Include(u => u.Company).FirstAsync(u => u.Id == id);
            return Ok(new DocumentApiResponse<UserFull> { Data = await MapUserDbToFull(updatedUser) });
        }


        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] UserDeletePayload payload, [FromServices] ValuePulse.Backend.API.Services.Voice.VoiceService? voice = null)
        {
            if (payload.Users == null || !payload.Users.Any()) return BadRequest("No user IDs provided.");

            var userIds = payload.Users.Select(long.Parse).ToList();
            if (!Can("userDelete") || (userIds.Count > 1 && !Can("usersBulkDelete"))) return Deny("You don't have permission to remove people.");
            if (userIds.Contains(_currentUser.UserId)) return Deny("You can't remove yourself.");
            var usersToDelete = await _context.Users.Where(u => userIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId).ToListAsync();
            if (usersToDelete.Count == 0) return NotFound();
            var aboveDel = await AboveYouAsync(usersToDelete.Select(u => u.RoleId));
            if (aboveDel != null) return Deny(aboveDel);
            var lockoutDel = await _guard.LockoutReasonAsync(_currentUser.CompanyId, userChange: (uid, cur) => userIds.Contains(uid) ? null : cur);
            if (lockoutDel != null) return Deny(lockoutDel);

            // an agent removed here takes its voice profile and reference recording with it; if the recording cannot be
            // confirmed gone, nobody is removed and the reason is returned
            if (voice != null)
            {
                foreach (var agent in usersToDelete.Where(u => u.Kind == "service"))
                {
                    try { await voice.EraseAsync(_currentUser.CompanyId, agent.Id); }
                    catch (ValuePulse.Backend.API.Services.Voice.VoiceException e) { return StatusCode(503, new { message = e.Message }); }
                }
            }

            _context.Users.RemoveRange(usersToDelete);
            await _context.SaveChangesAsync();
            return NoContent();
        }

        [HttpPut]
        public async Task<IActionResult> BulkEdit([FromBody] UserUpdateManyPayload payload)
        {
            if (payload.Users == null || !payload.Users.Any()) return BadRequest("No user IDs provided.");

            var userIds = payload.Users.Select(long.Parse).ToList();
            if (!Can("userUpdate")) return Deny("You don't have permission to edit people.");
            var usersToUpdate = await _context.Users.Where(u => userIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId).ToListAsync();
            if (usersToUpdate.Count == 0) return NotFound();
            if (usersToUpdate.Any(ValuePulse.Backend.API.Services.Auth.AgentRules.IsAgent)) return Deny("Change AI agents under Access management → Agents.");
            if ((!string.IsNullOrEmpty(payload.Status) || !string.IsNullOrEmpty(payload.Role)) && userIds.Contains(_currentUser.UserId))
                return Deny("You can't change your own role or status.");
            var aboveBulk = await AboveYouAsync(usersToUpdate.Select(u => u.RoleId));
            if (aboveBulk != null) return Deny(aboveBulk);
            long? bulkRole = null;
            if (!string.IsNullOrEmpty(payload.Role))
            {
                if (!DirectoryGuard.Has(User, "roles", "roleMemberCreate")) return Deny("You don't have permission to change people's roles.");
                bulkRole = long.Parse(payload.Role);
                // agent roles are for AI agents and only for them; agents' roles are changed under Integrations
                if (usersToUpdate.Any(u => u.Kind == "service" && AgentRoles.IsAiAgent(u.Name))) return BadRequest(new { message = AgentRoles.AgentProblem });
                if (AgentRoles.IsAgentRole(await _context.Roles.Where(r => r.Id == bulkRole && r.CompanyId == _currentUser.CompanyId).Select(r => r.Name).FirstOrDefaultAsync()))
                    return BadRequest(new { message = AgentRoles.PersonProblem });
                var assign = await _guard.CanAssignRoleAsync(User, _currentUser.CompanyId, bulkRole.Value);
                if (assign != null) return Deny(assign);
            }
            var lockoutBulk = await _guard.LockoutReasonAsync(_currentUser.CompanyId,
                userChange: (uid, cur) => userIds.Contains(uid) ? (bulkRole ?? cur.RoleId, string.IsNullOrEmpty(payload.Status) ? cur.Status : payload.Status) : cur);
            if (lockoutBulk != null) return Deny(lockoutBulk);

            foreach (var user in usersToUpdate)
            {
                if (!string.IsNullOrEmpty(payload.Status)) user.Status = payload.Status;
                if (!string.IsNullOrEmpty(payload.Role)) user.RoleId = long.Parse(payload.Role);
                if (!string.IsNullOrEmpty(payload.Department)) user.DepartmentId = payload.Department;
            }

            await _context.SaveChangesAsync();
            return NoContent();
        }

        [HttpGet("{id:long}/permissions")]
        public async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> ListUserGrants(long id) =>
            await ResourceGrantHttpResponses.List(_grantService, ResourceGrantKinds.UserDelegate, id.ToString(), User);

        [HttpPost("{id:long}/permissions")]
        public async Task<ActionResult<ResourceGrantDto>> CreateUserGrant(long id, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Create(_grantService, ResourceGrantKinds.UserDelegate, id.ToString(), payload, User, nameof(ListUserGrants), new { id });

        [HttpPut("{id:long}/permissions/{grantId:guid}")]
        public async Task<ActionResult<ResourceGrantDto>> UpdateUserGrant(long id, Guid grantId, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Update(_grantService, ResourceGrantKinds.UserDelegate, id.ToString(), grantId, payload, User);

        [HttpDelete("{id:long}/permissions/{grantId:guid}")]
        public async Task<IActionResult> DeleteUserGrant(long id, Guid grantId) =>
            await ResourceGrantHttpResponses.Delete(_grantService, ResourceGrantKinds.UserDelegate, id.ToString(), grantId, User);

        private UserLight MapUserDbToLight(UserDB user, HashSet<string>? boEmails = null)
        {
            return new UserLight
            {
                Id = user.Id.ToString(),
                Name = user.Name,
                Email = user.Email,
                Status = user.Status,
                IsBO = boEmails != null && !string.IsNullOrEmpty(user.Email) && boEmails.Contains(user.Email.ToLower()),
                Image = !string.IsNullOrEmpty(user.Image) ? _azureBlob.GetBlobUrl(user.Image, ContainerNames.maincontainer) : null,
                Role = user.Role != null ? new RoleLight { Id = user.Role.Id.ToString(), Name = user.Role.Name } : null,
                Company = user.Company != null ? new CompanyLight { Id = user.Company.Id.ToString(), Name = user.Company.Name } : null,
                Department = user.Company?.Departments?.FirstOrDefault(dep => dep.Id == user.DepartmentId)
            };
        }

        private async Task<UserFull> MapUserDbToFull(UserDB user, HashSet<string>? boEmails = null)
        {
            boEmails ??= await _context.BOAdmins
                .Where(a => a.Email != null)
                .Select(a => a.Email.ToLower())
                .ToHashSetAsync();

            var light = MapUserDbToLight(user, boEmails);
            return new UserFull
            {
                Id = light.Id,
                Name = light.Name,
                Email = light.Email,
                Status = light.Status,
                IsBO = light.IsBO,
                Image = light.Image,
                Role = light.Role,
                Department = light.Department,
                Company = light.Company,
                Created = user.CreatedDate,
                Counts = new UserCounts
                {
                    Users = new UserCountsUsers { Owner = await _context.Users.CountAsync(u => u.OwnerId == user.Id) },
                    Roles = new UserCountsRoles { Owner = await _context.Roles.CountAsync(r => r.OwnerId == user.Id) },
                    Connections = new UserCountsConnections { Owner = await _context.Connections.CountAsync(c => c.OwnerId == user.Id) }
                }
            };
        }
    }
} 
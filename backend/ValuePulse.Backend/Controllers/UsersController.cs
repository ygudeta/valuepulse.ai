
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
    /// <summary>SEEDING TEMP: <see cref="AllowAnonymous"/> bypasses global <c>RequireAuthenticatedUser</c>. Still pass JWT/cookie so <see cref="ICurrentUserContext"/> resolves. Revert after seed.</summary>
    [AllowAnonymous]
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

        public UsersController(AppDbContext context, ICurrentUserContext currentUser, IResourceGrantService grantService, IResourceGrantEmbedService grantEmbed, IEffectivePermissionsService effectivePermissions)
        {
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
                .Where(u => u.CompanyId == _currentUser.CompanyId);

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

            // TODO: re-enable when JWT scopes are wired from role assignments — users: usersRead
            // if (!await _resourceAccess.HasUserDelegatePermissionAsync(id, "usersRead", User))
            //     return Forbid();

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

            // TODO: re-enable when JWT scopes are wired from role assignments — users/me: usersRead
            // if (!await _resourceAccess.HasUserDelegatePermissionAsync(userDb.Id, "usersRead", User))
            //     return Forbid();

            var userFull = await MapUserDbToFull(userDb);

            var response = new DocumentApiResponse<UserFull>
            {
                Meta = new MetaDocument(),
                Data = userFull
            };
            return Ok(response);
        }

        [HttpPost]
        public async Task<ActionResult<DocumentApiResponse<UserFull>>> Create([FromBody] UserCreatePayload payload)
        {
             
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

            // TODO: re-enable when JWT scopes are wired from role assignments — users: usersUpdate
            // if (!await _resourceAccess.HasUserDelegatePermissionAsync(id, "usersUpdate", User))
            //     return Forbid();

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
            var updatedUser = await _context.Users.Include(u => u.Role).Include(u => u.Company).FirstAsync(u => u.Id == id);
            return Ok(new DocumentApiResponse<UserFull> { Data = await MapUserDbToFull(updatedUser) });
        }


        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] UserDeletePayload payload)
        {
            if (payload.Users == null || !payload.Users.Any()) return BadRequest("No user IDs provided.");

            var userIds = payload.Users.Select(long.Parse).ToList();
            var usersToDelete = await _context.Users.Where(u => userIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId).ToListAsync();
            if (usersToDelete.Count == 0) return NotFound();

            _context.Users.RemoveRange(usersToDelete);
            await _context.SaveChangesAsync();
            return NoContent();
        }

        [HttpPut]
        public async Task<IActionResult> BulkEdit([FromBody] UserUpdateManyPayload payload)
        {
            if (payload.Users == null || !payload.Users.Any()) return BadRequest("No user IDs provided.");

            var userIds = payload.Users.Select(long.Parse).ToList();
            var usersToUpdate = await _context.Users.Where(u => userIds.Contains(u.Id) && u.CompanyId == _currentUser.CompanyId).ToListAsync();
            if (usersToUpdate.Count == 0) return NotFound();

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
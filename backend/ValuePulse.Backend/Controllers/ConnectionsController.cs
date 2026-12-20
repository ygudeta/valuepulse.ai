// --- START OF FILE ConnectionsController.cs ---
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
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Resources;
using Azure;
using Hangfire; 
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.ControllerModels;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.API.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Controllers
{
    [Route("connections")]
    [ApiController]
    public class ConnectionsController : ControllerBase
    {
        private const string MetadataRecurringJobPrefix = "connection-";
        private const string MetadataRecurringJobSuffix = "-metadata";

        private readonly AppDbContext _context;
        private readonly ConnectionTester _connectionTester;
        private readonly AirflowApiClient _airflowApiClient;
        private readonly IBackgroundJobClient _backgroundJobClient;
        private readonly IRecurringJobManager _recurringJobManager;  
        private readonly ILogger<ConnectionsController> _logger;
        private readonly ICurrentUserContext _currentUser;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IResourceAccessEvaluator _resourceAccess;
        private readonly IEffectivePermissionsService _effectivePermissions;

        public ConnectionsController(
            AppDbContext context,
            ConnectionTester connectionTester,
            AirflowApiClient airflowApiClient,
            IBackgroundJobClient backgroundJobClient,
            IRecurringJobManager recurringJobManager,
            ILogger<ConnectionsController> logger,
            ICurrentUserContext currentUser,
            IResourceGrantService grantService,
            IResourceGrantEmbedService grantEmbed,
            IResourceAccessEvaluator resourceAccess,
            IEffectivePermissionsService effectivePermissions)
        {
            _context = context;
            _connectionTester = connectionTester;
            _airflowApiClient = airflowApiClient;
            _backgroundJobClient = backgroundJobClient;
            _recurringJobManager = recurringJobManager;
            _logger = logger;
            _currentUser = currentUser;
            _grantService = grantService;
            _grantEmbed = grantEmbed;
            _resourceAccess = resourceAccess;
            _effectivePermissions = effectivePermissions;
        }

        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<ConnectionLight>>> List([FromQuery] Query? query, [FromQuery(Name = "")] ConnectionFilter? filter)
        {
            IQueryable<ConnectionDB> dbQuery = _context.Connections.Include(c => c.Owner)
                .Where(c => c.CompanyId == _currentUser.CompanyId);

            if (!string.IsNullOrEmpty(query?.Search))
            {
                dbQuery = dbQuery.Where(c => c.Name.ToLower().Contains(query.Search.ToLower()) || c.Note.ToLower().Contains(query.Search.ToLower()));
            }
            if (filter?.Status?.Any() == true)
            {
                var statusList = filter.Status.Select(s => s.ToLower()).ToList();
                dbQuery = dbQuery.Where(c => statusList.Contains(c.Status.ToLower()));
            }
            if (filter?.Platform?.Any() == true)
            {
                var platformList = filter.Platform.Select(p => p.ToLower()).ToList();
                dbQuery = dbQuery.Where(c => platformList.Contains(c.PlatformName.ToLower()));
            }
            if (filter?.Auth?.Any() == true)
            {
                var authList = filter.Auth.Select(a => a.ToLower()).ToList();
                dbQuery = dbQuery.Where(c => c.Auth != null && authList.Contains(c.Auth.Method.ToLower()));
            }

            var totalCount = await dbQuery.CountAsync();

            if (!string.IsNullOrEmpty(query?.Sort))
            {
                var isDesc = query.Order?.ToLower() == "descending";
                dbQuery = query.Sort.ToLower() switch
                {
                    "name" => isDesc ? dbQuery.OrderByDescending(c => c.Name) : dbQuery.OrderBy(c => c.Name),
                    "status" => isDesc ? dbQuery.OrderByDescending(c => c.Status) : dbQuery.OrderBy(c => c.Status),
                    "platform" => isDesc ? dbQuery.OrderByDescending(c => c.PlatformName) : dbQuery.OrderBy(c => c.PlatformName),
                    "created" => isDesc ? dbQuery.OrderByDescending(c => c.CreatedDate) : dbQuery.OrderBy(c => c.CreatedDate),
                    _ => dbQuery.OrderByDescending(c => c.CreatedDate)
                };
            }
            else
            {
                dbQuery = dbQuery.OrderByDescending(c => c.CreatedDate);
            }

            var skip = query?.Skip ?? 0;
            var limit = query?.Limit ?? 10;
            var connectionDbList = await dbQuery.Skip(skip).Take(limit).ToListAsync();
            var connectionLightList = connectionDbList.Select(MapConnectionDbToLight).ToList();

            var connectionPerms = await _effectivePermissions.GetEffectiveForManyAsync(
                ResourceGrantKinds.Connection, connectionLightList.Select(c => c.Id.ToString()).ToList(), User);
            foreach (var light in connectionLightList)
            {
                if (connectionPerms.TryGetValue(light.Id.ToString(), out var perms))
                    light.Permissions = perms.ToList();
            }

            var response = new CollectionApiResponse<ConnectionLight>
            {
                Meta = new MetaCollection { Total = totalCount, Limit = limit, Skip = skip },
                Data = connectionLightList
            };
            return Ok(response);
        }

        [HttpGet("{id:long}")]
        public async Task<ActionResult<DocumentApiResponse<ConnectionFull>>> Get(long id)
        {
            var connectionDb = await _context.Connections.Include(c => c.Owner).FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == _currentUser.CompanyId);
            if (connectionDb == null) return NotFound();

            if (!await _resourceAccess.HasConnectionPermissionAsync(id, "connectionDetailsRead", User))
                return Forbid();

            var full = WithSchedules(MapConnectionDbToFull(connectionDb), connectionDb);
            full.Grants = (await _grantEmbed.GetGrantsForViewerAsync(ResourceGrantKinds.Connection, id.ToString(), User)).ToList();
            full.Permissions = (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.Connection, id.ToString(), User)).ToList();

            var response = new DocumentApiResponse<ConnectionFull>
            {
                Meta = new MetaDocument(),
                Data = full
            };
            return Ok(response);
        }

        [HttpPost]
        public async Task<ActionResult<DocumentApiResponse<ConnectionFull>>> Create([FromBody] ConnectionCreatePayload payload)
        {
            if (payload == null)
                return BadRequest(new { message = "Payload is required." });

            if (payload.Auth == null)
                return BadRequest(new { message = "Auth is required." });

            if (ScheduleRules.Problem(ScheduleRules.ReadList(payload.Schedule, payload.Schedules)) is { } scheduleProblem)
                return BadRequest(new { message = scheduleProblem });

            if (string.IsNullOrWhiteSpace(payload.Auth.Method))
                return BadRequest(new { message = "Auth.Method is required." });

            var connectionDb = new ConnectionDB
            {
                CompanyId = _currentUser.CompanyId,
                Name = payload.Name,
                Status = payload.Status,
                Note = payload.Note,
                Type = payload.Platform,
                PlatformName = payload.Platform,
                Resource = payload.Resource,
                Auth = new ConnectionFullAuth
                {
                    Method = payload.Auth.Method,
                    Label = AuthMethodProvider.GetLabelForAuthMethod(payload.Auth.Method),
                    Credentials = payload.Auth.Credentials
                },
                OwnerId = _currentUser.UserId,
                CreatedDate = DateTime.UtcNow
            };

            _context.Connections.Add(connectionDb);
            await _context.SaveChangesAsync();

            // storage connections (S3, ADLS) hold WorkIQ files: nothing to extract
            if (ValuePulse.Backend.API.Services.WorkIq.WorkIqStorageKeys.IsStoragePlatform(connectionDb.PlatformName))
                return CreatedAtAction(nameof(Get), new { id = connectionDb.Id }, new DocumentApiResponse<ConnectionFull> { Data = MapConnectionDbToFull(connectionDb) });

            // 2. Trigger Immediate "Run Now" Job (User Feedback)
            _logger.LogInformation("Connection {ConnectionId} created. Triggering initial Metadata Extraction job.", connectionDb.Id);

            var initialJobExecution = new JobExecution
            {
                JobName = $"Initial Metadata Extraction for Connection {connectionDb.Name}",
                ConnectionId = connectionDb.Id,
                CompanyId = connectionDb.CompanyId,
                Status = JobStatus.Queued,
                HangfireJobId = "pending",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.JobExecutions.Add(initialJobExecution);
            await _context.SaveChangesAsync();

            var request = new MetadataExtractionRequest
            {
                ConnectionId = connectionDb.Id,
                Platform = connectionDb.PlatformName
            };

            // Enqueue the "One-Off" job immediately
            string hangfireJobId = _backgroundJobClient.Enqueue<JobExecutionService>(
                service => service.RunMetadataExtractionJob(initialJobExecution.Id, request, CancellationToken.None));

            initialJobExecution.HangfireJobId = hangfireJobId;
            await _context.SaveChangesAsync();

            // 3. Register Recurring Job (The Schedule)
            // Default: nightly at 2 AM (first run is the full load above; nightly runs pick up changes).
            // A paused schedule (or one with no cron) registers nothing: the connection refreshes only when someone starts it.
            // Several schedules: one recurring job per active one. An empty list means manual runs only.
            var schedules = payload.Schedules != null || payload.Schedule != null
                ? ScheduleRules.ReadList(payload.Schedule, payload.Schedules)
                : ScheduleRules.ReadList(new Schedule { Cron = "0 2 * * *", Timezone = "UTC", Mode = "simple" }, null);
            foreach (var bad in schedules.Where(s => !string.IsNullOrWhiteSpace(s.Timezone) && !ScheduleRules.TryResolveTimeZone(s.Timezone, out _)))
                _logger.LogWarning("Invalid timezone '{Timezone}', defaulting to UTC.", LogSafe.Clean(bad.Timezone));

            // NOTE: the recurring jobs call 'RunScheduledMetadataExtraction' (wrapper method) because
            // recurring jobs must create their OWN JobExecution ID on every run.
            schedules = RecurringSchedules.ApplyConnection(_recurringJobManager, connectionDb.Id, schedules);
            _logger.LogInformation("Connection {ConnectionId}: {Active} active of {Count} schedules", connectionDb.Id, schedules.Count(s => !ScheduleRules.IsInactive(s)), schedules.Count);

            var response = new DocumentApiResponse<ConnectionFull>
            {
                Meta = new MetaDocument(),
                Data = MapConnectionDbToFull(connectionDb)
            };

            return CreatedAtAction(nameof(Get), new { id = connectionDb.Id }, response);
        }

        [HttpPut("{id}")]
        public async Task<ActionResult<DocumentApiResponse<ConnectionFull>>> Update(long id, [FromBody] ConnectionCreatePayload payload)
        {
            var connectionDb = await _context.Connections.Include(c => c.Owner).FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == _currentUser.CompanyId);
            if (connectionDb == null) return NotFound();
            if (!await _resourceAccess.HasConnectionPermissionAsync(id, "connectionUpdate", User))
                return Forbid();
            if (ScheduleRules.Problem(ScheduleRules.ReadList(payload.Schedule, payload.Schedules)) is { } scheduleProblem)
                return BadRequest(scheduleProblem);

            connectionDb.Name = payload.Name;
            connectionDb.Status = payload.Status;
            connectionDb.Note = payload.Note;
            connectionDb.Type = payload.Platform;
            connectionDb.PlatformName = payload.Platform;
            connectionDb.Resource = payload.Resource;
            var existingPassword = connectionDb.Auth?.Credentials?.Password;
            var existingUsername = connectionDb.Auth?.Credentials?.Username;
            var existingExtension = connectionDb.Auth?.Credentials?.ExtensionData;
            var incomingPassword = payload.Auth?.Credentials?.Password;
            var keepPassword = string.IsNullOrWhiteSpace(incomingPassword);
            var incomingExtension = payload.Auth?.Credentials?.ExtensionData;
            connectionDb.Auth = new ConnectionFullAuth
            {
                Method = payload.Auth.Method,
                Label = AuthMethodProvider.GetLabelForAuthMethod(payload.Auth.Method),
                Credentials = new Credentials
                {
                    Username = payload.Auth.Credentials?.Username ?? existingUsername,
                    Password = keepPassword ? existingPassword : incomingPassword,
                    ExtensionData = incomingExtension?.Count > 0 ? incomingExtension : existingExtension
                }
            };

            await _context.SaveChangesAsync();

            // the schedules: one recurring job per active one, none for paused or deleted ones (storage connections have none)
            if ((payload.Schedules != null || payload.Schedule != null) && !ValuePulse.Backend.API.Services.WorkIq.WorkIqStorageKeys.IsStoragePlatform(connectionDb.PlatformName))
                RecurringSchedules.ApplyConnection(_recurringJobManager, connectionDb.Id, ScheduleRules.ReadList(payload.Schedule, payload.Schedules));

            var response = new DocumentApiResponse<ConnectionFull>
            {
                Meta = new MetaDocument(),
                Data = MapConnectionDbToFull(connectionDb)
            };
            return Ok(response);
        }


        [HttpDelete]
        public async Task<IActionResult> Delete([FromBody] ConnectionDeletePayload payload)
        {
            if (payload.Connections == null || !payload.Connections.Any())
            {
                return BadRequest("No connection IDs provided.");
            }


            var connectionsToDelete = await _context.Connections
                .Where(c => payload.Connections.Contains(c.Id) && c.CompanyId == _currentUser.CompanyId)
                .ToListAsync();

            if (connectionsToDelete.Count == 0)
            {

                return NotFound("None of the provided connection IDs were found.");
            }

            foreach (var c in connectionsToDelete)
            {
                _recurringJobManager.RemoveIfExists($"{MetadataRecurringJobPrefix}{c.Id}{MetadataRecurringJobSuffix}");
                RecurringSchedules.RemoveAll(_recurringJobManager, RecurringSchedules.ConnectionJobId(c.Id));
                _recurringJobManager.RemoveIfExists($"connection-sync-{c.Id}");
            }
            // catalog details synced from the source (owner and grantee names among them) go with the connection, in the same save
            await ValuePulse.Backend.API.Services.Catalog.SourceCatalogSyncService.ForgetConnectionsAsync(
                _context, _recurringJobManager, _currentUser.CompanyId, connectionsToDelete.Select(c => c.Id).ToList());

            _context.Connections.RemoveRange(connectionsToDelete);
            await _context.SaveChangesAsync();

            return NoContent();
        }

        [HttpPost("test")]
        public async Task<IActionResult> TestConnection([FromBody] ConnectionCreatePayload payload)
        {
            ConnectionPost? post;
            if (payload?.Id is > 0)
            {
                // only a connection of the caller's company, by someone who may edit it
                var companyId = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>().CompanyId;
                var connectionDb = await _context.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == payload.Id && c.CompanyId == companyId);
                if (connectionDb == null) return NotFound();
                if (!await _resourceAccess.HasConnectionPermissionAsync(connectionDb.Id, "connectionUpdate", User))
                    return StatusCode(403, new { message = "You don't have permission to edit this connection." });
                var stored = ConnectionPostFromDb(connectionDb);
                // pointing the test somewhere else must not carry the stored secrets there: then the caller enters them
                static bool Moves(string? asked, string? had) =>
                    !string.IsNullOrWhiteSpace(asked) && !string.Equals(asked.Trim(), (had ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
                var r = payload.Resource;
                var movesHost = r != null && (Moves(r.Host, stored.Resource?.Host) || Moves(r.Account, stored.Resource?.Account) ||
                    Moves(r.Endpoint, stored.Resource?.Endpoint) || (r.Port is > 0 && r.Port != stored.Resource?.Port));
                post = movesHost ? ToConnectionPost(payload) : MergePayloadForTest(stored, payload);
            }
            else
            {
                post = ToConnectionPost(payload);
            }

            if (post == null) return BadRequest("Invalid payload.");

            var result = await _connectionTester.TestConnection(post, new CancellationToken());
            if (result.Success)
            {
                return Ok(new { message = string.IsNullOrWhiteSpace(result.Detail) ? "Connection successful." : $"Connection successful ({result.Detail}).", status = "connected", version = result.Detail });
            }
            return BadRequest(new { message = "Connection failed.", status = "disconnected", detail = result.Error });
        }

        public static ConnectionPost ToConnectionPost(ConnectionCreatePayload payload)
        {
            if (payload == null) return null;

            return new ConnectionPost
            {
                Id = payload.Id ?? 0,
                Name = payload.Name,
                Status = payload.Status,
                Note = payload.Note ?? string.Empty,
                Platform = payload.Platform,
                Resource = payload.Resource,
                Auth = new Auth
                {
                    Method = payload.Auth?.Method,
                    Label = payload.Auth?.Method,
                    Credentials = new Credentials
                    {
                        Username = payload.Auth?.Credentials?.Username,
                        Password = payload.Auth?.Credentials?.Password,
                        ExtensionData = payload.Auth?.Credentials?.ExtensionData
                    }
                }
            };
        }

        public static ConnectionPost ConnectionPostFromDb(ConnectionDB db)
        {
            return new ConnectionPost
            {
                Id = db.Id,
                Name = db.Name,
                Status = db.Status,
                Note = db.Note ?? string.Empty,
                Platform = db.PlatformName,
                Resource = db.Resource,
                Auth = new Auth
                {
                    Method = db.Auth?.Method,
                    Label = db.Auth?.Label ?? db.Auth?.Method,
                Credentials = new Credentials
                {
                    Username = db.Auth?.Credentials?.Username,
                    Password = db.Auth?.Credentials?.Password,
                    ExtensionData = db.Auth?.Credentials?.ExtensionData
                }
                }
            };
        }

        /// <summary>Overlay request fields onto a DB-backed ConnectionPost; keep stored password when payload password is empty.</summary>
        private static ConnectionPost MergePayloadForTest(ConnectionPost fromDb, ConnectionCreatePayload payload)
        {
            if (payload == null) return fromDb;

            if (!string.IsNullOrEmpty(payload.Name)) fromDb.Name = payload.Name;
            if (!string.IsNullOrEmpty(payload.Status)) fromDb.Status = payload.Status;
            if (payload.Note != null) fromDb.Note = payload.Note;
            if (!string.IsNullOrEmpty(payload.Platform)) fromDb.Platform = payload.Platform;
            if (payload.Resource != null) fromDb.Resource = payload.Resource;

            if (payload.Auth != null)
            {
                fromDb.Auth ??= new Auth { Credentials = new Credentials() };
                if (!string.IsNullOrEmpty(payload.Auth.Method))
                {
                    fromDb.Auth.Method = payload.Auth.Method;
                    fromDb.Auth.Label = payload.Auth.Method;
                }
                fromDb.Auth.Credentials ??= new Credentials();
                var u = payload.Auth.Credentials?.Username;
                if (!string.IsNullOrEmpty(u)) fromDb.Auth.Credentials.Username = u;
                var p = payload.Auth.Credentials?.Password;
                if (!string.IsNullOrEmpty(p)) fromDb.Auth.Credentials.Password = p;
                var ext = payload.Auth.Credentials?.ExtensionData;
                if (ext?.Count > 0) fromDb.Auth.Credentials.ExtensionData = ext;
            }

            return fromDb;
        }

        private PlatformProfile GetPlatformProfile(string platformKey)
        {
            var platformMap = PlatformProvider.GetPlatforms();

            var platformInfo = platformMap.FirstOrDefault(p => p.Key == platformKey);

            return new PlatformProfile
            {
                Key = platformKey,
                Label = platformInfo?.Label ?? platformKey,
                Type = platformInfo?.Type ?? "unknown",
                Image = platformInfo?.Image
            };
        }

        private ConnectionLight MapConnectionDbToLight(ConnectionDB db)
        {
            return new ConnectionLight
            {
                Id = db.Id,
                Name = db.Name,
                Status = db.Status,
                Note = db.Note,
                Platform = GetPlatformProfile(db.PlatformName),
                AuthMethod = db.Auth?.Method,
                Scope = (db.PlatformName ?? "").ToLowerInvariant() switch
                {
                    "databricks" => db.Resource?.Catalog,
                    "snowflake" => db.Resource?.Database,
                    "bigquery" => db.Resource?.Project,
                    _ => null,
                },
            };
        }

        private ConnectionFull MapConnectionDbToFull(ConnectionDB db)
        {
            var lightPart = MapConnectionDbToLight(db);
            return new ConnectionFull
            {
                Id = lightPart.Id,
                Name = lightPart.Name,
                Status = lightPart.Status,
                Note = lightPart.Note,
                Platform = lightPart.Platform,
                Created = db.CreatedDate,
                Owner = db.Owner != null ? new UserLight { Id = db.Owner.Id.ToString(), Name = db.Owner.Name } : null,
                Resource = db.Resource,
                Auth = MapAuthForResponse(db.Auth),
            };
        }

        /// <summary>The connection's refresh schedules (none for storage connections): the list and, for older readers, the first.</summary>
        private ConnectionFull WithSchedules(ConnectionFull full, ConnectionDB db)
        {
            if (ValuePulse.Backend.API.Services.WorkIq.WorkIqStorageKeys.IsStoragePlatform(db.PlatformName)) return full;
            full.Schedules = RecurringSchedules.Read(RecurringSchedules.ConnectionJobId(db.Id)) ?? new List<Schedule>();
            full.Schedule = ScheduleRules.Primary(full.Schedules);
            return full;
        }

        /// <summary>
        /// Change only the refresh schedules (Pause / Resume / Delete in the details panel): [PUT] /connections/{id}/schedules.
        /// An empty list leaves the connection unscheduled (manual runs only).
        /// </summary>
        [HttpPut("{id:long}/schedules")]
        public async Task<ActionResult<SchedulesPayload>> UpdateSchedules(long id, [FromBody] SchedulesPayload payload)
        {
            var connectionDb = await _context.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == _currentUser.CompanyId);
            if (connectionDb == null) return NotFound();
            if (!await _resourceAccess.HasConnectionPermissionAsync(id, "connectionUpdate", User))
                return Forbid();
            if (ValuePulse.Backend.API.Services.WorkIq.WorkIqStorageKeys.IsStoragePlatform(connectionDb.PlatformName))
                return BadRequest("Storage connections have no refresh schedule.");
            var schedules = ScheduleRules.ReadList(null, payload?.Schedules ?? new List<Schedule>());
            if (ScheduleRules.Problem(schedules) is { } problem) return BadRequest(problem);
            return Ok(new SchedulesPayload { Schedules = RecurringSchedules.ApplyConnection(_recurringJobManager, id, schedules) });
        }

        [HttpGet("{id:long}/permissions")]
        public async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> ListConnectionGrants(long id) =>
            await ResourceGrantHttpResponses.List(_grantService, ResourceGrantKinds.Connection, id.ToString(), User);

        [HttpPost("{id:long}/permissions")]
        public async Task<ActionResult<ResourceGrantDto>> CreateConnectionGrant(long id, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Create(_grantService, ResourceGrantKinds.Connection, id.ToString(), payload, User, nameof(ListConnectionGrants), new { id });

        [HttpPut("{id:long}/permissions/{grantId:guid}")]
        public async Task<ActionResult<ResourceGrantDto>> UpdateConnectionGrant(long id, Guid grantId, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Update(_grantService, ResourceGrantKinds.Connection, id.ToString(), grantId, payload, User);

        [HttpDelete("{id:long}/permissions/{grantId:guid}")]
        public async Task<IActionResult> DeleteConnectionGrant(long id, Guid grantId) =>
            await ResourceGrantHttpResponses.Delete(_grantService, ResourceGrantKinds.Connection, id.ToString(), grantId, User);

        private static ConnectionFullAuth? MapAuthForResponse(ConnectionFullAuth? auth)
        {
            if (auth == null) return null;
            return new ConnectionFullAuth
            {
                Method = auth.Method,
                Label = auth.Label,
                Credentials = new Credentials
                {
                    Username = auth.Credentials?.Username,
                    Password = null
                }
            };
        }
    }
}
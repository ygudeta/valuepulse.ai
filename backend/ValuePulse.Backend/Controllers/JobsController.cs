using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Hangfire;
using Hangfire.Storage;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Utility; // Ensure JobDescriptionGenerator is here
using ValuePulse.Backend.Models.API.Jobs; // Ensure new DTOs are here
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.API.ControllerModels;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.API.Service.Jobs;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Base;
using PlatformProfile = ValuePulse.Backend.Models.API.Resources.PlatformProfile;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper; // For TriggerJobRequest
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers
{
    [ApiController]
    [ValuePulse.Backend.API.Services.ResourceGrants.AuditChanges("Job")]
    [Route("jobs")] // Standardized route
    // job/run/task times are stored as UTC (DateTime.UtcNow) but come back from Postgres as Unspecified:
    // send them with "Z" so Jobs/Timeline show local time like the Audit tab does
    [WorkIqUtcDates]
    public class JobsController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly RepositoryService _repositoryService;
        private readonly ArangoGraphService _graphService;
        private readonly IBackgroundJobClient _backgroundJobClient;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly AirflowApiClient _airflowApiClient;
        private readonly ILogger<JobsController> _logger;
        private readonly ITableJobScheduler _tableScheduler;
        private readonly IProductJobScheduler _productScheduler;
        private readonly IDashboardJobScheduler _dashboardScheduler;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IResourceAccessEvaluator _resourceAccess;
        private readonly IEffectivePermissionsService _effectivePermissions;
        private readonly ICurrentUserContext _currentUser;

        public JobsController(
            AppDbContext context,
            RepositoryService repositoryService,
             ArangoGraphService graphService,
            IBackgroundJobClient backgroundJobClient,
             IServiceScopeFactory serviceScopeFactory,
            AirflowApiClient airflowApiClient,
            ILogger<JobsController> logger,
            ITableJobScheduler tableScheduler,
            IProductJobScheduler productScheduler,
            IDashboardJobScheduler dashboardScheduler,
            IResourceGrantService grantService,
            IResourceGrantEmbedService grantEmbed,
            IResourceAccessEvaluator resourceAccess,
            IEffectivePermissionsService effectivePermissions,
            ICurrentUserContext currentUser)
        {
            _context = context;
            _repositoryService = repositoryService;
            _graphService = graphService;
            _backgroundJobClient = backgroundJobClient;
            _serviceScopeFactory = serviceScopeFactory;
            _airflowApiClient = airflowApiClient;
            _logger = logger;
            _productScheduler = productScheduler;
            _dashboardScheduler = dashboardScheduler;
            _tableScheduler = tableScheduler;
            _backgroundJobClient = backgroundJobClient;
            _grantService = grantService;
            _grantEmbed = grantEmbed;
            _resourceAccess = resourceAccess;
            _effectivePermissions = effectivePermissions;
            _currentUser = currentUser;
        }




        // =================================================================================
        // 1. TRIGGERING JOBS (Restored)
        // =================================================================================

        [HttpPost("trigger-job")]
        public async Task<IActionResult> TriggerMetadataJob([FromBody] TriggerJobRequest triggerRequest)
        {
            if (!long.TryParse(triggerRequest.connectionId, out long connectionId))
            {
                return BadRequest("ConnectionId is invalid.");
            }

            // the connection must be the caller's company's (checked first: the duplicate check below must not reveal other companies' jobs)
            var connection = await _context.Connections.FirstOrDefaultAsync(c => c.Id == connectionId && c.CompanyId == _currentUser.CompanyId);
            if (connection == null) return NotFound("Connection not found.");

            // Idempotency check
            var activeJob = await _context.JobExecutions
                .Where(j => j.ConnectionId == connectionId && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running))
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefaultAsync();

            if (activeJob != null)
            {
                _logger.LogInformation("Found active job {HangfireJobId} for ConnectionId {ConnectionId}. Skipping.", activeJob.HangfireJobId, connectionId);
                return Ok(new { JobId = activeJob.HangfireJobId, Message = "An active job is already in progress." });
            }

            // Create Tracking Record
            var jobExecution = new JobExecution
            {
                ConnectionId = connectionId,
                CompanyId = connection.CompanyId,
                JobName = $"Metadata Extraction for Connection {connection.Name}",
                Status = JobStatus.Queued,
                HangfireJobId = "pending",
                JobType = JobType.MetadataExtraction, // Parent Type
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.JobExecutions.Add(jobExecution);
            await _context.SaveChangesAsync();

            var request = new MetadataExtractionRequest
            {
                ConnectionId = connection.Id,
                Platform = connection.PlatformName
            };

            // Enqueue Hangfire Job
            string hangfireJobId = _backgroundJobClient.Enqueue<JobExecutionService>(
                service => service.RunMetadataExtractionJob(jobExecution.Id, request, new CancellationToken()));

            // Update Tracking Record
            jobExecution.HangfireJobId = hangfireJobId;
            jobExecution.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return Ok(new { JobId = hangfireJobId });
        }


        // =================================================================================
        // UPDATE JOB (Schedule only) - [PUT] /jobs/{id}
        // =================================================================================
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateJob(long id, [FromBody] JobUpdatePayload payload)
        {
            var job = await _context.JobExecutions.FindAsync(id);
            if (job == null) return NotFound("Job execution template not found.");
            if (job.CompanyId != _currentUser.CompanyId)
                return Forbid();

            // 1. Connection schedule: the same recurring job the connection registered at creation
            if (job.ConnectionId.HasValue)
            {
                long connectionId = job.ConnectionId.Value;
                // nothing sent: the nightly default the connection started with
                var schedules = payload.Schedules != null || payload.Schedule != null
                    ? ScheduleRules.ReadList(payload.Schedule, payload.Schedules)
                    : ScheduleRules.ReadList(new Schedule { Cron = "0 2 * * *", Timezone = "UTC", Mode = "simple" }, null);
                if (ScheduleRules.Problem(schedules) is { } problem) return BadRequest(problem);
                // one recurring job per active schedule; paused or deleted ones are removed (manual runs still work)
                schedules = RecurringSchedules.ApplyConnection(new RecurringJobManager() /* JobStorage.Current, as RecurringJob.* uses */, connectionId, schedules);
                var active = schedules.Count(s => !ScheduleRules.IsInactive(s));
                return Ok(new { message = active > 0
                    ? $"Connection metadata refresh: {active} of {schedules.Count} schedules active."
                    : "Connection metadata refresh is not scheduled: it runs only when you start it.", schedules });
            }

            // 2. Dashboard Schedule (Dynamic CRON from payload or Board)
            if (!string.IsNullOrEmpty(job.BoardId))
            {
                var boardSchedules = ScheduleRules.ReadList(payload.Schedule, payload.Schedules);
                if (ScheduleRules.Problem(boardSchedules) is { } problem) return BadRequest(problem);
                _dashboardScheduler.UpsertDashboardSchedules(job.BoardId, boardSchedules);
                return Ok(new { message = $"Dashboard {job.BoardId} schedule updated." });
            }

            // 3. Product Schedule (Not currently required for schedules)
            if (job.ProductId.HasValue)
            {
                return BadRequest("Product-based jobs do not currently support recurring schedules.");
            }

            return BadRequest("Could not determine the entity type to schedule.");
        }

        // =================================================================================
        // TRIGGER NEW RUN - [POST] /jobs/{id}/run
        // =================================================================================
        [HttpPost("{id}/run")]
        public async Task<IActionResult> RunJob(long id, [FromBody] JobRunPayload payload)
        {
            var job = await _context.JobExecutions.FindAsync(id);
            if (job == null) return NotFound("Job execution template not found.");
            if (job.CompanyId != _currentUser.CompanyId)
                return Forbid();

            // A. Optional: Update schedule first if payload contains it
            if (payload.Schedule != null || payload.Schedules != null)
            {
                await UpdateJob(id, new JobUpdatePayload { Schedule = payload.Schedule, Schedules = payload.Schedules });
            }

            // B. Trigger the logic based on entity type

            // 1. Quality/Table Run (MUST come before connection check -- quality jobs also have ConnectionId)
            if (!string.IsNullOrEmpty(job.TableId) && job.JobType == JobType.QualityRuleGeneration)
            {
                _backgroundJobClient.Enqueue<QualityJobService>(
                    s => s.RunProfilingAndQualityAsync(0, job.TableId, job.TableId));
                return Ok(new { message = "Quality profiling job enqueued." });
            }

            // 2. Connection Run
            if (job.ConnectionId.HasValue)
            {
                return await TriggerMetadataJob(new TriggerJobRequest { connectionId = job.ConnectionId.Value.ToString() });
            }

            // 3. Product Run
            if (job.ProductId.HasValue)
            {
                if (job.JobType == JobType.ProductDiscovery || job.JobType == JobType.RelationshipDiscovery)
                {
                    await _productScheduler.EnqueueProduct360Discovery(job.ProductId.Value);
                }
                else if (job.JobType == JobType.GlossaryGeneration)
                {
                    await _productScheduler.EnqueueGlossaryGeneration(job.ProductId.Value);
                }
                return Ok(new { message = "Product job enqueued." });
            }

            // 4. Dashboard Run
            if (!string.IsNullOrEmpty(job.BoardId))
            {
                _dashboardScheduler.TriggerNow(job.BoardId);
                return Ok(new { message = "Dashboard refresh triggered." });
            }

            return BadRequest("Could not determine the entity type to trigger a run.");
        }


        // =================================================================================
        // 2. JOB HISTORY & HIERARCHY (New Logic)
        // =================================================================================



        [HttpGet]
        public async Task<ActionResult<CollectionApiResponse<JobCompound>>> GetJobs(
            [FromQuery] Query? query,
            [FromQuery(Name = "")] JobFilter? filter)
        {
            var allowedJobTypes = new[]
            {
                JobType.MetadataExtraction,
                JobType.ProductDiscovery,
                JobType.DashboardRefresh,
                JobType.GlossaryGeneration,
                JobType.QualityRuleGeneration
            };

            var allParentExecutions = await _context.JobExecutions
                .Include(j => j.ChildJobs)
                .AsNoTracking()
                .Where(j => j.ParentJobId == null && allowedJobTypes.Contains(j.JobType) && j.CompanyId == _currentUser.CompanyId)
                .OrderByDescending(j => j.CreatedAt)
                .ToListAsync();

            var groupedJobs = allParentExecutions
                .GroupBy(GroupKey)
                .ToList();

            var connectionIds = new HashSet<long>();
            var productIds = new HashSet<long>();
            var boardKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var group in groupedJobs)
            {
                var latest = group.OrderByDescending(x => x.CreatedAt).First();
                if (latest.ConnectionId.HasValue) connectionIds.Add(latest.ConnectionId.Value);
                if (latest.ProductId.HasValue) productIds.Add(latest.ProductId.Value);
                if (!string.IsNullOrEmpty(latest.BoardId)) boardKeys.Add(latest.BoardId);
            }

            var connDict = connectionIds.Count == 0
                ? new Dictionary<long, ConnectionDB>()
                : await _context.Connections.AsNoTracking()
                    .Include(c => c.Owner)
                    .Where(c => connectionIds.Contains(c.Id))
                    .ToDictionaryAsync(c => c.Id);

            var prodDict = productIds.Count == 0
                ? new Dictionary<long, ProductDB>()
                : await _context.Products.AsNoTracking()
                    .Include(p => p.Owner)
                    .Include(p => p.Connection)
                    .Include(p => p.Company)
                    .Where(p => productIds.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id);

            var boardsList = boardKeys.Count == 0
                ? new List<BoardVertex>()
                : (await _graphService.GetBoardsAsync(_currentUser.CompanyId)).ToList();

            var rows = new List<JobGroupRow>();
            foreach (var group in groupedJobs)
            {
                var ordered = group.OrderByDescending(x => x.CreatedAt).ToList();
                var latestExecution = ordered.First();

                object? entity = null;
                var sourceFrom = "unknown";
                UserLight? owner = null;

                if (!string.IsNullOrEmpty(latestExecution.TableId))
                {
                    sourceFrom = "repository";
                    ConnectionDB? connForRepo = null;
                    if (latestExecution.ConnectionId.HasValue)
                        connDict.TryGetValue(latestExecution.ConnectionId.Value, out connForRepo);
                    entity = await BuildRepositoryEntityForJobAsync(latestExecution.TableId, connForRepo);
                    if (latestExecution.ConnectionId.HasValue && connDict.TryGetValue(latestExecution.ConnectionId.Value, out var conn) && conn.Owner != null)
                        owner = new UserLight { Id = conn.Owner.Id.ToString(), Name = conn.Owner.Name };
                }
                else if (latestExecution.ConnectionId.HasValue)
                {
                    sourceFrom = "connection";
                    if (connDict.TryGetValue(latestExecution.ConnectionId.Value, out var conn))
                    {
                        entity = MapConnectionDbToLight(conn);
                        owner = conn.Owner != null ? new UserLight { Id = conn.Owner.Id.ToString(), Name = conn.Owner.Name } : null;
                    }
                }
                else if (latestExecution.ProductId.HasValue && prodDict.TryGetValue(latestExecution.ProductId.Value, out var prod))
                {
                    sourceFrom = "product";
                    entity = await MapProductToLightEntityAsync(prod);
                    owner = prod.Owner != null ? new UserLight { Id = prod.Owner.Id.ToString(), Name = prod.Owner.Name } : null;
                }
                else if (!string.IsNullOrEmpty(latestExecution.BoardId))
                {
                    sourceFrom = "board";
                    entity = MapBoardFromVertexList(latestExecution.BoardId, boardsList);
                }
                else if (DeletedSourceOf(latestExecution) is { } gone)
                {
                    // its product/board was deleted (the link is cleared on delete): say what it was for
                    sourceFrom = "deleted";
                    entity = gone;
                }

                rows.Add(new JobGroupRow(latestExecution, ordered, sourceFrom, entity, owner));
            }

            IEnumerable<JobGroupRow> filtered = rows;
            if (!string.IsNullOrWhiteSpace(query?.Search))
            {
                var s = query.Search.Trim();
                // a job is found by what it is (name, note, the full run name) or what it ran on (source, its kind, owner)
                filtered = filtered.Where(r =>
                    JobDescriptionGenerator.GenerateRunName(r.Latest).Contains(s, StringComparison.OrdinalIgnoreCase)
                    || JobDescriptionGenerator.GenerateRunNote(r.Latest).Contains(s, StringComparison.OrdinalIgnoreCase)
                    || (r.Latest.JobName ?? "").Contains(s, StringComparison.OrdinalIgnoreCase)
                    || SourceSearchText(r).Contains(s, StringComparison.OrdinalIgnoreCase));
            }

            filtered = ApplyJobFilter(filtered, filter);

            var sortField = string.IsNullOrWhiteSpace(query?.Sort) ? "created" : query!.Sort!;
            var descending = !string.Equals(query?.Order, "ascending", StringComparison.OrdinalIgnoreCase);
            filtered = sortField.ToLowerInvariant() switch
            {
                "name" => descending
                    ? filtered.OrderByDescending(r => JobDescriptionGenerator.GenerateRunName(r.Latest))
                    : filtered.OrderBy(r => JobDescriptionGenerator.GenerateRunName(r.Latest)),
                "status" => descending
                    ? filtered.OrderByDescending(r => JobDescriptionGenerator.MapStatus(ResolveRunStatus(r.Latest, r.Latest.ChildJobs?.ToList() ?? new List<JobExecution>())))
                    : filtered.OrderBy(r => JobDescriptionGenerator.MapStatus(ResolveRunStatus(r.Latest, r.Latest.ChildJobs?.ToList() ?? new List<JobExecution>()))),
                _ => descending
                    ? filtered.OrderByDescending(r => r.Latest.CreatedAt)
                    : filtered.OrderBy(r => r.Latest.CreatedAt)
            };

            var materialized = filtered.ToList();
            var total = materialized.Count;
            var skip = query?.Skip ?? 0;
            var limit = query?.Limit ?? 50;
            var page = materialized.Skip(skip).Take(limit).ToList();

            var results = new List<JobCompound>();
            foreach (var row in page)
            {
                var latestExecution = row.Latest;
                var group = row.Runs;
                var miniHistory = group
                    .OrderByDescending(x => x.CreatedAt)
                    .Take(5)
                    .Select(run => new RunDto
                    {
                        Id = run.Id.ToString(),
                        Job = latestExecution.Id.ToString(),
                        Name = JobDescriptionGenerator.GenerateRunName(run),
                        Note = JobDescriptionGenerator.GenerateRunNote(run),
                        Status = JobDescriptionGenerator.MapStatus(ResolveRunStatus(run, run.ChildJobs?.ToList() ?? new List<JobExecution>())),
                        Created = run.CreatedAt,
                        Started = run.StartedAt,
                        Finished = run.FinishedAt,
                        Duration = run.DurationMs,
                        Tasks = new List<TaskDto>()
                    }).ToList();

                if (miniHistory.Count == 0) continue;

                results.Add(new JobCompound
                {
                    Id = latestExecution.Id.ToString(),
                    Name = JobDescriptionGenerator.GenerateRunName(latestExecution),
                    Note = JobDescriptionGenerator.GenerateRunNote(latestExecution),
                    Status = miniHistory.First().Status,
                    Created = latestExecution.CreatedAt,
                    Started = latestExecution.StartedAt,
                    Finished = latestExecution.FinishedAt,
                    Duration = latestExecution.DurationMs,
                    Owner = row.Owner,
                    Source = new JobSource { From = row.SourceFrom, Entity = row.Entity },
                    Runs = miniHistory
                });
            }

            var jobPerms = await _effectivePermissions.GetEffectiveForManyAsync(
                ResourceGrantKinds.Job, results.Select(r => r.Id).ToList(), User);
            foreach (var r in results)
            {
                if (jobPerms.TryGetValue(r.Id, out var perms))
                    r.Permissions = perms.ToList();
            }

            return Ok(new CollectionApiResponse<JobCompound>
            {
                Meta = new MetaCollection
                {
                    Total = total,
                    Limit = limit,
                    Skip = skip,
                    Search = query?.Search,
                    Sort = query?.Sort,
                    Order = query?.Order
                },
                Data = results
            });
        }
        [HttpGet("{id}")]
        public async Task<ActionResult<JobCompound>> GetJobById(long id)
        {
            var requestedJob = await _context.JobExecutions
                .Include(j => j.ChildJobs)
                .Include(j => j.Connection)
                    .ThenInclude(c => c.Owner)
                .Include(j => j.Product)
                    .ThenInclude(p => p.Owner)
                .FirstOrDefaultAsync(j => j.Id == id);

            if (requestedJob == null) return NotFound("Job not found.");

            if (requestedJob.CompanyId != _currentUser.CompanyId)
                return Forbid();

            if (!await _resourceAccess.HasJobPermissionAsync(id, "jobDetailsRead", User))
                return Forbid();

            var root = await ResolveRootJobAsync(requestedJob);

            object? entity = null;
            UserLight? owner = null;
            var sourceFrom = "unknown";

            if (!string.IsNullOrEmpty(root.TableId))
            {
                sourceFrom = "repository";
                var conn = root.ConnectionId.HasValue
                    ? await _context.Connections.AsNoTracking().Include(c => c.Owner)
                        .FirstOrDefaultAsync(c => c.Id == root.ConnectionId.Value)
                    : null;
                entity = await BuildRepositoryEntityForJobAsync(root.TableId, conn);
                owner = conn?.Owner != null
                    ? new UserLight { Id = conn.Owner.Id.ToString(), Name = conn.Owner.Name }
                    : null;
            }
            else if (root.ConnectionId.HasValue)
            {
                sourceFrom = "connection";
                var conn = await _context.Connections.AsNoTracking().Include(c => c.Owner)
                    .FirstOrDefaultAsync(c => c.Id == root.ConnectionId.Value);
                if (conn != null)
                {
                    entity = MapConnectionDbToLight(conn);
                    owner = conn.Owner != null
                        ? new UserLight { Id = conn.Owner.Id.ToString(), Name = conn.Owner.Name }
                        : null;
                }
            }
            else if (root.ProductId.HasValue)
            {
                sourceFrom = "product";
                var prod = await _context.Products
                    .Include(p => p.Connection)
                    .Include(p => p.Company)
                    .Include(p => p.Owner)
                    .FirstOrDefaultAsync(p => p.Id == root.ProductId.Value);
                entity = await MapProductToLightEntityAsync(prod);
                owner = prod?.Owner != null
                    ? new UserLight { Id = prod.Owner.Id.ToString(), Name = prod.Owner.Name }
                    : null;
            }
            else if (!string.IsNullOrEmpty(root.BoardId))
            {
                sourceFrom = "board";
                var boards = (await _graphService.GetBoardsAsync(_currentUser.CompanyId)).ToList();
                entity = MapBoardFromVertexList(root.BoardId, boards);
            }

            var lastRuns = await QueryLastRunsForGroupAsync(root);
            var syntheticJobId = root.Id.ToString();
            var runs = lastRuns
                .Select(r => MapToRunDto(r, syntheticJobId, sourceFrom, null))
                .ToList();

            var compound = new JobCompound
            {
                Id = requestedJob.Id.ToString(),
                Name = JobDescriptionGenerator.GenerateRunName(requestedJob),
                Note = JobDescriptionGenerator.GenerateRunNote(requestedJob),
                Status = runs.FirstOrDefault()?.Status ?? JobDescriptionGenerator.MapStatus(requestedJob.Status),
                Created = requestedJob.CreatedAt,
                Started = requestedJob.StartedAt,
                Finished = requestedJob.FinishedAt,
                Duration = requestedJob.DurationMs,
                Owner = owner,
                // what is registered (paused schedules included), else the nightly default
                Schedules = (sourceFrom == "connection" && root.ConnectionId.HasValue
                        ? RecurringSchedules.Read(RecurringSchedules.ConnectionJobId(root.ConnectionId.Value))
                        : sourceFrom == "board" && !string.IsNullOrEmpty(root.BoardId)
                            ? RecurringSchedules.Read(RecurringSchedules.DashboardJobId(root.BoardId))
                            : null)
                    ?? ScheduleRules.ReadList(new Schedule { Cron = "0 2 * * *", Mode = "simple" }, null),
                Launch = "manual",
                Source = new JobSource { From = sourceFrom, Entity = entity },
                Runs = runs
            };
            compound.Grants = (await _grantEmbed.GetGrantsForViewerAsync(ResourceGrantKinds.Job, requestedJob.Id.ToString(), User)).ToList();
            compound.Permissions = (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.Job, requestedJob.Id.ToString(), User)).ToList();

            return Ok(compound);
        }

        // =================================================================================
        // DELETE JOBS - [DELETE] /jobs
        // Body: { "jobs": ["<jobExecutionId>", ...] }
        // For each id, deletes the whole job group: every run sharing the same GroupKey
        // plus its child tasks.
        // =================================================================================
        [HttpDelete]
        public async Task<IActionResult> DeleteJobs([FromBody] JobDeletePayload payload)
        {
            if (payload?.Jobs == null || !payload.Jobs.Any())
                return BadRequest("Job list cannot be empty.");

            var jobIds = payload.Jobs
                .Select(s => long.TryParse(s, out var id) ? id : (long?)null)
                .Where(x => x != null)
                .Select(x => x!.Value)
                .ToList();

            if (jobIds.Count != payload.Jobs.Count)
                return BadRequest("One or more job ids are invalid.");

            var targets = await _context.JobExecutions
                .Where(j => jobIds.Contains(j.Id) && j.CompanyId == _currentUser.CompanyId)
                .ToListAsync();

            if (targets.Count != jobIds.Count)
                return NotFound("One or more jobs not found.");

            var allowedJobTypes = new[]
            {
                JobType.MetadataExtraction,
                JobType.ProductDiscovery,
                JobType.DashboardRefresh,
                JobType.GlossaryGeneration,
                JobType.QualityRuleGeneration
            };

            // Resolve each target to its root run, then collect all runs in the same group.
            var roots = new List<JobExecution>();
            foreach (var t in targets)
                roots.Add(await ResolveRootJobAsync(t));

            var toDelete = new List<JobExecution>(roots);

            foreach (var root in roots)
            {
                List<JobExecution> groupRuns;
                if (root.ProductId.HasValue && IsProductPipelineJobType(root.JobType))
                {
                    groupRuns = await _context.JobExecutions
                        .Include(j => j.ChildJobs)
                        .Where(j => j.ParentJobId == null
                                    && j.ProductId == root.ProductId
                                    && (j.JobType == JobType.ProductDiscovery
                                        || j.JobType == JobType.GlossaryGeneration)
                                    && allowedJobTypes.Contains(j.JobType)
                                    && j.CompanyId == _currentUser.CompanyId)
                        .ToListAsync();
                }
                else
                {
                    var nt = NormalizeTableIdForQuery(root.TableId);
                    var ntWithoutPrefix = nt.StartsWith("Table/", StringComparison.Ordinal) && nt.Length > "Table/".Length
                        ? nt.Substring("Table/".Length)
                        : nt;

                    groupRuns = await _context.JobExecutions
                        .Include(j => j.ChildJobs)
                        .Where(j => j.ParentJobId == null
                                    && j.ConnectionId == root.ConnectionId
                                    && j.ProductId == root.ProductId
                                    && (j.BoardId ?? "") == (root.BoardId ?? "")
                                    && (nt == ""
                                        ? j.TableId == null || j.TableId == ""
                                        : j.TableId == nt || j.TableId == ntWithoutPrefix)
                                    && j.JobType == root.JobType
                                    && allowedJobTypes.Contains(j.JobType)
                                    && j.CompanyId == _currentUser.CompanyId)
                        .ToListAsync();
                }

                foreach (var run in groupRuns)
                {
                    toDelete.Add(run);
                    if (run.ChildJobs != null)
                        toDelete.AddRange(run.ChildJobs);
                }
            }

            _context.JobExecutions.RemoveRange(toDelete.Distinct());
            await _context.SaveChangesAsync();

            return NoContent();
        }

        // --- PRIVATE HELPERS FOR ENTITY MAPPING ---

        /// <summary>Searchable text of a job's source: its name (and full name for tables), kind and owner.</summary>
        private static string SourceSearchText(JobGroupRow r)
        {
            var parts = new List<string> { r.SourceFrom };
            if (r.Owner?.Name is { } on) parts.Add(on);
            if (r.Entity != null)
            {
                try
                {
                    var e = System.Text.Json.JsonSerializer.SerializeToElement(r.Entity);
                    foreach (var key in new[] { "name", "Name", "fullName", "FullName", "kind", "path", "Path" })
                        if (e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String)
                            parts.Add(v.GetString()!);
                    if (e.TryGetProperty("platform", out var pl) && pl.ValueKind == System.Text.Json.JsonValueKind.Object && pl.TryGetProperty("label", out var pll))
                        parts.Add(pll.GetString() ?? "");
                }
                catch { /* entity shapes vary: name-only search still works on the job itself */ }
            }
            return string.Join(" ", parts);
        }

        /// <summary>A job whose product or board was deleted: the item's kind and name, from the job name
        /// ("Ontology Generation for product Retail 360", "Product 360 discovery for Retail 360").</summary>
        private static object? DeletedSourceOf(JobExecution job)
        {
            var kind = job.JobType switch
            {
                JobType.ProductDiscovery or JobType.RelationshipDiscovery or JobType.OntologyGeneration or JobType.GlossaryGeneration => "product",
                _ => null,
            };
            if (kind == null) return null;
            var m = System.Text.RegularExpressions.Regex.Match(job.JobName ?? "", @"\bfor (?:product )?(?<name>.+)$");
            var name = m.Success ? m.Groups["name"].Value.Trim() : null;
            return string.IsNullOrWhiteSpace(name) ? null : new { kind, name, id = (string?)null };
        }

        private async Task<object?> MapProductByIdToLight(long productId)
        {
            var product = await _context.Products
                .Include(p => p.Connection)
                .Include(p => p.Company)
                .FirstOrDefaultAsync(p => p.Id == productId);
            return await MapProductToLightEntityAsync(product);
        }

        private async Task<object?> MapProductToLightEntityAsync(ProductDB? product)
        {
            if (product == null) return null;

            var department = product.Company?.Departments?.FirstOrDefault(d => d.Id.ToString() == product.Department);
            var certification = product.Certification ?? new Certification { Status = "pending" };

            if (product.Kit == "asset")
            {
                RepositoryBase? repository = null;
                if (!string.IsNullOrEmpty(product.RepositoryId))
                {
                    repository = await _repositoryService.GetRepositoryLightAsync("Table/" + product.RepositoryId);
                    if (repository != null) repository.Definitions = null;
                }

                if (product.Connection != null && repository != null)
                    repository.Platform = GetPlatformProfile(product.Connection.PlatformName);

                var jobAssetLight = new ProductAssetLight
                {
                    Id = product.Id.ToString(),
                    Name = product.Name,
                    Note = product.Note,
                    Status = product.Status,
                    Kit = product.Kit,
                    Certification = certification,
                    Department = department,
                    Connection = product.Connection != null ? MapConnectionDbToLight(product.Connection) : null,
                    Repository = repository
                };
                ProductLightMappingHelper.ApplyTableVisuals(jobAssetLight, repository);
                return jobAssetLight;
            }

            return new ProductThreeSixtyLight
            {
                Id = product.Id.ToString(),
                Name = product.Name,
                Note = product.Note,
                Status = product.Status,
                Kit = product.Kit,
                Certification = certification,
                Department = department,
                Assets = new List<ProductAssetLight>()
            };
        }

        private async Task<BoardLight?> MapBoardByIdToLight(string boardKey)
        {
            var boards = (await _graphService.GetBoardsAsync(_currentUser.CompanyId)).ToList();
            return MapBoardFromVertexList(boardKey, boards);
        }



        [HttpGet("connection/{connectionId}")]
        public async Task<ActionResult<JobCompound>> GetJobsForConnection(long connectionId)
        {
            // 1. Fetch Source Entity (Connection) with Owner
            var connection = await _context.Connections
                .AsNoTracking()
                .Include(c => c.Owner)
                .FirstOrDefaultAsync(c => c.Id == connectionId);

            if (connection == null) return NotFound("Connection not found");
            if (connection.CompanyId != _currentUser.CompanyId)
                return Forbid();

            // 2. Map Connection & Owner
            var connectionLight = MapConnectionDbToLight(connection);

            var jobOwner = connection.Owner != null ? new UserLight
            {
                Id = connection.Owner.Id.ToString(),
                Name = connection.Owner.Name,
                Email = connection.Owner.Email,
                Status = connection.Owner.Status
            } : null;

            // 3. Fetch Executions (Parent Runs + Child Tasks)
            var runEntities = await _context.JobExecutions
                .AsNoTracking()
                .Include(j => j.ChildJobs)
                .Where(j => j.ConnectionId == connectionId && j.ParentJobId == null && j.CompanyId == _currentUser.CompanyId) // Root Nodes
                .OrderByDescending(j => j.CreatedAt) // Newest Runs first
                .ToListAsync();

            string jobId = $"job-conn-{connectionId}";

            // 4. Map, Filter, and Order
            var mappedRuns = runEntities
                .Select(run => MapToRunDto(run, jobId, "connection", null))
                .Where(r => r.Tasks.Any()) // Filter: Exclude runs with 0 tasks (Legacy/Empty)
                .ToList();

            // Note: Tasks inside MapToRunDto are already ordered by Created (.OrderBy(t => t.Created))

            var latestRun = mappedRuns.FirstOrDefault();

            var jobResponse = new JobCompound
            {
                Id = jobId,
                Name = $"{connection.PlatformName} Ingest",
                Note = connection.Note ?? $"Main pipeline for {connection.Name}",
                Status = latestRun?.Status.ToString().ToLower() ?? "completed",
                Created = mappedRuns.LastOrDefault()?.Created ?? DateTime.UtcNow,
                Started = latestRun?.Started,
                Finished = latestRun?.Finished,
                Duration = latestRun?.Duration,

                Owner = jobOwner,
                Schedules = RecurringSchedules.Read(RecurringSchedules.ConnectionJobId(connectionId)) ?? ScheduleRules.ReadList(new Schedule { Cron = "0 2 * * *", Mode = "simple" }, null),
                Launch = "manual",

                Source = new JobSource
                {
                    From = "connection",
                    Entity = connectionLight
                },

                Runs = mappedRuns
            };

            return Ok(jobResponse);
        }

        [HttpGet("repository/{repositoryId}")]
        public async Task<ActionResult<JobCompound>> GetJobsForRepository(string repositoryId)
        {
            string decodedId = System.Net.WebUtility.UrlDecode(repositoryId);

            // 2. Fetch Executions
            var tasksForTable = await _context.JobExecutions
                .Include(j => j.ParentJob)
                .Where(j => (j.TableId == decodedId || j.TableId == "Table/" + repositoryId) && j.CompanyId == _currentUser.CompanyId)
                .OrderByDescending(j => j.CreatedAt)
                .ToListAsync();

            long? associatedConnectionId = tasksForTable.FirstOrDefault()?.ConnectionId;
            ConnectionDB? connForRepo = null;
            if (associatedConnectionId.HasValue)
            {
                connForRepo = await _context.Connections
                    .Include(c => c.Owner)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == associatedConnectionId.Value && c.CompanyId == _currentUser.CompanyId);
            }

            if (connForRepo == null && tasksForTable.Any())
                return Forbid();

            var repoDetails = await BuildRepositoryEntityForJobAsync(
                decodedId.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? decodedId : "Table/" + decodedId,
                connForRepo);
            if (repoDetails == null) return NotFound("Repository entity not found");

            UserLight? jobOwner = null;
            if (connForRepo?.Owner != null)
            {
                jobOwner = new UserLight
                {
                    Id = connForRepo.Owner.Id.ToString(),
                    Name = connForRepo.Owner.Name,
                    Email = connForRepo.Owner.Email,
                    Status = connForRepo.Owner.Status
                };
            }

            // 4. Group tasks by their Parent Run
            var runsList = new List<RunDto>();
            string jobId = $"job-repo-{decodedId.GetHashCode()}";

            var groupedByParent = tasksForTable.GroupBy(t => t.ParentJobId);

            foreach (var group in groupedByParent)
            {
                if (group.Key != null && group.First().ParentJob != null)
                {
                    // Parent exists
                    var parentRun = group.First().ParentJob;
                    var tableTasks = group.ToList();
                    runsList.Add(MapToRunDto(parentRun, jobId, "repository", tableTasks));
                }
                else
                {
                    // Legacy/Standalone task
                    foreach (var task in group)
                    {
                        runsList.Add(MapToRunDto(task, jobId, "repository", new List<JobExecution> { task }));
                    }
                }
            }

            runsList = runsList.OrderByDescending(r => r.Created).ToList();

            var jobResponse = new JobCompound
            {
                Id = jobId,
                Name = $"Maintenance: {repoDetails.Name}",
                Note = "Data quality and profiling tasks",
                Status = runsList.FirstOrDefault()?.Status ?? "completed",
                Created = runsList.LastOrDefault()?.Created ?? DateTime.UtcNow,
                Started = runsList.FirstOrDefault()?.Started,
                Finished = runsList.FirstOrDefault()?.Finished,
                Duration = runsList.FirstOrDefault()?.Duration,

                // Mapped Owner
                Owner = jobOwner,

                Schedule = new Schedule { Cron = "0 4 * * *", Mode = "simple" },
                Launch = "auto",
                Source = new JobSource
                {
                    From = "repository",
                    Entity = repoDetails
                },
                Runs = runsList
            };

            return Ok(jobResponse);
        }
        // =================================================================================
        // 3. HANGFIRE STATUS (Restored)
        // =================================================================================

        [HttpGet("status/{jobId}")]
        public async Task<IActionResult> GetJobStatus(string jobId)
        {
            // only jobs the caller's company started (tracked in JobExecutions)
            var ours = await _context.JobExecutions.AsNoTracking().AnyAsync(j => j.HangfireJobId == jobId &&
                ((j.Connection != null && j.Connection.CompanyId == _currentUser.CompanyId) || (j.Product != null && j.Product.CompanyId == _currentUser.CompanyId)));
            if (!ours) return NotFound(new { message = $"Job with ID {jobId} not found." });
            var _monitoringApi = JobStorage.Current.GetMonitoringApi();
            var jobDetails = _monitoringApi.JobDetails(jobId);

            if (jobDetails == null)
            {
                return NotFound(new { message = $"Job with ID {jobId} not found." });
            }

            string status;
            bool isFinalState = true;

            switch (jobDetails.History.FirstOrDefault()?.StateName)
            {
                case "Succeeded": status = "Completed"; break;
                case "Failed": status = "Completed_Failed"; break;
                case "Processing": status = "Running"; isFinalState = false; break;
                case "Enqueued":
                case "Scheduled":
                case "Awaiting": status = "Pending"; isFinalState = false; break;
                default: status = "Unknown"; isFinalState = false; break;
            }

            return Ok(new { hangfireJobId = jobId, status = status, isFinalState = isFinalState });
        }

        // =================================================================================
        // 4. AIRFLOW INTEGRATION (Restored)
        // =================================================================================

        [Microsoft.AspNetCore.Authorization.Authorize(Policy = "BackofficeAdmin")] // Airflow runs and logs span every company
        [HttpGet("dags/active")]
        public async Task<IActionResult> GetActiveDags()
        {
            var dags = await _airflowApiClient.GetActiveDagIdsAsync();
            return Ok(dags);
        }

        [Microsoft.AspNetCore.Authorization.Authorize(Policy = "BackofficeAdmin")] // Airflow runs and logs span every company
        [HttpGet("dags/{dagId}/runs")]
        public async Task<IActionResult> GetDagRuns(string dagId, [FromQuery] int limit = 5)
        {
            var runs = await _airflowApiClient.GetDagRunsAsync(dagId, limit);
            return Ok(runs);
        }

        [Microsoft.AspNetCore.Authorization.Authorize(Policy = "BackofficeAdmin")] // Airflow runs and logs span every company
        [HttpGet("dags/{dagId}/runs/{dagRunId}/tasks")]
        public async Task<IActionResult> GetTaskInstances(string dagId, string dagRunId)
        {
            var tasks = await _airflowApiClient.GetTaskInstancesAsync(dagId, dagRunId);
            return Ok(tasks);
        }

        [Microsoft.AspNetCore.Authorization.Authorize(Policy = "BackofficeAdmin")] // Airflow runs and logs span every company
        [HttpGet("dags/{dagId}/runs/{dagRunId}/tasks/{taskId}/logs")]
        public async Task<IActionResult> GetTaskLogs(string dagId, string dagRunId, string taskId, [FromQuery] int tryNumber = 1)
        {
            var logs = await _airflowApiClient.GetTaskLogsAsync(dagId, dagRunId, taskId, tryNumber);
            return Ok(new { logs });
        }

        // =================================================================================
        // 5. PRIVATE MAPPERS & HELPERS
        // =================================================================================

        private sealed record JobGroupRow(
            JobExecution Latest,
            List<JobExecution> Runs,
            string SourceFrom,
            object? Entity,
            UserLight? Owner);

        private static object GroupKey(JobExecution j)
        {
            if (j.ProductId.HasValue && IsProductPipelineJobType(j.JobType))
                return new { Kind = 0, j.ProductId };
            return new
            {
                Kind = 1,
                j.ConnectionId,
                j.ProductId,
                B = j.BoardId ?? "",
                T = TableKeyForGroup(j.TableId),
                JT = j.JobType
            };
        }

        private static bool IsProductPipelineJobType(JobType t) =>
            t == JobType.ProductDiscovery || t == JobType.GlossaryGeneration;

        private static string TableKeyForGroup(string? tableId) =>
            string.IsNullOrEmpty(tableId) ? "" : StripTablePrefix(tableId);

        private static string StripTablePrefix(string tableId) =>
            tableId.StartsWith("Table/", StringComparison.OrdinalIgnoreCase)
                ? tableId.Substring("Table/".Length)
                : tableId.Trim();

        private static string NormalizeTableIdForQuery(string? s) =>
            string.IsNullOrEmpty(s) ? "" : (s.StartsWith("Table/") ? s : "Table/" + s.Trim());

        private IEnumerable<JobGroupRow> ApplyJobFilter(IEnumerable<JobGroupRow> rows, JobFilter? filter)
        {
            if (filter == null) return rows;
            var r = rows;
            if (filter.Source?.Any() == true)
            {
                var set = new HashSet<string>(filter.Source.Select(s => s.ToLowerInvariant()));
                r = r.Where(row => set.Contains(row.SourceFrom.ToLowerInvariant()));
            }
            if (filter.JobType?.Any() == true)
            {
                var types = new HashSet<string>(filter.JobType.Select(s => s.Trim()));
                r = r.Where(row => types.Contains(row.Latest.JobType.ToString()));
            }
            if (filter.Status?.Any() == true)
            {
                var set = new HashSet<string>(filter.Status.Select(s => s.Trim()));
                r = r.Where(row => set.Contains(row.Latest.Status.ToString()));
            }
            if (filter.Connection?.Any() == true)
            {
                var ids = filter.Connection.Select(s => long.TryParse(s, out var id) ? id : (long?)null).Where(x => x != null).Select(x => x!.Value).ToHashSet();
                if (ids.Count > 0)
                    r = r.Where(row => row.Latest.ConnectionId.HasValue && ids.Contains(row.Latest.ConnectionId.Value));
            }
            if (filter.Product?.Any() == true)
            {
                var ids = filter.Product.Select(s => long.TryParse(s, out var id) ? id : (long?)null).Where(x => x != null).Select(x => x!.Value).ToHashSet();
                if (ids.Count > 0)
                    r = r.Where(row => row.Latest.ProductId.HasValue && ids.Contains(row.Latest.ProductId.Value));
            }
            if (filter.Board?.Any() == true)
            {
                var set = new HashSet<string>(filter.Board);
                r = r.Where(row => set.Contains(row.Latest.BoardId ?? ""));
            }
            if (filter.Repository?.Any() == true)
            {
                var set = new HashSet<string>(filter.Repository, StringComparer.OrdinalIgnoreCase);
                r = r.Where(row =>
                    row.SourceFrom == "repository"
                    && !string.IsNullOrEmpty(row.Latest.TableId)
                    && set.Contains(StripTablePrefix(row.Latest.TableId)));
            }
            return r;
        }

        private static BoardLight? MapBoardFromVertexList(string? boardKey, List<BoardVertex> boards)
        {
            if (string.IsNullOrEmpty(boardKey) || boards.Count == 0) return null;
            var board = boards.FirstOrDefault(b =>
                b.Key == boardKey || b.Id == boardKey
                || (!string.IsNullOrEmpty(b.Key) && boardKey.EndsWith(b.Key, StringComparison.Ordinal))
                || $"Board/{b.Key}" == boardKey);
            if (board == null) return null;
            return new BoardLight
            {
                Id = board.Key,
                Name = board.Name,
                Description = board.Description,
                Status = board.Status,
                Created = board.Created,
                Owner = new UserLight()
            };
        }

        private async Task<JobExecution> ResolveRootJobAsync(JobExecution job)
        {
            var current = job;
            var visited = new HashSet<long> { current.Id };
            const int maxDepth = 100;
            var depth = 0;
            while (current.ParentJobId != null && depth < maxDepth)
            {
                if (!visited.Add(current.ParentJobId!.Value))
                    break;
                var parent = await _context.JobExecutions
                    .Include(j => j.ChildJobs)
                    .Include(j => j.Connection).ThenInclude(c => c.Owner)
                    .Include(j => j.Product).ThenInclude(p => p.Owner)
                    .AsSplitQuery()
                    .FirstOrDefaultAsync(j => j.Id == current.ParentJobId!.Value);
                if (parent == null) break;
                current = parent;
                depth++;
            }
            return current;
        }

        private async Task<List<JobExecution>> QueryLastRunsForGroupAsync(JobExecution root)
        {
            var allowedJobTypes = new[]
            {
                JobType.MetadataExtraction,
                JobType.ProductDiscovery,
                JobType.DashboardRefresh,
                JobType.GlossaryGeneration,
                JobType.QualityRuleGeneration
            };

            if (root.ProductId.HasValue && IsProductPipelineJobType(root.JobType))
            {
                // Inline job-type filter (EF cannot translate IsProductPipelineJobType to SQL).
                return await _context.JobExecutions
                    .Include(j => j.ChildJobs)
                    .Where(j => j.ParentJobId == null
                                && j.ProductId == root.ProductId
                                && (j.JobType == JobType.ProductDiscovery
                                    || j.JobType == JobType.GlossaryGeneration)
                                && allowedJobTypes.Contains(j.JobType))
                    .OrderByDescending(j => j.CreatedAt)
                    .Take(5)
                    .AsSplitQuery()
                    .ToListAsync();
            }

            var nt = NormalizeTableIdForQuery(root.TableId);
            var ntWithoutPrefix = nt.StartsWith("Table/", StringComparison.Ordinal) && nt.Length > "Table/".Length
                ? nt.Substring("Table/".Length)
                : nt;

            return await _context.JobExecutions
                .Include(j => j.ChildJobs)
                .Where(j => j.ParentJobId == null
                            && j.ConnectionId == root.ConnectionId
                            && j.ProductId == root.ProductId
                            && (j.BoardId ?? "") == (root.BoardId ?? "")
                            && (nt == ""
                                ? j.TableId == null || j.TableId == ""
                                : j.TableId == nt || j.TableId == ntWithoutPrefix)
                            && j.JobType == root.JobType
                            && allowedJobTypes.Contains(j.JobType))
                .OrderByDescending(j => j.CreatedAt)
                .Take(5)
                .AsSplitQuery()
                .ToListAsync();
        }

        private async Task<RepositoryBase?> BuildRepositoryEntityForJobAsync(string? tableIdRaw, ConnectionDB? conn)
        {
            if (string.IsNullOrEmpty(tableIdRaw)) return null;
            var key = StripTablePrefix(tableIdRaw);
            var repo = await _repositoryService.GetRepositoryLightAsync("Table/" + key);
            if (repo == null) return null;
            repo.Definitions = null;
            if (conn != null)
                repo.Platform = GetPlatformProfile(conn.PlatformName);
            return repo;
        }

        private RunDto MapToRunDto(JobExecution parent, string jobId, string contextFlag, List<JobExecution>? specificTasks = null)
        {
            var tasksToMap = specificTasks ?? parent.ChildJobs?.ToList() ?? new List<JobExecution>();
            if (!tasksToMap.Any())
                tasksToMap = new List<JobExecution> { parent };

            string runId = $"run-{parent.Id}";

            var runStatus = ResolveRunStatus(parent, tasksToMap);

            // A run spans its whole pipeline: from the first step that started to the last one that finished,
            // not just the parent extraction step. While steps are still queued/running it has no finish time.
            var runStarted = tasksToMap.Append(parent).Where(t => t.StartedAt != null).Select(t => t.StartedAt).Min() ?? parent.StartedAt;
            var runFinished = runStatus is JobStatus.Running or JobStatus.Queued
                ? null
                : tasksToMap.Append(parent).Where(t => t.FinishedAt != null).Select(t => t.FinishedAt).Max() ?? parent.FinishedAt;
            long? runDuration = runStarted != null && runFinished != null
                ? (long)(runFinished.Value - runStarted.Value).TotalMilliseconds
                : parent.DurationMs;

            return new RunDto
            {
                Id = runId,
                Job = jobId,
                Name = JobDescriptionGenerator.GenerateRunName(parent),
                Note = JobDescriptionGenerator.GenerateRunNote(parent, tasksToMap),
                Status = JobDescriptionGenerator.MapStatus(runStatus),
                Created = parent.CreatedAt,
                Started = runStarted,
                Finished = runFinished,
                Duration = runDuration,
                Schedule = new Schedule { Cron = "0 2 * * *", Mode = "simple" },

                // Group each table's steps together, in pipeline order (raw JobName kept out of the UI).
                Tasks = tasksToMap
                    .OrderBy(t => t.JobType == JobType.MetadataExtraction ? 0 : 1)
                    .ThenBy(t => t.JobName == null ? "" : t.JobName[(t.JobName.LastIndexOf(" for table ", StringComparison.Ordinal) + 1)..], StringComparer.OrdinalIgnoreCase)
                    .ThenBy(t => JobDescriptionGenerator.StepOrder(t.JobType))
                    .Select(t => new TaskDto
                {
                    Id = t.Id.ToString(),
                    Job = jobId,
                    Run = runId,
                    Name = JobDescriptionGenerator.GenerateTaskName(t, t.TableId),
                    Target = JobDescriptionGenerator.Target(t),
                    Step = JobDescriptionGenerator.Step(t.JobType),
                    Reason = t.Status == JobStatus.Failed ? JobDescriptionGenerator.ExplainError(t.Error)
                        : JobDescriptionGenerator.IsWarning(t) ? t.Error // finished with a warning: show the real text
                        : null,
                    Note = JobDescriptionGenerator.GenerateTaskNote(t),
                    Status = JobDescriptionGenerator.MapStatus(t.Status),
                    Created = t.CreatedAt,
                    Started = t.StartedAt,
                    Finished = t.FinishedAt,
                    Duration = t.DurationMs,

                    Type = JobDescriptionGenerator.MapToTaskType(t.JobType),
                    Flag = contextFlag,

                    Logs = !string.IsNullOrEmpty(t.Error)
                        ? new List<TaskLog> { new TaskLog { Time = t.FinishedAt ?? DateTime.UtcNow, Message = t.Error, Event = JobDescriptionGenerator.IsWarning(t) ? "WARNING" : "ERROR" } }
                        : new List<TaskLog>()
                }).ToList()
            };
        }

        /// <summary>
        /// Derives the effective run status from child tasks when present, so a run whose parent
        /// finished extraction still shows Running/Failed while its enrichment tasks are in progress.
        /// </summary>
        private static JobStatus ResolveRunStatus(JobExecution parent, List<JobExecution> tasks)
        {
            var children = tasks.Where(t => t.Id != parent.Id).ToList();
            if (children.Count == 0) return parent.Status;

            if (children.Any(c => c.Status == JobStatus.Running || c.Status == JobStatus.Queued))
                return JobStatus.Running;
            if (children.Any(c => c.Status == JobStatus.Failed))
                return JobStatus.Failed;
            return JobStatus.Succeeded;
        }

        [HttpGet("{id:long}/permissions")]
        public async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> ListJobGrants(long id) =>
            await ResourceGrantHttpResponses.List(_grantService, ResourceGrantKinds.Job, id.ToString(), User);

        [HttpPost("{id:long}/permissions")]
        public async Task<ActionResult<ResourceGrantDto>> CreateJobGrant(long id, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Create(_grantService, ResourceGrantKinds.Job, id.ToString(), payload, User, nameof(ListJobGrants), new { id });

        [HttpPut("{id:long}/permissions/{grantId:guid}")]
        public async Task<ActionResult<ResourceGrantDto>> UpdateJobGrant(long id, Guid grantId, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Update(_grantService, ResourceGrantKinds.Job, id.ToString(), grantId, payload, User);

        [HttpDelete("{id:long}/permissions/{grantId:guid}")]
        public async Task<IActionResult> DeleteJobGrant(long id, Guid grantId) =>
            await ResourceGrantHttpResponses.Delete(_grantService, ResourceGrantKinds.Job, id.ToString(), grantId, User);

        private ConnectionLight MapConnectionDbToLight(ConnectionDB db)
        {
            return new ConnectionLight
            {
                Id = db.Id,
                Name = db.Name,
                Status = db.Status,
                Note = db.Note,
                Platform = GetPlatformProfile(db.PlatformName)
            };
        }

        private PlatformProfile GetPlatformProfile(string platformKey)
        {
            // Assuming PlatformProvider is available as a static helper or injected service
            // If static:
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
    }
}
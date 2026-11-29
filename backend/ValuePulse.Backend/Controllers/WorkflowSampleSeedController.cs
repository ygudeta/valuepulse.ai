using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service.Jobs;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Dev/test endpoints: workflow sample seed and DQ profile seed (Hangfire, non-blocking).
/// </summary>
[Route("test")]
[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
public class WorkflowSampleSeedController : ControllerBase
{
    private readonly IBackgroundJobClient _backgroundJobClient;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _config;
    private readonly AppDbContext _context;
    private readonly ArangoGraphService _graphService;

    public WorkflowSampleSeedController(
        IBackgroundJobClient backgroundJobClient,
        IWebHostEnvironment env,
        IConfiguration config,
        AppDbContext context,
        ArangoGraphService graphService)
    {
        _backgroundJobClient = backgroundJobClient;
        _env = env;
        _config = config;
        _context = context;
        _graphService = graphService;
    }

    /// <summary>Queues workflow sample seed; returns Hangfire job id.</summary>
    [HttpPost("workflow-sample-seed")]
    public IActionResult PostWorkflowSampleSeed()
    {
        if (!IsSeedAllowed())
            return NotFound();

        var hangfireJobId = _backgroundJobClient.Enqueue<WorkflowSampleSeedService>(s => s.RunSeedAsync());
        return Accepted(new { hangfireJobId });
    }

    /// <summary>Queues DQ profile creation for asset product repositories missing profile runs.</summary>
    [HttpPost("dq-profiles")]
    public IActionResult PostDqProfiles()
    {
        if (!IsSeedAllowed())
            return NotFound();

        var hangfireJobId = _backgroundJobClient.Enqueue<DQProfileSeedService>(s => s.RunSeedAsync());
        return Accepted(new { hangfireJobId });
    }

    /// <summary>Queues KPI generation for asset-kit products (per <c>RepositoryId</c>); skips tables that already have KPIs when configured.</summary>
    [HttpPost("kpi-regeneration-seed")]
    public IActionResult PostKpiRegenerationSeed()
    {
        if (!IsSeedAllowed())
            return NotFound();

        var hangfireJobId = _backgroundJobClient.Enqueue<KpiRegenerationSeedService>(s => s.RunForAssetProductsAsync());
        return Accepted(new { hangfireJobId });
    }

    /// <summary>One-off: set auth.method userpass + label from enums for rows still using legacy "basic". Credentials unchanged.</summary>
    [HttpPost("migrate-connection-auth-basic-to-userpass")]
    public async Task<IActionResult> PostMigrateConnectionAuthBasicToUserpass(CancellationToken cancellationToken)
    {
        if (!IsSeedAllowed())
            return NotFound();

        var userpassLabel = AuthMethodProvider.CreateAuthMethods()
            .Find(m => string.Equals(m.Method, "userpass", StringComparison.OrdinalIgnoreCase))
            ?.Label ?? "Username & Password";

        var connections = await _context.Connections.ToListAsync(cancellationToken);
        var updatedIds = new List<long>();
        foreach (var c in connections)
        {
            if (c.Auth == null) continue;
            if (!string.Equals(c.Auth.Method, "basic", StringComparison.OrdinalIgnoreCase)) continue;

            c.Auth = new ConnectionFullAuth
            {
                Method = "userpass",
                Label = userpassLabel,
                Credentials = c.Auth.Credentials
            };
            updatedIds.Add(c.Id);
        }

        if (updatedIds.Count > 0)
            await _context.SaveChangesAsync(cancellationToken);

        return Ok(new { updated = updatedIds.Count, skipped = connections.Count - updatedIds.Count, ids = updatedIds });
    }

    /// <summary>One-off (Development): set the caller's companyId on Arango Board documents missing it.</summary>
    [HttpPost("seed-boards-company-id")]
    public async Task<IActionResult> PostSeedBoardsCompanyId()
    {
        if (!IsSeedAllowed())
            return NotFound();
        if (!long.TryParse(User.FindFirst("company_id")?.Value, out var companyId))
            return Forbid();

        var updated = await _graphService.SeedBoardCompanyIdAsync(companyId);
        return Ok(new { updated, companyId });
    }

    /// <summary>
    /// Seeds and one-off migrations run only on a Development machine and only for someone who administers roles.
    /// Everywhere else these endpoints don't exist (404); there is no configuration switch to turn them on.
    /// </summary>
    private bool IsSeedAllowed() =>
        _env.IsDevelopment()
        && User.Identity?.IsAuthenticated == true
        && ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "roles", "roleUpdate");
}

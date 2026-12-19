using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>DecisionIQ: optimisation scenarios (LP/MIP, HiGHS) on a product's certified ontology.</summary>
[ApiController]
[Authorize]
public sealed class DecisionIqController : ControllerBase
{
    private readonly DecisionIqService _service;
    private readonly IResourceAccessEvaluator _access;

    public DecisionIqController(DecisionIqService service, IResourceAccessEvaluator access)
    {
        _service = service;
        _access = access;
    }

    /// <summary>360 products the caller can open, with ontology certification and scenario counts (DecisionIQ page).</summary>
    [HttpGet("/decisioniq/products")]
    public async Task<IActionResult> Products(CancellationToken ct) =>
        Ok(await _service.GetOverviewAsync(id => _access.HasProductPermissionAsync(id, "productOntologyRead", User, ct), ct));

    /// <summary>Every scenario on products the caller can read, newest first (DecisionIQ home list / grid).</summary>
    [HttpGet("/decisioniq/scenarios")]
    public async Task<IActionResult> Scenarios(CancellationToken ct) =>
        Ok(await _service.ListScenariosAsync(id => _access.HasProductPermissionAsync(id, "productOntologyRead", User, ct), ct,
            _ => Task.FromResult(ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "roles", "rolePermissionUpdate"))));

    /// <summary>Every run of the scenarios the caller can open, newest first; status = succeeded | failed | running.</summary>
    [HttpGet("/decisioniq/runs")]
    public async Task<IActionResult> Runs([FromQuery] string? status, [FromQuery] string? scenario, [FromQuery] bool mine, [FromQuery] string? q,
        [FromQuery] int limit = 200, CancellationToken ct = default) =>
        Ok(await _service.ListRunsAsync(id => _access.HasProductPermissionAsync(id, "productOntologyRead", User, ct),
            _ => Task.FromResult(ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "roles", "rolePermissionUpdate")),
            status, scenario, mine, q, limit, ct));

    /// <summary>Templates (with bindings suggested from the ontology), the ontology's entities and columns, saved scenarios.</summary>
    [HttpGet("/products/{id:long}/decisioniq")]
    public Task<IActionResult> Workspace(long id, [FromServices] ValuePulse.Backend.Repository.AppDbContext db,
        [FromServices] ValuePulse.Backend.API.Services.Auth.ICurrentUserContext me, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () =>
        {
            var ws = await _service.GetWorkspaceAsync(id, ct, await ManagerAsync(id, ct));
            ws.OthersCanCertify = await ValuePulse.Backend.API.Service.OssieSemanticsService.AnotherCertifierExistsAsync(db, me.CompanyId, me.UserId, ct);
            ws.CanDescribe = await _access.HasProductPermissionAsync(id, "productQuery", User, ct) && await _access.HasProductPermissionAsync(id, "productUpdate", User, ct);
            return Ok(ws);
        });

    /// <summary>
    /// Describe a decision in plain words: proposes a draft scenario (closest existing template, bindings, objective, the
    /// decision rules that apply) and a review list of every part of the request. Saves nothing and runs nothing.
    /// Needs the right to create scenarios plus manage rights on the data product.
    /// </summary>
    [HttpPost("/products/{id:long}/decisioniq/describe")]
    public async Task<IActionResult> Describe(long id, [FromBody] DescribeRequest request, CancellationToken ct)
    {
        // built from the request's services (no startup registration needed for this one scoped helper)
        var describer = ActivatorUtilities.CreateInstance<DecisionIqDescriber>(HttpContext.RequestServices);
        if (!await _access.HasProductPermissionAsync(id, "productUpdate", User, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Describing a scenario in words needs manage rights on this data product." });
        return await Guard(id, "productQuery", async () =>
            Ok(await describer.ProposeAsync(id, request ?? new DescribeRequest(), pid => _access.HasProductPermissionAsync(pid, "productQuery", User, ct), ct)));
    }

    [HttpGet("/products/{id:long}/decisioniq/scenarios/{key}")]
    public Task<IActionResult> Scenario(long id, string key, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () =>
        {
            var (_, level) = await _service.RequireAsync(id, key, ScenarioAccess.View, await ManagerAsync(id, ct), ct);
            var detail = await _service.GetScenarioAsync(id, key, ct);
            detail.MyAccess = level;
            return Ok(detail);
        });

    [HttpPost("/products/{id:long}/decisioniq/scenarios")]
    public Task<IActionResult> Create(long id, [FromBody] ScenarioSaveRequest request, CancellationToken ct) =>
        Guard(id, "productQuery", async () => Ok(await _service.SaveScenarioAsync(id, null, request, ct)));

    [HttpPut("/products/{id:long}/decisioniq/scenarios/{key}")]
    public Task<IActionResult> Update(long id, string key, [FromBody] ScenarioSaveRequest request, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            await _service.RequireAsync(id, key, ScenarioAccess.Run, await ManagerAsync(id, ct), ct);
            return Ok(await _service.SaveScenarioAsync(id, key, request, ct));
        });

    [HttpDelete("/products/{id:long}/decisioniq/scenarios/{key}")]
    public Task<IActionResult> Delete(long id, string key, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            await _service.RequireAsync(id, key, ScenarioAccess.Owner, await ManagerAsync(id, ct), ct);
            await _service.DeleteScenarioAsync(id, key, ct);
            return NoContent();
        });

    /// <summary>Reads the bound data from its sources, solves, and stores the run (synchronous; the solve has a time limit).</summary>
    [HttpPost("/products/{id:long}/decisioniq/scenarios/{key}/run")]
    public Task<IActionResult> Run(long id, string key, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            await _service.RequireAsync(id, key, ScenarioAccess.Run, await ManagerAsync(id, ct), ct);
            return Ok(await _service.RunAsync(id, key, ct));
        });

    /// <summary>Adds the scenario's bound columns that aren't ontology properties yet to the ontology (removes certification).</summary>
    [HttpPost("/products/{id:long}/decisioniq/scenarios/{key}/promote")]
    public Task<IActionResult> Promote(long id, string key, [FromServices] ValuePulse.Backend.API.Service.OntologyEditService edits, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _service.PromoteColumnsAsync(id, key, edits, ct)));

    [HttpGet("/products/{id:long}/decisioniq/runs/{runKey}")]
    public Task<IActionResult> GetRun(long id, string runKey, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () =>
        {
            var run = await _service.GetRunAsync(id, runKey, ct);
            await _service.RequireAsync(id, run.ScenarioKey, ScenarioAccess.View, await ManagerAsync(id, ct), ct);
            return Ok(run);
        });

    // ---- explain the plan: what moves the result, trade-off curve, why no plan exists
    // Built from the request's services (no startup registration needed for this one scoped helper), like Describe.

    private DecisionIqExplainService Explain() => ActivatorUtilities.CreateInstance<DecisionIqExplainService>(HttpContext.RequestServices);

    /// <summary>The numeric limits of the run's scenario a job can move, the goals a trade-off can use, and what could conflict.</summary>
    [HttpGet("/products/{id:long}/decisioniq/runs/{runKey}/explain/limits")]
    public Task<IActionResult> ExplainLimits(long id, string runKey, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () =>
        {
            await RequireRunViewAsync(id, runKey, ct);
            return Ok(await Explain().GetLimitsAsync(id, runKey, ct));
        });

    /// <summary>Explain jobs started from this run, newest first.</summary>
    [HttpGet("/products/{id:long}/decisioniq/runs/{runKey}/explain/jobs")]
    public Task<IActionResult> ExplainJobs(long id, string runKey, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () =>
        {
            await RequireRunViewAsync(id, runKey, ct);
            return Ok(await Explain().ListJobsAsync(id, runKey, ct));
        });

    /// <summary>Starts an explain job (capped by runs and seconds, cancellable). Needs the right to run the scenario.</summary>
    [HttpPost("/products/{id:long}/decisioniq/runs/{runKey}/explain/jobs")]
    public Task<IActionResult> StartExplain(long id, string runKey, [FromBody] ExplainStartRequest request, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            await RequireRunAsync(id, runKey, ct);
            return Ok(await Explain().StartAsync(id, runKey, request ?? new ExplainStartRequest(), User, ct));
        });

    [HttpGet("/products/{id:long}/decisioniq/explain/jobs/{jobKey}")]
    public Task<IActionResult> ExplainJob(long id, string jobKey, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () =>
        {
            var job = await Explain().GetJobAsync(id, jobKey, ct);
            await _service.RequireAsync(id, job.ScenarioKey, ScenarioAccess.View, await ManagerAsync(id, ct), ct);
            return Ok(job);
        });

    /// <summary>No further solver run starts; the run in progress finishes and the partial result is kept (approximate).</summary>
    [HttpPost("/products/{id:long}/decisioniq/explain/jobs/{jobKey}/cancel")]
    public Task<IActionResult> CancelExplain(long id, string jobKey, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            var explain = Explain();
            var job = await explain.GetJobAsync(id, jobKey, ct);
            await _service.RequireAsync(id, job.ScenarioKey, ScenarioAccess.Run, await ManagerAsync(id, ct), ct);
            return Ok(await explain.CancelAsync(id, jobKey, ct));
        });

    /// <summary>"Save as scenario" on a trade-off plan: a new scenario with that plan, solved once. The original stays as it is.</summary>
    [HttpPost("/products/{id:long}/decisioniq/explain/jobs/{jobKey}/points/{index:int}/save")]
    public Task<IActionResult> SaveTradePoint(long id, string jobKey, int index, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            var explain = Explain();
            var job = await explain.GetJobAsync(id, jobKey, ct);
            await _service.RequireAsync(id, job.ScenarioKey, ScenarioAccess.Run, await ManagerAsync(id, ct), ct);
            return Ok(await explain.SavePointAsync(id, jobKey, index, ct));
        });

    /// <summary>"Try this": a copy of the scenario with one suggested relaxation applied, solved. The original is only read.</summary>
    [HttpPost("/products/{id:long}/decisioniq/explain/jobs/{jobKey}/relaxations/{index:int}/try")]
    public Task<IActionResult> TryRelaxation(long id, string jobKey, int index, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            var explain = Explain();
            var job = await explain.GetJobAsync(id, jobKey, ct);
            await _service.RequireAsync(id, job.ScenarioKey, ScenarioAccess.Run, await ManagerAsync(id, ct), ct);
            return Ok(await explain.TryRelaxationAsync(id, jobKey, index, ct));
        });

    private async Task RequireRunViewAsync(long productId, string runKey, CancellationToken ct)
    {
        var run = await _service.GetRunAsync(productId, runKey, ct);
        await _service.RequireAsync(productId, run.ScenarioKey, ScenarioAccess.View, await ManagerAsync(productId, ct), ct);
    }

    /// <summary>What publishing a run's plan to its source would do: target, columns, statement (nothing runs).</summary>
    [HttpPost("/products/{id:long}/decisioniq/runs/{runKey}/publish/preview")]
    public Task<IActionResult> PublishPreview(long id, string runKey, [FromBody] PublishRequest request, [FromServices] DecisionIqPublisher publisher, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            await RequireRunAsync(id, runKey, ct);
            return Ok(await publisher.PreviewAsync(id, runKey, request, ct));
        });

    /// <summary>
    /// Writes one result table of a run (the roster, the crew plan…) to the source system as rows of a plan table, stamped
    /// with run, scenario, objective, publisher and time. Needs Repository Write Back on the source table.
    /// </summary>
    [HttpPost("/products/{id:long}/decisioniq/runs/{runKey}/publish")]
    public Task<IActionResult> Publish(long id, string runKey, [FromBody] PublishRequest request, [FromServices] DecisionIqPublisher publisher,
        [FromServices] ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard tables, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            await RequireRunAsync(id, runKey, ct);
            return Ok(await publisher.PublishAsync(id, runKey, request, key => tables.DenyReasonAsync(key, "repositoryWriteBack", User, ct), ct));
        });

    /// <summary>The model a run solved, as a file: format=lp (readable algebra) or mps (for Gurobi, CPLEX, CBC…).</summary>
    [HttpGet("/products/{id:long}/decisioniq/runs/{runKey}/model")]
    public Task<IActionResult> RunModel(long id, string runKey, [FromQuery] string format, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () =>
        {
            var run = await _service.GetRunAsync(id, runKey, ct);
            await _service.RequireAsync(id, run.ScenarioKey, ScenarioAccess.View, await ManagerAsync(id, ct), ct);
            var (text, name) = await _service.GetModelFileAsync(id, runKey, (format ?? "lp").ToLowerInvariant(), ct);
            return File(System.Text.Encoding.UTF8.GetBytes(text), "text/plain; charset=utf-8", name);
        });

    /// <summary>Solvers the DecisionIQ service can run, the Gurobi licence on file (never its secret) and the cuOpt server.</summary>
    [HttpGet("/decisioniq/solvers")]
    public async Task<IActionResult> Solvers([FromServices] DecisionIqSolvers solvers, CancellationToken ct) =>
        Ok(await solvers.GetAsync(CanManageSolvers(), ct));

    /// <summary>Upload or remove the company's Gurobi licence, set the cuOpt server (company admins).</summary>
    [HttpPut("/decisioniq/solvers")]
    public async Task<IActionResult> SaveSolvers([FromBody] SolverSettingsRequest request, [FromServices] DecisionIqSolvers solvers,
        [FromServices] ValuePulse.Backend.Repository.AppDbContext db, [FromServices] ValuePulse.Backend.API.Services.Auth.ICurrentUserContext me, CancellationToken ct)
    {
        if (!CanManageSolvers()) return StatusCode(StatusCodes.Status403Forbidden, new { message = "Only company admins can change solver licences and servers." });
        try
        {
            var who = db.Users.Where(u => u.Id == me.UserId).Select(u => u.Name).FirstOrDefault();
            return Ok(await solvers.SaveAsync(request, who, ct));
        }
        catch (DecisionIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    private bool CanManageSolvers() =>
        ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "company", "companyUpdate")
        || ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "roles", "rolePermissionUpdate");

    /// <summary>The Python that builds a template's model.</summary>
    [HttpGet("/decisioniq/templates/{templateId}/source")]
    public async Task<IActionResult> TemplateSource(string templateId, CancellationToken ct)
    {
        try { return Ok(await _service.GetTemplateSourceAsync(templateId, ct)); }
        catch (DecisionIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    /// <summary>Who the scenario is shared with: owner, people (view / run), and what everyone with product access may do.</summary>
    [HttpGet("/products/{id:long}/decisioniq/scenarios/{key}/share")]
    public Task<IActionResult> GetShare(long id, string key, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _service.GetShareAsync(id, key, await ManagerAsync(id, ct), ct)));

    /// <summary>Owner (or a manager of the data product) sets who can view or run the scenario. Product permissions still apply.</summary>
    [HttpPut("/products/{id:long}/decisioniq/scenarios/{key}/share")]
    public Task<IActionResult> SaveShare(long id, string key, [FromBody] ScenarioShareRequest request, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _service.SaveShareAsync(id, key, request, await ManagerAsync(id, ct), ct)));

    /// <summary>
    /// Owner rights on every scenario: company access admins (who can change role permissions). Product permissions are
    /// not enough: roles such as Member often hold every product permission, which would make everyone an owner.
    /// </summary>
    private Task<bool> ManagerAsync(long productId, CancellationToken ct) =>
        Task.FromResult(ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "roles", "rolePermissionUpdate"));

    private async Task RequireRunAsync(long productId, string runKey, CancellationToken ct)
    {
        var run = await _service.GetRunAsync(productId, runKey, ct);
        await _service.RequireAsync(productId, run.ScenarioKey, ScenarioAccess.Run, await ManagerAsync(productId, ct), ct);
    }

    private async Task<IActionResult> Guard(long productId, string permission, Func<Task<IActionResult>> action)
    {
        if (!await _access.HasProductPermissionAsync(productId, permission, User))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
        try
        {
            return await action();
        }
        catch (DecisionIqException ex)
        {
            return StatusCode(ex.Status, new { message = ex.Message });
        }
    }
}

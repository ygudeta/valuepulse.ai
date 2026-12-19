using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Agents;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// The Practice tab of an agent's page: sample requests with expected checks, and runs. For the agent's owner and for people
/// who manage roles (roleUpdate); an agent's own token never reaches these routes.
/// </summary>
[ApiController]
[Route("access/agent-triggers/{id:long}/practice")]
[AgentExceptionFilter]
public sealed class AgentPracticeController : ControllerBase
{
    public sealed record CasePayload(string? Name, string? Request, List<PracticeCheck>? Checks);

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    private readonly AgentPracticeService _practice;

    public AgentPracticeController(AppDbContext db, ICurrentUserContext current, AgentPracticeService practice)
    {
        _db = db;
        _current = current;
        _practice = practice;
    }

    private async Task RequireAsync(long id, CancellationToken ct)
    {
        if (User.FindFirst("principal_type")?.Value == "service") throw new AgentException(403, "Practice runs are managed by people, not by the agent.");
        var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == id && p.CompanyId == _current.CompanyId, ct);
        var manages = DirectoryGuard.Has(User, "roles", "roleUpdate");
        if (!manages && (sp == null || sp.OwnerUserId != _current.UserId)) throw new AgentException(403, "You don't have access to this agent.");
        if (sp == null) throw new AgentException(404, "Integration not found.");
    }

    private static object Case(Models.DB.AgentPracticeCaseDb c) => new { id = c.Id, name = c.Name, request = c.Request, checks = AgentPracticeChecks.Read(c.ChecksJson) };

    [HttpGet]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        await RequireAsync(id, ct);
        var cases = await _db.AgentPracticeCases.AsNoTracking().Where(c => c.CompanyId == _current.CompanyId && c.AgentId == id).OrderBy(c => c.Id).ToListAsync(ct);
        var runs = await _practice.RunsAsync(_current.CompanyId, id, ct);
        var latest = runs.Count == 0 ? null : await _practice.RunAsync(_current.CompanyId, id, runs[0].Id, ct);
        if (latest != null) runs = await _practice.RunsAsync(_current.CompanyId, id, ct); // the refresh may have settled cases
        return Ok(new
        {
            cases = cases.Select(Case), runs, latest,
            limits = new { cases = AgentPracticeService.MaxCases, checks = AgentPracticeChecks.MaxChecks, text = AgentPracticeChecks.MaxText, runs = AgentPracticeService.MaxRuns },
        });
    }

    [HttpPost("cases")]
    public async Task<IActionResult> Create(long id, [FromBody] CasePayload p, CancellationToken ct)
    {
        await RequireAsync(id, ct);
        var c = await _practice.SaveCaseAsync(_current.CompanyId, id, _current.UserId, null, new(p.Name, p.Request, p.Checks), ct);
        return Ok(Case(c));
    }

    [HttpPut("cases/{caseId:long}")]
    public async Task<IActionResult> Update(long id, long caseId, [FromBody] CasePayload p, CancellationToken ct)
    {
        await RequireAsync(id, ct);
        return Ok(Case(await _practice.SaveCaseAsync(_current.CompanyId, id, _current.UserId, caseId, new(p.Name, p.Request, p.Checks), ct)));
    }

    [HttpDelete("cases/{caseId:long}")]
    public async Task<IActionResult> Delete(long id, long caseId, CancellationToken ct)
    {
        await RequireAsync(id, ct);
        await _practice.DeleteCaseAsync(_current.CompanyId, id, caseId, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("run")]
    public async Task<IActionResult> Run(long id, CancellationToken ct)
    {
        await RequireAsync(id, ct);
        var run = await _practice.StartAsync(_current.CompanyId, id, _current.UserId, ct);
        return Ok(await _practice.RunAsync(_current.CompanyId, id, run.Id, ct));
    }

    [HttpGet("runs/{runId:long}")]
    public async Task<IActionResult> RunDetail(long id, long runId, CancellationToken ct)
    {
        await RequireAsync(id, ct);
        return Ok(await _practice.RunAsync(_current.CompanyId, id, runId, ct) ?? throw new AgentException(404, "Run not found."));
    }
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Memory;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

public sealed class MemoryDecisionPayload { public bool Accept { get; set; } }
public sealed class MemoryRecallPayload { public string Task { get; set; } = ""; }

[Route("workiq/memory")]
[ApiController]
[WorkIqScope("workiqAccess")]
public class AgentMemoryController : ControllerBase
{
    private readonly AgentMemoryService _svc;
    private readonly ICurrentUserContext _user;
    private readonly AppDbContext _db;

    public AgentMemoryController(AgentMemoryService svc, ICurrentUserContext user, AppDbContext db) { _svc = svc; _user = user; _db = db; }

    private async Task<ActionResult> Run<T>(Func<MemoryCaller, Task<T>> f)
    {
        var me = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == _user.UserId);
        var agent = me != null && AgentRules.IsAgent(me);
        var caller = new MemoryCaller(_user.CompanyId, _user.UserId, agent, !agent && JwtScopeClaims.HasScope(User, "company", "companyUpdate"));
        try { return Ok(await f(caller)); }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpGet("agents")]
    public Task<ActionResult> Agents(CancellationToken ct) => Run(c => _svc.AgentsAsync(c, ct));

    [HttpGet]
    public Task<ActionResult> List([FromQuery] long? agentId, [FromQuery] string? q, [FromQuery] string? tag, [FromQuery] bool deleted, CancellationToken ct) =>
        Run(c => _svc.ListAsync(c, agentId, q, tag, deleted, ct));

    [HttpGet("reads")]
    public Task<ActionResult> Reads([FromQuery] long? agentId, CancellationToken ct) => Run(c => _svc.ReadsAsync(c, agentId, ct));

    [HttpGet("{id:long}")]
    public Task<ActionResult> Get(long id, CancellationToken ct) => Run(c => _svc.GetAsync(c, id, ct));

    [HttpPost]
    public Task<ActionResult> Create([FromBody] MemoryPayload p, CancellationToken ct) => Run(c => _svc.CreateAsync(c, p, ct));

    [HttpPut("{id:long}")]
    public Task<ActionResult> Update(long id, [FromBody] MemoryPayload p, CancellationToken ct) => Run(c => _svc.UpdateAsync(c, id, p, ct));

    [HttpPost("{id:long}/suggestion")]
    public Task<ActionResult> Decide(long id, [FromBody] MemoryDecisionPayload p, CancellationToken ct) => Run(c => _svc.DecideAsync(c, id, p.Accept, ct));

    [HttpDelete("{id:long}")]
    public Task<ActionResult> Delete(long id, CancellationToken ct) => Run(async c => { await _svc.DeleteAsync(c, id, ct); return new { deleted = true }; });

    [HttpPost("{id:long}/restore")]
    public Task<ActionResult> Restore(long id, CancellationToken ct) => Run(c => _svc.RestoreAsync(c, id, ct));

    [HttpPost("{id:long}/confirm")]
    public Task<ActionResult> Confirm(long id, CancellationToken ct) => Run(c => _svc.ConfirmAsync(c, id, ct));

    [HttpPost("recall")]
    public Task<ActionResult> Recall([FromBody] MemoryRecallPayload p, CancellationToken ct) => Run(c => _svc.RecallAsync(c, p.Task, ct));
}

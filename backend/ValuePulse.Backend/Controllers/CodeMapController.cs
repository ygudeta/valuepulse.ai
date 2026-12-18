using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.CodeMaps;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

public sealed class CodeMapAccessPayload { public List<MapAccessEntry> Entries { get; set; } = new(); }

[Route("workiq/codemaps")]
[ApiController]
[WorkIqScope("workiqAccess")]
public class CodeMapController : ControllerBase
{
    private readonly CodeMapService _svc;
    private readonly ICurrentUserContext _user;
    private readonly AppDbContext _db;

    public CodeMapController(CodeMapService svc, ICurrentUserContext user, AppDbContext db) { _svc = svc; _user = user; _db = db; }

    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    /// <summary>Connecting and sharing a repository is for people; agents read the maps they were added to.</summary>
    private async Task PeopleOnlyAsync()
    {
        var me = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == _user.UserId);
        if (me == null || AgentRules.IsAgent(me)) throw new WorkIqException(403, "A person connects and shares repositories.");
    }

    [HttpGet]
    public Task<ActionResult> List(CancellationToken ct) => Run(() => _svc.ListAsync(_user.CompanyId, _user.UserId, ct));

    [HttpGet("{id:long}")]
    public Task<ActionResult> Get(long id, CancellationToken ct) => Run(() => _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpPost]
    public Task<ActionResult> Connect([FromBody] MapConnectPayload p, CancellationToken ct) =>
        Run(async () => { await PeopleOnlyAsync(); return await _svc.ConnectAsync(_user.CompanyId, _user.UserId, p, ct); });

    // the request may be dropped while a large repository is read: the refresh still finishes
    [HttpPost("{id:long}/refresh")]
    public Task<ActionResult> Refresh(long id) => Run(() => _svc.RefreshAsync(_user.CompanyId, _user.UserId, id, CancellationToken.None));

    [HttpGet("{id:long}/candidates")]
    public Task<ActionResult> Candidates(long id, [FromQuery] string? q, CancellationToken ct) => Run(async () =>
    {
        await PeopleOnlyAsync();
        return await _svc.CandidatesAsync(_user.CompanyId, _user.UserId, id, q, ct);
    });

    [HttpPut("{id:long}/access")]
    public Task<ActionResult> Access(long id, [FromBody] CodeMapAccessPayload p, CancellationToken ct) => Run(async () =>
    {
        await PeopleOnlyAsync();
        await _svc.SetAccessAsync(_user.CompanyId, _user.UserId, id, p.Entries, ct);
        return await _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct);
    });

    [HttpDelete("{id:long}")]
    public Task<ActionResult> Delete(long id, CancellationToken ct) => Run(async () =>
    {
        await PeopleOnlyAsync();
        await _svc.DeleteAsync(_user.CompanyId, _user.UserId, id, ct);
        return new { deleted = true };
    });

    [HttpGet("by-page/{wikiPageId:long}")]
    public Task<ActionResult> ByPage(long wikiPageId, CancellationToken ct) =>
        Run(async () => new { page = await _svc.ByWikiPageAsync(_user.CompanyId, _user.UserId, wikiPageId, ct) });

    [HttpGet("{id:long}/drawings/{pageId:long}")]
    public Task<ActionResult> Drawing(long id, long pageId, CancellationToken ct) => Run(() => _svc.DrawingAsync(_user.CompanyId, _user.UserId, id, pageId, ct));

    [HttpPost("pages/{pageId:long}/suggestion")]
    public Task<ActionResult> Decide(long pageId, [FromBody] MemoryDecisionPayload p, CancellationToken ct) =>
        Run(() => _svc.DecideAsync(_user.CompanyId, _user.UserId, pageId, p.Accept, ct));
}

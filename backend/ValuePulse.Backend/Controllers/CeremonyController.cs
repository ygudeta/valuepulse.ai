using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.API.Services.WorkTracker;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Agent ceremonies (stand-ups, design sessions, retros). People and agents use the same endpoints.</summary>
[Route("collab/ceremonies")]
[ApiController]
[CollabScope("collabAccess")]
public class CeremonyController(CeremonyService svc, ICurrentUserContext user) : ControllerBase
{
    private long C => user.CompanyId;
    private long U => user.UserId;
    private bool Bearer => Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    private async Task<ActionResult> Run(Func<Task<object>> f)
    {
        try { return Ok(await f()); }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (WorkTrackerException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    public sealed record TextBody(string? Text, long AgentId = 0);
    public sealed record ItemBody(string? Title, long OwnerId = 0, string? Status = null);
    public sealed record DecideBody(bool Accept, string? Text = null);
    public sealed record LessonBody(string? Verdict = null);

    [HttpGet] public Task<ActionResult> List(CancellationToken ct) => Run(() => svc.ListAsync(C, U, ct));
    [HttpGet("options")] public Task<ActionResult> Options(CancellationToken ct) => Run(() => svc.OptionsAsync(C, U, ct));
    [HttpPost] public Task<ActionResult> Schedule([FromBody] CeremonyInput input, CancellationToken ct) => Run(() => svc.ScheduleAsync(C, U, input, ct));
    [HttpGet("{id:long}")] public Task<ActionResult> Get(long id, CancellationToken ct) => Run(() => svc.GetAsync(C, U, id, ct));
    [HttpGet("{id:long}/notes")] public Task<ActionResult> Notes(long id, CancellationToken ct) => Run(() => svc.NotesAsync(C, U, id, ct));
    [HttpPost("{id:long}/join")] public Task<ActionResult> Join(long id, CancellationToken ct) => Run(() => svc.JoinAsync(C, U, id, ct));
    // a start runs the agents' turns: it goes on even if the browser leaves the page
    [HttpPost("{id:long}/start")] public Task<ActionResult> Start(long id) => Run(() => svc.StartAsync(C, U, id, CancellationToken.None));
    [HttpPost("{id:long}/end")] public Task<ActionResult> End(long id, CancellationToken ct) => Run(() => svc.EndAsync(C, U, id, ct));
    [HttpPost("{id:long}/stop-repeating")] public Task<ActionResult> StopRepeating(long id, CancellationToken ct) => Run(() => svc.StopRepeatingAsync(C, U, id, ct));
    [HttpPost("{id:long}/messages")] public Task<ActionResult> Post(long id, [FromBody] TextBody b, CancellationToken ct) => Run(() => svc.PostAsync(C, U, id, b.Text, ct));
    [HttpPost("{id:long}/ask")] public Task<ActionResult> Ask(long id, [FromBody] TextBody b, CancellationToken ct) => Run(() => svc.AskAsync(C, U, id, b.AgentId, b.Text, ct));
    [HttpPost("{id:long}/items")]
    public Task<ActionResult> AddItem(long id, [FromBody] ItemBody b, CancellationToken ct) => Run(() => svc.AddItemAsync(C, U, User, Bearer, id, b.Title, b.OwnerId, ct));
    [HttpPut("{id:long}/items/{itemId:long}")]
    public Task<ActionResult> SetItem(long id, long itemId, [FromBody] ItemBody b, CancellationToken ct) => Run(() => svc.SetItemStatusAsync(C, U, User, Bearer, id, itemId, b.Status, ct));
    [HttpPost("{id:long}/proposals/{proposalId:int}")]
    public Task<ActionResult> Decide(long id, int proposalId, [FromBody] DecideBody b, CancellationToken ct) => Run(() => svc.DecideAsync(C, U, id, proposalId, b.Accept, b.Text, ct));
    [HttpPost("{id:long}/lessons")] public Task<ActionResult> Propose(long id, [FromBody] TextBody b, CancellationToken ct) => Run(() => svc.ProposeLessonAsync(C, U, id, b.AgentId, b.Text, ct));
    [HttpPut("{id:long}/lessons/{lessonId:long}")]
    public Task<ActionResult> Verdict(long id, long lessonId, [FromBody] LessonBody b, CancellationToken ct) => Run(() => svc.LessonAsync(C, U, id, lessonId, b.Verdict, false, ct));
    [HttpDelete("{id:long}/lessons/{lessonId:long}")]
    public Task<ActionResult> Remove(long id, long lessonId, CancellationToken ct) => Run(() => svc.LessonAsync(C, U, id, lessonId, null, true, ct));
}

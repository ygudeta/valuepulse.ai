using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

public sealed record ApprovalMessagePayload(string? Text);
public sealed record ApprovalUsePayload(string? Action);
public sealed record ApprovalDelegatePayload(long UserId, string? Note);

/// <summary>
/// The approvals API (agents) and inbox (people). The rules are in <see cref="ApprovalService"/>. Data access and
/// ontology action requests are only listed here; they are decided by their own endpoints and rules.
/// </summary>
[ApiController]
[Route("api/approvals")]
public sealed class ApprovalsController : ControllerBase
{
    private readonly ApprovalService _svc;
    private readonly ICurrentUserContext _me;

    public ApprovalsController(ApprovalService svc, ICurrentUserContext me) { _svc = svc; _me = me; }

    private bool IsService => User.FindFirst("principal_type")?.Value is "service" or "support";
    private ApprovalCaller Caller => new(_me.UserId, _me.CompanyId, IsService, User);

    private async Task<IActionResult> Run(Func<Task<IActionResult>> f)
    {
        try { return await f(); }
        catch (ApprovalException ex) { return StatusCode(ex.Status, new { message = ex.Message, code = ex.Code }); }
    }

    [HttpPost]
    public Task<IActionResult> Create([FromBody] ApprovalInput input, CancellationToken ct) => Run(async () =>
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // practice mode: the ask is recorded on the timeline and nothing else. No approval row, no inbox item, no notification.
        if (IsService && HttpContext?.RequestServices.GetService<ValuePulse.Backend.Repository.AppDbContext>() is { } practiceDb
            && await ValuePulse.Backend.API.Services.Agents.PracticeMode.ActiveAsync(practiceDb, _me.UserId, ct) is long practiceEvent)
        {
            if (HttpContext.RequestServices.GetService<ValuePulse.Backend.API.Services.Agents.AgentRunRecorder>() is { } practiceRecorder)
                await practiceRecorder.RecordAsync(_me.CompanyId, _me.UserId, new ValuePulse.Backend.API.Services.Agents.AgentStep("approval",
                    Tool: "request_approval", DurationMs: (int)clock.ElapsedMilliseconds), practiceEvent);
            return StatusCode(201, new { id = 0, status = "pending", practice = true, message = "Practice mode: this was recorded on the run timeline. No approval was created and nobody was notified." });
        }
        var (id, created) = await _svc.CreateAsync(Caller, input, ct);
        // an approval the agent asked for is a step of the event it is working on (who answered is read from the request later)
        if (created && IsService && HttpContext?.RequestServices.GetService<ValuePulse.Backend.API.Services.Agents.AgentRunRecorder>() is { } recorder)
            await recorder.RecordAsync(_me.CompanyId, _me.UserId, new ValuePulse.Backend.API.Services.Agents.AgentStep("approval",
                Tool: "request_approval", TargetKind: "approval", TargetId: id.ToString(), DurationMs: (int)clock.ElapsedMilliseconds));
        var view = await _svc.GetAsync(Caller, id, 0, ct);
        return StatusCode(created ? 201 : 200, view);
    });

    [HttpGet("{id:long}")]
    public Task<IActionResult> Get(long id, [FromQuery] int wait, CancellationToken ct) => Run(async () => Ok(await _svc.GetAsync(Caller, id, Math.Clamp(wait, 0, 30), ct)));

    /// <summary>Everything the person can see: agent requests, plus data access and action requests they may decide.</summary>
    [HttpGet]
    public Task<IActionResult> Inbox([FromServices] DataAccessRequests data, [FromServices] OntologyActionService actions,
        [FromServices] IResourceAccessEvaluator access, CancellationToken ct) => Run(async () =>
    {
        var items = await _svc.ListAsync(Caller, ct);
        var warnings = new List<string>();
        var dataItems = new List<AccessRequestDto>();
        var actionItems = new List<OntologyActionRunDoc>();
        try { dataItems = (await data.ListAsync(User, "pending", false, ct)).Where(r => r.CanDecide).ToList(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { warnings.Add("Data access requests couldn't be loaded."); }
        var mayDecide = _svc.ActionDecider(Caller, pid => access.HasProductPermissionAsync(pid, "productUpdate", User, ct));
        try { actionItems = await ActionInbox.DecidableAsync(await actions.PendingAsync(ct), _me.UserId, mayDecide); }
        catch (Exception ex) when (ex is not OperationCanceledException) { warnings.Add("Action requests couldn't be loaded."); }
        // not "data": the web client takes a top-level "data" property to be the whole answer
        return Ok(new { items, dataAccess = dataItems, actions = actionItems, warnings });
    });

    [HttpGet("{id:long}/delegates")]
    public Task<IActionResult> Delegates(long id, CancellationToken ct) => Run(async () => Ok(await _svc.DelegatesAsync(Caller, id, ct)));

    [HttpPost("{id:long}/delegate")]
    public Task<IActionResult> Delegate(long id, [FromBody] ApprovalDelegatePayload p, CancellationToken ct) =>
        Run(async () => { await _svc.DelegateAsync(Caller, id, p.UserId, p.Note, ct); return Ok(new { delegated = true }); });

    [HttpPost("{id:long}/evidence/{index:int}/open")]
    public Task<IActionResult> OpenEvidence(long id, int index, CancellationToken ct) =>
        Run(async () => Ok(new { url = await _svc.OpenEvidenceAsync(Caller, id, index, ct) }));

    [HttpPost("{id:long}/approve")]
    public Task<IActionResult> Approve(long id, [FromBody] DecisionInput p, CancellationToken ct) =>
        Run(async () => { await _svc.DecideAsync(Caller, id, true, p, ct); return Ok(new { status = "approved" }); });

    [HttpPost("{id:long}/reject")]
    public Task<IActionResult> Reject(long id, [FromBody] DecisionInput p, CancellationToken ct) =>
        Run(async () => { await _svc.DecideAsync(Caller, id, false, p, ct); return Ok(new { status = "rejected" }); });

    [HttpPost("{id:long}/messages")]
    public Task<IActionResult> Message(long id, [FromBody] ApprovalMessagePayload p, CancellationToken ct) =>
        Run(async () => { await _svc.MessageAsync(Caller, id, p.Text, ct); return Ok(new { sent = true }); });

    [HttpPost("{id:long}/use")]
    public Task<IActionResult> Use(long id, [FromBody] ApprovalUsePayload p, CancellationToken ct) =>
        Run(async () => { await _svc.UseAsync(Caller, id, p.Action, ct); return Ok(new { used = true }); });

    [HttpPost("{id:long}/withdraw")]
    public Task<IActionResult> Withdraw(long id, CancellationToken ct) =>
        Run(async () => { await _svc.WithdrawAsync(Caller, id, ct); return Ok(new { status = "withdrawn" }); });
}

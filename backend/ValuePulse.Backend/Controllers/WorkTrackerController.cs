using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.WorkTracker;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// A body or query that can't be read gets the same { message } answer as every other refusal. It names the fields, not
/// the parser's error. Runs before the built-in model state answer.
/// </summary>
public sealed class WorkTrackerBadRequestAttribute : ActionFilterAttribute
{
    public WorkTrackerBadRequestAttribute() => Order = -3000;

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (context.ModelState.IsValid) return;
        // the body parameter's own name ("input") means nothing to the caller
        var bodies = context.ActionDescriptor.Parameters?.Where(p => p.BindingInfo?.BindingSource == BindingSource.Body).Select(p => p.Name).ToHashSet() ?? new();
        var fields = context.ModelState.Where(f => f.Value?.Errors.Count > 0).Select(f => f.Key.TrimStart('$', '.'))
            .Where(f => f.Length > 0 && !bodies.Contains(f)).ToList();
        var message = "The request couldn't be read." + (fields.Count == 0 ? "" : $" Check: {string.Join(", ", fields)}.");
        context.Result = new BadRequestObjectResult(new { message });
    }
}

/// <summary>Work tracker for people and AI agents (projects, items, comments, links, history). Company-scoped.</summary>
[ApiController]
[Authorize]
[Route("work-tracker")]
[WorkTrackerBadRequest]
public sealed class WorkTrackerController(WorkTrackerService work, ICurrentUserContext current, WorkSourceService? sources = null) : ControllerBase
{
    public sealed record CommentPayload(string? Text);
    public sealed record FollowPayload(bool Following);
    public sealed record ReactionPayload(string? Emoji);
    public sealed record DecisionPayload(string? Decision);
    public sealed record InboxPayload(bool? Read, bool? Archived);
    public sealed record UndoPayload(List<string>? Batches);

    private Task<WorkActor> Me(CancellationToken ct) => work.ActorAsync(User, current.CompanyId, current.UserId,
        Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase), ct);

    private async Task<IActionResult> Run(Func<WorkActor, Task<object>> what, CancellationToken ct)
    {
        try { return Ok(await what(await Me(ct))); }
        catch (WorkTrackerException e) { return Refused(e); }
        catch (Exception e) when (WorkTrackerException.From(e) != null) { return Refused(work.Refuse(e)); }
    }

    private ObjectResult Refused(WorkTrackerException e) => StatusCode(e.Status, new { message = e.Message });

    [HttpGet("projects")]
    public Task<IActionResult> Projects(CancellationToken ct) => Run(a => work.ProjectsAsync(a, ct), ct);

    [HttpPost("projects")]
    public Task<IActionResult> CreateProject([FromBody] ProjectInput input, CancellationToken ct) => Run(a => work.CreateProjectAsync(a, input, ct), ct);

    [HttpPatch("projects/{id:long}")]
    public Task<IActionResult> UpdateProject(long id, [FromBody] ProjectInput input, CancellationToken ct) => Run(a => work.UpdateProjectAsync(a, id, input, ct), ct);

    // sprints and the backlog

    [HttpGet("projects/{id:long}/sprints")]
    public Task<IActionResult> Sprints(long id, CancellationToken ct) => Run(a => work.SprintsAsync(a, id, ct), ct);

    [HttpPost("projects/{id:long}/sprints/enable")]
    public Task<IActionResult> EnableSprints(long id, CancellationToken ct) => Run(a => work.EnableSprintsAsync(a, id, ct), ct);

    [HttpPost("projects/{id:long}/sprints")]
    public Task<IActionResult> CreateSprint(long id, [FromBody] SprintInput input, CancellationToken ct) => Run(a => work.CreateSprintAsync(a, id, input, ct), ct);

    [HttpPost("projects/{id:long}/items/move")]
    public Task<IActionResult> MoveItems(long id, [FromBody] MoveInput input, CancellationToken ct) => Run(a => work.MoveItemsAsync(a, id, input, ct), ct);

    [HttpPost("projects/{id:long}/backlog/rank")]
    public Task<IActionResult> RankBacklog(long id, [FromBody] RankInput input, CancellationToken ct) => Run(a => work.RankAsync(a, id, input, ct), ct);

    [HttpPatch("sprints/{id:long}")]
    public Task<IActionResult> UpdateSprint(long id, [FromBody] SprintInput input, CancellationToken ct) => Run(a => work.UpdateSprintAsync(a, id, input, ct), ct);

    [HttpDelete("sprints/{id:long}")]
    public Task<IActionResult> DeleteSprint(long id, CancellationToken ct) => Run(a => work.DeleteSprintAsync(a, id, ct), ct);

    [HttpPost("sprints/{id:long}/start")]
    public Task<IActionResult> StartSprint(long id, [FromBody] SprintInput? input, CancellationToken ct) => Run(a => work.StartSprintAsync(a, id, input ?? new SprintInput(null, null, null, null), ct), ct);

    [HttpPost("sprints/{id:long}/complete")]
    public Task<IActionResult> CompleteSprint(long id, [FromBody] CompleteInput input, CancellationToken ct) => Run(a => work.CompleteSprintAsync(a, id, input, ct), ct);

    // reports and releases

    [HttpGet("sprints/{id:long}/burndown")]
    public Task<IActionResult> Burndown(long id, CancellationToken ct) => Run(a => work.BurndownAsync(a, id, ct), ct);

    [HttpGet("projects/{id:long}/velocity")]
    public Task<IActionResult> Velocity(long id, CancellationToken ct) => Run(a => work.VelocityAsync(a, id, ct), ct);

    [HttpGet("projects/{id:long}/releases")]
    public Task<IActionResult> Releases(long id, CancellationToken ct) => Run(a => work.ReleasesAsync(a, id, ct), ct);

    [HttpPost("projects/{id:long}/releases")]
    public Task<IActionResult> CreateRelease(long id, [FromBody] ReleaseInput input, CancellationToken ct) => Run(a => work.CreateReleaseAsync(a, id, input, ct), ct);

    [HttpGet("releases/{id:long}")]
    public Task<IActionResult> Release(long id, CancellationToken ct) => Run(a => work.ReleaseAsync(a, id, ct), ct);

    [HttpPatch("releases/{id:long}")]
    public Task<IActionResult> UpdateRelease(long id, [FromBody] ReleaseInput input, CancellationToken ct) => Run(a => work.UpdateReleaseAsync(a, id, input, ct), ct);

    [HttpDelete("releases/{id:long}")]
    public Task<IActionResult> DeleteRelease(long id, CancellationToken ct) => Run(a => work.DeleteReleaseAsync(a, id, ct), ct);

    [HttpPost("releases/{id:long}/items")]
    public Task<IActionResult> AddReleaseItems(long id, [FromBody] ReleaseItemsInput input, CancellationToken ct) => Run(a => work.AddReleaseItemsAsync(a, id, input, ct), ct);

    [HttpPost("releases/{id:long}/items/remove")]
    public Task<IActionResult> RemoveReleaseItems(long id, [FromBody] ReleaseItemsInput input, CancellationToken ct) => Run(a => work.RemoveReleaseItemsAsync(a, id, input, ct), ct);

    [HttpPost("releases/{id:long}/released")]
    public Task<IActionResult> MarkReleased(long id, [FromBody] ReleaseDoneInput? input, CancellationToken ct) =>
        Run(a => work.MarkReleasedAsync(a, id, input ?? new ReleaseDoneInput(null, null, null, null), ct), ct);

    [HttpPost("releases/{id:long}/reopen")]
    public Task<IActionResult> ReopenRelease(long id, CancellationToken ct) => Run(a => work.ReopenReleaseAsync(a, id, ct), ct);

    [HttpPost("releases/{id:long}/notes")]
    public Task<IActionResult> DraftNotes(long id, [FromServices] ValuePulse.Backend.API.Services.Wiki.WikiService wiki, CancellationToken ct) =>
        Run(a => work.DraftReleaseNotesAsync(a, id, wiki, ct), ct);

    [HttpGet("assignees")]
    public Task<IActionResult> Assignees([FromQuery] int limit = WorkTrackerService.MaxAssignees, CancellationToken ct = default) => Run(async a => await work.AssigneesAsync(a, ct, limit), ct);

    [HttpGet("items")]
    public Task<IActionResult> Items([FromQuery] ItemFilter filter, CancellationToken ct) => Run(a => work.ListAsync(a, filter, ct), ct);

    [HttpPost("items")]
    public Task<IActionResult> Create([FromBody] ItemInput input, CancellationToken ct) => Run(a => work.CreateAsync(a, input, ct), ct);

    /// <summary>By id, or by key (AIF-12) so a shared address opens the item.</summary>
    [HttpGet("items/{idOrKey}")]
    public Task<IActionResult> Get(string idOrKey, CancellationToken ct) => Run(async a =>
    {
        var id = await work.ResolveItemAsync(a, idOrKey, ct);
        var detail = await work.GetAsync(a, id, ct);
        // where it came from: a field only when this viewer may open the source now, so a private source isn't revealed
        if (sources == null || await sources.SourceOfAsync(a, id, ct) is not { } source) return detail;
        var node = System.Text.Json.JsonSerializer.SerializeToNode(detail, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.AsObject();
        node["source"] = System.Text.Json.JsonSerializer.SerializeToNode(source, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        return node;
    }, ct);

    [HttpPut("items/{id:long}/blocked")]
    public Task<IActionResult> Block(long id, [FromBody] BlockInput input, CancellationToken ct) => Run(a => work.BlockAsync(a, id, input, ct), ct);

    [HttpDelete("items/{id:long}/blocked")]
    public Task<IActionResult> Unblock(long id, CancellationToken ct) => Run(a => work.UnblockAsync(a, id, ct), ct);

    [HttpPost("items/{id:long}/blockers")]
    public Task<IActionResult> AddBlocker(long id, [FromBody] DependencyInput input, CancellationToken ct) => Run(a => work.AddBlockerAsync(a, id, input.Blocker, ct), ct);

    [HttpDelete("items/{id:long}/blockers/{blockerId:long}")]
    public Task<IActionResult> RemoveBlocker(long id, long blockerId, CancellationToken ct) => Run(a => work.RemoveBlockerAsync(a, id, blockerId, ct), ct);

    /// <summary>What would move if the items waiting on this one started after its due date.</summary>
    [HttpGet("items/{id:long}/shift")]
    public Task<IActionResult> ShiftPreview(long id, CancellationToken ct) => Run(a => work.ShiftPreviewAsync(a, id, ct), ct);

    [HttpPost("items/{id:long}/shift")]
    public Task<IActionResult> Shift(long id, [FromBody] ShiftInput input, CancellationToken ct) => Run(a => work.ShiftAsync(a, id, input, ct), ct);

    [HttpPut("items/{id:long}/projects/{projectId:long}")]
    public Task<IActionResult> AddProject(long id, long projectId, CancellationToken ct) => Run(a => work.AddProjectAsync(a, id, projectId, ct), ct);

    [HttpDelete("items/{id:long}/projects/{projectId:long}")]
    public Task<IActionResult> RemoveProject(long id, long projectId, CancellationToken ct) => Run(a => work.RemoveProjectAsync(a, id, projectId, ct), ct);

    [HttpGet("profiles/{userId:long}")]
    public Task<IActionResult> Profile(long userId, [FromQuery] string? timeZone, CancellationToken ct) => Run(a => work.ProfileAsync(a, userId, timeZone, ct), ct);

    [HttpGet("search")]
    public Task<IActionResult> Search([FromQuery] string? q, CancellationToken ct) => Run(async a => await work.SearchAsync(a, q, ct), ct);

    /// <summary>A plain question about work. { answer: null } when the text isn't one.</summary>
    [HttpGet("ask")]
    public Task<IActionResult> Ask([FromQuery] string? q, [FromQuery] string? timeZone, CancellationToken ct) =>
        Run(async a => new { answer = await work.AskAsync(a, q, timeZone, ct) }, ct);

    [HttpPatch("items/{id:long}")]
    public Task<IActionResult> Update(long id, [FromBody] ItemInput input, CancellationToken ct) => Run(a => work.UpdateAsync(a, id, input, ct), ct);

    [HttpDelete("items/{id:long}")]
    public Task<IActionResult> Delete(long id, CancellationToken ct) => Run(async a => { await work.DeleteAsync(a, id, ct); return new { deleted = true }; }, ct);

    [HttpPost("items/{id:long}/comments")]
    public Task<IActionResult> Comment(long id, [FromBody] CommentPayload body, CancellationToken ct) => Run(a => work.CommentAsync(a, id, body.Text, ct), ct);

    [HttpPost("items/{id:long}/links")]
    public Task<IActionResult> AddLink(long id, [FromBody] LinkInput link, CancellationToken ct) => Run(a => work.AddLinkAsync(a, id, link, ct), ct);

    [HttpDelete("items/{id:long}/links/{linkId:long}")]
    public Task<IActionResult> RemoveLink(long id, long linkId, CancellationToken ct) => Run(a => work.RemoveLinkAsync(a, id, linkId, ct), ct);

    [HttpGet("items/{id:long}/history")]
    public Task<IActionResult> History(long id, CancellationToken ct) => Run(async a => await work.HistoryAsync(a, id, ct), ct);

    [HttpGet("my")]
    public Task<IActionResult> MyWork([FromQuery] string? today, CancellationToken ct) => Run(a => work.MyWorkAsync(a, today, ct), ct);

    [HttpGet("inbox")]
    public Task<IActionResult> Inbox([FromQuery] string? box, CancellationToken ct) => Run(a => work.InboxAsync(a, box, ct), ct);

    [HttpGet("inbox/unread")]
    public Task<IActionResult> Unread(CancellationToken ct) => Run(async a => new { unread = await work.UnreadAsync(a, ct) }, ct);

    [HttpPatch("inbox/{id:long}")]
    public Task<IActionResult> Mark(long id, [FromBody] InboxPayload body, CancellationToken ct) => Run(a => work.MarkAsync(a, id, body.Read, body.Archived, ct), ct);

    [HttpPut("items/{id:long}/follow")]
    public Task<IActionResult> Follow(long id, [FromBody] FollowPayload body, CancellationToken ct) => Run(a => work.FollowAsync(a, id, body.Following, ct), ct);

    [HttpPost("items/{id:long}/decision")]
    public Task<IActionResult> Decide(long id, [FromBody] DecisionPayload body, CancellationToken ct) => Run(a => work.DecideAsync(a, id, body.Decision, ct), ct);

    [HttpPut("comments/{id:long}/reactions")]
    public Task<IActionResult> React(long id, [FromBody] ReactionPayload body, CancellationToken ct) => Run(a => work.ReactAsync(a, id, body.Emoji, ct), ct);

    [HttpPost("undo")]
    public Task<IActionResult> Undo([FromBody] UndoPayload body, CancellationToken ct) => Run(a => work.UndoAsync(a, body.Batches, ct), ct);

    [HttpPost("changes/{id:long}/undo")]
    public Task<IActionResult> UndoChange(long id, CancellationToken ct) => Run(a => work.UndoChangeAsync(a, id, ct), ct);

    [HttpGet("history")]
    public Task<IActionResult> WorkspaceHistory([FromQuery] string? actorKind, [FromQuery] long? before, CancellationToken ct) =>
        Run(async a => await work.WorkspaceHistoryAsync(a, actorKind, ct, before), ct);
}

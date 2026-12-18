using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

public sealed class WikiSpacePayload { public string Name { get; set; } = ""; public string? Description { get; set; } public string? Icon { get; set; } public string? Color { get; set; } public string? Visibility { get; set; } }
public sealed class WikiMemberPayload { public long UserId { get; set; } public long? GroupRoleId { get; set; } public string? Role { get; set; } }
public sealed class WikiNewPagePayload { public long? ParentId { get; set; } public string Title { get; set; } = ""; public string? Type { get; set; } public string? Html { get; set; } }
public sealed class WikiSavePayload
{
    public string? Title { get; set; } public string? Html { get; set; } public string? Type { get; set; } public string? Category { get; set; }
    public string? Summary { get; set; } public DateTime? ReviewBy { get; set; } public bool ClearReview { get; set; }
}
public sealed class WikiMovePayload { public long? ParentId { get; set; } public int Position { get; set; } }
public sealed class WikiVerifyPayload { public bool On { get; set; } = true; }
public sealed class WikiCommentTextPayload { public string Text { get; set; } = ""; }
public sealed class WikiResolvePayload { public bool Resolved { get; set; } = true; }
public sealed class WikiReactPayload { public string Emoji { get; set; } = ""; }
public sealed class WikiFollowPayload { public bool Following { get; set; } = true; }
public sealed class WikiReadPayload { public long? Id { get; set; } public long? PageId { get; set; } public Guid? ThreadId { get; set; } }
public sealed class WikiAssistPayload { public string Prompt { get; set; } = ""; public string? Html { get; set; } }

/// <summary>WorkIQ Wiki: spaces, page tree, pages, versions, verification, members.</summary>
[Route("wiki")]
[ApiController]
[WorkIqScope("workiqAccess")]
public class WikiController : ControllerBase
{
    private readonly WikiService _svc;
    private readonly WorkIqAssistant _assistant;
    private readonly ICurrentUserContext _user;
    private readonly AssetLinksService _links;
    // the discussion service is registered at startup; it is optional only so code that builds this controller by hand keeps working
    private readonly WikiComments? _discussion;
    private WikiComments _comments => _discussion ?? throw new InvalidOperationException("Wiki comments are not registered.");
    public WikiController(WikiService svc, WorkIqAssistant assistant, AssetLinksService links, ICurrentUserContext user, WikiComments? comments = null) { _svc = svc; _assistant = assistant; _links = links; _user = user; _discussion = comments; }

    private bool Admin => JwtScopeClaims.HasScope(User, "company", "companyUpdate");
    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpGet("spaces")] public Task<ActionResult> Spaces(CancellationToken ct) => Run(() => _svc.SpacesAsync(_user.CompanyId, _user.UserId, Admin, ct));
    [WorkIqScope("workiqWikiSpaceCreate")] [HttpPost("spaces")] public Task<ActionResult> NewSpace([FromBody] WikiSpacePayload p, CancellationToken ct) => Run(() => _svc.SaveSpaceAsync(_user.CompanyId, _user.UserId, Admin, null, p.Name, p.Description, p.Icon, p.Color, p.Visibility, ct));
    [HttpPut("spaces/{id:long}")] public Task<ActionResult> EditSpace(long id, [FromBody] WikiSpacePayload p, CancellationToken ct) => Run(() => _svc.SaveSpaceAsync(_user.CompanyId, _user.UserId, Admin, id, p.Name, p.Description, p.Icon, p.Color, p.Visibility, ct));
    [HttpDelete("spaces/{id:long}")] public Task<ActionResult> ArchiveSpace(long id, CancellationToken ct) => Run(async () => { await _svc.ArchiveSpaceAsync(_user.CompanyId, _user.UserId, Admin, id, ct); return new { archived = true }; });
    [HttpGet("spaces/{id:long}/members")] public Task<ActionResult> Members(long id, CancellationToken ct) => Run(() => _svc.MembersAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpPut("spaces/{id:long}/members")] public Task<ActionResult> SetMember(long id, [FromBody] WikiMemberPayload p, CancellationToken ct) => Run(() => _svc.SetMemberAsync(_user.CompanyId, _user.UserId, Admin, id, p.UserId, p.Role, ct, p.GroupRoleId));
    /// <summary>Roles that can be added to a space as a group.</summary>
    [HttpGet("groups")] public Task<ActionResult> Groups([FromQuery] string? q, CancellationToken ct) => Run(() => _svc.GroupsAsync(_user.CompanyId, q, ct));
    [HttpGet("spaces/{id:long}/tree")] public Task<ActionResult> Tree(long id, CancellationToken ct) => Run(() => _svc.TreeAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpPost("spaces/{id:long}/pages")] public Task<ActionResult> NewPage(long id, [FromBody] WikiNewPagePayload p, CancellationToken ct) => Run(async () =>
    {
        var page = await _svc.CreatePageAsync(_user.CompanyId, _user.UserId, Admin, id, p.ParentId, p.Title, p.Type, p.Html, ct);
        await _links.SyncWikiLinksAsync(_user.CompanyId, _user.UserId, page.Id, page.ContentHtml, ct);
        return page;
    });
    [HttpGet("pages/{id:long}")] public Task<ActionResult> Page(long id, CancellationToken ct) => Run(() => _svc.GetPageAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpPut("pages/{id:long}")] public Task<ActionResult> Save(long id, [FromBody] WikiSavePayload p, CancellationToken ct) => Run(async () =>
    {
        var was = _discussion == null ? 0 : await _discussion.VersionOfAsync(id, ct);
        var page = await _svc.SavePageAsync(_user.CompanyId, _user.UserId, Admin, id, p.Title, p.Html, p.Type, p.Category, p.Summary, p.ReviewBy, p.ClearReview, ct);
        if (_discussion != null) await _discussion.PageSavedAsync(_user.CompanyId, _user.UserId, id, was, ct);   // followers hear about the new version
        // links to data products and tables in the page become its lineage ("built on this")
        await _links.SyncWikiLinksAsync(_user.CompanyId, _user.UserId, page.Id, page.ContentHtml, ct);
        return page;
    });
    /// <summary>What a page was built from (products the viewer may see).</summary>
    [HttpGet("pages/{id:long}/sources")] public Task<ActionResult> PageSources(long id, CancellationToken ct) => Run(async () =>
    {
        await _svc.GetPageAsync(_user.CompanyId, _user.UserId, Admin, id, ct); // must be able to read the page
        return await _links.SourcesAsync(_user.CompanyId, User, "wiki_page", id.ToString(), ct);
    });
    [HttpPut("pages/{id:long}/move")] public Task<ActionResult> Move(long id, [FromBody] WikiMovePayload p, CancellationToken ct) => Run(() => _svc.MoveAsync(_user.CompanyId, _user.UserId, Admin, id, p.ParentId, p.Position, ct));
    [HttpPut("pages/{id:long}/verify")] public Task<ActionResult> Verify(long id, [FromBody] WikiVerifyPayload p, CancellationToken ct) => Run(() => _svc.VerifyAsync(_user.CompanyId, _user.UserId, Admin, id, p.On, ct));
    [HttpDelete("pages/{id:long}")] public Task<ActionResult> Delete(long id, CancellationToken ct) => Run(async () => { await _svc.DeletePageAsync(_user.CompanyId, _user.UserId, Admin, id, ct); await _links.ForgetTargetAsync(_user.CompanyId, "wiki_page", id.ToString(), ct); return new { deleted = true }; });
    [HttpGet("pages/{id:long}/versions")] public Task<ActionResult> Versions(long id, CancellationToken ct) => Run(() => _svc.VersionsAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpPost("pages/{id:long}/versions/{v:int}/restore")] public Task<ActionResult> Restore(long id, int v, CancellationToken ct) => Run(async () =>
    {
        var was = _discussion == null ? 0 : await _discussion.VersionOfAsync(id, ct);
        var page = await _svc.RestoreAsync(_user.CompanyId, _user.UserId, Admin, id, v, ct);
        if (_discussion != null) await _discussion.PageSavedAsync(_user.CompanyId, _user.UserId, id, was, ct);
        return page;
    });

    // ---- comments, following and notifications (reading the page's space is the one gate) ----
    [HttpGet("pages/{id:long}/comments")] public Task<ActionResult> Comments(long id, CancellationToken ct) => Run(() => _comments.ListAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpPost("pages/{id:long}/comments")] public Task<ActionResult> AddComment(long id, [FromBody] WikiComments.CreateInput p, CancellationToken ct) => Run(() => _comments.CreateAsync(_user.CompanyId, _user.UserId, Admin, id, p, ct));
    [HttpPatch("pages/{id:long}/comments/{cid:guid}")] public Task<ActionResult> EditComment(long id, Guid cid, [FromBody] WikiCommentTextPayload p, CancellationToken ct) => Run(async () => { await _comments.EditAsync(_user.CompanyId, _user.UserId, Admin, id, cid, p.Text, ct); return new { ok = true }; });
    [HttpDelete("pages/{id:long}/comments/{cid:guid}")] public Task<ActionResult> DeleteComment(long id, Guid cid, CancellationToken ct) => Run(async () => { await _comments.DeleteAsync(_user.CompanyId, _user.UserId, Admin, id, cid, ct); return new { ok = true }; });
    [HttpPost("pages/{id:long}/comments/{cid:guid}/resolve")] public Task<ActionResult> ResolveComment(long id, Guid cid, [FromBody] WikiResolvePayload p, CancellationToken ct) => Run(async () => { await _comments.ResolveAsync(_user.CompanyId, _user.UserId, Admin, id, cid, p.Resolved, ct); return new { ok = true }; });
    [HttpPost("pages/{id:long}/comments/{cid:guid}/react")] public Task<ActionResult> ReactComment(long id, Guid cid, [FromBody] WikiReactPayload p, CancellationToken ct) => Run(async () => { await _comments.ReactAsync(_user.CompanyId, _user.UserId, Admin, id, cid, p.Emoji, ct); return new { ok = true }; });
    [HttpGet("pages/{id:long}/mentionable")] public Task<ActionResult> Mentionable(long id, [FromQuery] string? q, CancellationToken ct) => Run(() => _comments.MentionableAsync(_user.CompanyId, _user.UserId, Admin, id, q, ct));
    [HttpPut("pages/{id:long}/follow")] public Task<ActionResult> Follow(long id, [FromBody] WikiFollowPayload p, CancellationToken ct) => Run(() => _comments.FollowAsync(_user.CompanyId, _user.UserId, Admin, id, p.Following, ct));
    [HttpGet("notifications")] public Task<ActionResult> Notifications(CancellationToken ct) => Run(() => _comments.NotificationsAsync(_user.CompanyId, _user.UserId, ct));
    [HttpPost("notifications/read")] public Task<ActionResult> ReadNotifications([FromBody] WikiReadPayload p, CancellationToken ct) => Run(async () => { await _comments.MarkReadAsync(_user.CompanyId, _user.UserId, p.Id, p.PageId, p.ThreadId, ct); return await _comments.NotificationsAsync(_user.CompanyId, _user.UserId, ct); });

    /// <summary>PulseIQ on a wiki page: draft, rewrite, summarize from the page (HTML to insert).</summary>
    [WorkIqScope("workiqAIAssist")]
    [HttpPost("pages/{id:long}/assist")]
    public Task<ActionResult> Assist(long id, [FromBody] WikiAssistPayload p, CancellationToken ct) => Run(async () =>
    {
        var page = await _svc.GetPageAsync(_user.CompanyId, _user.UserId, Admin, id, ct);
        return new { html = await _assistant.AskAsync(_user.CompanyId, "wiki page", page.Title, p.Prompt, WikiService.TextOf(p.Html ?? page.ContentHtml), null, ct) };
    });
}

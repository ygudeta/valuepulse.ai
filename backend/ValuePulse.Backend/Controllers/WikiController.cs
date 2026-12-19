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
public sealed class WikiDraftPayload { public string? Title { get; set; } public string? Html { get; set; } public string? Settings { get; set; } public int? BaseVersion { get; set; } }
public sealed class WikiSuggestPayload { public string? Html { get; set; } public string? Note { get; set; } public int? BaseVersion { get; set; } }
public sealed class WikiAcceptPayload { public string? Verified { get; set; } }
public sealed class WikiPublishPayload { public Dictionary<string, string>? Resolutions { get; set; } }
public sealed class WikiMovePayload { public long? ParentId { get; set; } public int Position { get; set; } }
public sealed class WikiTemplatePayload { public string? Name { get; set; } public string? Description { get; set; } }
public sealed class WikiPinPayload { public bool On { get; set; } = true; }
public sealed class WikiRelocatePayload { public long TargetSpaceId { get; set; } public long? ParentId { get; set; } public bool Copy { get; set; } public bool WithChildren { get; set; } public bool Confirm { get; set; } }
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
        var page = await _svc.SavePageAsync(_user.CompanyId, _user.UserId, Admin, id, p.Title, p.Html, p.Type, p.Category, p.Summary, p.ReviewBy, p.ClearReview, ct);   // followers are told inside the service, for every save path
        // links to data products and tables in the page become its lineage ("built on this")
        await _links.SyncWikiLinksAsync(_user.CompanyId, _user.UserId, page.Id, page.ContentHtml, ct);
        return page;
    });
    // ---- private drafts, who is editing, publish with merge (drafts are only ever returned to their own author)
    [HttpGet("pages/{id:long}/draft")] public Task<ActionResult> Draft(long id, CancellationToken ct) => Run(() => _svc.GetDraftAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpPut("pages/{id:long}/draft")] public Task<ActionResult> SaveDraft(long id, [FromBody] WikiDraftPayload p, CancellationToken ct) => Run(() => _svc.SaveDraftAsync(_user.CompanyId, _user.UserId, Admin, id, p.Title, p.Html, p.Settings, p.BaseVersion, ct));
    [HttpDelete("pages/{id:long}/draft")] public Task<ActionResult> DiscardDraft(long id, CancellationToken ct) => Run(async () => { await _svc.DiscardDraftAsync(_user.CompanyId, _user.UserId, Admin, id, ct); return new { discarded = true }; });
    [HttpPost("pages/{id:long}/editing")] public Task<ActionResult> Editing(long id, CancellationToken ct) => Run(() => _svc.HeartbeatAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpDelete("pages/{id:long}/editing")] public Task<ActionResult> StopEditing(long id, CancellationToken ct) => Run(async () => { await _svc.LeaveAsync(_user.CompanyId, _user.UserId, Admin, id, ct); return new { left = true }; });
    [HttpPost("pages/{id:long}/draft/publish")] public Task<ActionResult> PublishDraft(long id, [FromBody] WikiPublishPayload? p, CancellationToken ct) => Run(async () =>
    {
        var r = await _svc.PublishDraftAsync(_user.CompanyId, _user.UserId, Admin, id, p?.Resolutions, ct);
        if (r.Page != null) await _links.SyncWikiLinksAsync(_user.CompanyId, _user.UserId, r.Page.Id, r.Page.ContentHtml, ct);
        return r;
    });

    /// <summary>
    /// A data block's current result, run as the person asking (never cached, never another person's rows). No grant gives
    /// status "no-access" with no rows. Reading the wiki is the only gate on the route; the data has its own guards.
    /// </summary>
    [HttpPost("data-block")]
    public Task<ActionResult> DataBlock([FromBody] WikiDataBlockPayload p, CancellationToken ct) => Run(async () =>
    {
        try
        {
            var sp = HttpContext.RequestServices;
            var repo = sp.GetRequiredService<ValuePulse.Backend.Services.RepositoryService>();
            return await WikiDataBlocks.RunAsync(sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>(), sp.GetRequiredService<IResourceAccessEvaluator>(),
                sp.GetRequiredService<ITableAccessGuard>(), repo.ReadTableRowsAsync, repo.TableExistsAsync, User, _user.CompanyId, p, ct);
        }
        catch (Exception ex) when (ex is not WorkIqException && ex is not OperationCanceledException)
        {
            return (object)new { status = "error", message = "The data could not be loaded right now. Try again." };
        }
    });
    /// <summary>What a page was built from (products the viewer may see).</summary>
    [HttpGet("pages/{id:long}/sources")] public Task<ActionResult> PageSources(long id, CancellationToken ct) => Run(async () =>
    {
        await _svc.GetPageAsync(_user.CompanyId, _user.UserId, Admin, id, ct); // must be able to read the page
        return await _links.SourcesAsync(_user.CompanyId, User, "wiki_page", id.ToString(), ct);
    });
    [HttpPut("pages/{id:long}/move")] public Task<ActionResult> Move(long id, [FromBody] WikiMovePayload p, CancellationToken ct) => Run(() => _svc.MoveAsync(_user.CompanyId, _user.UserId, Admin, id, p.ParentId, p.Position, ct));

    // ---- organisation: space home, pins, own templates, search in a space, move and copy between spaces, export ----
    [HttpGet("spaces/{id:long}/home")] public Task<ActionResult> Home(long id, CancellationToken ct) => Run(() => _svc.HomeAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpGet("spaces/{id:long}/search")] public Task<ActionResult> SearchSpace(long id, [FromQuery] string? q, CancellationToken ct) => Run(() => _svc.SearchInSpaceAsync(_user.CompanyId, _user.UserId, Admin, id, q, ct));
    [HttpGet("spaces/{id:long}/templates")] public Task<ActionResult> Templates(long id, CancellationToken ct) => Run(() => _svc.TemplatesAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpDelete("spaces/{id:long}/templates/{tid:long}")] public Task<ActionResult> DeleteTemplate(long id, long tid, CancellationToken ct) => Run(async () => { await _svc.DeleteTemplateAsync(_user.CompanyId, _user.UserId, Admin, id, tid, ct); return new { deleted = true }; });
    [HttpPost("pages/{id:long}/template")] public Task<ActionResult> SaveTemplate(long id, [FromBody] WikiTemplatePayload p, CancellationToken ct) => Run(() => _svc.SaveTemplateAsync(_user.CompanyId, _user.UserId, Admin, id, p.Name, p.Description, ct));
    [HttpPut("pages/{id:long}/pin")] public Task<ActionResult> Pin(long id, [FromBody] WikiPinPayload p, CancellationToken ct) => Run(() => _svc.PinAsync(_user.CompanyId, _user.UserId, Admin, id, p.On, ct));
    [HttpPost("pages/{id:long}/move-preview")] public Task<ActionResult> MovePreview(long id, [FromBody] WikiRelocatePayload p, CancellationToken ct) => Run(() => _svc.PreviewAsync(_user.CompanyId, _user.UserId, Admin, id, p.TargetSpaceId, p.ParentId, p.Copy, p.WithChildren, ct));
    [HttpPost("pages/{id:long}/move-to")] public Task<ActionResult> MoveTo(long id, [FromBody] WikiRelocatePayload p, CancellationToken ct) => Run(() => _svc.MoveToSpaceAsync(_user.CompanyId, _user.UserId, Admin, id, p.TargetSpaceId, p.ParentId, p.Confirm, ct));
    [HttpPost("pages/{id:long}/copy")] public Task<ActionResult> CopyTo(long id, [FromBody] WikiRelocatePayload p, CancellationToken ct) => Run(async () =>
    {
        var r = await _svc.CopyToSpaceAsync(_user.CompanyId, _user.UserId, Admin, id, p.TargetSpaceId, p.ParentId, p.WithChildren, p.Confirm, ct);
        foreach (var (pid, html) in r.Created) await _links.SyncWikiLinksAsync(_user.CompanyId, _user.UserId, pid, html, ct);
        return r;
    });
    [HttpGet("pages/{id:long}/export")]
    public async Task<ActionResult> Export(long id, [FromQuery] string? format, [FromQuery] bool subtree = false, CancellationToken ct = default)
    {
        try
        {
            var f = await _svc.ExportAsync(_user.CompanyId, _user.UserId, Admin, id, format, subtree, WikiService.RunnerFor(HttpContext.RequestServices, User, _user.CompanyId, ct), ct);
            Response.Headers["X-Wiki-Export-Pages"] = f.Pages.ToString();
            Response.Headers["X-Wiki-Export-Omitted"] = f.Omitted.ToString();
            return File(f.Bytes, f.ContentType, f.FileName);
        }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }
    [HttpPut("pages/{id:long}/verify")] public Task<ActionResult> Verify(long id, [FromBody] WikiVerifyPayload p, CancellationToken ct) => Run(() => _svc.VerifyAsync(_user.CompanyId, _user.UserId, Admin, id, p.On, ct));
    [HttpDelete("pages/{id:long}")] public Task<ActionResult> Delete(long id, CancellationToken ct) => Run(async () => { await _svc.DeletePageAsync(_user.CompanyId, _user.UserId, Admin, id, ct); await _links.ForgetTargetAsync(_user.CompanyId, "wiki_page", id.ToString(), ct); return new { deleted = true }; });
    [HttpGet("pages/{id:long}/versions")] public Task<ActionResult> Versions(long id, CancellationToken ct) => Run(() => _svc.VersionsAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpPost("pages/{id:long}/versions/{v:int}/restore")] public Task<ActionResult> Restore(long id, int v, CancellationToken ct) => Run(() => _svc.RestoreAsync(_user.CompanyId, _user.UserId, Admin, id, v, ct));

    // ---- suggestions (anyone who can read may suggest; only editors and owners decide) and comparing two versions ----
    [HttpPost("pages/{id:long}/suggestions")] public Task<ActionResult> Suggest(long id, [FromBody] WikiSuggestPayload p, CancellationToken ct) => Run(() => _svc.SuggestAsync(_user.CompanyId, _user.UserId, Admin, id, p.Html, p.Note, p.BaseVersion, ct));
    [HttpGet("pages/{id:long}/suggestions")] public Task<ActionResult> Suggestions(long id, CancellationToken ct) => Run(() => _svc.SuggestionsAsync(_user.CompanyId, _user.UserId, Admin, id, ct));
    [HttpPost("pages/{id:long}/suggestions/{sid:guid}/changes/{cid:long}/accept")] public Task<ActionResult> AcceptChange(long id, Guid sid, long cid, [FromBody] WikiAcceptPayload? p, CancellationToken ct) => Run(async () =>
    {
        var r = await _svc.AcceptChangeAsync(_user.CompanyId, _user.UserId, Admin, id, sid, cid, p?.Verified, ct);
        var page = await _svc.GetPageAsync(_user.CompanyId, _user.UserId, Admin, id, ct);
        await _links.SyncWikiLinksAsync(_user.CompanyId, _user.UserId, page.Id, page.ContentHtml, ct);
        return new { suggestion = r, page };
    });
    [HttpPost("pages/{id:long}/suggestions/{sid:guid}/changes/{cid:long}/reject")] public Task<ActionResult> RejectChange(long id, Guid sid, long cid, CancellationToken ct) => Run(() => _svc.RejectChangeAsync(_user.CompanyId, _user.UserId, Admin, id, sid, cid, ct));
    [HttpGet("pages/{id:long}/compare")] public Task<ActionResult> Compare(long id, [FromQuery] int from, [FromQuery] int to, CancellationToken ct) => Run(() => _svc.CompareAsync(_user.CompanyId, _user.UserId, Admin, id, from, to, ct));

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

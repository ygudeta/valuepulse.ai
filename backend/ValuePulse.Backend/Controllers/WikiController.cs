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
public sealed class WikiPublishPayload { public Dictionary<string, string>? Resolutions { get; set; } }
public sealed class WikiMovePayload { public long? ParentId { get; set; } public int Position { get; set; } }
public sealed class WikiVerifyPayload { public bool On { get; set; } = true; }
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
    public WikiController(WikiService svc, WorkIqAssistant assistant, AssetLinksService links, ICurrentUserContext user) { _svc = svc; _assistant = assistant; _links = links; _user = user; }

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
        var page = await _svc.SavePageAsync(_user.CompanyId, _user.UserId, Admin, id, p.Title, p.Html, p.Type, p.Category, p.Summary, p.ReviewBy, p.ClearReview, ct);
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
    [HttpPost("pages/{id:long}/versions/{v:int}/restore")] public Task<ActionResult> Restore(long id, int v, CancellationToken ct) => Run(() => _svc.RestoreAsync(_user.CompanyId, _user.UserId, Admin, id, v, ct));

    /// <summary>PulseIQ on a wiki page: draft, rewrite, summarize from the page (HTML to insert).</summary>
    [WorkIqScope("workiqAIAssist")]
    [HttpPost("pages/{id:long}/assist")]
    public Task<ActionResult> Assist(long id, [FromBody] WikiAssistPayload p, CancellationToken ct) => Run(async () =>
    {
        var page = await _svc.GetPageAsync(_user.CompanyId, _user.UserId, Admin, id, ct);
        return new { html = await _assistant.AskAsync(_user.CompanyId, "wiki page", page.Title, p.Prompt, WikiService.TextOf(p.Html ?? page.ContentHtml), null, ct) };
    });
}

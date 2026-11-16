using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

public sealed class WorkIqStoragePayload
{
    public string Provider { get; set; } = "local";
    public Dictionary<string, string?> Settings { get; set; } = new();
}
public sealed class WorkIqFolderPayload { public Guid? ParentId { get; set; } public string Name { get; set; } = ""; }
public sealed class WorkIqNewFilePayload { public Guid? ParentId { get; set; } public string Kind { get; set; } = ""; public string? Name { get; set; } public string? Template { get; set; } }
public sealed class WorkIqUpdatePayload
{
    public string? Name { get; set; }
    public bool? Starred { get; set; }
    public bool? Trashed { get; set; }
    /// <summary>When true, ParentId is applied (null = My files).</summary>
    public bool Move { get; set; }
    public Guid? ParentId { get; set; }
}
public sealed class WorkIqPublicLinkPayload { public string? Role { get; set; } }
public sealed class WorkIqAssistPayload { public string Prompt { get; set; } = ""; public string? Document { get; set; } public string? Selection { get; set; } }
public sealed class WorkIqSharePayload { public long UserId { get; set; } public string? Role { get; set; } }

[Route("workiq")]
[ApiController]
public class WorkIqController : ControllerBase
{
    private readonly WorkIqService _svc;
    private readonly WorkIqAssistant _assistant;
    private readonly ICurrentUserContext _user;

    public WorkIqController(WorkIqService svc, WorkIqAssistant assistant, ICurrentUserContext user) { _svc = svc; _assistant = assistant; _user = user; }

    private bool IsCompanyAdmin => JwtScopeClaims.HasScope(User, "company", "companyUpdate");

    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    // ---- storage destination (company admin) ----

    [HttpGet("storage")]
    public Task<ActionResult> GetStorage(CancellationToken ct) =>
        Run(() => _svc.GetSettingsAsync(_user.CompanyId, ct));

    [HttpPut("storage")]
    public async Task<ActionResult> SaveStorage([FromBody] WorkIqStoragePayload p, CancellationToken ct)
    {
        if (!IsCompanyAdmin) return Forbid();
        return await Run(() => _svc.SaveSettingsAsync(_user.CompanyId, _user.UserId, p.Provider, p.Settings ?? new(), ct));
    }

    [HttpPost("storage/test")]
    public async Task<ActionResult> TestStorage([FromBody] WorkIqStoragePayload? p, CancellationToken ct)
    {
        if (!IsCompanyAdmin) return Forbid();
        var (ok, error) = await _svc.TestAsync(_user.CompanyId, p?.Provider, p?.Settings, ct);
        return Ok(new { ok, error });
    }

    // ---- files ----

    [HttpGet("files")]
    public Task<ActionResult> List([FromQuery] string? view, [FromQuery] Guid? parentId, [FromQuery] string? q, CancellationToken ct) =>
        Run(async () => new
        {
            items = await _svc.ListAsync(_user.CompanyId, _user.UserId, view ?? "files", parentId, q, ct),
            path = await _svc.PathAsync(_user.CompanyId, _user.UserId, parentId, ct),
        });

    [HttpGet("files/{id:guid}")]
    public Task<ActionResult> Get(Guid id, CancellationToken ct) => Run(() => _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpPost("folders")]
    public Task<ActionResult> NewFolder([FromBody] WorkIqFolderPayload p, CancellationToken ct) =>
        Run(() => _svc.CreateFolderAsync(_user.CompanyId, _user.UserId, p.ParentId, p.Name, ct));

    /// <summary>New blank document, spreadsheet, presentation or PDF from a built-in template.</summary>
    [HttpPost("files/new")]
    public Task<ActionResult> NewFile([FromBody] WorkIqNewFilePayload p, CancellationToken ct) =>
        Run(async () =>
        {
            var (ext, title) = p.Kind switch
            {
                "document" => (".docx", "Untitled document"),
                "spreadsheet" => (".xlsx", "Untitled spreadsheet"),
                "presentation" => (".pptx", "Untitled presentation"),
                "pdf" => (".pdf", "Untitled PDF"),
                _ => throw new WorkIqException(400, "Kind must be document, spreadsheet, presentation or pdf."),
            };
            var template = string.IsNullOrWhiteSpace(p.Template) ? null
                : WorkIqTemplates.All.FirstOrDefault(t => t.Id == p.Template && t.Kind == p.Kind) ?? throw new WorkIqException(400, "Unknown template.");
            await using var blank = template == null ? WorkIqTemplates.Open(ext) : WorkIqTemplates.OpenTemplate(template);
            if (template != null) title = template.Name;
            var name = string.IsNullOrWhiteSpace(p.Name) ? title + ext : (Path.GetExtension(p.Name) == ext ? p.Name : p.Name + ext);
            return await _svc.CreateFileAsync(_user.CompanyId, _user.UserId, p.ParentId, name, blank, ct);
        });

    [HttpGet("templates")]
    public ActionResult Templates() => Ok(WorkIqTemplates.All.Select(t => new { t.Id, t.Kind, t.Name, t.Description }));

    [HttpPost("files/upload")]
    [RequestSizeLimit(WorkIqService.MaxUploadBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = WorkIqService.MaxUploadBytes + 1024 * 1024)]
    public Task<ActionResult> Upload([FromForm] Guid? parentId, [FromForm] List<IFormFile> files, CancellationToken ct) =>
        Run(async () =>
        {
            var created = new List<WorkIqFileDto>();
            foreach (var file in files)
            {
                await using var s = file.OpenReadStream();
                created.Add(await _svc.CreateFileAsync(_user.CompanyId, _user.UserId, parentId, file.FileName, s, ct));
            }
            return created;
        });

    [HttpGet("files/{id:guid}/content")]
    public async Task<ActionResult> Content(Guid id, CancellationToken ct)
    {
        try
        {
            var (s, name, type) = await _svc.ReadAsync(_user.CompanyId, _user.UserId, id, ct);
            Response.Headers.CacheControl = "no-store";
            return File(s, type, name);
        }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpPut("files/{id:guid}/content")]
    [RequestSizeLimit(WorkIqService.MaxUploadBytes + 1024 * 1024)]
    public Task<ActionResult> SaveContent(Guid id, CancellationToken ct) =>
        Run(() => _svc.SaveContentAsync(_user.CompanyId, _user.UserId, id, Request.Body, ct));

    [HttpPatch("files/{id:guid}")]
    public Task<ActionResult> Update(Guid id, [FromBody] WorkIqUpdatePayload p, CancellationToken ct) =>
        Run(() => _svc.UpdateAsync(_user.CompanyId, _user.UserId, id, p.Name, p.Starred, p.Trashed, p.Move, p.ParentId, ct));

    [HttpPost("files/{id:guid}/duplicate")]
    public Task<ActionResult> Duplicate(Guid id, CancellationToken ct) => Run(() => _svc.DuplicateAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpDelete("files/{id:guid}")]
    public Task<ActionResult> DeleteForever(Guid id, CancellationToken ct) =>
        Run(async () => { await _svc.DeleteForeverAsync(_user.CompanyId, _user.UserId, id, ct); return new { deleted = true }; });

    [HttpPut("files/{id:guid}/public-link")]
    public Task<ActionResult> PublicLink(Guid id, [FromBody] WorkIqPublicLinkPayload p, CancellationToken ct) =>
        Run(() => _svc.SetPublicLinkAsync(_user.CompanyId, _user.UserId, id, p.Role, ct));

    // ---- assistant (writing tasks on the open file; data research goes through PulseIQ) ----

    [HttpPost("files/{id:guid}/assist")]
    public Task<ActionResult> Assist(Guid id, [FromBody] WorkIqAssistPayload p, CancellationToken ct) =>
        Run(async () =>
        {
            var f = await _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct); // needs access to the file
            return new { html = await _assistant.AskAsync(_user.CompanyId, f.Kind, f.Name, p.Prompt, p.Document, p.Selection, ct) };
        });

    // ---- sharing with people ----

    [HttpGet("people")]
    public Task<ActionResult> People([FromQuery] string? q, CancellationToken ct) => Run(() => _svc.PeopleAsync(_user.CompanyId, _user.UserId, q, ct));

    [HttpGet("files/{id:guid}/access")]
    public Task<ActionResult> Access(Guid id, CancellationToken ct) => Run(() => _svc.AccessListAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpPut("files/{id:guid}/access")]
    public Task<ActionResult> Share(Guid id, [FromBody] WorkIqSharePayload p, CancellationToken ct) =>
        Run(() => _svc.SetShareAsync(_user.CompanyId, _user.UserId, id, p.UserId, p.Role, ct));

    // ---- public links: anyone with the link, no sign-in ----

    [AllowAnonymous]
    [HttpGet("public/{token}")]
    public Task<ActionResult> PublicMeta(string token, CancellationToken ct) => Run(() => _svc.GetPublicAsync(token, ct));

    [AllowAnonymous]
    [HttpGet("public/{token}/content")]
    public async Task<ActionResult> PublicContent(string token, CancellationToken ct)
    {
        try
        {
            var (s, name, type) = await _svc.ReadPublicAsync(token, ct);
            Response.Headers.CacheControl = "no-store";
            Response.Headers["X-Robots-Tag"] = "noindex";
            return File(s, type, name);
        }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [AllowAnonymous]
    [HttpPut("public/{token}/content")]
    [RequestSizeLimit(WorkIqService.MaxUploadBytes + 1024 * 1024)]
    public Task<ActionResult> PublicSave(string token, CancellationToken ct) => Run(() => _svc.SavePublicAsync(token, Request.Body, ct));
}

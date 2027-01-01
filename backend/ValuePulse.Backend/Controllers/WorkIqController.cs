using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

public sealed class WorkIqStoragePayload
{
    /// <summary>"local" or "connection".</summary>
    public string Provider { get; set; } = "local";
    public long? ConnectionId { get; set; }
    public long? SyncConnectionId { get; set; }
    public int? SyncMinutes { get; set; }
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
public sealed class WorkIqAssistPayload
{
    public string Prompt { get; set; } = ""; public string? Document { get; set; } public string? Selection { get; set; } public string? Mode { get; set; }
    /// <summary>PulseIQ's sources for new writing: auto (company and web), enterprise, web; empty: the file only</summary>
    public string? Research { get; set; }
}
public sealed class WorkIqTitlePayload { public string Text { get; set; } = ""; }
public sealed class WorkIqRoutePayload { public string Prompt { get; set; } = ""; public string Kind { get; set; } = "document"; public bool HasSources { get; set; } }
public sealed class WorkIqSearchPayload { public string Query { get; set; } = ""; public string Scope { get; set; } = "files"; }
public sealed class WorkIqPolishPayload { public string? Palette { get; set; } }
public sealed class WorkIqAskPayload { public string Question { get; set; } = ""; }
public sealed class WorkIqLabelPayload { public string Name { get; set; } = ""; public string? Color { get; set; } }
public sealed class WorkIqFileLabelPayload { public long LabelId { get; set; } public bool On { get; set; } = true; }
public sealed class WorkIqSourcesPayload { public List<long>? Products { get; set; } public List<string>? Tables { get; set; } public string? How { get; set; } }
public sealed class WorkIqTemplatePayload { public Guid? FileId { get; set; } public string? Name { get; set; } public string? Description { get; set; } }
public sealed class WorkIqClaimPayload { public string Code { get; set; } = ""; public string? Name { get; set; } public string? Platform { get; set; } public string? LocalPath { get; set; } }
public sealed class WorkIqHeartbeatPayload { public int Files { get; set; } public long Bytes { get; set; } }
public sealed class WorkIqSharePayload { public long UserId { get; set; } public string? TeamKey { get; set; } public string? Role { get; set; } }
public sealed class WorkIqCommentPayload { public string Text { get; set; } = ""; public int? Block { get; set; } public string? Sheet { get; set; } public string? Cell { get; set; } public int? Slide { get; set; } }
public sealed class WorkIqDecidePayload { public bool Approve { get; set; } public string? Role { get; set; } public string? Message { get; set; } }

[Route("workiq")]
[ApiController]
[WorkIqScope("workiqAccess")]
[WorkIqUtcDates]
public class WorkIqController : ControllerBase
{
    private readonly WorkIqService _svc;
    private readonly WorkIqSyncService _sync;
    private readonly WorkIqOrgTemplates _templates;
    private readonly AssetLinksService _links;
    private readonly WorkIqIndexer _indexer;
    private readonly WorkIqAssistant _assistant;
    private readonly ICurrentUserContext _user;
    private readonly WorkIqAccessRequests _requests;

    public WorkIqController(WorkIqService svc, WorkIqSyncService sync, WorkIqOrgTemplates templates, AssetLinksService links, WorkIqIndexer indexer, WorkIqAssistant assistant, ICurrentUserContext user, WorkIqAccessRequests requests)
    { _svc = svc; _sync = sync; _templates = templates; _links = links; _indexer = indexer; _assistant = assistant; _user = user; _requests = requests; }

    /// <summary>Company admin: put every file of the company (back) into PulseIQ enterprise search.</summary>
    [HttpPost("reindex")]
    public async Task<ActionResult> Reindex(CancellationToken ct)
    {
        if (!IsCompanyAdmin) return Forbid();
        var ids = await _svc.FileIdsAsync(_user.CompanyId, ct);
        var n = 0;
        foreach (var id in ids) n += await _indexer.IndexAsync(id, ct);
        return Ok(new { files = ids.Count, chunks = n });
    }

    private bool IsCompanyAdmin => JwtScopeClaims.HasScope(User, "company", "companyUpdate");

    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    // ---- storage destination (company admin) ----

    [WorkIqScope("workiqStorageManage")]
    [HttpGet("storage")]
    public Task<ActionResult> GetStorage(CancellationToken ct) =>
        Run(() => _svc.GetSettingsAsync(_user.CompanyId, ct));

    [WorkIqScope("workiqStorageManage")]
    [HttpPut("storage")]
    public async Task<ActionResult> SaveStorage([FromBody] WorkIqStoragePayload p, CancellationToken ct)
    {
        return await Run(() => _svc.SaveSettingsAsync(_user.CompanyId, _user.UserId, p.Provider, p.ConnectionId, p.SyncConnectionId, p.SyncMinutes, ct));
    }

    /// <summary>Copy new local versions to the cloud connection now.</summary>
    [WorkIqScope("workiqStorageManage")]
    [HttpPost("storage/sync")]
    public async Task<ActionResult> SyncNow(CancellationToken ct)
    {
        var (files, versions, error) = await _svc.SyncToCloudAsync(_user.CompanyId, true, ct);
        return Ok(new { files, versions, error });
    }

    // ---- files ----

    /// <summary>Move PulseIQ-made files at the top of My files into the PulseIQ folder.</summary>
    [HttpPost("organize")]
    public Task<ActionResult> Organize(CancellationToken ct) => Run(async () => new { moved = await _svc.OrganizePulseIqAsync(_user.CompanyId, _user.UserId, ct, true) });

    [HttpGet("files")]
    public Task<ActionResult> List([FromQuery] string? view, [FromQuery] Guid? parentId, [FromQuery] string? q, CancellationToken ct) =>
        Run(async () => new
        {
            items = await _svc.ListAsync(_user.CompanyId, _user.UserId, view ?? "files", parentId, q, ct),
            path = await _svc.PathAsync(_user.CompanyId, _user.UserId, parentId, ct),
        });

    [HttpGet("files/{id:guid}")]
    public Task<ActionResult> Get(Guid id, CancellationToken ct) => Run(() => _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct));

    /// <summary>Where the file's current version is stored: GCS / S3 / ADLS path (or the server), for File information.</summary>
    [HttpGet("files/{id:guid}/storage")]
    public Task<ActionResult> StorageLocation(Guid id, CancellationToken ct) =>
        Run(() => _svc.StorageLocationAsync(_user.CompanyId, _user.UserId, id, ct));

    /// <summary>What a file was built from: data products / assets the viewer may see (lineage, upstream).</summary>
    [HttpGet("files/{id:guid}/sources")]
    public Task<ActionResult> Sources(Guid id, CancellationToken ct) => Run(async () =>
    {
        await _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct); // must be able to open the file
        return await _links.SourcesAsync(_user.CompanyId, User, "workiq_file", id.ToString(), ct);
    });

    /// <summary>PulseIQ put research or a dataset from these data products into the file: record them as its sources.</summary>
    [HttpPost("files/{id:guid}/sources")]
    public Task<ActionResult> AddSources(Guid id, [FromBody] WorkIqSourcesPayload p, CancellationToken ct) => Run(async () =>
    {
        var f = await _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct);
        if (WorkIqService.Rank(f.Role) < WorkIqService.Editor) throw new WorkIqException(403, "You need edit access to this file.");
        var ids = (p.Products ?? new()).Distinct().ToList();
        var known = await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>().Products
            .Where(x => ids.Contains(x.Id) && x.CompanyId == _user.CompanyId).Select(x => x.Id).ToListAsync(ct);
        var how = p.How is "research" or "dataset" or "written" ? p.How : "written";
        // catalog tables read straight into the file (spreadsheet "Load from data source"): only ones the person may query
        var guard = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard>();
        var tables = new List<string>();
        foreach (var t in (p.Tables ?? new()).Distinct().Take(50))
            if (await guard.DenyReasonAsync(t, "repositoryQuery", User, ct) == null) tables.Add(t);
        await _links.RecordAsync(_user.CompanyId, _user.UserId, "workiq_file", id.ToString(),
            known.Select(k => ("product", k.ToString())).Concat(tables.Select(t => ("table", t))), how, ct);
        return await _links.SourcesAsync(_user.CompanyId, User, "workiq_file", id.ToString(), ct);
    });

    [WorkIqScope("workiqFileCreate")]
    [HttpPost("folders")]
    public Task<ActionResult> NewFolder([FromBody] WorkIqFolderPayload p, CancellationToken ct) =>
        Run(() => _svc.CreateFolderAsync(_user.CompanyId, _user.UserId, p.ParentId, p.Name, ct));

    /// <summary>New blank document, spreadsheet, presentation or PDF from a built-in template.</summary>
    [WorkIqScope("workiqFileCreate")]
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
            Stream blank;
            if (p.Template?.StartsWith("org:") == true)
            {
                var org = await _templates.OpenAsync(_user.CompanyId, p.Template, ct);
                if (org.Kind != p.Kind) throw new WorkIqException(400, "That template is for a different kind of file.");
                (blank, title) = (org.Content, org.Name);
            }
            else
            {
                var template = string.IsNullOrWhiteSpace(p.Template) ? null
                    : WorkIqTemplates.All.FirstOrDefault(t => t.Id == p.Template && t.Kind == p.Kind) ?? throw new WorkIqException(400, "Unknown template.");
                blank = template == null ? WorkIqTemplates.Open(ext) : WorkIqTemplates.OpenTemplate(template);
                if (template != null) title = template.Name;
            }
            await using var _ = blank;
            var name = string.IsNullOrWhiteSpace(p.Name) ? title + ext : (Path.GetExtension(p.Name) == ext ? p.Name : p.Name + ext);
            return await _svc.CreateFileAsync(_user.CompanyId, _user.UserId, p.ParentId, name, blank, ct);
        });

    /// <summary>Organization templates first, then the built-in ones; canManage = company admin.</summary>
    [HttpGet("templates")]
    public Task<ActionResult> Templates(CancellationToken ct) =>
        Run(async () => new { canManage = JwtScopeClaims.HasScope(User, "workiq", "workiqTemplateManage"), items = await _templates.ListAsync(_user.CompanyId, ct) });

    /// <summary>Company admins: upload an organization template (multipart: file, name?, description?).</summary>
    [WorkIqScope("workiqTemplateManage")]
    [HttpPost("templates")]
    [RequestSizeLimit(WorkIqOrgTemplates.MaxBytes + 1024 * 1024)]
    public Task<ActionResult> UploadTemplate([FromForm] IFormFile file, [FromForm] string? name, [FromForm] string? description, CancellationToken ct) =>
        Run(async () =>
        {
            if (file == null) throw new WorkIqException(400, "Choose a file.");
            await using var s = file.OpenReadStream();
            return await _templates.CreateAsync(_user.CompanyId, _user.UserId, file.FileName, s, name, description, ct);
        });

    /// <summary>Company admins: save a WorkIQ file as an organization template.</summary>
    [WorkIqScope("workiqTemplateManage")]
    [HttpPost("templates/from-file")]
    public Task<ActionResult> TemplateFromFile([FromBody] WorkIqTemplatePayload p, CancellationToken ct) =>
        Run(async () =>
        {
            if (p.FileId == null) throw new WorkIqException(400, "fileId is required.");
            return await _templates.FromFileAsync(_user.CompanyId, _user.UserId, p.FileId.Value, p.Name, p.Description, ct);
        });

    [WorkIqScope("workiqTemplateManage")]
    [HttpPut("templates/{id:guid}")]
    public Task<ActionResult> UpdateTemplate(Guid id, [FromBody] WorkIqTemplatePayload p, CancellationToken ct) =>
        Run(async () =>
        {
            return await _templates.UpdateAsync(_user.CompanyId, id, p.Name, p.Description, ct);
        });

    [WorkIqScope("workiqTemplateManage")]
    [HttpDelete("templates/{id:guid}")]
    public Task<ActionResult> DeleteTemplate(Guid id, CancellationToken ct) =>
        Run(async () =>
        {
            await _templates.DeleteAsync(_user.CompanyId, id, ct);
            return new { deleted = true };
        });

    [WorkIqScope("workiqFileUpload")]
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

    /// <summary>
    /// Explorer › Save to WorkIQ: the grid's rows (an Arrow IPC stream in the body) become an Excel workbook — one sheet
    /// with an Excel table — in My Drive or the given folder. With table=, the catalog table it came from is recorded
    /// as the file's source (lineage), when the person may query it.
    /// </summary>
    [WorkIqScope("workiqFileCreate")]
    [HttpPost("files/from-data")]
    [DisableFormValueModelBinding]
    [RequestSizeLimit(1L << 30)]
    public Task<ActionResult> FromData([FromQuery] string name, [FromQuery] Guid? parentId, [FromQuery] string? table, [FromQuery] long? product, [FromQuery] string? sheet, CancellationToken ct) =>
        Run(async () =>
        {
            var fileName = (string.IsNullOrWhiteSpace(name) ? "Query result" : name.Trim());
            if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) fileName += ".xlsx";
            var tmp = Path.Combine(Path.GetTempPath(), "vp-xlsx-" + Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                long rows;
                await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16))
                    rows = await XlsxFromArrow.WriteAsync(Request.Body, fs, sheet ?? Path.GetFileNameWithoutExtension(fileName), ct);
                WorkIqFileDto file;
                await using (var fs = System.IO.File.OpenRead(tmp))
                    file = await _svc.CreateFileAsync(_user.CompanyId, _user.UserId, parentId, fileName, fs, ct);
                // lineage: the data product the query ran in (when it is this company's) and the table, when the person may query it
                var sources = new List<(string, string)>();
                if (product is > 0 && await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>().Products
                        .AnyAsync(x => x.Id == product && x.CompanyId == _user.CompanyId, ct))
                    sources.Add(("product", product.Value.ToString()));
                if (!string.IsNullOrWhiteSpace(table))
                {
                    var guard = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard>();
                    if (await guard.DenyReasonAsync(table, "repositoryQuery", User, ct) == null) sources.Add(("table", table));
                }
                if (sources.Count > 0) await _links.RecordAsync(_user.CompanyId, _user.UserId, "workiq_file", file.Id.ToString(), sources, "dataset", ct);
                return new { file, rows };
            }
            finally { try { System.IO.File.Delete(tmp); } catch { } }
        });

    /// <summary>Save sheet to database: the connections it can go to and the suggested connection and name.</summary>
    [HttpGet("files/{id:guid}/to-database")]
    public Task<ActionResult> ToDatabaseSuggest(Guid id, CancellationToken ct) =>
        Run(() => HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Data.SheetToTableService>().SuggestAsync(_user.CompanyId, _user.UserId, id, ct));

    /// <summary>
    /// Save sheet to database (Sigma-style input table): one sheet of this spreadsheet — with the columns and formulas
    /// added in it — becomes a table in the chosen connection. Saving again replaces the table this file created.
    /// </summary>
    [HttpPost("files/{id:guid}/to-database")]
    public Task<ActionResult> ToDatabase(Guid id, [FromBody] ValuePulse.Backend.API.Services.Data.SheetToTableRequest p, CancellationToken ct) =>
        Run(() => HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.Data.SheetToTableService>().SaveAsync(_user.CompanyId, _user.UserId, User, id, p, ct));

    [HttpGet("files/{id:guid}/content")]
    public async Task<ActionResult> Content(Guid id, CancellationToken ct, [FromQuery] bool thumb = false)
    {
        try
        {
            var (s, name, type) = await _svc.ReadAsync(_user.CompanyId, _user.UserId, id, ct, markOpened: !thumb);
            Response.Headers.CacheControl = "no-store";
            // media: never sniffed, and a picture (an SVG can hold a script) is served sandboxed so nothing in it runs
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Content-Security-Policy"] = "sandbox; default-src 'none'; style-src 'unsafe-inline'";
            // range processing: video and audio seek without downloading the whole file (the access check above is the same)
            return File(s, type, name, enableRangeProcessing: true);
        }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    /// <summary>The videos and audio files a Word document links to, each with whether this person may play it (a placeholder when not).</summary>
    [HttpGet("files/{id:guid}/media")]
    public Task<ActionResult> DocumentMedia(Guid id, CancellationToken ct) =>
        Run(() => _svc.MediaInDocumentAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpPut("files/{id:guid}/content")]
    [DisableFormValueModelBinding]
    [RequestSizeLimit(WorkIqService.MaxUploadBytes + 1024 * 1024)]
    public Task<ActionResult> SaveContent(Guid id, CancellationToken ct) =>
        Run(() => _svc.SaveContentAsync(_user.CompanyId, _user.UserId, id, Request.Body, ct));

    [HttpGet("files/{id:guid}/versions")]
    public Task<ActionResult> Versions(Guid id, CancellationToken ct) => Run(() => _svc.VersionsAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpGet("files/{id:guid}/versions/{version:int}/content")]
    public async Task<ActionResult> VersionContent(Guid id, int version, CancellationToken ct)
    {
        try
        {
            var (s, name, type) = await _svc.ReadVersionAsync(_user.CompanyId, _user.UserId, id, version, ct);
            Response.Headers.CacheControl = "no-store";
            return File(s, type, name);
        }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpPost("files/{id:guid}/versions/{version:int}/restore")]
    public Task<ActionResult> RestoreVersion(Guid id, int version, CancellationToken ct) =>
        Run(() => _svc.RestoreVersionAsync(_user.CompanyId, _user.UserId, id, version, ct));

    [HttpPatch("files/{id:guid}")]
    public Task<ActionResult> Update(Guid id, [FromBody] WorkIqUpdatePayload p, CancellationToken ct) =>
        Run(() => _svc.UpdateAsync(_user.CompanyId, _user.UserId, id, p.Name, p.Starred, p.Trashed, p.Move, p.ParentId, ct));

    [WorkIqScope("workiqFileCreate")]
    [HttpPost("files/{id:guid}/duplicate")]
    public Task<ActionResult> Duplicate(Guid id, CancellationToken ct) => Run(() => _svc.DuplicateAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpDelete("files/{id:guid}")]
    public Task<ActionResult> DeleteForever(Guid id, CancellationToken ct) =>
        Run(async () => { await _svc.DeleteForeverAsync(_user.CompanyId, _user.UserId, id, ct); await _links.ForgetTargetAsync(_user.CompanyId, "workiq_file", id.ToString(), ct); return new { deleted = true }; });

    [HttpPut("files/{id:guid}/public-link")]
    public Task<ActionResult> PublicLink(Guid id, [FromBody] WorkIqPublicLinkPayload p, CancellationToken ct) =>
        // turning a link off is always allowed; turning one on needs the role permission
        !string.IsNullOrWhiteSpace(p.Role) && !JwtScopeClaims.HasScope(User, "workiq", "workiqPublicLink")
            ? Task.FromResult<ActionResult>(StatusCode(403, new { message = "Your role doesn't allow public links in WorkIQ. Ask an admin to update your role." }))
            : Run(() => _svc.SetPublicLinkAsync(_user.CompanyId, _user.UserId, id, p.Role, ct));

    // ---- assistant (writing tasks on the open file; data research goes through PulseIQ) ----

    [WorkIqScope("workiqAIAssist")]
    [HttpPost("files/{id:guid}/assist")]
    public Task<ActionResult> Assist(Guid id, [FromBody] WorkIqAssistPayload p, CancellationToken ct) =>
        Run(async () =>
        {
            var f = await _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct); // needs access to the file
            return new { html = await _assistant.AskAsync(_user.CompanyId, f.Kind, f.Name, p.Prompt, p.Document, p.Selection, ct, p.Mode, null, p.Research, _user.UserId) };
        });

    /// <summary>
    /// The same answer, streamed as it is written (text/plain, the HTML fragment piece by piece), so the editor can write it
    /// into the document live: each finished paragraph, heading, list or table goes in as soon as it closes.
    /// </summary>
    [WorkIqScope("workiqAIAssist")]
    [HttpPost("files/{id:guid}/assist/stream")]
    public async Task AssistStream(Guid id, [FromBody] WorkIqAssistPayload p, CancellationToken ct)
    {
        WorkIqFileDto f;
        try { f = await _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct); }
        catch (WorkIqException ex) { Response.StatusCode = ex.Status; await Response.WriteAsync(ex.Message, ct); return; }
        Response.ContentType = "text/plain; charset=utf-8";
        Response.Headers["Cache-Control"] = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";
        await Response.StartAsync(ct);
        var sent = false;
        try
        {
            await _assistant.AskAsync(_user.CompanyId, f.Kind, f.Name, p.Prompt, p.Document, p.Selection, ct, p.Mode, research: p.Research, userId: _user.UserId, onDelta: async delta =>
            {
                sent = true;
                await Response.WriteAsync(delta, ct);
                await Response.Body.FlushAsync(ct);
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // the stream has started: the error goes in-band, marked so the editor doesn't write it into the file
            await Response.WriteAsync((sent ? "\n" : "") + "\u0001ERROR:" + ex.Message, ct);
        }
    }

    /// <summary>A suggested name for a file that's still "Untitled …", from its content.</summary>
    [WorkIqScope("workiqAIAssist")]
    [HttpPost("files/{id:guid}/title")]
    public Task<ActionResult> Title(Guid id, [FromBody] WorkIqTitlePayload p, CancellationToken ct) =>
        Run(async () =>
        {
            var f = await _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct); // needs access to the file
            return new { title = await _assistant.TitleAsync(_user.CompanyId, f.Kind, p.Text, ct) };
        });

    /// <summary>The PulseIQ router: which action a request in WorkIQ needs.</summary>
    [WorkIqScope("workiqAIAssist")]
    [HttpPost("route")]
    public Task<ActionResult> Route([FromBody] WorkIqRoutePayload p, CancellationToken ct) =>
        Run(() => _assistant.RouteAsync(_user.CompanyId, p.Kind, p.Prompt, p.HasSources, ct));

    [WorkIqScope("workiqAIAssist")]
    [HttpPost("search")]
    public Task<ActionResult> Search([FromBody] WorkIqSearchPayload p, CancellationToken ct) =>
        Run(() => _assistant.SearchAsync(_user.CompanyId, _user.UserId, p.Scope == "catalog" ? "catalog" : "files", p.Query, ct));

    /// <summary>
    /// "@" in Ask WorkIQ: what the person can point PulseIQ at, by name: data products (360 and assets), BI dashboards,
    /// KPIs, tables and WorkIQ files they can open.
    /// </summary>
    /// <summary>Data products for "Load from data source": this company's 360 products and assets the person may read, by name.</summary>
    [HttpGet("data/products")]
    public async Task<ActionResult> DataProducts([FromQuery] string? q, CancellationToken ct)
    {
        var db = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var access = HttpContext.RequestServices.GetRequiredService<IResourceAccessEvaluator>();
        var term = (q ?? "").Trim().ToLower();
        var list = await db.Products.AsNoTracking()
            .Where(p => p.CompanyId == _user.CompanyId && (p.Kit == "360" || p.RepositoryId != null))
            .Where(p => term == "" || p.Name.ToLower().Contains(term))
            .OrderBy(p => p.Kit == "360" ? 0 : 1).ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.Kit, p.Assets })
            .Take(40).ToListAsync(ct);
        var shown = new List<object>();
        foreach (var p in list)
        {
            if (shown.Count >= 15) break;
            if (!await access.HasProductPermissionAsync(p.Id, "productDetailsRead", User, ct)) continue;
            shown.Add(new { id = p.Id, name = p.Name, kind = p.Kit == "360" ? "product" : "asset", tables = p.Kit == "360" ? p.Assets?.Count ?? 0 : 1 });
        }
        return Ok(shown);
    }

    /// <summary>A data product's tables (a 360 product's assets, or the asset's own table): what "Load from data source" loads, a tab each.
    /// Rows are then queried per table through /repository/{id}/query/arrow, which applies the table's own access rules.</summary>
    [HttpGet("data/products/{id:long}/tables")]
    public async Task<ActionResult> DataProductTables(long id, CancellationToken ct)
    {
        var db = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var access = HttpContext.RequestServices.GetRequiredService<IResourceAccessEvaluator>();
        var p = await db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _user.CompanyId, ct);
        if (p == null) return NotFound(new { message = "Data product not found." });
        if (!await access.HasProductPermissionAsync(id, "productDetailsRead", User, ct)) return StatusCode(403, new { message = "You don't have access to this data product." });
        var ids = p.Kit == "360" ? (p.Assets ?? new()) : new List<long> { p.Id };
        var assets = await db.Products.AsNoTracking()
            .Where(x => ids.Contains(x.Id) && x.CompanyId == _user.CompanyId && x.RepositoryId != null)
            .Select(x => new { x.Id, x.Name, x.RepositoryId })
            .ToListAsync(ct);
        return Ok(new
        {
            id = p.Id,
            name = p.Name,
            tables = assets.OrderBy(x => ids.IndexOf(x.Id)).Select(x => new { assetId = x.Id, name = x.Name, tableId = x.RepositoryId!.Replace("Table/", "") }),
        });
    }

    [HttpGet("mentions")]
    public async Task<ActionResult> Mentions([FromQuery] string? q, [FromServices] ValuePulse.Backend.API.Service.InternalSearchService search, CancellationToken ct)
    {
        var query = (q ?? "").Trim();
        if (query.Length == 0) return Ok(Array.Empty<object>());
        var catalog = new List<object>();
        try
        {
            var all = await search.SearchEverythingAsync(query, new[] { "product", "dashboard", "kpi", "table" }, _user.CompanyId, _user.UserId, ct);
            // a short "@" prefix ("pri") matches some word in almost any long description or glossary ("Privacy"):
            // in the picker people type names, so short queries must start a word of the name
            var shortQuery = query.Length < 4;
            bool NameMatches(string? name) => !shortQuery || System.Text.RegularExpressions.Regex.IsMatch(name ?? "", @"(^|[^\p{L}\p{N}])" + System.Text.RegularExpressions.Regex.Escape(query), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (var g in all.Groups)
                foreach (var h in g.Hits.Where(h => NameMatches(h.Name)).Take(g.Key == "products" ? 6 : 4))
                    catalog.Add(new
                    {
                        kind = h.Kind == "product" ? (h.Badge == "360" ? "product" : "asset") : h.Kind is "dashboard" or "kpi" or "table" ? h.Kind : "file",
                        id = h.Id, name = h.Name, subtitle = h.Subtitle, route = h.Route,
                        // trust: the picker lists certified and much-used first and marks deprecated assets (counts only)
                        certified = h.Trust?.Certified == true,
                        deprecated = h.Trust?.Deprecated == null ? null : new { reason = h.Trust.Deprecated.Reason, at = h.Trust.Deprecated.At, retireOn = h.Trust.Deprecated.RetireOn, replacementId = h.Trust.Deprecated.ReplacementId, replacementName = h.Trust.Deprecated.ReplacementName },
                        usage = h.Trust == null ? null : new { queries = h.Trust.Usage.Queries, boards = h.Trust.Usage.Boards, people = h.Trust.Usage.People },
                    });
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* the files still come */ _ = ex; }
        var files = new List<object>();
        try
        {
            foreach (var f in (await _assistant.SearchAsync(_user.CompanyId, _user.UserId, "files", query, ct)).Take(5))
                files.Add(new { kind = "file", id = f.Id, name = f.Name, subtitle = f.Type, route = f.Route });
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
        return Ok(catalog.Concat(files).Take(16));
    }

    [WorkIqScope("workiqAIAssist")]
    [HttpPost("files/{id:guid}/polish")]
    public Task<ActionResult> Polish(Guid id, [FromBody] WorkIqPolishPayload? p, CancellationToken ct) =>
        Run(() => _svc.PolishAsync(_user.CompanyId, _user.UserId, id, p?.Palette, ct));

    [HttpGet("palettes")]
    public ActionResult Palettes() => Ok(WorkIqPolisher.Palettes);

    // ---- home, counts, labels, Ask WorkIQ ----

    [HttpGet("home")]
    public Task<ActionResult> Home(CancellationToken ct) => Run(() => _svc.HomeAsync(_user.CompanyId, _user.UserId, ct));

    [HttpGet("counts")]
    public Task<ActionResult> Counts(CancellationToken ct) => Run(() => _svc.CountsAsync(_user.CompanyId, _user.UserId, ct));

    [HttpPost("labels")]
    public Task<ActionResult> NewLabel([FromBody] WorkIqLabelPayload p, CancellationToken ct) => Run(() => _svc.SaveLabelAsync(_user.CompanyId, _user.UserId, null, p.Name, p.Color, ct));

    [HttpPut("labels/{id:long}")]
    public Task<ActionResult> EditLabel(long id, [FromBody] WorkIqLabelPayload p, CancellationToken ct) => Run(() => _svc.SaveLabelAsync(_user.CompanyId, _user.UserId, id, p.Name, p.Color, ct));

    [HttpDelete("labels/{id:long}")]
    public Task<ActionResult> DeleteLabel(long id, CancellationToken ct) => Run(async () => { await _svc.DeleteLabelAsync(_user.UserId, id, ct); return new { deleted = true }; });

    [HttpPut("files/{id:guid}/labels")]
    public Task<ActionResult> FileLabel(Guid id, [FromBody] WorkIqFileLabelPayload p, CancellationToken ct) =>
        Run(() => _svc.SetLabelAsync(_user.CompanyId, _user.UserId, id, p.LabelId, p.On, ct));

    /// <summary>Ask WorkIQ: an answer from the files you can open, with citations.</summary>
    [WorkIqScope("workiqAIAssist")]
    [HttpPost("ask")]
    public Task<ActionResult> Ask([FromBody] WorkIqAskPayload p, CancellationToken ct) => Run(() => _assistant.AskFilesAsync(_user.CompanyId, _user.UserId, p.Question, ct));

    // ---- sharing with people ----

    [HttpGet("people")]
    public Task<ActionResult> People([FromQuery] string? q, CancellationToken ct) => Run(() => _svc.PeopleAsync(_user.CompanyId, _user.UserId, q, ct));

    [HttpGet("files/{id:guid}/access")]
    public Task<ActionResult> Access(Guid id, CancellationToken ct) => Run(() => _svc.AccessListAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpPut("files/{id:guid}/access")]
    public Task<ActionResult> Share(Guid id, [FromBody] WorkIqSharePayload p, CancellationToken ct) =>
        // removing someone is always allowed; giving access needs the role permission
        !string.IsNullOrWhiteSpace(p.Role) && !JwtScopeClaims.HasScope(User, "workiq", "workiqFileShare")
            ? Task.FromResult<ActionResult>(StatusCode(403, new { message = "Your role doesn't allow sharing in WorkIQ. Ask an admin to update your role." }))
            : !string.IsNullOrWhiteSpace(p.TeamKey)
                ? Run(() => _svc.SetTeamShareAsync(_user.CompanyId, _user.UserId, id, p.TeamKey!, p.Role, ct))
                : Run(async () =>
                {
                    var list = await _svc.SetShareAsync(_user.CompanyId, _user.UserId, id, p.UserId, p.Role, ct);
                    // sharing with someone answers their pending request
                    if (!string.IsNullOrWhiteSpace(p.Role)) await _requests.CloseAsync(_user.CompanyId, id, p.UserId, _user.UserId, ct);
                    return list;
                });

    /// <summary>Add a comment (commenters and up): written into the file by the server at the selection
    /// (Word paragraph, Excel cell, PowerPoint slide); the content itself never changes.</summary>
    [HttpPost("files/{id:guid}/comments")]
    public Task<ActionResult> AddComment(Guid id, [FromBody] WorkIqCommentPayload p, CancellationToken ct) =>
        Run(() => _svc.AddCommentAsync(_user.CompanyId, _user.UserId, id, p.Text,
            new WorkIqCommentAnchor { Block = p.Block, Sheet = p.Sheet, Cell = p.Cell, Slide = p.Slide }, ct));

    // ---- comments (Docs style; commenters and up) ----

    [HttpGet("files/{id:guid}/threads")]
    public Task<ActionResult> Threads(Guid id, [FromServices] WorkIqComments comments, CancellationToken ct) =>
        Run(() => comments.ListAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpPost("files/{id:guid}/threads")]
    public Task<ActionResult> NewComment(Guid id, [FromBody] WorkIqComments.CreateInput p, [FromServices] WorkIqComments comments, CancellationToken ct) =>
        Run(() => comments.CreateAsync(_user.CompanyId, _user.UserId, id, p, ct));

    public sealed class WorkIqCommentEdit { public string Text { get; set; } = ""; }
    public sealed class WorkIqResolve { public bool Resolved { get; set; } = true; }

    [HttpPatch("files/{id:guid}/threads/{cid:guid}")]
    public Task<ActionResult> EditComment(Guid id, Guid cid, [FromBody] WorkIqCommentEdit p, [FromServices] WorkIqComments comments, CancellationToken ct) =>
        Run(async () => { await comments.EditAsync(_user.CompanyId, _user.UserId, id, cid, p.Text, ct); return new { ok = true }; });

    [HttpDelete("files/{id:guid}/threads/{cid:guid}")]
    public Task<ActionResult> DeleteComment(Guid id, Guid cid, [FromServices] WorkIqComments comments, CancellationToken ct) =>
        Run(async () => { await comments.DeleteAsync(_user.CompanyId, _user.UserId, id, cid, ct); return new { ok = true }; });

    [HttpPost("files/{id:guid}/threads/{cid:guid}/resolve")]
    public Task<ActionResult> ResolveComment(Guid id, Guid cid, [FromBody] WorkIqResolve p, [FromServices] WorkIqComments comments, CancellationToken ct) =>
        Run(async () => { await comments.ResolveAsync(_user.CompanyId, _user.UserId, id, cid, p.Resolved, ct); return new { ok = true }; });

    public sealed class WorkIqEmailPayload { public string? Subject { get; set; } public string Message { get; set; } = ""; }
    public sealed class WorkIqMentionPayload { public long UserId { get; set; } public string? Text { get; set; } }
    public sealed class WorkIqTabPayload { public string? Name { get; set; } public int? Move { get; set; } }
public sealed class WorkIqVersionNote { public string? Note { get; set; } }

    /// <summary>File › Email collaborators: a message to everyone who can open the file (anyone who can open it may send).</summary>
    [HttpPost("files/{id:guid}/email")]
    public Task<ActionResult> EmailCollaborators(Guid id, [FromBody] WorkIqEmailPayload p, CancellationToken ct) => Run(async () =>
    {
        var message = (p.Message ?? "").Trim();
        if (message.Length == 0) throw new WorkIqException(400, "Write a message first.");
        if (message.Length > 5000) message = message[..5000];
        var access = await _svc.AccessListAsync(_user.CompanyId, _user.UserId, id, ct);
        var people = access.Where(e => e.TeamKey == null).Select(e => e.UserId).ToList();
        var f = await _svc.GetAsync(_user.CompanyId, _user.UserId, id, ct);
        var subject = string.IsNullOrWhiteSpace(p.Subject) ? f.Name : p.Subject!.Trim();
        var sent = await HttpContext.RequestServices.GetRequiredService<WorkIqNotify>().CollaboratorsAsync(_user.CompanyId, _user.UserId, id, people, subject, message, ct);
        return new { sent };
    });

    /// <summary>A person @mentioned in the file (smart chip): they get an email; someone who can't open the file is reported
    /// so the writer can share it.</summary>
    [HttpPost("files/{id:guid}/mention")]
    public Task<ActionResult> Mention(Guid id, [FromBody] WorkIqMentionPayload p, CancellationToken ct) => Run(async () =>
    {
        await _svc.RequireAsync(_user.CompanyId, _user.UserId, id, WorkIqService.Editor, ct);
        var canOpen = true;
        try { await _svc.RequireAsync(_user.CompanyId, p.UserId, id, WorkIqService.Viewer, ct); }
        catch (WorkIqException) { canOpen = false; }
        if (canOpen)
            await HttpContext.RequestServices.GetRequiredService<WorkIqNotify>().CommentAsync(_user.CompanyId, _user.UserId, p.UserId, id, Guid.Empty, "mentioned", null, null,
                string.IsNullOrWhiteSpace(p.Text) ? "mentioned you in this file." : p.Text!, ct);
        return new { emailed = canOpen, noAccess = !canOpen };
    });

    /// <summary>File › Version history › Name current version (editors).</summary>
    // ---------------------------------------------------------------- document tabs
    [HttpGet("files/{id:guid}/tabs")]
    public Task<ActionResult> Tabs(Guid id, CancellationToken ct) => Run(() => _svc.TabsAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpPost("files/{id:guid}/tabs")]
    public Task<ActionResult> AddTab(Guid id, [FromBody] WorkIqTabPayload p, CancellationToken ct) =>
        Run(() => _svc.AddTabAsync(_user.CompanyId, _user.UserId, id, p.Name, ct));

    [HttpPatch("files/{id:guid}/tabs/{tabId:guid}")]
    public Task<ActionResult> UpdateTab(Guid id, Guid tabId, [FromBody] WorkIqTabPayload p, CancellationToken ct) =>
        Run(async () =>
        {
            if (p.Name != null) await _svc.RenameTabAsync(_user.CompanyId, _user.UserId, id, tabId, p.Name, ct);
            if (p.Move is int by && by != 0) await _svc.MoveTabAsync(_user.CompanyId, _user.UserId, id, tabId, by, ct);
            return await _svc.TabsAsync(_user.CompanyId, _user.UserId, id, ct);
        });

    [HttpDelete("files/{id:guid}/tabs/{tabId:guid}")]
    public Task<ActionResult> DeleteTab(Guid id, Guid tabId, CancellationToken ct) =>
        Run(async () => { await _svc.DeleteTabAsync(_user.CompanyId, _user.UserId, id, tabId, ct); return new { deleted = true }; });

    /// <summary>The whole document as one Word file: every tab, each from a new page.</summary>
    [HttpGet("files/{id:guid}/combined")]
    public async Task<ActionResult> Combined(Guid id, CancellationToken ct)
    {
        try
        {
            var (bytes, name) = await _svc.CombinedAsync(_user.CompanyId, _user.UserId, id, ct);
            Response.Headers.CacheControl = "no-store";
            return File(bytes, WorkIqService.ContentTypeOf(name), name);
        }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpPatch("files/{id:guid}/versions/{version:int}")]
    public Task<ActionResult> NameVersion(Guid id, int version, [FromBody] WorkIqVersionNote p, CancellationToken ct) => Run(async () =>
    {
        await _svc.RequireAsync(_user.CompanyId, _user.UserId, id, WorkIqService.Editor, ct);
        var db = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var v = await db.WorkIqFileVersions.FirstOrDefaultAsync(x => x.FileId == id && x.Version == version, ct) ?? throw new WorkIqException(404, "That version doesn't exist.");
        var note = (p.Note ?? "").Trim();
        v.Note = note.Length == 0 ? null : note.Length > 64 ? note[..64] : note;
        await db.SaveChangesAsync(ct);
        return new { version, note = v.Note };
    });

    /// <summary>Teams to share with (Access Management), with head counts.</summary>
    [HttpGet("teams")]
    public Task<ActionResult> Teams(CancellationToken ct) => Run(() => _svc.TeamsAsync(_user.CompanyId, ct));

    /// <summary>Access requests waiting on me (files I own), newest first.</summary>
    [HttpGet("requests")]
    public Task<ActionResult> Requests(CancellationToken ct) => Run(() => _requests.PendingForOwnerAsync(_user.CompanyId, _user.UserId, null, ct));

    /// <summary>Pending requests for one file (its owner).</summary>
    [HttpGet("files/{id:guid}/requests")]
    public Task<ActionResult> FileRequests(Guid id, CancellationToken ct) => Run(async () =>
    {
        await _svc.RequireAsync(_user.CompanyId, _user.UserId, id, WorkIqService.Owner, ct);
        return await _requests.PendingForOwnerAsync(_user.CompanyId, _user.UserId, id, ct);
    });

    /// <summary>Approve (shares with the requested or chosen role) or deny a request; the requester gets an email.</summary>
    [HttpPost("requests/{rid:guid}/decide")]
    public Task<ActionResult> Decide(Guid rid, [FromBody] WorkIqDecidePayload p, CancellationToken ct) =>
        p.Approve && !JwtScopeClaims.HasScope(User, "workiq", "workiqFileShare")
            ? Task.FromResult<ActionResult>(StatusCode(403, new { message = "Your role doesn't allow sharing in WorkIQ. Ask an admin to update your role." }))
            : Run(() => _requests.DecideAsync(_user.CompanyId, _user.UserId, rid, p.Approve, p.Role, p.Message, ct));

    public sealed class WorkIqNotifyPayload { public long UserId { get; set; } public string Role { get; set; } = "viewer"; public string? Message { get; set; } }
    public sealed class WorkIqRequestPayload { public string Role { get; set; } = "editor"; public string? Message { get; set; } }

    /// <summary>After sharing: email the person through CollabIQ ("X shared a document with you"). Owners only; the
    /// person must already have the access named.</summary>
    [HttpPost("files/{id:guid}/notify")]
    public Task<ActionResult> NotifyShared(Guid id, [FromBody] WorkIqNotifyPayload p, [FromServices] ValuePulse.Backend.API.Services.WorkIq.WorkIqNotify notify, CancellationToken ct) =>
        Run(async () =>
        {
            await _svc.RequireAsync(_user.CompanyId, _user.UserId, id, WorkIqService.Owner, ct);
            var why = await notify.SharedAsync(_user.CompanyId, _user.UserId, p.UserId, id, p.Role, p.Message, ct);
            return new { sent = why == null, reason = why };
        });

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> RequestSeen = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, List<DateTime>> RequestLog = new();

    /// <summary>Ask the owner for access, like Drive's "Request access": from viewers and commenters, and from people
    /// with no access at all (the page that says the file isn't shared with them). Always answers "sent" right away and
    /// reveals nothing about the file; the email goes out in the background, and only for a real file in the person's
    /// company that isn't in the trash. Limited to one request per file every 15 minutes and 10 an hour per person.</summary>
    [HttpPost("files/{id:guid}/request-access")]
    public ActionResult RequestAccess(Guid id, [FromBody] WorkIqRequestPayload p, [FromServices] IServiceScopeFactory scopes)
    {
        var (companyId, userId) = (_user.CompanyId, _user.UserId);
        var now = DateTime.UtcNow;
        var role = p.Role is "viewer" or "commenter" or "editor" ? p.Role : "editor";
        var message = (p.Message ?? "").Trim();
        if (message.Length > 1000) message = message[..1000];
        var log = RequestLog.GetOrAdd(userId, _ => new List<DateTime>());
        lock (log)
        {
            log.RemoveAll(t => now - t > TimeSpan.FromHours(1));
            if (log.Count >= 10) return StatusCode(429, new { message = "You've sent a lot of requests. Try again in a little while." });
            if (RequestSeen.TryGetValue($"{userId}:{id}", out var last) && now - last < TimeSpan.FromMinutes(15))
                return Ok(new { sent = true, already = true });
            log.Add(now);
            RequestSeen[$"{userId}:{id}"] = now;
        }
        // resolved now: the background task must not touch the request after it returns
        var logger = HttpContext?.RequestServices?.GetService<ILogger<WorkIqController>>();
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
                var f = await db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId && x.TrashedAt == null);
                if (f == null || f.OwnerUserId == userId) return;   // nothing to ask for: stay silent
                await scope.ServiceProvider.GetRequiredService<WorkIqAccessRequests>().RecordAsync(companyId, userId, id, role, message, CancellationToken.None);
                var why = await scope.ServiceProvider.GetRequiredService<WorkIqNotify>().AccessRequestedAsync(companyId, userId, id, role, message, CancellationToken.None);
                if (why != null) logger?.LogWarning("WorkIQ access request for file {FileId} by user {UserId} not sent: {Reason}", id, userId, why);
            }
            catch (Exception ex) { logger?.LogWarning(ex, "WorkIQ access request for file {FileId} by user {UserId} failed", id, userId); }
        });
        return Ok(new { sent = true });
    }

    // ---- Computers (WorkIQ for desktop) ----

    [HttpGet("devices")]
    public Task<ActionResult> Devices(CancellationToken ct) => Run(() => _sync.DevicesAsync(_user.CompanyId, _user.UserId, ct));

    [WorkIqScope("workiqComputerSync")]
    [HttpPost("devices/pair")]
    public Task<ActionResult> Pair(CancellationToken ct) => Run(async () => { var (code, expires) = await _sync.PairAsync(_user.CompanyId, _user.UserId, ct); return new { code, expires }; });

    [HttpDelete("devices/{id:guid}")]
    public Task<ActionResult> Revoke(Guid id, CancellationToken ct) => Run(async () => { await _sync.RevokeAsync(_user.CompanyId, _user.UserId, id, ct); return new { revoked = true }; });

    /// <summary>The desktop client claims a pairing code (no sign-in: the code is the proof).</summary>
    [AllowAnonymous]
    [HttpPost("sync/claim")]
    public Task<ActionResult> Claim([FromBody] WorkIqClaimPayload p, CancellationToken ct)
    {
        // the code is the only proof: at most 10 tries per address per 10 minutes, so it can't be guessed
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "?";
        var now = DateTime.UtcNow;
        var tries = ClaimTries.GetOrAdd(ip, _ => new Queue<DateTime>());
        lock (tries)
        {
            while (tries.Count > 0 && now - tries.Peek() > TimeSpan.FromMinutes(10)) tries.Dequeue();
            if (tries.Count >= 10) return Task.FromResult<ActionResult>(StatusCode(429, new { message = "Too many pairing attempts. Wait a few minutes and try again." }));
            tries.Enqueue(now);
        }
        return Run(async () => { var (token, device) = await _sync.ClaimAsync(p.Code, p.Name, p.Platform, p.LocalPath, ct); return new { token, device }; });
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Queue<DateTime>> ClaimTries = new();

    private Task<Models.DB.WorkIqDeviceDb> DeviceAsync(CancellationToken ct) => _sync.AuthAsync(Request.Headers["X-WorkIQ-Device"].FirstOrDefault(), ct);

    [AllowAnonymous]
    [HttpGet("sync/manifest")]
    public Task<ActionResult> Manifest(CancellationToken ct) => Run(async () => { var d = await DeviceAsync(ct); return new { device = d.Name, entries = await _sync.ManifestAsync(d, ct) }; });

    [AllowAnonymous]
    [HttpPut("sync/file")]
    [DisableFormValueModelBinding]
    [RequestSizeLimit(WorkIqService.MaxUploadBytes + 1024 * 1024)]
    public Task<ActionResult> SyncUpload([FromQuery] string path, [FromQuery] int? baseVersion, CancellationToken ct) =>
        Run(async () => await _sync.UploadAsync(await DeviceAsync(ct), path, baseVersion, Request.Body, ct));

    [AllowAnonymous]
    [HttpPut("sync/folder")]
    public Task<ActionResult> SyncFolder([FromQuery] string path, CancellationToken ct) => Run(async () => await _sync.MakeFolderAsync(await DeviceAsync(ct), path, ct));

    [AllowAnonymous]
    [HttpGet("sync/file/{id:guid}")]
    public async Task<ActionResult> SyncDownload(Guid id, CancellationToken ct)
    {
        try
        {
            var (s, name, type) = await _sync.DownloadAsync(await DeviceAsync(ct), id, ct);
            return File(s, type, name);
        }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [AllowAnonymous]
    [HttpDelete("sync/file/{id:guid}")]
    public Task<ActionResult> SyncDelete(Guid id, CancellationToken ct) => Run(async () => { await _sync.DeleteAsync(await DeviceAsync(ct), id, ct); return new { trashed = true }; });

    [AllowAnonymous]
    [HttpPost("sync/heartbeat")]
    public Task<ActionResult> Heartbeat([FromBody] WorkIqHeartbeatPayload p, CancellationToken ct) =>
        Run(async () => { await _sync.HeartbeatAsync(await DeviceAsync(ct), p.Files, p.Bytes, ct); return new { ok = true }; });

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
    [DisableFormValueModelBinding]
    [RequestSizeLimit(WorkIqService.MaxUploadBytes + 1024 * 1024)]
    public Task<ActionResult> PublicSave(string token, CancellationToken ct) => Run(() => _svc.SavePublicAsync(token, Request.Body, ct));
}

/// <summary>File bodies are raw bytes: stop ASP.NET reading a form-encoded body into form values first.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DisableFormValueModelBindingAttribute : Attribute, Microsoft.AspNetCore.Mvc.Filters.IResourceFilter
{
    public void OnResourceExecuting(Microsoft.AspNetCore.Mvc.Filters.ResourceExecutingContext context)
    {
        var factories = context.ValueProviderFactories;
        for (var i = factories.Count - 1; i >= 0; i--)
            if (factories[i] is Microsoft.AspNetCore.Mvc.ModelBinding.FormValueProviderFactory
                or Microsoft.AspNetCore.Mvc.ModelBinding.FormFileValueProviderFactory
                or Microsoft.AspNetCore.Mvc.ModelBinding.JQueryFormValueProviderFactory)
                factories.RemoveAt(i);
    }
    public void OnResourceExecuted(Microsoft.AspNetCore.Mvc.Filters.ResourceExecutedContext context) { }
}

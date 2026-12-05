using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>PulseIQ Work: a deck or report from the chat as a native file, downloaded or saved to WorkIQ.</summary>
[ApiController]
[Route("pulseiq/work")]
public class WorkController : ControllerBase
{
    public sealed class FileInput
    {
        public WorkDoc Doc { get; set; } = new();
        /// <summary>pptx | docx | xlsx</summary>
        public string Format { get; set; } = "pptx";
        public Guid? ParentId { get; set; }
        /// <summary>the chat the document was made in: the saved file is remembered on its turn (Open in WorkIQ after a reload)</summary>
        public string? ThreadId { get; set; }
    }

    private readonly WorkIqService _workiq;
    private readonly ICurrentUserContext _user;
    private readonly ValuePulse.Backend.API.Services.Connectors.ConnectorService _connectors;
    private readonly ValuePulse.Backend.API.Services.WorkIq.AssetLinksService _links;
    private readonly ValuePulse.Backend.Repository.Graph.ArangoGraphService _graph;

    public WorkController(WorkIqService workiq, ICurrentUserContext user, ValuePulse.Backend.API.Services.Connectors.ConnectorService connectors,
        ValuePulse.Backend.API.Services.WorkIq.AssetLinksService links, ValuePulse.Backend.Repository.Graph.ArangoGraphService graph)
    {
        _links = links;
        _graph = graph;
        _workiq = workiq; _user = user; _connectors = connectors;
    }

    public sealed class GoogleInput
    {
        public WorkDoc Doc { get; set; } = new();
        /// <summary>pptx | docx | xlsx</summary>
        public string Format { get; set; } = "pptx";
        /// <summary>true: Google Slides, Docs or Sheets (editable in Google); false: the Office file as it is</summary>
        public bool Convert { get; set; } = true;
    }

    private async Task<(string? Token, ActionResult? Problem)> GoogleAsync(CancellationToken ct)
    {
        var token = await _connectors.GoogleWriteTokenAsync(_user.CompanyId, _user.UserId, ct);
        return token != null ? (token, null) : (null, StatusCode(409, new
        {
            message = "Connect Google Drive (or reconnect it) so PulseIQ can save files to your Drive.",
            connect = "google-drive",
        }));
    }

    /// <summary>The deck, report or workbook in the person's Google Drive, as Google Slides, Docs or Sheets (or the Office file).</summary>
    [HttpPost("save-google")]
    public async Task<ActionResult> SaveGoogle([FromBody] GoogleInput input, CancellationToken ct)
    {
        if (input.Format is not ("pptx" or "docx" or "xlsx")) return BadRequest(new { message = "Format must be pptx, docx or xlsx." });
        var (token, problem) = await GoogleAsync(ct);
        if (problem != null) return problem;
        var (bytes, type, ext) = Build(input.Doc, input.Format);
        var convertTo = !input.Convert ? null : input.Format switch
        {
            "pptx" => "application/vnd.google-apps.presentation",
            "docx" => "application/vnd.google-apps.document",
            _ => "application/vnd.google-apps.spreadsheet",
        };
        try
        {
            var (id, name, link) = await ValuePulse.Backend.API.Services.Connectors.BuiltInConnectors.UploadToDriveAsync(token!, WorkFiles.FileName(input.Doc, ext).Replace('_', ' '), bytes, type, convertTo, ct);
            return Ok(new { id, name, link });
        }
        catch (HttpRequestException ex)
        {
            return StatusCode(502, new { message = ex.Message.Contains("403") ? "Google refused the upload: enable the Google Drive API for the sign-in app, or reconnect Google Drive." : "Google Drive didn't accept the file: " + ex.Message });
        }
    }

    public sealed class MicrosoftInput
    {
        public WorkDoc Doc { get; set; } = new();
        /// <summary>pptx | docx | xlsx</summary>
        public string Format { get; set; } = "pptx";
        /// <summary>a SharePoint site id; empty: the person's OneDrive</summary>
        public string? Site { get; set; }
    }

    private async Task<(string? Token, ActionResult? Problem)> MicrosoftAsync(CancellationToken ct)
    {
        var token = await _connectors.MicrosoftWriteTokenAsync(_user.CompanyId, _user.UserId, ct);
        return token != null ? (token, null) : (null, StatusCode(409, new
        {
            message = "Connect OneDrive & SharePoint so PulseIQ can save files there.",
            connect = "sharepoint",
        }));
    }

    private ActionResult MicrosoftFailed(HttpRequestException ex) => StatusCode(502, new
    {
        message = ex.Message.Contains("SPO license")
            ? "Your Microsoft 365 organization has no SharePoint license, so OneDrive and SharePoint aren't available. Assign a plan that includes SharePoint (e.g. Microsoft 365 Business Basic) in the Microsoft 365 admin center."
            : ex.Message.StartsWith("403") || ex.Message.StartsWith("401")
            ? "Microsoft refused: an admin needs to grant Files.ReadWrite.All and Sites.ReadWrite.All to the sign-in app, then reconnect OneDrive & SharePoint."
            : ex.Message.Contains("generalException") || ex.Message.StartsWith("5")
                ? "SharePoint isn't ready yet (Microsoft is still setting it up for your organisation). Try again later."
                : "Microsoft 365 refused the request: " + ex.Message,
    });

    /// <summary>SharePoint sites the person can save to (their OneDrive comes first, as "me").</summary>
    [HttpGet("microsoft-sites")]
    public async Task<ActionResult> MicrosoftSites([FromQuery] string? q, CancellationToken ct)
    {
        var (token, problem) = await MicrosoftAsync(ct);
        if (problem != null) return problem;
        try
        {
            var sites = await ValuePulse.Backend.API.Services.Connectors.BuiltInConnectors.SitesAsync(token!, q, ct);
            return Ok(sites.Select(s => new { id = s.Id, name = s.Name, url = s.Url }));
        }
        catch (HttpRequestException ex) { return MicrosoftFailed(ex); }
    }

    /// <summary>The deck, report or workbook as an Office file in the person's OneDrive or a SharePoint site (folder PulseIQ).</summary>
    [HttpPost("save-microsoft")]
    public async Task<ActionResult> SaveMicrosoft([FromBody] MicrosoftInput input, CancellationToken ct)
    {
        if (input.Format is not ("pptx" or "docx" or "xlsx")) return BadRequest(new { message = "Format must be pptx, docx or xlsx." });
        var (token, problem) = await MicrosoftAsync(ct);
        if (problem != null) return problem;
        var (bytes, type, ext) = Build(input.Doc, input.Format);
        try
        {
            var (id, name, link, where) = await ValuePulse.Backend.API.Services.Connectors.BuiltInConnectors.UploadToMicrosoftAsync(token!, input.Site, "PulseIQ",
                WorkFiles.FileName(input.Doc, ext).Replace('_', ' '), bytes, type, ct);
            return Ok(new { id, name, link, where });
        }
        catch (HttpRequestException ex) { return MicrosoftFailed(ex); }
    }

    /// <summary>A file the browser made (the PDF) into the person's Google Drive.</summary>
    [HttpPost("save-google-file")]
    [RequestSizeLimit(60 * 1024 * 1024)]
    public async Task<ActionResult> SaveGoogleFile([FromQuery] string name, CancellationToken ct)
    {
        var (token, problem) = await GoogleAsync(ct);
        if (problem != null) return problem;
        using var ms = new MemoryStream();
        await Request.Body.CopyToAsync(ms, ct);
        if (ms.Length == 0) return BadRequest(new { message = "No file was sent." });
        var safe = System.Text.RegularExpressions.Regex.Replace(name ?? "PulseIQ.pdf", @"[\\/:*?""<>|]+", " ").Trim();
        try
        {
            var (id, saved, link) = await ValuePulse.Backend.API.Services.Connectors.BuiltInConnectors.UploadToDriveAsync(token!, safe, ms.ToArray(), Request.ContentType ?? "application/pdf", null, ct);
            return Ok(new { id, name = saved, link });
        }
        catch (HttpRequestException ex)
        {
            return StatusCode(502, new { message = "Google Drive didn't accept the file: " + ex.Message });
        }
    }

    private static (byte[] Bytes, string Type, string Ext) Build(WorkDoc d, string format) => format switch
    {
        "docx" => (WorkFiles.Docx(d), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "docx"),
        "xlsx" => (WorkFiles.Xlsx(d), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx"),
        _ => (WorkFiles.Pptx(d), "application/vnd.openxmlformats-officedocument.presentationml.presentation", "pptx"),
    };

    [HttpPost("file")]
    public ActionResult File([FromBody] FileInput input)
    {
        if (input.Format is not ("pptx" or "docx" or "xlsx")) return BadRequest(new { message = "Format must be pptx, docx or xlsx." });
        var (bytes, type, ext) = Build(input.Doc, input.Format);
        return File(bytes, type, WorkFiles.FileName(input.Doc, ext));
    }

    /// <summary>The file in the person's WorkIQ drive (My Drive, or the folder given), ready to edit and share.</summary>
    [WorkIqScope("workiqFileCreate")]
    [HttpPost("save")]
    public async Task<ActionResult> Save([FromBody] FileInput input, CancellationToken ct)
    {
        if (input.Format is not ("pptx" or "docx" or "xlsx")) return BadRequest(new { message = "Format must be pptx, docx or xlsx." });
        try
        {
            var (bytes, _, ext) = Build(input.Doc, input.Format);
            using var ms = new MemoryStream(bytes);
            // older PulseIQ files at the top of My files join them (once)
            try { await _workiq.OrganizePulseIqAsync(_user.CompanyId, _user.UserId, ct); } catch { /* tidying never blocks a save */ }
            // no folder given: PulseIQ's own folder, by kind (PulseIQ / Documents, Presentations, Spreadsheets)
            var parent = input.ParentId ?? await _workiq.FolderPathAsync(_user.CompanyId, _user.UserId,
                new[] { "PulseIQ", ext switch { "docx" => "Documents", "xlsx" => "Spreadsheets", _ => "Presentations" } }, ct);
            var saved = await _workiq.CreateFileAsync(_user.CompanyId, _user.UserId, parent, WorkFiles.FileName(input.Doc, ext).Replace('_', ' '), ms, ct);
            // what the figures came from becomes the file's "Built from" (lineage); never blocks the save
            var from = (input.Doc.Lineage ?? new()).Where(l => l.Kind is "product" or "table" && !string.IsNullOrWhiteSpace(l.Id))
                .Select(l => (l.Kind, l.Id)).Distinct().ToList();
            if (from.Count > 0)
                try { await _links.RecordAsync(_user.CompanyId, _user.UserId, "workiq_file", saved.Id.ToString(), from, "research", ct); } catch { }
            try { await RememberSavedAsync(input, saved.Id.ToString(), saved.Name); } catch (Exception ex) { Console.Error.WriteLine("Work save: remembering the file on the chat failed: " + ex.Message); }
            return Ok(saved);
        }
        catch (WorkIqException ex)
        {
            return StatusCode(ex.Status, new { message = ex.Message });
        }
    }

    public sealed class SavedInput
    {
        public WorkDoc Doc { get; set; } = new();
        public string Format { get; set; } = "pdf";
        public string? ThreadId { get; set; }
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
    }

    /// <summary>A copy saved by the browser itself (the PDF is rendered there and uploaded): remember it on the chat's turn.</summary>
    [HttpPost("saved")]
    public async Task<ActionResult> Saved([FromBody] SavedInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Id) || input.Format is not ("pdf" or "pptx" or "docx" or "xlsx")) return BadRequest();
        await RememberSavedAsync(new FileInput { Doc = input.Doc, Format = input.Format, ThreadId = input.ThreadId }, input.Id, input.Name);
        return NoContent();
    }

    /// <summary>
    /// The chat's document chunk keeps which WorkIQ file it was saved as ({"saved":{"docx":{"id","name"}}}), so the panel
    /// shows "Open in WorkIQ" instead of "Save to WorkIQ" after a reload. Only the person's own chat; the doc is matched
    /// by title and date (the same key the panel uses).
    /// </summary>
    private async Task RememberSavedAsync(FileInput input, string id, string name)
    {
        if (string.IsNullOrEmpty(input.ThreadId)) return;
        var thread = await _graph.GetVertexByKeyAsync<ValuePulse.Backend.Models.Graph.ThreadVertex>("Threads", input.ThreadId);
        if (thread?.Conversations == null || thread.CompanyId != _user.CompanyId || thread.OwnerId != _user.UserId) return;
        var changed = false;
        foreach (var chunk in thread.Conversations.SelectMany(c => c.Chunks ?? new()).OfType<ValuePulse.Backend.API.Hubs.Mapper.FormatDocumentDto>())
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(chunk.Data) is not System.Text.Json.Nodes.JsonObject doc) continue;
            if ((string?)doc["title"] != input.Doc.Title || (string?)doc["date"] != input.Doc.Date) continue;
            var savedMap = doc["saved"] as System.Text.Json.Nodes.JsonObject ?? new System.Text.Json.Nodes.JsonObject();
            savedMap[input.Format] = new System.Text.Json.Nodes.JsonObject { ["id"] = id, ["name"] = name };
            doc["saved"] = savedMap;
            chunk.Data = doc.ToJsonString();
            changed = true;
        }
        if (changed) await _graph.UpdateVertexAsync("Threads", input.ThreadId, thread);
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

public sealed class WorkIqDrawingPayload
{
    public string? Name { get; set; }
    public Guid? ParentId { get; set; }
    /// <summary>Flowchart, sequence or class diagram text; drawn by the first browser that opens the drawing.</summary>
    public string? Mermaid { get; set; }
    /// <summary>Excalidraw JSON (elements, appState, files).</summary>
    public JsonElement? Excalidraw { get; set; }
    /// <summary>The pictures of this version, rendered by the editor.</summary>
    public string? Png { get; set; }
    public string? Svg { get; set; }
    /// <summary>The version the change was made from: refused if the drawing moved on since.</summary>
    public int? BaseVersion { get; set; }
}

public sealed class WorkIqDrawingDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public int Version { get; set; }
    public string Role { get; set; } = "";
    /// <summary>True when this version has a picture to export or insert.</summary>
    public bool Drawn { get; set; }
    public bool Pending { get; set; }
    public string Description { get; set; } = "";
    public string? Mermaid { get; set; }
    public JsonNode? Excalidraw { get; set; }
}

public sealed class WorkIqDocDrawingDto
{
    public Guid DrawingId { get; set; }
    /// <summary>The version whose picture the document holds.</summary>
    public int InsertedVersion { get; set; }
    /// <summary>Null when the person can't open the drawing: they see the picture, nothing else.</summary>
    public string? Name { get; set; }
    public int? CurrentVersion { get; set; }
    public string? ChangedBy { get; set; }
    public bool? OutOfDate { get; set; }
}

/// <summary>
/// Drawings in WorkIQ. A drawing is an ordinary WorkIQ file, so folders, sharing, roles, versions, comments and trash
/// are the file's; every method here goes through WorkIqService's access checks.
/// </summary>
public sealed class WorkIqDrawings
{
    private readonly WorkIqService _files;
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;

    public WorkIqDrawings(WorkIqService files, AppDbContext db, IConfiguration config) { _files = files; _db = db; _config = config; }

    public async Task<WorkIqDrawingDto> CreateAsync(long companyId, long userId, WorkIqDrawingPayload p, CancellationToken ct)
    {
        var doc = WorkIqDrawingFile.New();
        Apply(doc, p, creating: true);
        var name = string.IsNullOrWhiteSpace(p.Name) ? "Untitled drawing" : p.Name.Trim();
        if (name.EndsWith(WorkIqDrawingFile.Extension, StringComparison.OrdinalIgnoreCase)) name = name[..^WorkIqDrawingFile.Extension.Length];
        // file names are cut at 255 characters: cut the name, never the extension that makes it a drawing
        var room = 255 - WorkIqDrawingFile.Extension.Length;
        name = (name.Length > room ? name[..room] : name) + WorkIqDrawingFile.Extension;
        var file = await _files.CreateFileAsync(companyId, userId, p.ParentId, name, new MemoryStream(WorkIqDrawingFile.Bytes(doc)), ct);
        return Dto(file, doc);
    }

    public async Task<WorkIqDrawingDto> GetAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (file, doc) = await LoadAsync(companyId, userId, id, ct);
        return Dto(file, doc);
    }

    public async Task<WorkIqDrawingDto> UpdateAsync(long companyId, long userId, Guid id, WorkIqDrawingPayload p, CancellationToken ct)
    {
        await _files.RequireAsync(companyId, userId, id, WorkIqService.Editor, ct);
        var (file, doc) = await LoadAsync(companyId, userId, id, ct);
        if (p.BaseVersion != null && p.BaseVersion != file.Version)
            throw new WorkIqException(409, $"The drawing changed (it is now version {file.Version}). Reload it, or save your work as a copy.");
        Apply(doc, p, creating: false);
        // the save is refused (409) if another one landed since this version was read; it also records the edit in the audit log
        var saved = await _files.SaveContentAsync(companyId, userId, id, new MemoryStream(WorkIqDrawingFile.Bytes(doc)), ct, expectedVersion: file.Version);
        return Dto(saved, doc);
    }

    private static void Apply(JsonObject doc, WorkIqDrawingPayload p, bool creating)
    {
        var scene = p.Excalidraw is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) };
        var mermaid = p.Mermaid != null;
        if (scene && mermaid) throw new WorkIqException(400, "Send Mermaid text or Excalidraw JSON, not both.");
        if (!creating && !scene && !mermaid) throw new WorkIqException(400, "Send Mermaid text or Excalidraw JSON.");
        if (mermaid)
        {
            if (p.Png != null || p.Svg != null) throw new WorkIqException(400, "Pictures are sent with the drawn shapes, not with Mermaid text.");
            WorkIqDrawingFile.SetMermaid(doc, p.Mermaid!);
            return;
        }
        if (scene) WorkIqDrawingFile.SetScene(doc, p.Excalidraw!.Value);
        ((JsonObject)doc["valuepulse"]!)["pending"] = false;
        // pictures of an earlier version would be stale, so only this save's are kept
        WorkIqDrawingFile.SetRenders(doc, p.Png, p.Svg);
    }

    /// <summary>The picture of the current version; 409 until a browser has drawn it.</summary>
    public async Task<(byte[] Bytes, string Name, string ContentType)> ExportAsync(long companyId, long userId, Guid id, string? format, CancellationToken ct)
    {
        format = (format ?? "png").ToLowerInvariant();
        if (format is not ("png" or "svg")) throw new WorkIqException(400, "Format must be png or svg.");
        var (file, doc) = await LoadAsync(companyId, userId, id, ct);
        byte[] bytes;
        if (format == "png")
        {
            bytes = WorkIqDrawingFile.Png(doc) ?? throw NotDrawn();
            WorkIqDrawingFile.CheckPng(bytes);
        }
        else
        {
            var svg = WorkIqDrawingFile.Svg(doc) ?? throw NotDrawn();
            WorkIqDrawingFile.CheckSvg(svg);   // the file could also have been uploaded, not saved through this service
            bytes = System.Text.Encoding.UTF8.GetBytes(svg);
        }
        await _files.AuditDrawingAsync(companyId, userId, id, file.Name, "drawing.export", file.Version, ct);
        return (bytes, Path.GetFileNameWithoutExtension(file.Name) + "." + format, format == "png" ? "image/png" : "image/svg+xml");
    }

    private static WorkIqException NotDrawn() =>
        new(409, "This version isn't drawn yet. Open the drawing in WorkIQ and save it, then export.");

    // ---------------- drawings inside documents ----------------

    public async Task<List<WorkIqDocDrawingDto>> InDocumentAsync(long companyId, long userId, Guid documentId, CancellationToken ct)
    {
        var (_, bytes) = await DocumentAsync(companyId, userId, documentId, WorkIqService.Viewer, ct);
        var embeds = WorkIqDocDrawings.List(bytes);
        var visible = await _files.VisibleAsync(companyId, userId, embeds.Select(e => e.DrawingId), ct);
        var files = await _db.WorkIqFiles.AsNoTracking().Where(f => visible.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        var editors = files.Values.Select(f => f.UpdatedBy ?? f.OwnerUserId).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => editors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return embeds.Select(e => files.TryGetValue(e.DrawingId, out var f)
            ? new WorkIqDocDrawingDto
            {
                DrawingId = e.DrawingId, InsertedVersion = e.Version, Name = f.Name, CurrentVersion = f.Version,
                ChangedBy = names.GetValueOrDefault(f.UpdatedBy ?? f.OwnerUserId), OutOfDate = f.Version > e.Version,
            }
            : new WorkIqDocDrawingDto { DrawingId = e.DrawingId, InsertedVersion = e.Version }).ToList();
    }

    public async Task<byte[]> DocumentImageAsync(long companyId, long userId, Guid documentId, Guid drawingId, CancellationToken ct)
    {
        var (_, bytes) = await DocumentAsync(companyId, userId, documentId, WorkIqService.Viewer, ct);
        return WorkIqDocDrawings.Image(bytes, drawingId) ?? throw new WorkIqException(404, "That drawing isn't in this document.");
    }

    /// <summary>Inserts the drawing's picture at the end of the document, or (refresh) replaces the one it holds.</summary>
    public async Task<WorkIqFileDto> PutInDocumentAsync(long companyId, long userId, Guid documentId, Guid drawingId, bool refresh, CancellationToken ct)
    {
        // edit on the document and view on the drawing, checked before anything is read from either
        var (document, bytes) = await DocumentAsync(companyId, userId, documentId, WorkIqService.Editor, ct);
        var (drawing, doc) = await LoadAsync(companyId, userId, drawingId, ct);
        var png = WorkIqDrawingFile.Png(doc) ?? throw NotDrawn();
        WorkIqDrawingFile.CheckPng(png);
        var name = Path.GetFileNameWithoutExtension(drawing.Name);
        var url = $"{(_config["Collab:AppUrl"] ?? "").TrimEnd('/')}/workiq/file/{drawingId}?v={drawing.Version}";
        var description = WorkIqDrawingFile.Describe(doc);
        var next = refresh
            ? WorkIqDocDrawings.Refresh(bytes, drawingId, drawing.Version, name, description, url, png)
            : WorkIqDocDrawings.Insert(bytes, drawingId, drawing.Version, name, description, url, png);
        var saved = await _files.SaveContentAsync(companyId, userId, documentId, new MemoryStream(next), ct);
        await _files.AuditDrawingAsync(companyId, userId, drawingId, drawing.Name, refresh ? "drawing.refresh" : "drawing.insert",
            drawing.Version, ct, document.Name);
        return saved;
    }

    private async Task<(WorkIqFileDto File, byte[] Bytes)> DocumentAsync(long companyId, long userId, Guid id, int need, CancellationToken ct)
    {
        await _files.RequireAsync(companyId, userId, id, need, ct);
        var file = await _files.GetAsync(companyId, userId, id, ct);
        if (!file.Name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)) throw new WorkIqException(400, "Drawings can be inserted into Word documents.");
        return (file, await ReadAsync(companyId, userId, id, ct));
    }

    private async Task<(WorkIqFileDto File, JsonObject Doc)> LoadAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        await _files.RequireAsync(companyId, userId, id, WorkIqService.Viewer, ct);
        var file = await _files.GetAsync(companyId, userId, id, ct);
        if (file.Kind != WorkIqDrawingFile.Kind) throw new WorkIqException(404, "Drawing not found.");
        return (file, WorkIqDrawingFile.Parse(await ReadAsync(companyId, userId, id, ct)));
    }

    private async Task<byte[]> ReadAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (stream, _, _) = await _files.ReadAsync(companyId, userId, id, ct);
        await using (stream)
        {
            var m = new MemoryStream();
            await stream.CopyToAsync(m, ct);
            return m.ToArray();
        }
    }

    private static WorkIqDrawingDto Dto(WorkIqFileDto file, JsonObject doc)
    {
        // the pictures are fetched with export: they would only bloat every read
        var scene = (JsonObject)doc.DeepClone();
        scene.Remove("valuepulse");
        return new WorkIqDrawingDto
        {
            Id = file.Id, Name = file.Name, Version = file.Version, Role = file.Role,
            Drawn = WorkIqDrawingFile.Png(doc) != null, Pending = WorkIqDrawingFile.Pending(doc),
            Description = WorkIqDrawingFile.Describe(doc), Mermaid = WorkIqDrawingFile.Mermaid(doc), Excalidraw = scene,
        };
    }
}

using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Import a transformation project's manifest (and run results) onto a connection's catalog: preview first (nothing written),
/// then apply; uploading again updates in place; an import can be removed. Needs the right to change the connection.
/// </summary>
[ApiController]
[Route("catalog/imports")]
public sealed class ProjectImportController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ProjectImportService _import;
    private readonly IResourceAccessEvaluator _access;
    private readonly ICurrentUserContext _me;

    public ProjectImportController(AppDbContext db, ProjectImportService import, IResourceAccessEvaluator access, ICurrentUserContext me)
    { _db = db; _import = import; _access = access; _me = me; }

    private sealed record Row(ProjectImportItemDb Item, string Import, DateTime ImportedAt);

    private static async Task<byte[]?> ReadAsync(IFormFile? file, int max, CancellationToken ct)
    {
        if (file == null || file.Length == 0) return null;
        if (file.Length > max) throw new ManifestRejectedException($"The file is larger than the {max / (1024 * 1024)} MB limit. Nothing was imported.");
        await using var s = file.OpenReadStream();
        using var ms = new MemoryStream();
        var buf = new byte[81920]; int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > max) throw new ManifestRejectedException($"The file is larger than the {max / (1024 * 1024)} MB limit. Nothing was imported.");
        }
        return ms.ToArray();
    }

    private async Task<(ParsedManifest? Parsed, IActionResult? Error)> ParseAsync(IFormFile? manifest, IFormFile? results, CancellationToken ct)
    {
        try
        {
            var m = await ReadAsync(manifest, ProjectManifestParser.MaxManifestBytes, ct);
            if (m == null) return (null, BadRequest(new { message = "Choose a manifest JSON file." }));
            var r = await ReadAsync(results, ProjectManifestParser.MaxResultsBytes, ct);
            return (ProjectManifestParser.Parse(m, r), null);
        }
        catch (ManifestRejectedException ex) { return (null, BadRequest(new { message = ex.Message })); }
    }

    private async Task<(ConnectionDB? Conn, IActionResult? Error)> ManageAsync(long id, CancellationToken ct)
    {
        var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _me.CompanyId, ct);
        if (c == null) return (null, NotFound(new { message = "Source not found." }));
        if (!await _access.HasConnectionPermissionAsync(id, "connectionUpdate", User, ct))
            return (null, StatusCode(403, new { message = "You don't have permission to import into this source." }));
        return (c, null);
    }

    /// <summary>The imports on a connection, and whether the caller may import (the action is hidden otherwise).</summary>
    [HttpGet("connections/{id:long}")]
    public async Task<IActionResult> List(long id, CancellationToken ct)
    {
        var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _me.CompanyId, ct);
        if (c == null) return NotFound(new { message = "Source not found." });
        var canManage = await _access.HasConnectionPermissionAsync(id, "connectionUpdate", User, ct);
        if (!canManage) return Ok(new { canManage = false, imports = Array.Empty<object>() });
        var rows = await _db.ProjectImports.AsNoTracking().Where(i => i.CompanyId == _me.CompanyId && i.ConnectionId == id).OrderBy(i => i.Name).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var stale = await _db.ProjectImportItems.AsNoTracking().Where(i => ids.Contains(i.ImportId) && i.Kind == "model" && i.Stale).Select(i => new { i.ImportId, i.Name }).ToListAsync(ct);
        return Ok(new
        {
            canManage = true,
            maxMegabytes = ProjectManifestParser.MaxManifestBytes / (1024 * 1024),
            imports = rows.Select(r => new
            {
                id = r.Id, name = r.Name, createdAt = r.CreatedAt, updatedAt = r.UpdatedAt, matched = r.Matched, hasRunResults = r.HasRunResults,
                unmatched = JsonSerializer.Deserialize<List<PlanUnmatched>>(r.UnmatchedJson) ?? new(),
                stale = stale.Where(s => s.ImportId == r.Id).Select(s => s.Name).OrderBy(x => x).ToList(),
            }),
        });
    }

    [HttpPost("connections/{id:long}/preview")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> Preview(long id, [FromForm] IFormFile? manifest, [FromForm] IFormFile? results, CancellationToken ct)
    {
        var (c, denied) = await ManageAsync(id, ct);
        if (denied != null) return denied;
        var (parsed, bad) = await ParseAsync(manifest, results, ct);
        if (bad != null) return bad;
        return Ok(await _import.PreviewAsync(_me.CompanyId, id, c!.PlatformName, parsed!, ct));
    }

    [HttpPost("connections/{id:long}/apply")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> Apply(long id, [FromForm] IFormFile? manifest, [FromForm] IFormFile? results, CancellationToken ct)
    {
        var (c, denied) = await ManageAsync(id, ct);
        if (denied != null) return denied;
        var (parsed, bad) = await ParseAsync(manifest, results, ct);
        if (bad != null) return bad;
        try { return Ok(await _import.ApplyAsync(_me.CompanyId, id, c!.PlatformName, _me.UserId, parsed!, ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StatusCode(503, new { message = "The import could not be completed. Nothing was kept; try again." });
        }
    }

    [HttpDelete("{importId:long}")]
    public async Task<IActionResult> Remove(long importId, CancellationToken ct)
    {
        var imp = await _db.ProjectImports.AsNoTracking().FirstOrDefaultAsync(i => i.Id == importId && i.CompanyId == _me.CompanyId, ct);
        if (imp == null) return NotFound(new { message = "Import not found." });
        if (!await _access.HasConnectionPermissionAsync(imp.ConnectionId, "connectionUpdate", User, ct))
            return StatusCode(403, new { message = "You don't have permission to remove this import." });
        await _import.RemoveAsync(_me.CompanyId, importId, _me.UserId, ct);
        return Ok(new { removed = true });
    }

    /// <summary>What imports added to a table, each with its origin (the import name and date), for the table page.</summary>
    [HttpGet("tables/{id}")]
    [TableAccess("repositoryDetailsRead")]
    public async Task<IActionResult> ForTable(string id, CancellationToken ct)
    {
        var rows = await (from i in _db.ProjectImportItems.AsNoTracking()
                          join p in _db.ProjectImports.AsNoTracking() on i.ImportId equals p.Id
                          where p.CompanyId == _me.CompanyId && (i.TableKey == id || (i.Kind == "lineage" && i.Value == id))
                          select new Row(i, p.Name, p.UpdatedAt)).ToListAsync(ct);
        if (rows.Count == 0) return Ok(new { hasImport = false });
        static object Shape(Row r) => new { name = r.Item.Name, value = r.Item.Value, column = r.Item.ColumnKey, import = r.Import, importedAt = r.ImportedAt, stale = r.Item.Stale };
        var own = rows.Where(r => r.Item.TableKey == id).ToList();
        return Ok(new
        {
            hasImport = true,
            description = own.Where(r => r.Item.Kind == "description").Select(r => new { text = r.Item.Value, kept = r.Item.AppliedText == null || r.Item.AppliedText != r.Item.Value, import = r.Import, importedAt = r.ImportedAt, stale = r.Item.Stale }).FirstOrDefault(),
            tags = own.Where(r => r.Item.Kind == "tag").Select(r => Shape(r)),
            columns = own.Where(r => r.Item.Kind == "column").Select(r => new { name = r.Item.Name, text = r.Item.Value, kept = r.Item.AppliedText != r.Item.Value, import = r.Import, importedAt = r.ImportedAt }),
            upstream = own.Where(r => r.Item.Kind == "lineage").Select(r => Shape(r)),
            downstream = rows.Where(r => r.Item.Kind == "lineage" && r.Item.Value == id && r.Item.TableKey != id).Select(r => new { tableKey = r.Item.TableKey, import = r.Import, importedAt = r.ImportedAt }),
            tests = own.Where(r => r.Item.Kind == "test").Select(r => Shape(r)),
            stale = own.Any(r => r.Item.Kind == "model" && r.Item.Stale),
        });
    }
}

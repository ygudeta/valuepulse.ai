using System.Text.Json;
using Hangfire;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Details a warehouse catalog holds (descriptions, tags or labels, owners, source grants), brought in by "Sync catalog
/// details". Syncing and scheduling need the right to change the source (connectionUpdate); reading an asset's details
/// needs the right to read that asset. Source grants are shown for information and never change ValuePulse access.
/// </summary>
[ApiController]
[Route("catalog/source")]
public sealed class SourceCatalogController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly SourceCatalogSyncService _sync;
    private readonly IResourceAccessEvaluator _access;
    private readonly ICurrentUserContext _me;
    private readonly ArangoGraphService _graph;
    private readonly IRecurringJobManager _jobs;
    private readonly AccessEventLog _audit;
    private readonly ITableAccessGuard _tables;

    public SourceCatalogController(AppDbContext db, SourceCatalogSyncService sync, IResourceAccessEvaluator access, ICurrentUserContext me,
        ArangoGraphService graph, IRecurringJobManager jobs, AccessEventLog audit, ITableAccessGuard tables)
    { _db = db; _sync = sync; _access = access; _me = me; _graph = graph; _jobs = jobs; _audit = audit; _tables = tables; }

    private static object Run(SourceSyncRunDb r) => new
    {
        id = r.Id, trigger = r.Trigger, startedAt = r.StartedAt, finishedAt = r.FinishedAt, status = r.Status,
        added = r.Added, updated = r.Updated, unchanged = r.Unchanged, keptEdit = r.KeptEdit, skipped = r.Skipped,
        skips = ParseSkips(r.SkipsJson),
    };

    /// <summary>Stored skips use the serializer's default (PascalCase) keys; the screen reads area, reason and fix.</summary>
    public static List<Dictionary<string, string>> ParseSkips(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        var raw = JsonSerializer.Deserialize<List<Dictionary<string, string>>>(json) ?? new();
        return raw.Select(d => d.ToDictionary(
            kv => kv.Key.Length == 0 ? kv.Key : char.ToLowerInvariant(kv.Key[0]) + kv.Key[1..],
            kv => kv.Value ?? "")).ToList();
    }

    /// <summary>The source's sync state: can this platform sync, can the caller manage it, the schedule and the latest runs.</summary>
    [HttpGet("connections/{id:long}")]
    public async Task<IActionResult> State(long id, CancellationToken ct)
    {
        var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _me.CompanyId, ct);
        if (c == null) return NotFound(new { message = "Source not found." });
        var supported = LiveSourceCatalogReaderFactory.Supports(c.PlatformName);
        var canManage = supported && await _access.HasConnectionPermissionAsync(id, "connectionUpdate", User, ct);
        // schedule, run history and skip reasons (which name source privileges) are for people who may read or manage this source
        var canRead = canManage || await _access.HasConnectionPermissionAsync(id, "connectionDetailsRead", User, ct);
        if (!canRead)
            return Ok(new { supported, canManage = false, platform = c.PlatformName, frequency = "none", lastRunAt = (DateTime?)null, runs = Array.Empty<object>() });
        var setting = await _db.SourceSyncSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ConnectionId == id, ct);
        var runs = await _db.SourceSyncRuns.AsNoTracking().Where(r => r.ConnectionId == id).OrderByDescending(r => r.StartedAt).Take(5).ToListAsync(ct);
        return Ok(new { supported, canManage, platform = c.PlatformName, frequency = setting?.Frequency ?? "none", lastRunAt = setting?.LastRunAt, runs = runs.Select(Run) });
    }

    [HttpPost("connections/{id:long}/sync")]
    public async Task<IActionResult> Sync(long id, CancellationToken ct)
    {
        var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _me.CompanyId, ct);
        if (c == null) return NotFound(new { message = "Source not found." });
        if (!await _access.HasConnectionPermissionAsync(id, "connectionUpdate", User, ct))
            return StatusCode(403, new { message = "You don't have permission to sync this source." });
        if (!LiveSourceCatalogReaderFactory.Supports(c.PlatformName))
            return BadRequest(new { message = "Catalog details can be synced from Databricks, Snowflake and BigQuery sources." });
        var summary = await _sync.SyncAsync(_me.CompanyId, id, "manual", _me.UserId, ct);
        if (summary == null) return BadRequest(new { message = "This source cannot be synced." });
        return Ok(new { run = summary.RunId, status = summary.Status, added = summary.Added, updated = summary.Updated, unchanged = summary.Unchanged,
            keptEdit = summary.KeptEdit, skipped = summary.Skipped, skips = summary.Skips.Select(s => new { area = s.Area, reason = s.Reason, fix = s.Fix }) });
    }

    public sealed class SchedulePayload { public string? Frequency { get; set; } }

    [HttpPut("connections/{id:long}/schedule")]
    public async Task<IActionResult> Schedule(long id, [FromBody] SchedulePayload? payload, CancellationToken ct)
    {
        var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _me.CompanyId, ct);
        if (c == null) return NotFound(new { message = "Source not found." });
        if (!await _access.HasConnectionPermissionAsync(id, "connectionUpdate", User, ct))
            return StatusCode(403, new { message = "You don't have permission to change this source." });
        if (!LiveSourceCatalogReaderFactory.Supports(c.PlatformName))
            return BadRequest(new { message = "Catalog details can be synced from Databricks, Snowflake and BigQuery sources." });
        var freq = (payload?.Frequency ?? "none").Trim().ToLowerInvariant();
        if (freq is not ("none" or "daily" or "weekly")) return BadRequest(new { message = "Choose none, daily or weekly." });
        var s = await _db.SourceSyncSettings.FirstOrDefaultAsync(x => x.ConnectionId == id, ct);
        if (s == null) _db.SourceSyncSettings.Add(s = new SourceSyncSettingDb { CompanyId = _me.CompanyId, ConnectionId = id });
        s.Frequency = freq; s.UpdatedById = _me.UserId;
        await _db.SaveChangesAsync(ct);
        var cron = SourceCatalogSyncService.Cron(freq);
        var company = _me.CompanyId;
        if (cron == null) _jobs.RemoveIfExists(SourceCatalogSyncService.JobId(id));
        else _jobs.AddOrUpdate<SourceCatalogSyncService>(SourceCatalogSyncService.JobId(id), j => j.RunScheduledAsync(company, id, CancellationToken.None), cron);
        await _audit.WriteAsync(_me.CompanyId, "connection", id.ToString(), _me.UserId, "catalog.source-schedule", true, "catalog", detail: $"Catalog details sync: {freq}", collapse: false, ct: ct);
        return Ok(new { frequency = freq });
    }

    private static object Shape(SourceDetailDb d) => new
    {
        id = d.Id, kind = d.Kind, name = d.Name, value = d.Value, platform = d.Platform, syncedAt = d.SyncedAt,
        column = d.ColumnName == "" ? null : d.ColumnName, columnKey = d.ColumnKey == "" ? null : d.ColumnKey,
    };

    /// <summary>
    /// An asset's source details, each marked with platform and sync time. A description the page already holds as someone
    /// else's text comes back as a conflict: both texts, so a person can accept the source's.
    /// </summary>
    [HttpGet("tables/{id}")]
    [TableAccess("repositoryDetailsRead")]
    public async Task<IActionResult> ForTable(string id, CancellationToken ct)
    {
        var rows = await _db.SourceDetails.AsNoTracking().Where(d => d.CompanyId == _me.CompanyId && d.TableKey == id && d.RemovedAt == null).OrderBy(d => d.Kind).ThenBy(d => d.Name).ToListAsync(ct);
        if (rows.Count == 0) return Ok(new { hasSource = false, description = (object?)null, tags = Array.Empty<object>(), owners = Array.Empty<object>(), grants = Array.Empty<object>(), columns = Array.Empty<object>() });
        var table = await _graph.GetVertexByIdAsync<TableVertex>("Table/" + id);
        var columns = (await _graph.GetColumnsForTable("Table/" + id)).ToDictionary(c => c.Key, c => c.Description);
        var canAccept = await _tables.DenyReasonAsync(id, "repositoryDetailsUpdate", User, ct) == null;

        object? Conflict(SourceDetailDb d)
        {
            var current = d.ColumnKey == "" ? table?.Summary : columns.GetValueOrDefault(d.ColumnKey);
            var same = string.Equals(current ?? "", d.Value, StringComparison.Ordinal);
            return new { id = d.Id, source = d.Value, current = current ?? "", conflict = !same && !string.IsNullOrWhiteSpace(current), canAccept, platform = d.Platform, syncedAt = d.SyncedAt };
        }

        var tableDesc = rows.FirstOrDefault(d => d.Kind == "description" && d.ColumnKey == "");
        return Ok(new
        {
            hasSource = true,
            description = tableDesc == null ? null : Conflict(tableDesc),
            tags = rows.Where(d => d.Kind == "tag" && d.ColumnKey == "").Select(Shape),
            owners = rows.Where(d => d.Kind == "owner").Select(Shape),
            grants = rows.Where(d => d.Kind == "grant").Select(Shape),
            columns = rows.Where(d => d.ColumnKey != "" && d.Kind is "description" or "tag").Select(d => new { detail = Shape(d), description = d.Kind == "description" ? Conflict(d) : null }),
            informationalNote = "Access at the source, shown for information. It does not change who can see this asset in ValuePulse.",
        });
    }

    /// <summary>Replaces the page's description with the source's. The text it replaces is kept in the history.</summary>
    [HttpPost("tables/{id}/accept/{detailId:long}")]
    [TableAccess("repositoryDetailsUpdate")]
    public async Task<IActionResult> Accept(string id, long detailId, CancellationToken ct)
    {
        var d = await _db.SourceDetails.FirstOrDefaultAsync(x => x.Id == detailId && x.CompanyId == _me.CompanyId && x.TableKey == id && x.Kind == "description" && x.RemovedAt == null, ct);
        if (d == null) return NotFound(new { message = "That source description was not found." });
        string previous;
        if (d.ColumnKey == "")
        {
            var t = await _graph.GetVertexByIdAsync<TableVertex>("Table/" + id);
            previous = t?.Summary ?? "";
            if (t == null) return NotFound(new { message = "Table not found." });
            t.Summary = d.Value; t.LastUpdatedAt = DateTime.UtcNow;
            await _graph.UpdateVertexAsync("Table", id, t);
        }
        else
        {
            var c = await _graph.GetVertexByIdAsync<ColumnVertex>("Column/" + d.ColumnKey);
            if (c == null) return NotFound(new { message = "Column not found." });
            previous = c.Description ?? "";
            c.Description = d.Value;
            await _graph.UpdateVertexAsync("Column", d.ColumnKey, c);
        }
        d.AppliedText = d.Value;
        _db.SourceDetailAccepts.Add(new SourceDetailAcceptDb { CompanyId = _me.CompanyId, DetailId = d.Id, TableKey = id, ColumnKey = d.ColumnKey, PreviousText = previous, AcceptedText = d.Value, ById = _me.UserId });
        await _db.SaveChangesAsync(ct);
        // the audit entry names the object, never the description text
        await _audit.WriteAsync(_me.CompanyId, "connection", d.ConnectionId.ToString(), _me.UserId, "catalog.source-accept", true, "catalog",
            detail: $"Accepted the source description of {d.TableName}{(d.ColumnName == "" ? "" : "." + d.ColumnName)}", collapse: false, ct: ct);
        return Ok(new { accepted = true });
    }

    /// <summary>The tags (name and value, with how many tables carry each) the filter offers.</summary>
    [HttpGet("tags")]
    public async Task<IActionResult> Tags(CancellationToken ct)
    {
        var all = await _db.SourceDetails.AsNoTracking().Where(d => d.CompanyId == _me.CompanyId && d.Kind == "tag" && d.RemovedAt == null)
            .Select(d => new { d.Name, d.Value, d.TableKey }).Distinct().ToListAsync(ct);
        var readable = await ReadableAsync(all.Select(x => x.TableKey), ct);
        var rows = all.Where(x => readable.Contains(x.TableKey))
            .GroupBy(d => new { d.Name, d.Value }).Select(g => new { name = g.Key.Name, value = g.Key.Value, tables = g.Select(x => x.TableKey).Distinct().Count() })
            .OrderBy(x => x.name).ThenBy(x => x.value).Take(500).ToList();
        return Ok(rows);
    }

    /// <summary>The table keys among these that the caller may read (same rule as the asset page); nothing else is counted or named.</summary>
    private async Task<HashSet<string>> ReadableAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        var hidden = await _tables.HiddenTableKeysAsync(User, ct);
        var ok = new HashSet<string>();
        foreach (var k in keys.Distinct())
            if (!hidden.Contains(k) && await _tables.DenyReasonAsync(k, "repositoryDetailsRead", User, ct) == null) ok.Add(k);
        return ok;
    }

    /// <summary>Keys of the tables that carry a tag ("name" or "name:value"); the tree keeps only those it already shows the caller.</summary>
    [HttpGet("tags/tables")]
    public async Task<IActionResult> TagTables([FromQuery] string? tag, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tag)) return Ok(Array.Empty<string>());
        var keys = await TableKeysWithTagAsync(_db, _me.CompanyId, tag, ct);
        var readable = await ReadableAsync(keys, ct);
        return Ok(keys.Where(readable.Contains).ToList());
    }

    /// <summary>Table keys that carry a tag "name" or "name:value" (used by the catalog list filter).</summary>
    public static async Task<List<string>> TableKeysWithTagAsync(AppDbContext db, long companyId, string tag, CancellationToken ct)
    {
        var parts = tag.Split(':', 2);
        var name = parts[0].Trim();
        var value = parts.Length > 1 ? parts[1].Trim() : null;
        var q = db.SourceDetails.AsNoTracking().Where(d => d.CompanyId == companyId && d.Kind == "tag" && d.RemovedAt == null && d.Name == name);
        if (value != null) q = q.Where(d => d.Value == value);
        return await q.Select(d => d.TableKey).Distinct().ToListAsync(ct);
    }
}

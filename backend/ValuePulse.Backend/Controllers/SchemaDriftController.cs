using Hangfire;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.SchemaDrift;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Controllers;

public sealed class WhatIfRequest
{
    /// <summary>remove, retype or rename</summary>
    public string Action { get; set; } = "remove";
    public string Column { get; set; } = "";
    /// <summary>For retype: the new type (a widening is safe).</summary>
    public string? NewType { get; set; }
}

/// <summary>
/// Schema change alerts: what changed in a table at each metadata refresh (breaking or safe), what rests on it, and the
/// review. Everything about a table needs the right to read the table's details; every impact item is limited to what the
/// asking person can open.
/// </summary>
[Route("schema-drift")]
[ApiController]
public class SchemaDriftController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ArangoGraphService _graph;
    private readonly ITableAccessGuard _tables;
    private readonly ICurrentUserContext _user;
    private readonly SchemaImpactService _impact;

    private readonly Hangfire.IBackgroundJobClient _jobs;

    public SchemaDriftController(AppDbContext db, ArangoGraphService graph, ITableAccessGuard tables, ICurrentUserContext user, SchemaImpactService impact, Hangfire.IBackgroundJobClient jobs)
    { _db = db; _graph = graph; _tables = tables; _user = user; _impact = impact; _jobs = jobs; }

    private static string Key(string id) => id.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? id[6..] : id;

    private async Task<long> ConnectionOfAsync(string key)
    {
        var d = await _graph.GetDatabaseByTableIdAsync("Table/" + key);
        return long.TryParse(d?.ConnectionId, out var c) ? c : 0;
    }

    /// <summary>The Changes tab: last refresh, current columns, history of snapshots and the changes with their review.</summary>
    [HttpGet("table/{id}")]
    public async Task<ActionResult> Table(string id, CancellationToken ct)
    {
        var key = Key(id);
        var deny = await _tables.DenyReasonAsync(key, "repositoryDetailsRead", User, ct);
        if (deny != null) return StatusCode(403, new { message = deny });
        var co = _user.CompanyId;
        var conn = await ConnectionOfAsync(key);
        var snaps = await _db.SchemaSnapshots.AsNoTracking().Where(s => s.CompanyId == co && s.TableKey == key).OrderByDescending(s => s.TakenAt).ThenByDescending(s => s.Id).ToListAsync(ct);
        var changes = await _db.SchemaChanges.AsNoTracking().Where(s => s.CompanyId == co && s.TableKey == key).OrderByDescending(s => s.DetectedAt).ThenByDescending(s => s.Id).ToListAsync(ct);
        var refresh = conn == 0 ? null : await _db.SchemaRefreshes.AsNoTracking().Where(r => r.CompanyId == co && r.ConnectionId == conn).OrderByDescending(r => r.At).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        var lastGood = conn == 0 ? null : await _db.SchemaRefreshes.AsNoTracking().Where(r => r.CompanyId == co && r.ConnectionId == conn && r.Status == "ok").OrderByDescending(r => r.At).FirstOrDefaultAsync(ct);
        var current = snaps.FirstOrDefault();
        return Ok(new
        {
            lastRefresh = refresh == null ? null : new { at = U(refresh.At), status = refresh.Status, error = refresh.Error, lastGoodAt = lastGood == null ? (DateTime?)null : U(lastGood.At) },
            current = current == null ? null : new { id = current.Id, takenAt = U(current.TakenAt), dropped = current.Dropped, columns = SchemaDiff.ReadList<SchemaColumn>(current.ColumnsJson) },
            snapshots = snaps.Select(s => new { id = s.Id, takenAt = U(s.TakenAt), dropped = s.Dropped, columns = SchemaDiff.ReadList<SchemaColumn>(s.ColumnsJson).Count }),
            changes = changes.Select(Shape),
        });
    }

    private static DateTime U(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static object Shape(ValuePulse.Backend.Models.DB.SchemaChangeDb c) => new
    {
        id = c.Id, detectedAt = U(c.DetectedAt), breaking = c.Breaking, safe = c.Safe, items = SchemaDiff.ReadList<SchemaChange>(c.ChangesJson),
        notified = c.NotifiedAt != null,
        review = c.ReviewedAt == null ? null : new { by = c.ReviewedByName, at = U(c.ReviewedAt.Value) },
    };

    /// <summary>What rests on the columns this change touched (the whole table for a dropped table), for this viewer.</summary>
    [HttpGet("change/{changeId:long}/impact")]
    public async Task<ActionResult> ChangeImpact(long changeId, CancellationToken ct)
    {
        var c = await _db.SchemaChanges.AsNoTracking().FirstOrDefaultAsync(x => x.Id == changeId && x.CompanyId == _user.CompanyId, ct);
        if (c == null) return NotFound(new { message = "Change not found." });
        var deny = await _tables.DenyReasonAsync(c.TableKey, "repositoryDetailsRead", User, ct);
        if (deny != null) return StatusCode(403, new { message = deny });
        var cols = SchemaDiff.ReadList<SchemaChange>(c.ChangesJson).Where(x => x.Breaking && x.Column != "").Select(x => x.Column).Distinct().ToList();
        var dropped = SchemaDiff.ReadList<SchemaChange>(c.ChangesJson).Any(x => x.Kind == "dropped");
        // a safe-only change breaks nothing: an empty column list would mean "every column"
        if (!dropped && cols.Count == 0) return Ok(SchemaImpactService.Finish(Array.Empty<ImpactItem>(), 0));
        var r = await _impact.ImpactAsync(_user.CompanyId, _user.UserId, User, c.TableKey, dropped ? Array.Empty<string>() : cols, ct);
        return Ok(r);
    }

    /// <summary>"What if this column changes": the same impact list with nothing changed and nothing stored.</summary>
    [HttpPost("table/{id}/what-if")]
    public async Task<ActionResult> WhatIf(string id, [FromBody] WhatIfRequest body, CancellationToken ct)
    {
        var key = Key(id);
        var deny = await _tables.DenyReasonAsync(key, "repositoryDetailsRead", User, ct);
        if (deny != null) return StatusCode(403, new { message = deny });
        var column = (body?.Column ?? "").Trim();
        if (column.Length == 0) return BadRequest(new { message = "Choose a column." });
        var action = (body?.Action ?? "remove").Trim().ToLowerInvariant();
        if (action is not ("remove" or "retype" or "rename")) return BadRequest(new { message = "Action must be remove, retype or rename." });
        var latest = await _db.SchemaSnapshots.AsNoTracking().Where(s => s.CompanyId == _user.CompanyId && s.TableKey == key).OrderByDescending(s => s.TakenAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        var existing = latest == null ? null : SchemaDiff.ReadList<SchemaColumn>(latest.ColumnsJson).FirstOrDefault(x => string.Equals(x.Name, column, StringComparison.OrdinalIgnoreCase));
        var breaking = action != "retype" || existing == null || string.IsNullOrWhiteSpace(body!.NewType) || !SchemaDiff.IsWidening(existing.Type, body.NewType);
        var r = await _impact.ImpactAsync(_user.CompanyId, _user.UserId, User, key, new[] { column }, ct);
        return Ok(new { action, column = existing?.Name ?? column, breaking, impact = r });
    }

    /// <summary>Refresh metadata now: the same job the schedule runs, for this table's connection (skipped when one is already running).</summary>
    [HttpPost("table/{id}/refresh")]
    public async Task<ActionResult> Refresh(string id, CancellationToken ct)
    {
        var key = Key(id);
        var deny = await _tables.DenyReasonAsync(key, "repositoryDetailsUpdate", User, ct);
        if (deny != null) return StatusCode(403, new { message = deny });
        var conn = await ConnectionOfAsync(key);
        var connection = conn == 0 ? null : await _db.Connections.FirstOrDefaultAsync(c => c.Id == conn && c.CompanyId == _user.CompanyId, ct);
        if (connection == null) return NotFound(new { message = "This table's connection was not found." });
        // only another metadata refresh blocks this one (not the profiling and summary jobs a refresh starts per table)
        var active = await _db.JobExecutions.AsNoTracking().AnyAsync(j => j.ConnectionId == conn && j.JobType == ValuePulse.Backend.Models.DB.JobType.MetadataExtraction && (j.Status == ValuePulse.Backend.Models.API.Enum.JobStatus.Queued || j.Status == ValuePulse.Backend.Models.API.Enum.JobStatus.Running), ct);
        if (active) return Ok(new { started = false, message = "A refresh is already running." });
        var job = new ValuePulse.Backend.Models.DB.JobExecution
        {
            ConnectionId = conn, CompanyId = connection.CompanyId, JobName = $"Metadata Extraction for Connection {connection.Name}",
            Status = ValuePulse.Backend.Models.API.Enum.JobStatus.Queued, HangfireJobId = "pending", JobType = ValuePulse.Backend.Models.DB.JobType.MetadataExtraction,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        _db.JobExecutions.Add(job);
        await _db.SaveChangesAsync(ct);
        var request = new ValuePulse.Backend.API.ControllerModels.MetadataExtractionRequest { ConnectionId = connection.Id, Platform = connection.PlatformName };
        job.HangfireJobId = _jobs.Enqueue<ValuePulse.Backend.API.Service.JobExecutionService>(s => s.RunMetadataExtractionJob(job.Id, request, CancellationToken.None));
        job.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(new { started = true });
    }

    /// <summary>The owner (or anyone who may edit the table's details) records that the change was reviewed.</summary>
    [HttpPost("change/{changeId:long}/review")]
    public async Task<ActionResult> Review(long changeId, CancellationToken ct)
    {
        var c = await _db.SchemaChanges.FirstOrDefaultAsync(x => x.Id == changeId && x.CompanyId == _user.CompanyId, ct);
        if (c == null) return NotFound(new { message = "Change not found." });
        var deny = await _tables.DenyReasonAsync(c.TableKey, "repositoryDetailsUpdate", User, ct);
        if (deny != null) return StatusCode(403, new { message = deny });
        if (c.ReviewedAt == null)
        {
            var name = await _db.Users.AsNoTracking().Where(u => u.Id == _user.UserId).Select(u => u.Name ?? u.Email).FirstOrDefaultAsync(ct);
            c.ReviewedBy = _user.UserId;
            c.ReviewedByName = name;
            c.ReviewedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
        return Ok(Shape(c));
    }
}

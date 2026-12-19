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
    /// <summary>For rename: the new name (optional).</summary>
    public string? NewName { get; set; }
}

/// <summary>
/// Schema change alerts: what changed in a table at each metadata refresh (breaking or safe), what rests on it, and the
/// review. Every endpoint first confirms the table belongs to the caller's company (an unknown table and another company's
/// table both get 404), then needs the right to read (or edit) the table's details; every impact item is limited to what the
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

    /// <summary>The key as given: trimmed, without an optional "Table/" prefix (the same form the access guard reads).</summary>
    public static string Key(string? id)
    {
        var k = (id ?? "").Trim();
        return k.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? k[6..].Trim() : k;
    }

    public const string TableNotFound = "Table not found.";
    public const string ChangeNotFound = "Change not found.";

    /// <summary>The connection id the graph gives for the table (0 when the table is unknown).</summary>
    protected virtual async Task<long> ConnectionOfAsync(string key)
    {
        var d = await _graph.GetDatabaseByTableIdAsync("Table/" + key);
        return long.TryParse(d?.ConnectionId, out var c) ? c : 0;
    }

    /// <summary>Graph table keys that equal <paramref name="key"/> ignoring case (a few at most).</summary>
    protected virtual async Task<List<string>> KeysIgnoringCaseAsync(string key)
    {
        const string aql = "FOR t IN Table FILTER LOWER(t._key) == @k LIMIT 10 RETURN t._key";
        return await _graph.QueryAsync<string>(aql, new Dictionary<string, object> { ["k"] = key.ToLowerInvariant() });
    }

    /// <summary>
    /// The table's connection when it belongs to the caller's company; null for an unknown table or another company's table,
    /// which are answered the same way (404) so a key from another company tells the caller nothing.
    /// </summary>
    private async Task<ValuePulse.Backend.Models.DB.ConnectionDB?> OwnedConnectionAsync(string key, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var conn = await ConnectionOfAsync(key);
        if (conn == 0) return null;
        return await _db.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == conn && c.CompanyId == _user.CompanyId, ct);
    }

    /// <summary>
    /// The stored (graph) key for what the caller typed, and its connection when it is the caller's company's table. The exact
    /// key wins; otherwise a key that differs only in case is used when exactly one such table belongs to the caller's company.
    /// The one key returned is used for the access check and for every lookup, so they can never disagree.
    /// </summary>
    private async Task<(string Key, ValuePulse.Backend.Models.DB.ConnectionDB? Connection)> ResolveAsync(string id, CancellationToken ct)
    {
        var key = Key(id);
        if (key.Length == 0) return (key, null);
        var exact = await OwnedConnectionAsync(key, ct);
        if (exact != null) return (key, exact);
        var owned = new List<(string, ValuePulse.Backend.Models.DB.ConnectionDB)>();
        foreach (var k in (await KeysIgnoringCaseAsync(key)).Where(k => !string.Equals(k, key, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal))
            if (await OwnedConnectionAsync(k, ct) is { } c) owned.Add((k, c));
        return owned.Count == 1 ? owned[0] : (key, null);
    }

    /// <summary>A change of the caller's company whose table still belongs to the caller's company, through the change's own connection.</summary>
    private async Task<ValuePulse.Backend.Models.DB.SchemaChangeDb?> OwnedChangeAsync(long changeId, bool track, CancellationToken ct)
    {
        var q = track ? _db.SchemaChanges : _db.SchemaChanges.AsNoTracking();
        var c = await q.FirstOrDefaultAsync(x => x.Id == changeId && x.CompanyId == _user.CompanyId, ct);
        if (c == null) return null;
        var connection = await OwnedConnectionAsync(c.TableKey, ct);
        return connection != null && connection.Id == c.ConnectionId ? c : null;
    }

    /// <summary>The Changes tab: last refresh, current columns, history of snapshots and the changes with their review.</summary>
    [HttpGet("table/{id}")]
    public async Task<ActionResult> Table(string id, CancellationToken ct)
    {
        var (key, connection) = await ResolveAsync(id, ct);
        if (connection == null) return NotFound(new { message = TableNotFound });
        var deny = await _tables.DenyReasonAsync(key, "repositoryDetailsRead", User, ct);
        if (deny != null) return StatusCode(403, new { message = deny });
        var co = _user.CompanyId;
        var conn = connection.Id;
        var snaps = await _db.SchemaSnapshots.AsNoTracking().Where(s => s.CompanyId == co && s.ConnectionId == conn && s.TableKey == key).OrderByDescending(s => s.TakenAt).ThenByDescending(s => s.Id).ToListAsync(ct);
        var changes = await _db.SchemaChanges.AsNoTracking().Where(s => s.CompanyId == co && s.ConnectionId == conn && s.TableKey == key).OrderByDescending(s => s.DetectedAt).ThenByDescending(s => s.Id).ToListAsync(ct);
        var refresh = await _db.SchemaRefreshes.AsNoTracking().Where(r => r.CompanyId == co && r.ConnectionId == conn).OrderByDescending(r => r.At).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        var lastGood = await _db.SchemaRefreshes.AsNoTracking().Where(r => r.CompanyId == co && r.ConnectionId == conn && r.Status == "ok").OrderByDescending(r => r.At).FirstOrDefaultAsync(ct);
        var current = snaps.FirstOrDefault();
        return Ok(new
        {
            lastRefresh = refresh == null ? null : new { at = U(refresh.At), status = refresh.Status, error = PlainError(refresh), lastGoodAt = lastGood == null ? (DateTime?)null : U(lastGood.At) },
            current = current == null ? null : new { id = current.Id, takenAt = U(current.TakenAt), dropped = current.Dropped, columns = SchemaDiff.ReadList<SchemaColumn>(current.ColumnsJson) },
            snapshots = snaps.Select(s => new { id = s.Id, takenAt = U(s.TakenAt), dropped = s.Dropped, columns = SchemaDiff.ReadList<SchemaColumn>(s.ColumnsJson).Count }),
            changes = changes.Select(Shape),
        });
    }

    private static readonly HashSet<string> PlainMessages = new(StringComparer.Ordinal)
    {
        SchemaDiff.FailedMessage, "The refresh returned no tables, so nothing was compared.", "The change check could not run.",
    };

    /// <summary>What a viewer is told about a refresh that did not go well: our own plain words only, never a stored raw error.</summary>
    public static string? PlainError(ValuePulse.Backend.Models.DB.SchemaRefreshDb r) => r.Status switch
    {
        "ok" => null,
        "suspect" => r.Error != null && r.Error.StartsWith("Only ", StringComparison.Ordinal) && r.Error.EndsWith("removals were not reported.", StringComparison.Ordinal) ? r.Error : "The refresh looked incomplete, so removals were not reported.",
        _ => r.Error != null && PlainMessages.Contains(r.Error) ? r.Error : SchemaDiff.FailedMessage,
    };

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
        var c = await OwnedChangeAsync(changeId, false, ct);
        if (c == null) return NotFound(new { message = ChangeNotFound });
        var deny = await _tables.DenyReasonAsync(c.TableKey, "repositoryDetailsRead", User, ct);
        if (deny != null) return StatusCode(403, new { message = deny });
        return Ok(await _impact.ForChangesAsync(_user.CompanyId, _user.UserId, User, c.TableKey, SchemaDiff.ReadList<SchemaChange>(c.ChangesJson), ct));
    }

    /// <summary>
    /// "What if this column changes": the change is judged against the latest snapshot with the same rules and the same impact
    /// decision as a real change (a widening retype breaks nothing, so it has no impact). Nothing is changed or stored.
    /// </summary>
    [HttpPost("table/{id}/what-if")]
    public async Task<ActionResult> WhatIf(string id, [FromBody] WhatIfRequest body, CancellationToken ct)
    {
        var (key, connection) = await ResolveAsync(id, ct);
        if (connection == null) return NotFound(new { message = TableNotFound });
        var deny = await _tables.DenyReasonAsync(key, "repositoryDetailsRead", User, ct);
        if (deny != null) return StatusCode(403, new { message = deny });
        var column = (body?.Column ?? "").Trim();
        if (column.Length == 0) return BadRequest(new { message = "Choose a column." });
        var action = (body?.Action ?? "remove").Trim().ToLowerInvariant();
        if (action is not ("remove" or "retype" or "rename")) return BadRequest(new { message = "Action must be remove, retype or rename." });
        var latest = await _db.SchemaSnapshots.AsNoTracking().Where(s => s.CompanyId == _user.CompanyId && s.ConnectionId == connection.Id && s.TableKey == key)
            .OrderByDescending(s => s.TakenAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        var columns = latest == null || latest.Dropped ? new List<SchemaColumn>() : SchemaDiff.ReadList<SchemaColumn>(latest.ColumnsJson);
        var changes = SchemaDiff.Proposed(columns, action, column, body!.NewType, body.NewName);
        if (changes == null)
            return BadRequest(new { message = $"The column {column} is not in the latest snapshot of this table. Refresh the table or choose one of its columns." });
        var existing = columns.First(x => string.Equals(x.Name, column, StringComparison.OrdinalIgnoreCase));
        var r = await _impact.ForChangesAsync(_user.CompanyId, _user.UserId, User, key, changes, ct);
        return Ok(new { action, column = existing.Name, breaking = changes.Any(x => x.Breaking), changes, impact = r });
    }

    /// <summary>Refresh metadata now: the same job the schedule runs, for this table's connection (skipped when one is already queued or running).</summary>
    [HttpPost("table/{id}/refresh")]
    public async Task<ActionResult> Refresh(string id, CancellationToken ct)
    {
        var (key, connection) = await ResolveAsync(id, ct);
        if (connection == null) return NotFound(new { message = TableNotFound });
        var deny = await _tables.DenyReasonAsync(key, "repositoryDetailsUpdate", User, ct);
        if (deny != null) return StatusCode(403, new { message = deny });
        // the check and the insert are one atomic step per connection, so two requests at once queue one job
        var job = await SchemaRefreshGate.TryQueueAsync(_db, connection, ct);
        if (job == null) return Ok(new { started = false, message = "A refresh is already running." });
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
        var c = await OwnedChangeAsync(changeId, true, ct);
        if (c == null) return NotFound(new { message = ChangeNotFound });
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

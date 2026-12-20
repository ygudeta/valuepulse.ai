using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.DataMonitors;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

public sealed class SnoozeInput { public int Hours { get; set; } }

/// <summary>
/// Freshness and row-volume monitors on a table. Reading needs the table's quality-read right, changing or snoozing needs the
/// right to set up checks. The badge lookup is open to anyone who can see a board: it says whether data may be stale and
/// only names a table to people who can open that table.
/// </summary>
[Route("monitors")]
[ApiController]
public class DataMonitorController : ControllerBase
{
    private readonly DataMonitorService _svc;
    private readonly IMonitorSource _source;
    private readonly ITableAccessGuard _tables;
    private readonly ICurrentUserContext _user;

    public DataMonitorController(DataMonitorService svc, IMonitorSource source, ITableAccessGuard tables, ICurrentUserContext user)
    { _svc = svc; _source = source; _tables = tables; _user = user; }

    private static string Key(string id) { var k = (id ?? "").Trim(); return k.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? k[6..] : k; }

    /// <summary>The table when it belongs to the caller's company; otherwise null (answered 404 without saying why).</summary>
    private async Task<MonitorTable?> OwnTableAsync(string id, CancellationToken ct)
    {
        var t = await _source.TableAsync(Key(id), ct);
        return t != null && t.CompanyId == _user.CompanyId ? t : null;
    }

    [HttpGet("table/{id}")]
    [TableAccess("repositoryQualityRead")]
    public async Task<IActionResult> Get(string id, CancellationToken ct)
    {
        var t = await OwnTableAsync(id, ct);
        if (t == null) return NotFound(new { message = "Table not found." });
        var canEdit = await _tables.DenyReasonAsync(t.Key, "repositoryQualityProfileCreate", User, ct) == null;
        return Ok(new { canEdit, table = new { t.Key, t.Name, t.Path }, state = await _svc.StateAsync(t, ct) });
    }

    [HttpPut("table/{id}")]
    [TableAccess("repositoryQualityProfileCreate")]
    public async Task<IActionResult> Save(string id, [FromBody] MonitorInput input, CancellationToken ct)
    {
        var t = await OwnTableAsync(id, ct);
        if (t == null) return NotFound(new { message = "Table not found." });
        try { var m = await _svc.SaveAsync(t, _user.UserId, input ?? new(), ct); return Ok(new { m.Id }); }
        catch (MonitorException ex) { return BadRequest(new { message = ex.Message, error = ex.Message }); }
    }

    [HttpDelete("table/{id}")]
    [TableAccess("repositoryQualityProfileCreate")]
    public async Task<IActionResult> Disable(string id, CancellationToken ct)
    {
        var t = await OwnTableAsync(id, ct);
        if (t == null) return NotFound(new { message = "Table not found." });
        await _svc.DisableAsync(t.CompanyId, t.Key, ct);
        return Ok(new { ok = true });
    }

    /// <summary>Runs the check now (the same check the schedule runs).</summary>
    [HttpPost("table/{id}/run")]
    [TableAccess("repositoryQualityProfileCreate")]
    public async Task<IActionResult> Run(string id, CancellationToken ct)
    {
        var t = await OwnTableAsync(id, ct);
        if (t == null) return NotFound(new { message = "Table not found." });
        var monitorId = await _svc.EnabledIdAsync(t.CompanyId, t.Key, ct);
        if (monitorId == null) return BadRequest(new { message = "Turn on Monitor for this table first." });
        var check = await _svc.RunAsync(monitorId.Value, ct);
        return Ok(new { check.Error });
    }

    [HttpPost("table/{id}/incidents/{incidentId:long}/snooze")]
    [TableAccess("repositoryQualityProfileCreate")]
    public async Task<IActionResult> Snooze(string id, long incidentId, [FromBody] SnoozeInput input, CancellationToken ct)
    {
        var t = await OwnTableAsync(id, ct);
        if (t == null) return NotFound(new { message = "Table not found." });
        try
        {
            // the incident must belong to the table the caller is allowed on, checked before anything is saved
            var i = await _svc.SnoozeAsync(t.CompanyId, t.Key, incidentId, input?.Hours ?? 0, ct);
            if (i == null) return NotFound(new { message = "Incident not found." });
            return Ok(new { i.SnoozedUntil });
        }
        catch (MonitorException ex) { return BadRequest(new { message = ex.Message, error = ex.Message }); }
    }

    /// <summary>
    /// "Data may be out of date" for the data products behind a board, a tile or an answer. The reply never names a source to a
    /// caller who cannot open that table: they only learn that the data may be stale, and since when.
    /// </summary>
    [HttpGet("badge")]
    public async Task<IActionResult> Badge([FromQuery] string? products, [FromQuery] string? tables, CancellationToken ct)
    {
        var ids = (products ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(s => long.TryParse(s, out var v) ? v : -1).Where(v => v > 0).Take(50).ToList();
        var keys = await _svc.TableKeysOfProductsAsync(_user.CompanyId, ids, ct);
        // a table named directly counts only if the caller may read it: a guessed key must not tell whether a hidden table is stale
        foreach (var key in (tables ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Key).Distinct().Take(50))
            if (await _tables.DenyReasonAsync(key, "repositoryQualityRead", User, ct) == null) keys.Add(key);
        var stale = await _svc.StaleAsync(_user.CompanyId, keys.Distinct().ToList(), ct);
        if (stale.Count == 0) return Ok(new { stale = false, since = (DateTime?)null, sources = Array.Empty<object>() });
        var sources = new List<object>();
        foreach (var inc in stale)
        {
            if (await _tables.DenyReasonAsync(inc.TableKey, "repositoryQualityRead", User, ct) != null) continue;
            var t = await _source.TableAsync(inc.TableKey, ct);
            sources.Add(new { tableId = inc.TableKey, table = t?.Name, incidentId = inc.Id, since = inc.OpenedAt });
        }
        return Ok(new { stale = true, since = stale.Min(i => i.OpenedAt), sources });
    }
}

using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Notifications;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.DataMonitors;

/// <summary>Where a check gets its numbers (the real one reads the source; tests use a stand-in).</summary>
public interface IMonitorSource
{
    Task<MonitorTable?> TableAsync(string tableKey, CancellationToken ct);
    Task<MonitorReading> ReadAsync(MonitorTable table, string? column, CancellationToken ct);
}

/// <summary>Tells the owner about an incident (the notification centre in the app).</summary>
public interface IMonitorNotifier
{
    Task NotifyAsync(DataMonitorDb monitor, DataMonitorIncidentDb incident, string tableName, CancellationToken ct);
}

public sealed class MonitorInput
{
    public bool FreshnessOn { get; set; } = true;
    public string? FreshnessColumn { get; set; }
    public int MaxAgeMinutes { get; set; } = 1440;
    public bool VolumeOn { get; set; } = true;
    public string VolumeMode { get; set; } = "learned";
    public long? MinRows { get; set; }
    public long? MaxRows { get; set; }
    public int ScheduleMinutes { get; set; } = 60;
}

public sealed class MonitorException(string message) : Exception(message);

/// <summary>
/// Freshness and row-volume monitors: saves them, runs their checks, and keeps incidents. A breach opens one incident per
/// monitor and kind; further breaches fold into it; a check back inside the limits closes it. The owner is told once when it
/// opens (and once more if a snooze ends while it is still breaching).
/// </summary>
public sealed class DataMonitorService
{
    private readonly AppDbContext _db;
    private readonly IMonitorSource _source;
    private readonly IMonitorNotifier _notifier;

    public DataMonitorService(AppDbContext db, IMonitorSource source, IMonitorNotifier notifier)
    { _db = db; _source = source; _notifier = notifier; }

    public const int MaxHistory = 300;

    // ---------------------------------------------------------------- settings

    public async Task<DataMonitorDb> SaveAsync(MonitorTable table, long ownerId, MonitorInput i, CancellationToken ct)
    {
        if (!i.FreshnessOn && !i.VolumeOn) throw new MonitorException("Turn on freshness, row volume or both.");
        var col = string.IsNullOrWhiteSpace(i.FreshnessColumn) ? null : i.FreshnessColumn.Trim();
        if (i.FreshnessOn && col == null && !DataMonitorRules.HasMetadata(table.Platform.ToLowerInvariant()))
            throw new MonitorException("Platform metadata isn't available for this source. Choose a timestamp column.");
        if (i.FreshnessOn && (i.MaxAgeMinutes < 1 || i.MaxAgeMinutes > 60 * 24 * 365)) throw new MonitorException("The maximum age must be between 1 minute and a year.");
        if (i.ScheduleMinutes < 1 || i.ScheduleMinutes > 60 * 24 * 7) throw new MonitorException("The schedule must be between every minute and every week.");
        var mode = i.VolumeMode == "fixed" ? "fixed" : "learned";
        if (i.VolumeOn && mode == "fixed")
        {
            if (i.MinRows == null && i.MaxRows == null) throw new MonitorException("Set a minimum, a maximum, or both for the row count.");
            if (i.MinRows < 0 || i.MaxRows < 0) throw new MonitorException("Row limits cannot be negative.");
            if (i.MinRows != null && i.MaxRows != null && i.MinRows > i.MaxRows) throw new MonitorException("The minimum must not be above the maximum.");
        }
        var m = await _db.DataMonitors.FirstOrDefaultAsync(x => x.CompanyId == table.CompanyId && x.TableKey == table.Key, ct);
        if (m == null) _db.DataMonitors.Add(m = new DataMonitorDb { CompanyId = table.CompanyId, TableKey = table.Key, OwnerId = ownerId });
        m.ConnectionId = table.ConnectionId; m.Enabled = true;
        m.FreshnessOn = i.FreshnessOn; m.FreshnessColumn = col; m.MaxAgeMinutes = i.MaxAgeMinutes;
        m.VolumeOn = i.VolumeOn; m.VolumeMode = mode;
        m.MinRows = mode == "fixed" ? i.MinRows : null; m.MaxRows = mode == "fixed" ? i.MaxRows : null;
        m.ScheduleMinutes = i.ScheduleMinutes;
        await _db.SaveChangesAsync(ct);
        return m;
    }

    public async Task<long?> EnabledIdAsync(long companyId, string tableKey, CancellationToken ct) =>
        await _db.DataMonitors.AsNoTracking().Where(x => x.CompanyId == companyId && x.TableKey == tableKey && x.Enabled).Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);

    public async Task DisableAsync(long companyId, string tableKey, CancellationToken ct)
    {
        var m = await _db.DataMonitors.FirstOrDefaultAsync(x => x.CompanyId == companyId && x.TableKey == tableKey, ct);
        if (m == null) return;
        m.Enabled = false;
        // nothing is being watched any more: open incidents end (and the badge with them)
        foreach (var inc in await _db.DataMonitorIncidents.Where(x => x.MonitorId == m.Id && x.Status == "Open").ToListAsync(ct))
        { inc.Status = "Closed"; inc.ClosedAt = DateTime.UtcNow; }
        await _db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- checks

    public async Task<int> RunDueAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var due = (await _db.DataMonitors.AsNoTracking().Where(m => m.Enabled).ToListAsync(ct))
            .Where(m => m.LastCheckedAt == null || now - m.LastCheckedAt >= TimeSpan.FromMinutes(m.ScheduleMinutes)).Select(m => m.Id).ToList();
        foreach (var id in due)
        {
            try { await RunAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { /* recorded on the check; the next monitor still runs */ }
        }
        return due.Count;
    }

    /// <summary>Runs one check now: reads the source, records the numbers, and opens, folds into or closes incidents.</summary>
    public async Task<DataMonitorCheckDb> RunAsync(long monitorId, CancellationToken ct)
    {
        var m = await _db.DataMonitors.FirstAsync(x => x.Id == monitorId, ct);
        var now = DateTime.UtcNow;
        var check = new DataMonitorCheckDb { CompanyId = m.CompanyId, MonitorId = m.Id, CheckedAt = now, MaxAgeMinutes = m.FreshnessOn ? m.MaxAgeMinutes : null };
        m.LastCheckedAt = now;
        var table = await _source.TableAsync(m.TableKey, ct);
        MonitorReading? reading = null;
        try
        {
            if (table == null) throw new MonitorException("The table is no longer in the catalog.");
            reading = await _source.ReadAsync(table, m.FreshnessOn ? m.FreshnessColumn : null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // a plain message only: the raw error may carry connection details
            check.Error = ex is MonitorException ? ex.Message : "The check could not read the source.";
        }
        if (reading == null)
        {
            // an unreadable source says nothing about the data: incidents stay as they are
            _db.DataMonitorChecks.Add(check);
            await _db.SaveChangesAsync(ct);
            return check;
        }

        var earlier = await _db.DataMonitorChecks.AsNoTracking().Where(c => c.MonitorId == m.Id && c.Error == null && c.RowCount != null)
            .OrderByDescending(c => c.CheckedAt).Take(30).Select(c => c.RowCount!.Value).ToListAsync(ct);
        var v = DataMonitorRules.Judge(now, new MonitorSettings(m.FreshnessOn, m.MaxAgeMinutes, m.VolumeOn, m.VolumeMode, m.MinRows, m.MaxRows), reading, DataMonitorRules.LearnedBounds(earlier));
        check.AgeMinutes = v.AgeMinutes; check.RowCount = reading.Rows; check.LowRows = v.Low; check.HighRows = v.High;
        check.FreshnessBreach = v.FreshnessBreach; check.VolumeBreach = v.VolumeBreach;
        _db.DataMonitorChecks.Add(check);

        if (m.FreshnessOn) await ApplyAsync(m, "freshness", v.FreshnessBreach, v.FreshnessDetail, table!, now, ct);
        if (m.VolumeOn) await ApplyAsync(m, "volume", v.VolumeBreach, v.VolumeDetail, table!, now, ct);
        await _db.SaveChangesAsync(ct);
        return check;
    }

    private async Task ApplyAsync(DataMonitorDb m, string kind, bool breach, string? detail, MonitorTable table, DateTime now, CancellationToken ct)
    {
        var open = await _db.DataMonitorIncidents.FirstOrDefaultAsync(i => i.MonitorId == m.Id && i.Kind == kind && i.Status == "Open", ct);
        if (!breach)
        {
            if (open != null) { open.Status = "Closed"; open.ClosedAt = now; open.SnoozedUntil = null; }
            return;
        }
        if (open == null)
        {
            open = new DataMonitorIncidentDb { CompanyId = m.CompanyId, MonitorId = m.Id, TableKey = m.TableKey, Kind = kind, OpenedAt = now, LastSeenAt = now, Detail = detail, Notices = 1 };
            _db.DataMonitorIncidents.Add(open);
            await _db.SaveChangesAsync(ct); // the incident has its id before the notice names it
            await _notifier.NotifyAsync(m, open, table.Name, ct);
            return;
        }
        open.Breaches++; open.LastSeenAt = now; open.Detail = detail;
        // a snooze that has ended while the data still breaches: tell the owner once more
        if (open.SnoozedUntil is DateTime until && until <= now)
        {
            open.SnoozedUntil = null; open.Notices++;
            await _db.SaveChangesAsync(ct);
            await _notifier.NotifyAsync(m, open, table.Name, ct);
        }
    }

    /// <summary>Snoozes an open incident of this table only: an incident of another table is "not found" (null) and nothing changes.</summary>
    public async Task<DataMonitorIncidentDb?> SnoozeAsync(long companyId, string tableKey, long incidentId, int hours, CancellationToken ct)
    {
        if (!DataMonitorRules.SnoozeHours.Contains(hours)) throw new MonitorException("Choose 1 hour, 4 hours, 24 hours or 1 week.");
        var i = await _db.DataMonitorIncidents.FirstOrDefaultAsync(x => x.Id == incidentId && x.CompanyId == companyId && x.TableKey == tableKey, ct);
        if (i == null) return null;
        if (i.Status != "Open") throw new MonitorException("This incident is already closed.");
        i.SnoozedUntil = DateTime.UtcNow.AddHours(hours);
        await _db.SaveChangesAsync(ct);
        return i;
    }

    // ---------------------------------------------------------------- reads

    public async Task<object> StateAsync(MonitorTable table, CancellationToken ct)
    {
        var m = await _db.DataMonitors.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == table.CompanyId && x.TableKey == table.Key, ct);
        var p = table.Platform.ToLowerInvariant();
        var cost = DataMonitorRules.Cost(p, m?.ScheduleMinutes ?? 60, true);
        var common = new { platform = p, metadataAvailable = DataMonitorRules.HasMetadata(p), cost = cost == null ? null : new { cost.ChecksPerDay, cost.Unit, cost.PerDay, cost.Note } };
        if (m == null || !m.Enabled) return new { common.platform, common.metadataAvailable, common.cost, monitor = (object?)null, incidents = new List<object>(), history = new List<object>() };
        var incidents = await _db.DataMonitorIncidents.AsNoTracking().Where(i => i.MonitorId == m.Id).OrderByDescending(i => i.OpenedAt).Take(20).ToListAsync(ct);
        var history = (await _db.DataMonitorChecks.AsNoTracking().Where(c => c.MonitorId == m.Id).OrderByDescending(c => c.CheckedAt).Take(MaxHistory).ToListAsync(ct)).OrderBy(c => c.CheckedAt).ToList();
        return new
        {
            common.platform, common.metadataAvailable, common.cost,
            monitor = new { m.Id, m.FreshnessOn, m.FreshnessColumn, m.MaxAgeMinutes, m.VolumeOn, m.VolumeMode, m.MinRows, m.MaxRows, m.ScheduleMinutes, m.LastCheckedAt, m.OwnerId },
            incidents = incidents.Select(i => (object)new { i.Id, i.Kind, i.Status, i.OpenedAt, i.LastSeenAt, i.ClosedAt, i.Breaches, i.Detail, i.SnoozedUntil }).ToList(),
            history = history.Select(c => (object)new { c.CheckedAt, c.AgeMinutes, c.RowCount, c.MaxAgeMinutes, c.LowRows, c.HighRows, c.FreshnessBreach, c.VolumeBreach, c.Error }).ToList(),
        };
    }

    /// <summary>Tables, among the given, with an open freshness incident (their data may be out of date).</summary>
    public async Task<List<DataMonitorIncidentDb>> StaleAsync(long companyId, IReadOnlyCollection<string> tableKeys, CancellationToken ct)
    {
        if (tableKeys.Count == 0) return new();
        var keys = tableKeys.ToList();
        return await _db.DataMonitorIncidents.AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.Kind == "freshness" && i.Status == "Open" && keys.Contains(i.TableKey)).ToListAsync(ct);
    }

    /// <summary>Table keys of the given data products (an asset product's table; a 360 product's assets' tables).</summary>
    public async Task<List<string>> TableKeysOfProductsAsync(long companyId, IReadOnlyCollection<long> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0) return new();
        var ids = productIds.ToList();
        var products = await _db.Products.AsNoTracking().Where(p => p.CompanyId == companyId && ids.Contains(p.Id)).Select(p => new { p.RepositoryId, p.Assets }).ToListAsync(ct);
        var assetIds = products.SelectMany(p => p.Assets ?? new List<long>()).Distinct().ToList();
        var keys = products.Where(p => !string.IsNullOrEmpty(p.RepositoryId)).Select(p => p.RepositoryId!).ToList();
        if (assetIds.Count > 0)
            keys.AddRange(await _db.Products.AsNoTracking().Where(p => p.CompanyId == companyId && assetIds.Contains(p.Id) && p.RepositoryId != null).Select(p => p.RepositoryId!).ToListAsync(ct));
        return keys.Distinct().ToList();
    }
}

using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service.Jobs;
using ValuePulse.Backend.API.Services.Notifications;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.DataMonitors;

/// <summary>Reads the source through the same platform connectors the quality checks use: one statement per check.</summary>
public sealed class DataMonitorSource : IMonitorSource
{
    private readonly ArangoGraphService _graph;
    private readonly AppDbContext _db;
    private readonly QualityJobService _runner;

    public DataMonitorSource(ArangoGraphService graph, AppDbContext db, QualityJobService runner)
    { _graph = graph; _db = db; _runner = runner; }

    public async Task<MonitorTable?> TableAsync(string tableKey, CancellationToken ct)
    {
        var t = await _graph.GetTableByIdAsync("Table/" + tableKey);
        var d = await _graph.GetDatabaseByTableIdAsync("Table/" + tableKey);
        if (t == null || !long.TryParse(d?.ConnectionId, out var cid)) return null;
        var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == cid, ct);
        return c == null ? null : new MonitorTable(tableKey, t.Name, t.FullName, t.DataBaseName, t.SchemaName, c.PlatformName ?? "", c.Id, c.CompanyId);
    }

    public async Task<MonitorReading> ReadAsync(MonitorTable table, string? column, CancellationToken ct)
    {
        var sql = DataMonitorRules.CheckSql(table, column) ?? throw new MonitorException("Platform metadata isn't available for this source.");
        var conn = await _db.Connections.AsNoTracking().FirstAsync(x => x.Id == table.ConnectionId, ct);
        var result = await _runner.ExecutePlatformQueryAsync(conn, sql, "Table/" + table.Key, table.Platform.ToLowerInvariant());
        var row = result?.Output?.Rows?.Data?.FirstOrDefault() ?? throw new MonitorException("The source returned nothing.");
        return new MonitorReading(Time(row.Count > 0 ? row[0] : null), Count(row.Count > 1 ? row[1] : null));
    }

    private static string? Text(object? v) => v is JsonElement e ? (e.ValueKind == JsonValueKind.Null ? null : e.ToString()) : v?.ToString();

    public static DateTime? Time(object? v)
    {
        if (v is DateTime d) return DateTime.SpecifyKind(d, DateTimeKind.Utc);
        if (v is DateTimeOffset o) return o.UtcDateTime;
        var s = Text(v);
        if (string.IsNullOrWhiteSpace(s)) return null;
        // the check asks for seconds since 1970 (UTC), the same on every platform and time zone
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var epoch) && epoch > 0 && epoch < 4e9)
            return DateTimeOffset.FromUnixTimeMilliseconds((long)(epoch * 1000)).UtcDateTime;
        return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var p) ? p : null;
    }

    public static long? Count(object? v)
    {
        var s = Text(v);
        if (string.IsNullOrWhiteSpace(s)) return null;
        return long.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var l) ? l
            : double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var f) ? (long)f : null;
    }
}

/// <summary>The bell: one item per incident opening (and per snooze that ended while still breaching).</summary>
public sealed class DataMonitorNotifier : IMonitorNotifier
{
    private readonly NotificationCentre _centre;
    public DataMonitorNotifier(NotificationCentre centre) { _centre = centre; }

    public Task NotifyAsync(DataMonitorDb m, DataMonitorIncidentDb i, string tableName, CancellationToken ct) =>
        _centre.WriteAsync(new NotifyEvent(m.CompanyId, "data_monitor", "data_monitor", m.Id.ToString(), $"incident-{i.Id}-{i.Notices}", null,
            i.Kind == "freshness" ? $"Data may be out of date: {tableName}" : $"Row count out of range: {tableName}", i.Detail, new[] { m.OwnerId }), ct);
}

/// <summary>Runs the monitors that are due, once a minute.</summary>
public sealed class DataMonitorWorker(IServiceScopeFactory scopes, ILogger<DataMonitorWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(30), stop); } catch (OperationCanceledException) { return; }
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<DataMonitorService>().RunDueAsync(stop);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Data monitor run failed"); }
            try { await Task.Delay(TimeSpan.FromMinutes(1), stop); } catch (OperationCanceledException) { return; }
        }
    }
}

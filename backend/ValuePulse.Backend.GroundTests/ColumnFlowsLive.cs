using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Connectors.Providers;
using ValuePulse.Backend.Connectors.Lineage;

namespace GroundTests;

/// <summary>Calls the extractor's bulk column lineage and the REST fallback directly. Runs when CF_OUT is set.</summary>
public class ColumnFlowsLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CF_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var conn = await db.Connections.FirstAsync(c => c.Id == 1);
        var log = new List<string>();
        var ex = new DatabricksSqlMetadataExtractor(conn.Resource.Host, conn.Auth.Credentials.Password, conn.Resource.Cluster, (e, m) => log.Add("LOG " + m + " " + e?.Message));
        try
        {
            var flows = await ex.GetColumnLineageAsync("industry", "airlines");
            log.Add($"flows: {flows.Count}");
            log.AddRange(flows.Take(5).Select(x => $"{x.SourceSchema}.{x.SourceTable}.{x.SourceColumn} -> {x.TargetSchema}.{x.TargetTable}.{x.TargetColumn} {x.EntityType} {x.LastSeen}"));
        }
        catch (Exception e) { log.Add("BULK FAILED: " + e.Message); }
        var run = typeof(DatabricksSqlMetadataExtractor).GetMethod("RunQueryAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        foreach (var q in new[] { "SELECT 1 AS one", "SELECT count(*) AS n FROM system.access.column_lineage WHERE target_table_full_name IS NOT NULL AND source_table_catalog = 'industry' AND source_table_schema = 'airlines'", "SELECT count(*) AS n FROM system.access.column_lineage WHERE target_table_full_name IS NOT NULL AND source_table_catalog = 'industry' AND source_table_schema = 'airlines' AND event_time >= current_timestamp() - INTERVAL 365 DAYS" })
        {
            try
            {
                var t = (Task<List<Dictionary<string, string>>>)run.Invoke(ex, new object[] { q, CancellationToken.None })!;
                var rows = await t;
                log.Add($"{q[..Math.Min(60, q.Length)]}… -> {rows.Count} rows: {string.Join(" | ", rows.Take(2).Select(r => string.Join(",", r.Select(kv => kv.Key + "=" + kv.Value))))}");
            }
            catch (Exception e) { log.Add("RUN FAILED: " + (e.InnerException?.Message ?? e.Message)); }
        }
        using var lc = new DatabricksLineageClient(conn.Resource.Host, conn.Auth.Credentials.Password);
        try
        {
            var cols = await lc.GetColumnLineageAsync("industry.airlines.flight", "flight_id");
            log.Add($"rest: {cols.Count}");
            log.AddRange(cols.Take(5).Select(x => $"{x.Direction} {x.SourceColumn.TableInfo.SchemaName}.{x.SourceColumn.TableInfo.Name}.{x.SourceColumn.Name} -> {x.TargetColumn.TableInfo.SchemaName}.{x.TargetColumn.TableInfo.Name}.{x.TargetColumn.Name}"));
        }
        catch (Exception e) { log.Add("REST FAILED: " + e.Message); }
        File.WriteAllLines(outPath, log);
    }
}

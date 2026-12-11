using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Repository.Graph;

namespace GroundTests;

/// <summary>Reloads lineage for one Databricks schema. Runs when LR_OUT is set (LR_SCHEMA, default airlines).</summary>
public class LineageRefreshLive
{
    private static async Task<List<string>> Snapshot(ArangoGraphService g) => await g.QueryAsync<string>(
        @"FOR l IN TableLineage FILTER l.schema == 'airlines' || l.Schema == 'airlines'
          LET r = l.tableLineageResponse || l.TableLineageResponse
          LET up = LENGTH(r.upstreams || r.Upstreams || [])
          LET down = LENGTH(r.downstreams || r.Downstreams || [])
          SORT (l.table || l.Table)
          LET cols = r.columnLineage || []
          RETURN CONCAT(l.table || l.Table, ': ', up, ' up, ', down, ' down, cols ', LENGTH(cols[* FILTER CURRENT.direction == 'upstream']), ' in/', LENGTH(cols[* FILTER CURRENT.direction == 'downstream']), ' out, changed ', l.changedAt || '-', ', checked ', l.refreshedAt || '-')",
        new Dictionary<string, object>());

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("LR_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var schema = Environment.GetEnvironmentVariable("LR_SCHEMA") ?? "airlines";
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ArangoGraphService>();
        var repo = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Repository.DatabricksRepository>();
        var log = new List<string> { "BEFORE:" };
        log.AddRange(await Snapshot(graph));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (tables, withLineage, failed) = await repo.RefreshLineageAsync(1, schema, CancellationToken.None);
        log.Add($"REFRESH 1: {tables} tables, {withLineage} lineage records reloaded, failed: [{string.Join(", ", failed)}] in {sw.Elapsed.TotalSeconds:0}s");
        sw.Restart();
        (tables, withLineage, failed) = await repo.RefreshLineageAsync(1, schema, CancellationToken.None);
        log.Add($"REFRESH 2 (should be unchanged): {tables} tables, {withLineage} checked in {sw.Elapsed.TotalSeconds:0}s");
        log.Add("AFTER:");
        log.AddRange(await graph.QueryAsync<string>(@"FOR l IN TableLineage FILTER l.schema == 'airlines' AND l.table == 'flight' FOR c IN (l.tableLineageResponse.columnLineage || []) LIMIT 6 RETURN CONCAT(c.direction, ' ', c.sourceColumn.tableInfo.schemaName, '.', c.sourceColumn.tableInfo.name, '.', c.sourceColumn.name, ' -> ', c.targetColumn.tableInfo.schemaName, '.', c.targetColumn.tableInfo.name, '.', c.targetColumn.name, ' ', c.entityType || '')", new Dictionary<string, object>()));
        log.AddRange(await Snapshot(graph));
        File.WriteAllLines(outPath, log);
    }
}

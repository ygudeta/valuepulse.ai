using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Repository.Graph;

namespace GroundTests;

/// <summary>Dumps the repository lineage API response for industry.airlines.flight. Runs when LA_OUT is set.</summary>
public class LineageApiLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("LA_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ArangoGraphService>();
        var keys = await graph.QueryAsync<string>(@"FOR t IN Table FILTER t.fullName == 'industry.airlines.flight'
            FOR l IN 1 OUTBOUND t HasLineage FILTER l.refreshedAt != null LIMIT 1 RETURN t._key", new Dictionary<string, object>());
        var svc = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Services.RepositoryService>();
        var lineage = await svc.GetRepositoryLineageAsync(keys.First());
        File.WriteAllText(outPath, System.Text.Json.JsonSerializer.Serialize(new { columns = lineage!.Columns, refreshedAt = lineage.RefreshedAt, sources = lineage.Sources.Count, targets = lineage.Targets.Count }));
    }
}

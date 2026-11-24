using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Repository.Graph;

namespace GroundTests;

public class LineageEdgesLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("LE_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var g = scope.ServiceProvider.GetRequiredService<ArangoGraphService>();
        var rows = await g.QueryAsync<string>(
            @"FOR p IN Product FILTER false RETURN 1", new Dictionary<string, object>()).ContinueWith(_ => new List<string>());
        // the tables PulseIQ and the product pages use: the repository ids of the airline products in Postgres
        var keys = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>()
            .Products.Where(p => p.RepositoryId != null && p.CompanyId == 2).Select(p => p.RepositoryId!).ToList();
        var result = await g.QueryAsync<string>(
            @"FOR k IN @keys
                LET t = DOCUMENT(CONCAT('Table/', k))
                FILTER t != null
                LET ls = (FOR l IN 1..1 OUTBOUND t HasLineage RETURN { at: l.lastUpdatedAt, up: LENGTH((l.tableLineageResponse || l.TableLineageResponse).upstreams || []), down: LENGTH((l.tableLineageResponse || l.TableLineageResponse).downstreams || []) })
                SORT t.name
                RETURN CONCAT(t.name, ': ', LENGTH(ls), ' lineage link(s); ', TO_STRING(ls))",
            new Dictionary<string, object> { { "keys", keys } });
        File.WriteAllLines(outPath, result);
    }
}

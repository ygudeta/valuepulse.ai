using Microsoft.Extensions.DependencyInjection;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;

namespace GroundTests;

/// <summary>
/// Simulated data steward for ContextLift: per table, certifies the top CERTIFY_TOP (default 3) validated KPIs by
/// ValuePulse's own score (duplicate titles removed). Question-blind. CERTIFY_PRODUCTS = ids, CERTIFY_OUT = log,
/// CERTIFY_CLEAR=1 removes every certification this runner made.
/// </summary>
public class CertifyKpisLive
{
    private const string By = "ContextLift simulated steward";

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CERTIFY_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var top = int.Parse(Environment.GetEnvironmentVariable("CERTIFY_TOP") ?? "3");
        var clear = Environment.GetEnvironmentVariable("CERTIFY_CLEAR") == "1";
        using var f = new DashboardLive.Factory();
        var log = new List<string>();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        if (clear)
        {
            var n = await graph.QueryAsync<int>("FOR k IN TableKpi FILTER k.certifiedBy == @by UPDATE k WITH { certified: false, certifiedBy: null, certifiedAt: null } IN TableKpi OPTIONS { keepNull: false } COLLECT WITH COUNT INTO c RETURN c",
                new Dictionary<string, object> { ["by"] = By });
            File.WriteAllText(outPath, $"cleared {n.FirstOrDefault()}");
            return;
        }
        var sessions = scope.ServiceProvider.GetRequiredService<ISessionManager>();
        foreach (var pid in Environment.GetEnvironmentVariable("CERTIFY_PRODUCTS")!.Split(',').Select(long.Parse))
        {
            var req = new UserMessageRequest { SessionId = "certify-" + Guid.NewGuid().ToString("N")[..6], Message = "x", ProductId = pid, UserId = 2, TenantId = 2, RequestType = "Chat" };
            var ctx = await sessions.GetActiveContextForRequestAsync(req, req.SessionId);
            foreach (var t in ctx.ScopedMetadata.Where(m => m.TableVertex?.Key != null))
            {
                var picked = await graph.QueryAsync<string>(@"
                    FOR tb IN Table FILTER tb._key == @k
                    FOR kpi IN OUTBOUND tb HasKpi
                      FILTER kpi.isValid == true AND kpi.queryTested == true AND kpi.expression != null
                      SORT kpi.score DESC, kpi.createdAt DESC
                      COLLECT title = LOWER(kpi.title) INTO g
                      LET best = FIRST(g[*].kpi)
                      SORT best.score DESC
                      LIMIT @top
                      UPDATE best WITH { certified: true, certifiedBy: @by, certifiedAt: DATE_ISO8601(DATE_NOW()) } IN TableKpi
                      RETURN best.title",
                    new Dictionary<string, object> { ["k"] = t.TableVertex.Key, ["top"] = top, ["by"] = By });
                log.Add($"product {pid} {t.TableVertex.Name}: {string.Join(" | ", picked)}");
                File.WriteAllLines(outPath, log);
            }
        }
    }
}

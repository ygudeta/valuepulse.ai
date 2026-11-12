using Microsoft.Extensions.DependencyInjection;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.BI.Input;
using Valuepulse.Backend.Agents.Pipeline;
namespace GroundTests;
public class OpportunitiesLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("OP_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sm = scope.ServiceProvider.GetRequiredService<Valuepulse.Backend.Agents.Session.ISessionManager>();
        var ctx = await sm.GetActiveContextForRequestAsync(new UserMessageRequest { SessionId = "op-" + Guid.NewGuid().ToString("N")[..6], TenantId = 2, UserId = 2, RequestType = "Dashboard", Sources = new() { new SourceRequest { From = "product", Entity = "18" } } }, "op");
        await scope.ServiceProvider.GetRequiredService<MetricViewService>().EnsureAsync(ctx);
        File.WriteAllText(outPath, AnalysisOpportunities.PlannerBlock(ctx) + $"\n(metadata tables: {ctx.ScopedMetadata?.Count}, with profiles: {ctx.ScopedMetadata?.Count(t => t.ColumnsWithProfiles?.Any(c => c.Profile?.DistinctCount != null) == true)})");
    }
}

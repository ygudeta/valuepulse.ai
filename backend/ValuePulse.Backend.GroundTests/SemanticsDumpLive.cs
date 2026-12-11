using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.BI.Input;
namespace GroundTests;
public class SemanticsDumpLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("SD_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sm = scope.ServiceProvider.GetRequiredService<Valuepulse.Backend.Agents.Session.ISessionManager>();
        var ctx = await sm.GetActiveContextForRequestAsync(new UserMessageRequest
        {
            SessionId = "sd-" + Guid.NewGuid().ToString("N")[..6], TenantId = 2, UserId = 2, RequestType = "Dashboard",
            Sources = new() { new SourceRequest { From = "product", Entity = "18" } },
        }, "sd");
        var lines = new List<string>();
        foreach (var v in ctx.SemanticViews)
        {
            var name = ctx.Datasets?.FirstOrDefault(d => d.Id == v.TableId)?.Name ?? v.TableId;
            lines.Add($"## {name} [{v.TableId}] measures={v.Measures?.Count} dims={v.Dimensions?.Count} grain={v.RowGranularity} key=[{string.Join(",", v.UniqueKey ?? new())}]");
            foreach (var r in v.Relationships ?? new())
                lines.Add($"   -> {ctx.Datasets?.FirstOrDefault(d => d.Id == r.TargetTableId)?.Name ?? r.TargetTableId} | {r.Cardinality} | {r.Confidence} | {r.Name} | {r.JoinExpression}");
        }
        File.WriteAllLines(outPath, lines);
    }
}

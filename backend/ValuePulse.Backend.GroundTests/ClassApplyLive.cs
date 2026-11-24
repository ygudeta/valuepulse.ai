using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class ClassApplyLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CA_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var ids = Environment.GetEnvironmentVariable("CA_IDS")!.Split(',');
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var acc = scope.ServiceProvider.GetService<IHttpContextAccessor>();
        if (acc != null) acc.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) };
        var pipe = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.Jobs.TablePipelineService>();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var lines = new List<string>();
        foreach (var id in ids)
        {
            await pipe.ClassifyTableAsync(id);
            var dto = await graph.GetTableWithColumnsByIdAsync(id);
            lines.Add($"## {dto.Table.Name}");
            foreach (var c in dto.Columns)
                lines.Add($"- {c.Name}: {c.Classification?.AttributeLabel} · {c.Classification?.Kind} {c.Classification?.Unit} · {c.Classification?.Sensitivity} · {c.Classification?.Method} {c.Classification?.Confidence} · by={c.Stewardship?.ClassificationBy}");
        }
        File.WriteAllLines(outPath, lines);
    }
}

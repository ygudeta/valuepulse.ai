using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class LoadTimeLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("LT_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var id = Environment.GetEnvironmentVariable("LT_ID")!;
        using var f = new DashboardLive.Factory();
        var lines = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            using var scope = f.Services.CreateScope();
            var bi = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
            bi.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"), new Claim("scope", "bi:biBoardsList"), new Claim("scope", "bi:biBoardUpdate"), new Claim("scope", "bi:biBoardDetailsRead") }, "t")) } };
            var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
            var sw = Stopwatch.StartNew();
            var b = await graph.GetBoardByIdAsync("Board/" + id);
            var tRead = sw.ElapsedMilliseconds; sw.Restart();
            await graph.UpdateVertexAsync("Board", id, b!);
            var tWrite = sw.ElapsedMilliseconds; sw.Restart();
            var r = await bi.GetBoardDetails(id, null, true);
            var tAll = sw.ElapsedMilliseconds; sw.Restart();
            var t = await bi.GetTrust(id);
            var tTrust = sw.ElapsedMilliseconds;
            var json = System.Text.Json.JsonSerializer.Serialize((r as ObjectResult)?.Value);
            var size = json.Length;
            if (i == 0) File.WriteAllText(outPath + ".board.json", json);
            lines.Add($"run {i}: arango read {tRead} ms, arango write {tWrite} ms, GetBoardDetails {tAll} ms ({size / 1024} KB), trust {tTrust} ms");
        }
        File.WriteAllLines(outPath, lines);
    }
}

using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class DetailsTimeLive
{
    [Fact]
    public async Task Run()
    {
        var id = Environment.GetEnvironmentVariable("DT_BOARD"); if (string.IsNullOrEmpty(id)) return;
        var lines = new List<string>();
        using var f = new DashboardLive.Factory();
        for (int i = 0; i < 2; i++)
        {
            using var scope = f.Services.CreateScope();
            var bi = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
            bi.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"), new Claim("scope", "bi:biBoardDetailsRead"), new Claim("scope", "bi:biBoardsList") }, "t")) } };
            var sw = Stopwatch.StartNew();
            try
            {
                var r = await bi.GetBoardDetails(id, "view-" + Guid.NewGuid().ToString("N")[..8]) as ObjectResult;
                var json = JsonSerializer.Serialize(r?.Value);
                lines.Add($"run {i}: {sw.Elapsed.TotalSeconds:0.0}s status={r?.StatusCode ?? 200} bytes={json.Length}"); File.WriteAllText(Environment.GetEnvironmentVariable("DT_OUT") + ".json", json);
            }
            catch (Exception ex) { lines.Add($"run {i}: {sw.Elapsed.TotalSeconds:0.0}s FAILED {ex.GetType().Name}: {ex.Message}"); }
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("DT_OUT")!, lines);
    }
}

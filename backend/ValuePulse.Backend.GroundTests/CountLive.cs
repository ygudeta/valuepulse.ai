using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class CountLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CT_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var acc = scope.ServiceProvider.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>();
        if (acc != null) acc.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) };
        var repo = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Services.RepositoryService>();
        var lines = new List<string>();
        foreach (var t in new[] { "route_airport", "route", "airport", "aircraft_route" })
        {
            try {
                var r = await repo.ExecuteQueryAsync("yOHHAqqAIrrDVEmBMUE2d1Jf-gQNMcMy9kH7NqvwwTs", new() { Input = $"SELECT COUNT(*) AS n FROM industry.airlines.{t}" });
                lines.Add($"{t}: {JsonSerializer.Serialize(r?.Output?.Rows)}");
            } catch (Exception e) { lines.Add($"{t}: EX {e.Message}"); }
        }
        File.WriteAllLines(outPath, lines);
    }
}

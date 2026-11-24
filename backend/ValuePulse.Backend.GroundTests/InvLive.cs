using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class InvLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("IV_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var acc = sp.GetService<IHttpContextAccessor>();
        if (acc != null) acc.HttpContext = new DefaultHttpContext { RequestServices = sp, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) };
        var ctl = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.RepositoryController>(sp);
        ctl.ControllerContext = new ControllerContext { HttpContext = acc!.HttpContext! };
        var key = "***REMOVED***";
        var lines = new List<string>();
        async Task Try(string col, string type, object cond)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var c = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(cond));
            var r = (ObjectResult)await ctl.InvestigateCheck(key, new() { Column = col, Type = type, Conditions = c });
            lines.Add($"== {col} {type} {JsonSerializer.Serialize(cond)} → {r.StatusCode ?? 200} in {sw.ElapsedMilliseconds} ms");
            lines.Add(JsonSerializer.Serialize(r.Value, new JsonSerializerOptions { WriteIndented = false }));
        }
        await Try("age_years", "plausibility", new { minValue = 0, maxValue = 25 });
        await Try("status", "conformity", new { allowedValues = new[] { "active", "maintenance" } });
        File.WriteAllLines(outPath, lines);
    }
}

using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class ReportDumpLive
{
    [Fact]
    public async Task Run()
    {
        var outDir = Environment.GetEnvironmentVariable("RD_DIR"); if (string.IsNullOrEmpty(outDir)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var acc = sp.GetService<IHttpContextAccessor>();
        if (acc != null) acc.HttpContext = new DefaultHttpContext { RequestServices = sp, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) };
        var dq = sp.GetRequiredService<ValuePulse.Backend.Services.DataQuality.DataQualityService>();
        var loader = sp.GetRequiredService<ValuePulse.Backend.Services.DataQuality.RepositoryQualityLoader>();
        var t = "Table/***REMOVED***";
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var list = await dq.ReportsAsync(t);
        File.WriteAllText(Path.Combine(outDir, "reports.json"), JsonSerializer.Serialize(list, web));
        var key = JsonDocument.Parse(JsonSerializer.Serialize(list, web)).RootElement.GetProperty("reports")[0].GetProperty("key").GetString()!;
        File.WriteAllText(Path.Combine(outDir, "report.json"), JsonSerializer.Serialize(await dq.ReportAsync(key), web));
        File.WriteAllText(Path.Combine(outDir, "quality.json"), JsonSerializer.Serialize(await loader.LoadRepositoryQualityAsync(t), web));
        File.WriteAllText(Path.Combine(outDir, "checks.json"), JsonSerializer.Serialize(await dq.GetEditableChecksAsync(t), web));
    }
}

using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace GroundTests;

/// <summary>What the table Details tab receives for one table (REPO_ID): column, description and value dictionary. REPO_OUT.</summary>
public class RepoValuesProbe
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("REPO_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var ctl = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.RepositoryController>(scope.ServiceProvider);
        ctl.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider } };
        if (Environment.GetEnvironmentVariable("REPO_CERTIFY") is { Length: > 0 } certify)
        {
            // "columnKey|value|meaning": certify one value meaning through the same update the Details tab sends
            var parts = certify.Split('|');
            var upd = await ctl.UpdateRepositoryDetails(Environment.GetEnvironmentVariable("REPO_ID")!, new ValuePulse.Backend.Models.API.Repository.DataQuality.RepositoryUpdatePayload
            {
                Definitions = new() { new() { Id = parts[0], Values = new() { new() { Value = parts[1], Meaning = parts[2] } } } }
            });
            File.WriteAllText(outPath + ".update.txt", (upd as ObjectResult)?.StatusCode + " " + upd.GetType().Name);
        }
        var res = await ctl.GetRepositoryDetails(Environment.GetEnvironmentVariable("REPO_ID")!);
        var json = JsonSerializer.Serialize((res as ObjectResult)?.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        File.WriteAllText(outPath, json);
    }
}

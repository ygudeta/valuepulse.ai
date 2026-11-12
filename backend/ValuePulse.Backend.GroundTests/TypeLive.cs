using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class TypeLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("TY_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var repoSvc = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Services.RepositoryService>();
        var d = await repoSvc.GetRepositoryDetailsAsync("Table/***REMOVED***");
        var json = JsonSerializer.Serialize(d, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } });
        var root = JsonDocument.Parse(json).RootElement;
        File.WriteAllLines(outPath, root.GetProperty("definitions").EnumerateArray().Select(x => $"{x.GetProperty("name")}: {x.GetProperty("type")}"));
    }
}

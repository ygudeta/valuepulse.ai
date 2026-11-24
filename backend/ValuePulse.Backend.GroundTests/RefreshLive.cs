using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
/// Re-runs saved boards' queries through the real refresh job (same as the Refresh button) and saves them.
public class RefreshLive
{
    [Fact]
    public async Task Run()
    {
        var ids = Environment.GetEnvironmentVariable("RF_BOARDS"); if (string.IsNullOrEmpty(ids)) return;
        var lines = new List<string>();
        using var f = new DashboardLive.Factory();
        foreach (var id in ids.Split(','))
        {
            using var scope = f.Services.CreateScope();
            var job = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.Jobs.DashboardJobService>();
            try
            {
                var board = await job.RunManualRefreshAsync(id);
                lines.Add($"== {id} {board.Name}");
                foreach (var w in board.Widgets!)
                {
                    var n = JsonNode.Parse(JsonSerializer.Serialize((object)w))!;
                    var src = n["view"]?["dataset"]?["source"]?.AsArray();
                    var dims = n["view"]?["dataset"]?["dimensions"]?.AsArray().Select(d => d?["displayName"]?.ToString() ?? d?["name"]?.ToString()).Take(5);
                    lines.Add(n["option"]?["value"] != null
                        ? $"  KPI {w.Name}: {n["option"]!["value"]} {n["option"]!["format"]}"
                        : $"  {n["view"]?["type"]} {w.Name}: rows={src?.Count} x={src?.FirstOrDefault()?[0]}..{src?.LastOrDefault()?[0]} dims=[{string.Join(", ", dims ?? Array.Empty<string?>())}]");
                }
            }
            catch (Exception ex) { lines.Add($"== {id} FAILED {ex.Message}"); }
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("RF_OUT")!, lines);
    }
}

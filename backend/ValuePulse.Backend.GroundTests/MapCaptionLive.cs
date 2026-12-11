using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
/// Replaces captions that are the manual-widget SQL instruction with a factual one from the widget's own data.
public class MapCaptionLive
{
    [Fact]
    public async Task Run()
    {
        var id = Environment.GetEnvironmentVariable("MC_BOARD"); if (string.IsNullOrEmpty(id)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var board = await graph.GetBoardByIdAsync($"Board/{id}");
        var log = new List<string>();
        foreach (var w in board.Widgets!.Where(w => (w.Insight ?? "").StartsWith("Generate a '") || (w.Description ?? "").StartsWith("Generate a '")))
        {
            string? caption = null;
            var opt = JsonNode.Parse(JsonSerializer.Serialize((object)w))?["option"]?["static"]?.AsArray();
            if (opt?.Count > 0)
            {
                var top = opt[0]!; var note = Regex.Replace(top["note"]?.ToString() ?? "", "<[^>]+>", " ");
                var value = Regex.Match(note, @"[\d,\.]+").Value;
                caption = $"Total affected flights per affected airport, {opt.Count} airports. Larger, darker bubbles mean more flights affected; {top["name"]} leads with {value}.";
            }
            log.Add($"{w.Name}: '{w.Insight}' -> '{caption}'");
            w.Insight = caption;
            if ((w.Description ?? "").StartsWith("Generate a '")) w.Description = null;
        }
        await graph.UpdateVertexAsync("Board", board.Key ?? id, board);
        File.WriteAllLines(Environment.GetEnvironmentVariable("MC_OUT")!, log);
    }
}

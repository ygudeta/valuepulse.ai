using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;
namespace GroundTests;
/// Lists Airline 360's metric views through the hub, then builds a widget by hand from a looked-up field.
public class MetricViewLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("MV_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var lines = new List<string>();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
        hub.Context = new DashboardLive.CallerCtx("products:productQuery"); hub.Groups = new DashboardLive.FakeGroups();
        var session = "mv-" + Guid.NewGuid().ToString("N")[..6];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var defs = await hub.GetSourceDefinitions(new BoardRequest { SessionId = session, Sources = new() { new() { From = "product", Entity = "18" } } });
        lines.Add($"definitions in {sw.Elapsed.TotalSeconds:0.0}s: {defs.Count} datasets, {defs.Count(d => d.Type == "metric_view")} metric views");
        foreach (var d in defs.Where(d => d.Type == "metric_view"))
        {
            lines.Add($"  [{d.Id}] measures: {string.Join(", ", d.Measures.Take(30).Select(m => m.Id.Split('|').Last()))}");
            lines.Add($"  coords: {string.Join("; ", d.Dimensions.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, "(?i)lat|lon")).Select(x => x.Name + " [" + x.Id.Split('|').Last() + "]"))} | columns: {d.Columns?.Count}");
            lines.Add($"  {d.Name} | {d.Dimensions.Count} fields | joined e.g. {string.Join("; ", d.Dimensions.Where(x => x.Name.Contains('·')).Take(4).Select(x => x.Name))}");
        }

        var spec = Environment.GetEnvironmentVariable("MV_WIDGET"); // "semanticId;xId;yId;type;name"
        if (!string.IsNullOrEmpty(spec))
        {
            var p = spec.Split(';');
            sw.Restart();
            try
            {
                var w = await hub.CreateWidget(new WidgetGenDto
                {
                    Name = p[4], Type = p[3], Semantic = p[0],
                    Metrics = new Metrics { X = new() { new SemanticView { Id = p[1] } }, Y = new() { new SemanticView { Id = p[2] } } },
                }, session);
                var n = JsonNode.Parse(JsonSerializer.Serialize((object)w))!;
                lines.Add($"widget in {sw.Elapsed.TotalSeconds:0.0}s: {w.Name} [{n["view"]?["type"]}]");
                lines.Add("  sql: " + (n["query"]?.ToString() ?? "").Replace("\n", " "));
                foreach (var r in n["view"]?["dataset"]?["source"]?.AsArray() ?? new JsonArray()) lines.Add("  " + r!.ToJsonString());
            }
            catch (Exception ex) { lines.Add("widget FAILED: " + ex.Message); }
        }
        File.WriteAllLines(outPath, lines);
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Repository.Graph;

namespace GroundTests;

/// <summary>Takes the widget specs of a saved research answer (R2D_IN, ChatLive JSON) and adds them to a new dashboard. R2D_OUT.</summary>
public class ResearchToDashboardLive
{
    [Fact]
    public async Task Run()
    {
        var input = Environment.GetEnvironmentVariable("R2D_IN");
        var outPath = Environment.GetEnvironmentVariable("R2D_OUT");
        if (string.IsNullOrWhiteSpace(input) || string.IsNullOrWhiteSpace(outPath)) return;
        var specs = new List<AnswerWidgetDto>();
        string? title = null;
        void Walk(JsonNode? n)
        {
            if (n is JsonObject o)
            {
                if (o["type"]?.ToString() == "markdown" && title == null && o["data"]?.ToString() is { } md && md.StartsWith("## ")) title = md.Split('\n')[0][3..].Trim();
                if (o["type"]?.ToString() == "tabs" && o["widget"] is JsonObject w && specs.Count < 4)
                    specs.Add(w.Deserialize<AnswerWidgetDto>()!);
                foreach (var kv in o) Walk(kv.Value);
            }
            else if (n is JsonArray a) foreach (var x in a) Walk(x);
        }
        Walk(JsonNode.Parse(File.ReadAllText(input)));
        // R2D_STRIP=1: an answer saved before it carried axes (only SQL + chart type)
        if (Environment.GetEnvironmentVariable("R2D_STRIP") == "1")
            specs = specs.Select(s => new AnswerWidgetDto { Title = s.Title, Sql = s.Sql, ChartType = s.ChartType }).ToList();
        var log = new List<string> { $"title: {title}", $"specs: {specs.Count}" };
        log.AddRange(specs.Select(s => $"  {s.Title} | {s.ChartType} x={s.X} y=[{string.Join(",", s.Y)}] series={s.Series}"));

        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var ctl = ActivatorUtilities.CreateInstance<BiController>(sp);
        var res = await ctl.AddFromAnswer(new BiController.FromAnswerInput
        {
            Name = (Environment.GetEnvironmentVariable("R2D_NAME") ?? "PulseIQ research: ") + (title ?? "test"),
            ProductId = 18,
            Page = title,
            Widgets = specs,
        });
        var ok = res as OkObjectResult;
        log.Add("result: " + JsonSerializer.Serialize((object?)ok?.Value ?? res.GetType().Name));
        if (ok != null)
        {
            var id = JsonNode.Parse(JsonSerializer.Serialize(ok.Value))!["data"]!["id"]!.ToString();
            var board = await sp.GetRequiredService<ArangoGraphService>().GetBoardByIdAsync($"Board/{id}");
            foreach (var w in board!.Widgets!)
            {
                var j = JsonSerializer.Serialize<object>(w);
                log.Add($"widget {w.Name} type={w.Type} page={w.Page} grid={w.Grid?.X},{w.Grid?.Y},{w.Grid?.W}x{w.Grid?.H} bytes={j.Length} hasData={(j.Contains("\"rows\"") || j.Contains("\"series\":[{") || j.Contains("\"data\":["))}");
            }
            log.Add("sources: " + JsonSerializer.Serialize(board.Sources));
            log.Add("pages: " + JsonSerializer.Serialize(board.Pages));
        }
        File.WriteAllLines(outPath, log);
    }
}

using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;
namespace GroundTests;

/// The user's own request through the full dashboard agent; prints what it built and saves it.
public class RmLive
{
    private static ClaimsPrincipal Principal() => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"),
        new Claim("scope", "products:productQuery"), new Claim("scope", "bi:biBoardCreate"), new Claim("scope", "bi:biBoardUpdate"), new Claim("scope", "bi:biBoardDetailsRead"),
    }, "test"));

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("RM_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var prompt = Environment.GetEnvironmentVariable("RM_PROMPT")!;
        var lines = new List<string>();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
        hub.Context = new DashboardLive.CallerCtx("products:productQuery explorer:queryExecute"); hub.Groups = new DashboardLive.FakeGroups();
        var sources = new List<SourceRequest> { new() { From = "product", Entity = "18" } };
        var sw = Stopwatch.StartNew();
        var board = await hub.CreateDashboard(new BoardRequest { SessionId = "rm-" + Guid.NewGuid().ToString("N")[..6], UserPrompt = prompt, Sources = sources });
        lines.Add($"built in {sw.Elapsed.TotalSeconds:0}s: {board?.Name} | pages: {string.Join(", ", board?.Pages?.Select(p => p.Name) ?? new List<string>())}");
        foreach (var w in board?.Widgets ?? new())
        {
            var n = JsonNode.Parse(JsonSerializer.Serialize((object)w))!;
            var o = n["option"] as JsonObject;
            var items = (n["view"]?["dataset"]?["source"]?.AsArray().Count ?? 0) + (o?["static"]?.AsArray().Count ?? 0) + (o?["flows"]?.AsArray().Count ?? 0) + (o?["regions"]?.AsArray().Count ?? 0) + (o?["aircraft"]?.AsArray().Count ?? 0);
            if (w.Type == "seatmap") lines.Add("  SEAT SQL: " + (n["query"]?.ToString() ?? "").Replace("\n", " ") + " | option: " + o?.ToJsonString()[..Math.Min(400, o?.ToJsonString().Length ?? 0)]);
            lines.Add($"- <{w.Page}> [{w.Type}{(o?["layer"] != null ? ":" + o["layer"] : "")}] {w.Name} | items={items} {(w.Type == "kpi" ? "value=" + o?["value"] : "")} | {w.Insight}");
        }
        var plan = JsonNode.Parse(JsonSerializer.Serialize((object?)board?.GetType().GetProperty("Analysis")?.GetValue(board) ?? new object()));
        File.WriteAllLines(outPath, lines);
        if (board != null) File.WriteAllText(outPath + ".board.json", JsonSerializer.Serialize(board, new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles }));
        if (Environment.GetEnvironmentVariable("RM_SAVE") != "1" || board == null) return;
        var node = JsonNode.Parse(JsonSerializer.Serialize(board, new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles }))!.AsObject();
        node.Remove("sources"); node.Remove("id"); node.Remove("semantics");
        var request = node.Deserialize<BoardGenRequest>()!;
        request.Sources = new List<SourceGenDto> { new() { From = "product", Entity = "18" } };
        var bi = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
        bi.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(), RequestServices = scope.ServiceProvider } };
        var saved = await bi.SaveBoard(request);
        var data = saved is ObjectResult ob && ob.Value != null ? JsonNode.Parse(JsonSerializer.Serialize(ob.Value)) : null;
        lines.Add($"saved: {(saved as ObjectResult)?.StatusCode} id={(data?["data"] ?? data)?["id"]}");
        File.WriteAllLines(outPath, lines);
    }
}

using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class StarCertLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("SC_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var id = Environment.GetEnvironmentVariable("SC_ID")!;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var bi = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
        bi.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"), new Claim("scope", "bi:biBoardsList"), new Claim("scope", "bi:biBoardUpdate"), new Claim("scope", "bi:biBoardDetailsRead") }, "t")) } };
        string Show(IActionResult r) => r is ObjectResult o ? $"{o.StatusCode ?? 200} {JsonSerializer.Serialize(o.Value)}" : r.GetType().Name;
        if (Environment.GetEnvironmentVariable("SC_SUGGEST") == "1")
        {
            var sugR = await bi.GetSuggestions();
            File.WriteAllText(outPath + ".json", JsonSerializer.Serialize((sugR as ObjectResult)?.Value));
            var sug = Show(sugR);
            await bi.GetBoardDetails(id);
            var list = Show(await bi.GetBoards(false));
            File.WriteAllLines(outPath, new[] { sug.Length > 1500 ? sug[..1500] : sug, "viewed: " + System.Text.RegularExpressions.Regex.Match(list, "\"Id\":\"" + id + "\".{0,4000}?\"Viewed\":\"?([^,\"]+)").Groups[1].Value });
            return;
        }
        var lines = new List<string>
        {
            "star 1: " + Show(await bi.ToggleFavorite(id)),
            "star 2: " + Show(await bi.ToggleFavorite(id)),
            "request: " + Show(await bi.Certify(id, new() { Action = "request", Note = "Numbers reconcile with finance close" })),
            "reject: " + Show(await bi.Certify(id, new() { Action = "reject", Note = "Fix the bookings label first" })),
            "request 2: " + Show(await bi.Certify(id, new() { Action = "request" })),
            "certify: " + Show(await bi.Certify(id, new() { Action = "certify", Note = "Checked totals vs base table" })),
            "bad: " + Show(await bi.Certify(id, new() { Action = "nope" })),
            "withdraw: " + Show(await bi.Certify(id, new() { Action = "withdraw" })),
            "toggle on: " + Show(await bi.Certify(id, null)),
            "toggle off: " + Show(await bi.Certify(id, null)),
        };
        var boards = Show(await bi.GetBoards(false));
        File.WriteAllText(outPath + ".list.json", boards); var at = 0;
        lines.Add("list entry: " + (at < 0 ? "missing" : boards.Substring(at, Math.Min(2500, boards.Length - at))));
        // leave the board as it was: no request, no test history
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var board = await graph.GetBoardByIdAsync("Board/" + id);
        board!.CertRequest = null; board.CertHistory = null; board.Certified = null;
        await graph.UpdateVertexAsync("Board", id, board);
        File.WriteAllLines(outPath, lines);
    }
}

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

/// Builds the "Maps & Seat Maps Gallery" board through the hub (as the widget editor does) and saves it via BiController.
public class GalleryLive
{
    private static ClaimsPrincipal Principal() => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"),
        new Claim("scope", "products:productQuery"), new Claim("scope", "bi:biBoardCreate"), new Claim("scope", "bi:biBoardUpdate"), new Claim("scope", "bi:biBoardDetailsRead"),
    }, "test"));

    private const string P = "mv:cQ-DhgN-2cswCBifrkgw2bobJFB1mgl_5VlPUkJ3RVI";   // passenger records + airport
    private const string R = "mv:4xbVpbFiYb4_zJlGP4NftbqLVBO2WoovjcL2QoGuQl0";   // route network + origin/destination airport
    private const string B = "5aPkVEaFUQWgojB5D9ZU-H4Ye5ywNvUhtMVAQZ1YEnE";        // booking transactions

    private record Spec(string Type, string Semantic, string[] X, string[] Y, string[] Single, WidgetDisplay? Display, string Page, GridPosition Grid);

    private static SemanticView[] Sv(string[] ids) => ids.Select(i => new SemanticView { Id = i }).ToArray();

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("GAL_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var lines = new List<string>();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
        hub.Context = new DashboardLive.CallerCtx("products:productQuery explorer:queryExecute"); hub.Groups = new DashboardLive.FakeGroups();
        var session = "gal-" + Guid.NewGuid().ToString("N")[..6];
        var sources = new List<SourceRequest> { new() { From = "product", Entity = "18" } };
        await hub.GetSourceDefinitions(new BoardRequest { SessionId = session, Sources = sources });

        var specs = new List<Spec>
        {
            new("map", P, new string[0], new string[0], new[] { $"{P}||total_passengers", $"{P}||total_miles" },
                new WidgetDisplay { Map = new MapDisplay { Layer = "points", SizeBy = 0, ColorBy = 1, Color = "orange", Labels = true } }, "maps", new GridPosition { X = 0, Y = 3, W = 6, H = 8 }),
            new("map", P, new[] { $"{P}|j_airport|state" }, new string[0], new[] { $"{P}||total_passengers" },
                new WidgetDisplay { Map = new MapDisplay { Layer = "regions", Color = "blue", Labels = true } }, "maps", new GridPosition { X = 6, Y = 3, W = 6, H = 8 }),
            new("map", R, new[] { $"{R}||origin_airport" }, new[] { $"{R}||destination_airport" }, new[] { $"{R}||revenue" },
                new WidgetDisplay { Map = new MapDisplay { Layer = "flows", SizeBy = 0, ColorBy = 0, Color = "orange", Labels = true } }, "maps", new GridPosition { X = 0, Y = 11, W = 8, H = 9 }),
            new("map", R, new[] { $"{R}|j_destination_airport|country" }, new string[0], new[] { $"{R}||revenue" },
                new WidgetDisplay { Map = new MapDisplay { Layer = "regions", Color = "green" } }, "maps", new GridPosition { X = 8, Y = 11, W = 4, H = 9 }),
            new("seatmap", B, new string[0], new[] { "fare_class" }, new[] { "total_revenue", "total_bookings" },
                new WidgetDisplay { Seat = new SeatDisplay { Aircraft = "Airbus A350-900", PerSeat = true, Measure = 0 } }, "seats", new GridPosition { X = 0, Y = 3, W = 12, H = 8 }),
            new("seatmap", B, new string[0], new[] { "fare_class" }, new[] { "total_bookings", "total_revenue" },
                new WidgetDisplay { Seat = new SeatDisplay { Aircraft = "Boeing 737-800", PerSeat = true, Measure = 0, Color = "orange" } }, "seats", new GridPosition { X = 0, Y = 11, W = 12, H = 8 }),
        };

        var widgets = new List<JsonObject>();
        foreach (var s in specs)
        {
            try
            {
                var w = await hub.CreateWidget(new WidgetGenDto
                {
                    Name = "New widget", Type = s.Type, Semantic = s.Semantic,
                    Metrics = new Metrics { X = Sv(s.X).ToList(), Y = Sv(s.Y).ToList(), Single = Sv(s.Single).ToList() },
                    Display = s.Display, Page = s.Page,
                }, session);
                w.Grid = s.Grid; w.Page = s.Page; w.Display = s.Display;
                var n = JsonNode.Parse(JsonSerializer.Serialize((object)w))!.AsObject();
                var opt = n["option"] as JsonObject;
                var count = opt?["static"]?.AsArray().Count + opt?["flows"]?.AsArray().Count ?? 0;
                count += opt?["regions"]?.AsArray().Count ?? 0; count += opt?["aircraft"]?.AsArray().Count ?? 0;
                lines.Add($"{s.Page} | {w.Type} {s.Display?.Map?.Layer} | {w.Name} | items={count} | {w.Description}");
                widgets.Add(n);
            }
            catch (Exception ex) { lines.Add($"FAILED {s.Type} {s.Display?.Map?.Layer}: {ex.Message}"); }
        }

        JsonObject Html(string id, string page, string md) => new()
        {
            ["id"] = id, ["name"] = "", ["type"] = "html", ["page"] = page,
            ["grid"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = 12, ["h"] = 3 },
            ["option"] = new JsonObject { ["value"] = md },
        };
        widgets.Insert(0, Html(Guid.NewGuid().ToString(), "maps",
            "## Where the network flies\n**Point map** — each airport sized by passengers, coloured by loyalty miles. **Choropleth** — US states shaded by passengers; countries shaded by route revenue to them. **Path map** — one curved line per route, thicker and darker for more revenue.\n\n<small>Airline 360 · synthetic digital-twin feed — validate before production reporting.</small>"));
        widgets.Insert(0, Html(Guid.NewGuid().ToString(), "seats",
            "## What each seat earns\nEvery aircraft drawn from its Delta cabin layout (Delta One / First, Premium Select, Comfort+, Main). Seats are shaded by their cabin's **revenue or bookings per seat** — switch aircraft and measure in each widget.\n\n<small>Bookings reach the aircraft through the flight (one aircraft per flight id, so revenue is never double-counted). Seat numbers in the feed are random, so values are per cabin, not per seat.</small>"));

        var board = new JsonObject
        {
            ["name"] = "Maps & Seat Maps Gallery",
            ["note"] = "Every map type (point, choropleth, path) and aircraft seat maps on Airline 360.",
            ["status"] = "active",
            ["palette"] = "pulse",
            ["pages"] = new JsonArray(new JsonObject { ["id"] = "maps", ["name"] = "Maps" }, new JsonObject { ["id"] = "seats", ["name"] = "Seat Maps" }),
            ["widgets"] = new JsonArray(widgets.Select(w => (JsonNode)w.DeepClone()).ToArray()),
        };
        var request = board.Deserialize<BoardGenRequest>()!;
        request.Sources = new List<SourceGenDto> { new() { From = "product", Entity = "18" } };
        var bi = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
        bi.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(), RequestServices = scope.ServiceProvider } };
        var saved = await bi.SaveBoard(request);
        var data = saved is ObjectResult o && o.Value != null ? JsonNode.Parse(JsonSerializer.Serialize(o.Value)) : null;
        var id = (data?["data"] ?? data)?["id"]?.ToString();
        lines.Add($"saved: {(saved as ObjectResult)?.StatusCode} id={id}");
        if (id != null)
        {
            var details = await bi.GetBoardDetails(id);
            var d = details is ObjectResult od && od.Value != null ? JsonNode.Parse(JsonSerializer.Serialize(od.Value)) : null;
            var ws = (d?["data"] ?? d)?["widgets"]?.AsArray();
            lines.Add($"reloaded: {ws?.Count} widgets; " + string.Join("; ", ws?.Select(w => $"{w?["type"]}:{w?["display"]?["map"]?["layer"] ?? w?["display"]?["seat"]?["aircraft"]}:{(w?["option"] as JsonObject)?.Count}") ?? Array.Empty<string>()));
        }
        File.WriteAllLines(outPath, lines);
    }
}

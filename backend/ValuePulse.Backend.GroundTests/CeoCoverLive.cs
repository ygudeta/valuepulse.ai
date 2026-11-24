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

/// Takes the agent's CEO board, adds every widget type of the designer it did not use (built the way the widget
/// editor builds them, on the page where it makes business sense), lays them out and saves the board.
public class CeoCoverLive
{
    private static ClaimsPrincipal Principal() => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"),
        new Claim("scope", "products:productQuery"), new Claim("scope", "bi:biBoardCreate"), new Claim("scope", "bi:biBoardUpdate"), new Claim("scope", "bi:biBoardDetailsRead"),
    }, "test"));

    const string B = "mv:5aPkVEaFUQWgojB5D9ZU-H4Ye5ywNvUhtMVAQZ1YEnE", P = "mv:cQ-DhgN-2cswCBifrkgw2bobJFB1mgl_5VlPUkJ3RVI", R = "mv:4xbVpbFiYb4_zJlGP4NftbqLVBO2WoovjcL2QoGuQl0",
        F = "mv:SghM0P17vohIZBAHFsB2hvVnlsi0NDgGUs350FQ7pr8", M = "mv:sVDUFP5Iqco5wm4Z5FHC8Dl0-bh410h1QP0n-Je2RZo", A = "***REMOVED***",
        C = "mv:amrg7LExxD4R8MAagje3QXwUJDPomX_jeJ1Y91z--7w";

    // key = what the designer calls it (type or map layer); page = which tab (matched by words)
    private record Spec(string Key, string Type, string Page, string Semantic, string[] Dims, string[] Measures, WidgetDisplay? Display = null, bool Wide = false);

    private static readonly Spec[] Catalog =
    {
        new("combo", "combo", "revenue", B, new[] { $"{B}||booking_month" }, new[] { $"{B}||total_revenue", $"{B}||total_bookings" }),
        new("seatmap", "seatmap", "revenue", B, new[] { $"{B}|j_flight_aircraft|aircraft_type", $"{B}||fare_class" }, new[] { $"{B}||total_revenue", $"{B}||total_bookings" }, new WidgetDisplay { Seat = new SeatDisplay { Aircraft = "Airbus A350-900", PerSeat = true } }, true),
        new("donut", "donut", "marketing", B, new[] { $"{B}||booking_channel" }, new[] { $"{B}||total_bookings" }),
        new("sankey", "sankey", "marketing", B, new[] { $"{B}||booking_channel", $"{B}||fare_class" }, new[] { $"{B}||total_bookings" }),
        new("radar", "radar", "marketing", P, new[] { $"{P}||loyalty_tier" }, new[] { $"{P}||avg_miles_per_passenger", $"{P}||avg_bookings_per_passenger", $"{P}||avg_miles_per_booking" }),
        new("map:regions", "map", "marketing", P, new[] { $"{P}|j_airport|state" }, new[] { $"{P}||total_passengers" }, new WidgetDisplay { Map = new MapDisplay { Layer = "regions", Color = "purple", Labels = true } }),
        new("gauge", "gauge", "flight", F, new string[0], new[] { $"{F}||on_time_performance_rate" }),
        new("table", "table", "flight", F, new[] { $"{F}||departure_airport" }, new[] { $"{F}||total_flights", $"{F}||on_time_performance_rate", $"{F}||average_delay_minutes", $"{F}||cancellation_rate" }, null, true),
        new("candle", "candle", "flight", F, new[] { $"{F}||flight_month" }, new[] { $"{F}||average_delay_minutes", $"{F}||average_delay_minutes_delayed_only", $"{F}||delay_minutes", $"{F}||max_delay_minutes" }),
        new("map:points", "map", "crew", C, new[] { $"{C}||base_airport" }, new[] { $"{C}||crew_headcount" }, new WidgetDisplay { Map = new MapDisplay { Layer = "points", Color = "green", Labels = true } }),
        new("map:flows", "map", "network", R, new[] { $"{R}||origin_airport", $"{R}||destination_airport" }, new[] { $"{R}||revenue" }, new WidgetDisplay { Map = new MapDisplay { Layer = "flows", Color = "orange", Top = 40 } }, true),
        new("scatter", "scatter", "network", R, new[] { $"{R}||route_code" }, new[] { $"{R}||average_route_distance_nm", $"{R}||average_load_factor" }),
        new("bubble", "bubble", "network", R, new[] { $"{R}||route_code" }, new[] { $"{R}||total_weekly_flights", $"{R}||average_load_factor", $"{R}||total_revenue" }),
        new("graph", "graph", "network", R, new[] { $"{R}||origin_airport", $"{R}||destination_airport" }, new[] { $"{R}||total_weekly_flights" }),
        new("chord", "chord", "network", R, new[] { $"{R}||origin_airport", $"{R}||destination_airport" }, new[] { $"{R}||total_revenue" }),
        new("boxplot", "boxplot", "maintenance", M, new[] { $"{M}||check_type" }, new[] { $"{M}||duration_hours" }),
        new("tree", "tree", "maintenance", A, new[] { "manufacturer", "aircraft_type", "status" }, new[] { "aircraft_count" }),
        new("treemap", "treemap", "maintenance", M, new[] { $"{M}||check_type", $"{M}||maintenance_status_group" }, new[] { $"{M}||total_maintenance_cost" }),
        new("heatmap", "heatmap", "maintenance", M, new[] { $"{M}||start_day_of_week", $"{M}||check_type" }, new[] { $"{M}||maintenance_event_count" }),
        new("area", "area", "crew", C, new[] { $"{C}||hire_year" }, new[] { $"{C}||crew_headcount" }),
        new("bar", "bar", "crew", C, new[] { $"{C}||role" }, new[] { $"{C}||crew_headcount", $"{C}||active_crew_count" }),
        new("line", "line", "flight", F, new[] { $"{F}||flight_month" }, new[] { $"{F}||on_time_performance_rate" }),
        new("pie", "pie", "marketing", P, new[] { $"{P}||loyalty_tier" }, new[] { $"{P}||total_passengers" }),
        new("sunburst", "sunburst", "maintenance", A, new[] { "manufacturer", "aircraft_type" }, new[] { "aircraft_count" }),
    };

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CEO_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var boardPath = Environment.GetEnvironmentVariable("CEO_BOARD")!;
        var lines = new List<string>();
        var board = JsonNode.Parse(File.ReadAllText(boardPath))!.AsObject();
        var widgets = board["widgets"]!.AsArray();
        var pages = board["pages"]?.AsArray().Select(p => (id: p!["id"]!.ToString(), name: p["name"]!.ToString())).ToList() ?? new();
        string PageFor(string word) => pages.FirstOrDefault(p => p.name.Contains(word, StringComparison.OrdinalIgnoreCase)).id ?? pages.First().id;
        string KeyOf(JsonNode w) => w["type"]?.ToString() == "map" ? "map:" + (w["option"]?["layer"]?.ToString() ?? "points") : w["type"]?.ToString() ?? "";
        // a seat map that reached no aircraft (one "All aircraft" entry) answers nothing: replace it
        foreach (var bad in widgets.Where(w => w!["type"]?.ToString() == "seatmap" && (w["option"]?["aircraft"]?.AsArray().Count ?? 0) <= 1).ToList())
        { lines.Add($"- removed broken seat map: {bad!["name"]}"); widgets.Remove(bad); }
        var have = widgets.Select(w => KeyOf(w!)).ToHashSet();
        lines.Add("pages: " + string.Join(" | ", pages.Select(p => p.name)));
        lines.Add("agent used: " + string.Join(", ", have.OrderBy(x => x)));

        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
        hub.Context = new DashboardLive.CallerCtx("products:productQuery explorer:queryExecute"); hub.Groups = new DashboardLive.FakeGroups();
        var session = "ceo-" + Guid.NewGuid().ToString("N")[..6];
        await hub.GetSourceDefinitions(new BoardRequest { SessionId = session, Sources = new() { new() { From = "product", Entity = "18" } } });

        var added = new List<JsonObject>();
        foreach (var s in Catalog.Where(s => !have.Contains(s.Key)))
        {
            try
            {
                var w = await hub.CreateWidget(new WidgetGenDto
                {
                    Name = "New widget", Type = s.Type, Semantic = s.Semantic,
                    Metrics = new Metrics { X = s.Dims.Select(i => new SemanticView { Id = i }).ToList(), Y = new(), Single = s.Measures.Select(i => new SemanticView { Id = i }).ToList() },
                    Display = s.Display, Page = PageFor(s.Page),
                }, session);
                w.Page = PageFor(s.Page); w.Display = s.Display ?? w.Display;
                var n = JsonNode.Parse(JsonSerializer.Serialize((object)w))!.AsObject();
                n["_wide"] = s.Wide;
                var o = n["option"] as JsonObject;
                var items = (n["view"]?["dataset"]?["source"]?.AsArray().Count ?? 0) + (o?["rows"]?.AsArray().Count ?? 0) + (o?["static"]?.AsArray().Count ?? 0)
                            + (o?["flows"]?.AsArray().Count ?? 0) + (o?["regions"]?.AsArray().Count ?? 0) + (o?["aircraft"]?.AsArray().Count ?? 0) + (n["view"]?["series"]?.AsArray().Count ?? 0);
                lines.Add($"+ {s.Key} -> [{w.Type}] {w.Name} on {s.Page} | items={items}");
                if (w.Type != s.Type) lines.Add($"   (asked {s.Type}, got {w.Type})");
                added.Add(n);
            }
            catch (Exception ex) { lines.Add($"! {s.Key} failed: {ex.Message[..Math.Min(160, ex.Message.Length)]}"); }
        }

        // layout: new widgets after the page's last widget (before its footer), two per row, wide ones full width
        foreach (var g in added.GroupBy(n => n["page"]?.ToString()))
        {
            var onPage = widgets.Where(w => w!["page"]?.ToString() == g.Key).ToList();
            var footer = onPage.FirstOrDefault(w => w!["layoutRole"]?.ToString() == "StoryFooter");
            var y = footer != null ? footer["grid"]!["y"]!.GetValue<int>() : onPage.Select(w => w!["grid"]!["y"]!.GetValue<int>() + w["grid"]!["h"]!.GetValue<int>()).DefaultIfEmpty(0).Max();
            int start = y, x = 0;
            foreach (var n in g)
            {
                var wide = n["_wide"]?.GetValue<bool>() == true || n["type"]?.ToString() == "map" && n["option"]?["layer"]?.ToString() == "flows";
                var h = n["type"]?.ToString() is "seatmap" or "map" ? 8 : n["type"]?.ToString() is "gauge" ? 5 : 6;
                if (wide && x > 0) { y += 6; x = 0; }
                n["grid"] = new JsonObject { ["x"] = x, ["y"] = y, ["w"] = wide ? 12 : 6, ["h"] = h };
                if (wide) { y += h; } else if (x == 0) x = 6; else { x = 0; y += h; }
                n.Remove("_wide");
                widgets.Add(n);
            }
            if (x > 0) y += 6;
            if (footer != null) footer["grid"]!["y"] = y;
        }

        board["name"] = "CEO vibe claude code dashboard";
        board.Remove("sources"); board.Remove("id"); board.Remove("semantics");
        File.WriteAllText(outPath + ".board.json", board.ToJsonString());
        var request = board.Deserialize<BoardGenRequest>()!;
        request.Sources = new List<SourceGenDto> { new() { From = "product", Entity = "18" } };
        var bi = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
        bi.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(), RequestServices = scope.ServiceProvider } };
        var replace = Environment.GetEnvironmentVariable("CEO_REPLACE");
        var saved = string.IsNullOrEmpty(replace) ? await bi.SaveBoard(request) : await bi.UpdateBoard(replace, request);
        var data = saved is ObjectResult ob && ob.Value != null ? JsonNode.Parse(JsonSerializer.Serialize(ob.Value)) : null;
        var id = (data?["data"] ?? data)?["id"]?.ToString();
        lines.Add($"saved: {(saved as ObjectResult)?.StatusCode} id={id} widgets={widgets.Count}");
        if (id != null)
        {
            var d = await bi.GetBoardDetails(id);
            var dn = d is ObjectResult od && od.Value != null ? JsonNode.Parse(JsonSerializer.Serialize(od.Value)) : null;
            var ws = (dn?["data"] ?? dn)?["widgets"]?.AsArray();
            lines.Add($"reloaded: {ws?.Count} widgets; types: {string.Join(", ", (ws?.Select(w => KeyOf(w!)).Distinct().OrderBy(x => x) ?? Enumerable.Empty<string>()))}");
        }
        File.WriteAllLines(outPath, lines);
    }
}

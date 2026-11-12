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

/// Builds the "PulseBI Showcase" board through the hub (as the widget editor does) and saves it via BiController.
public class ShowcaseLive
{
    private static ClaimsPrincipal Principal() => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"),
        new Claim("scope", "products:productQuery"), new Claim("scope", "bi:biBoardCreate"), new Claim("scope", "bi:biBoardUpdate"), new Claim("scope", "bi:biBoardDetailsRead"),
    }, "test"));

    private const string P = "mv:cQ-DhgN-2cswCBifrkgw2bobJFB1mgl_5VlPUkJ3RVI";   // passenger records + airport
    private const string R = "mv:4xbVpbFiYb4_zJlGP4NftbqLVBO2WoovjcL2QoGuQl0";   // route network + origin/destination airport
    private const string B = "5aPkVEaFUQWgojB5D9ZU-H4Ye5ywNvUhtMVAQZ1YEnE";        // booking transactions

    private record Spec(string Type, string Semantic, string[] X, string[] Y, string[] Single, WidgetDisplay? Display, string Page, GridPosition Grid, string? Instruction = null, string? Name = null);
    private const string F = "mv:SghM0P17vohIZBAHFsB2hvVnlsi0NDgGUs350FQ7pr8";   // flight operations + airports, aircraft, route

    private static SemanticView[] Sv(string[] ids) => ids.Select(i => new SemanticView { Id = i }).ToArray();

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("SHOW_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var lines = new List<string>();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
        hub.Context = new DashboardLive.CallerCtx("products:productQuery explorer:queryExecute"); hub.Groups = new DashboardLive.FakeGroups();
        var session = "show-" + Guid.NewGuid().ToString("N")[..6];
        var sources = new List<SourceRequest> { new() { From = "product", Entity = "18" } };
        await hub.GetSourceDefinitions(new BoardRequest { SessionId = session, Sources = sources });
        GridPosition G(int x, int y, int w, int h) => new() { X = x, Y = y, W = w, H = h };
        string m(string v, string id) => $"{v}||{id}";
        string j(string v, string join, string col) => $"{v}|{join}|{col}";

        var specs = new List<Spec>
        {
            // ---- Overview: headline numbers (hover preview), marks on a line and a bar, status lines ----
            new("kpi", F, new string[0], new string[0], new[] { m(F, "on_time_performance_rate") }, new WidgetDisplay { Better = "higher" }, "overview", G(0, 3, 3, 3)),
            new("kpi", F, new string[0], new string[0], new[] { m(F, "average_delay_minutes") }, new WidgetDisplay { Better = "lower" }, "overview", G(3, 3, 3, 3)),
            new("kpi", F, new string[0], new string[0], new[] { m(F, "cancellation_rate") }, new WidgetDisplay { Better = "lower" }, "overview", G(6, 3, 3, 3)),
            new("kpi", F, new string[0], new string[0], new[] { m(F, "average_load_factor") }, new WidgetDisplay { Better = "higher" }, "overview", G(9, 3, 3, 3)),
            new("line", F, new[] { m(F, "flight_month") }, new[] { m(F, "delay_rate"), m(F, "cancellation_rate") }, new string[0],
                new WidgetDisplay { Marks = new MarksDisplay { Line = "smooth", Shape = "diamond", Size = 1.3 }, Format = "percent" }, "overview", G(0, 6, 7, 7)),
            new("bar", F, new[] { j(F, "j_aircraft", "aircraft_type") }, new[] { m(F, "average_delay_minutes") }, new string[0],
                new WidgetDisplay { Marks = new MarksDisplay { Corners = "square", Size = 0.8, Opacity = 0.85 }, Sort = "desc", Top = 10, Labels = true }, "overview", G(7, 6, 5, 7)),
            // ---- Geography: geographic roles, drill-down, path map ----
            new("map", F, new[] { j(F, "j_departure_airport", "state") }, new string[0], new[] { m(F, "total_flights"), m(F, "on_time_performance_rate") },
                new WidgetDisplay { Map = new MapDisplay { Layer = "points", SizeBy = 0, ColorBy = 1, Color = "blue", Labels = true } }, "geo", G(0, 3, 6, 8), null, "Departures by State (point map from state names)"),
            new("map", F, new[] { j(F, "j_departure_airport", "state") }, new string[0], new[] { m(F, "on_time_performance_rate") },
                new WidgetDisplay { Map = new MapDisplay { Layer = "regions", Color = "green", Labels = true } }, "geo", G(6, 3, 6, 8), null, "On-Time Performance by State — click a state to drill in"),
            new("map", R, new[] { m(R, "origin_airport") }, new[] { m(R, "destination_airport") }, new[] { m(R, "revenue") },
                new WidgetDisplay { Map = new MapDisplay { Layer = "flows", SizeBy = 0, ColorBy = 0, Color = "purple", Top = 25, Basemap = "muted" } }, "geo", G(0, 11, 12, 9), null, "Top 25 Routes by Revenue"),
            // ---- Above / below par: signed measures, diverging colour (the AI writes these from the instruction) ----
            new("map", F, new[] { j(F, "j_departure_airport", "state") }, new string[0], new[] { m(F, "average_delay_minutes") },
                new WidgetDisplay { Map = new MapDisplay { Layer = "regions", Labels = true } }, "signed", G(0, 3, 7, 9),
                "Show each departure state's average delay minutes minus the network-wide average delay minutes (positive = worse than network, negative = better). One row per state, column delay_vs_network.",
                "Delay vs Network Average by State"),
            new("bar", F, new[] { j(F, "j_departure_airport", "airport_name") }, new[] { m(F, "on_time_performance_rate") }, new string[0],
                new WidgetDisplay { Format = "percent", Labels = true }, "signed", G(7, 3, 5, 9),
                "On-time performance rate minus the 85% target for each departure airport, as a signed fraction (0.05 = 5 points above target, negative = below). Keep the 15 busiest departure airports by flights. Column otp_vs_target.",
                "On-Time vs 85% Target by Airport"),
            new("heatmap", F, new[] { m(F, "day_of_week") }, new[] { m(F, "average_delay_minutes") }, new[] { m(F, "scheduled_departure_hour") },
                null, "signed", G(0, 12, 12, 8),
                "For each day of week and scheduled departure hour, the average delay minutes minus the overall average delay minutes (signed: negative = calmer than usual). Columns day_of_week, scheduled_departure_hour, delay_vs_average.",
                "When Delays Run Above Normal (day × hour)"),
            // ---- Fleet & seats ----
            new("seatmap", B, new string[0], new[] { "fare_class" }, new[] { "total_revenue", "total_bookings" },
                new WidgetDisplay { Seat = new SeatDisplay { Aircraft = "Airbus A350-900", PerSeat = true, Measure = 0 } }, "fleet", G(0, 3, 12, 8)),
            new("bar", F, new[] { j(F, "j_aircraft", "aircraft_type") }, new[] { m(F, "on_time_flights"), m(F, "delayed_flights") }, new string[0],
                new WidgetDisplay { Marks = new MarksDisplay { Size = 1.4 }, Legend = "bottom", Sort = "desc", Top = 8 }, "fleet", G(0, 11, 6, 7), null, "On-Time and Delayed Flights by Aircraft Type"),
            new("scatter", F, new[] { m(F, "average_load_factor") }, new[] { m(F, "average_delay_minutes") }, new string[0],
                new WidgetDisplay { Marks = new MarksDisplay { Shape = "triangle", Size = 1.4, Opacity = 0.7 } }, "fleet", G(6, 11, 6, 7), null, null),
        };

        var widgets = new List<JsonObject>();
        foreach (var s in specs)
        {
            try
            {
                var w = await hub.CreateWidget(new WidgetGenDto
                {
                    Name = s.Name ?? "New widget", Type = s.Type, Semantic = s.Semantic,
                    Metrics = new Metrics { X = Sv(s.X).ToList(), Y = Sv(s.Y).ToList(), Single = Sv(s.Single).ToList() },
                    Display = s.Display, Page = s.Page, Instruction = s.Instruction,
                }, session);
                w.Grid = s.Grid; w.Page = s.Page; w.Display = s.Display;
                if (s.Name != null) w.Name = s.Name;
                var n = JsonNode.Parse(JsonSerializer.Serialize((object)w))!.AsObject();
                var opt = n["option"] as JsonObject;
                var view = n["view"] as JsonObject;
                var rows = view?["dataset"]?["source"]?.AsArray();
                var count = (opt?["static"]?.AsArray().Count ?? 0) + (opt?["flows"]?.AsArray().Count ?? 0) + (opt?["regions"]?.AsArray().Count ?? 0);
                var sample = rows == null ? "" : string.Join(" ", rows.Take(4).Select(r => r?.ToJsonString()));
                var neg = rows?.Count(r => r is JsonArray a && a.Skip(1).Any(v => v is JsonValue jv && jv.TryGetValue<double>(out var d) && d < 0)) ?? 0;
                var ms = opt?["measures"]?.ToJsonString(); if (ms != null) lines.Add("   measures: " + (ms.Length > 300 ? ms[..300] : ms));
                lines.Add($"{s.Page} | {n["type"]} {opt?["layer"]} {opt?["regionLevel"]} | {w.Name} | items={count} rows={rows?.Count} neg={neg} | {sample}");
                widgets.Add(n);
            }
            catch (Exception ex) { lines.Add($"FAILED {s.Type} {s.Name}: {ex.Message}"); }
        }

        JsonObject Html(string page, int h, string md) => new()
        {
            ["id"] = Guid.NewGuid().ToString(), ["name"] = "", ["type"] = "html", ["page"] = page,
            ["grid"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = 12, ["h"] = h },
            ["option"] = new JsonObject { ["value"] = md },
        };
        widgets.Insert(0, Html("fleet", 3, "## Fleet & seats\n**Seat map** — the A350-900 drawn from its Delta cabin layout, each cabin shaded by revenue per seat (switch aircraft in the widget). **Bars** use the Marks card (wider bars); the **scatter** uses triangle marks at 70% opacity.\n\n<small>Bookings reach the aircraft through the flight, one aircraft per flight id, so revenue is never double-counted.</small>"));
        widgets.Insert(0, Html("signed", 3, "## Above or below par\nThese measures can be negative, so colour **diverges at zero**: orange = worse than the benchmark, grey = on par, blue = better. The map legend marks **0**; bars below target turn orange. Each widget was written by the AI from a one-line instruction in the widget editor.\n\n<small>Benchmarks: network-average delay, and an 85% on-time target.</small>"));
        widgets.Insert(0, Html("geo", 3, "## Where we fly\n**Point map from state names** — no latitude/longitude needed: bubbles sit at each state's centre (Tableau's geographic roles). **Choropleth** — click a state to **drill in**: the map zooms and the whole board filters to it; the breadcrumb takes you back. **Path map** — the 25 biggest routes by revenue on a muted basemap.\n\n<small>Hover any widget: the status line underneath shows marks and totals.</small>"));
        widgets.Insert(0, Html("overview", 3, "## PulseBI showcase — what to try\n- **Hover a chart tile in the editor** to see what it needs; **Choose for me** picks the best fit. **Marks** (size, shape, line, bar ends, opacity) are set per widget — the line here is smooth with diamonds, the bars square-ended.\n- **Status line** under every widget: marks shown and the total (or average for rates).\n- **Certification**: this board is waiting for your review — open ⋯ → *Needs review* to certify it with a note, or reject it.\n\n<small>Airline 360 · synthetic digital-twin feed (flight counts are rows in the feed) — validate before production reporting.</small>"));

        var board = new JsonObject
        {
            ["name"] = "PulseBI Showcase — Network & Operations",
            ["note"] = "A tour of the new PulseBI features on Airline 360: Marks, status lines, geographic roles, drill-down, diverging colour, seat maps and certification.",
            ["status"] = "active",
            ["palette"] = "pulse",
            ["pages"] = new JsonArray(
                new JsonObject { ["id"] = "overview", ["name"] = "Executive Overview" },
                new JsonObject { ["id"] = "geo", ["name"] = "Network Geography" },
                new JsonObject { ["id"] = "signed", ["name"] = "Above / Below Par" },
                new JsonObject { ["id"] = "fleet", ["name"] = "Fleet & Seats" }),
            ["widgets"] = new JsonArray(widgets.Select(w => (JsonNode)w.DeepClone()).ToArray()),
        };
        var request = board.Deserialize<BoardGenRequest>()!;
        request.Sources = new List<SourceGenDto> { new() { From = "product", Entity = "18" } };
        var bi = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
        bi.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(), RequestServices = scope.ServiceProvider } };
        if (Environment.GetEnvironmentVariable("SHOW_SAVE") != "1") { File.WriteAllLines(outPath, lines); return; }
        var saved = await bi.SaveBoard(request);
        var data = saved is ObjectResult o && o.Value != null ? JsonNode.Parse(JsonSerializer.Serialize(o.Value)) : null;
        var id = (data?["data"] ?? data)?["id"]?.ToString();
        lines.Add($"saved: {(saved as ObjectResult)?.StatusCode} id={id}");
        if (id != null)
        {
            var cert = await bi.Certify(id, new() { Action = "request", Note = "Showcase board for review: check the signed measures and the drill-down before certifying." });
            lines.Add("request: " + ((cert as ObjectResult)?.StatusCode ?? 200));
            var details = await bi.GetBoardDetails(id);
            var d = details is ObjectResult od && od.Value != null ? JsonNode.Parse(JsonSerializer.Serialize(od.Value)) : null;
            var ws = (d?["data"] ?? d)?["widgets"]?.AsArray();
            lines.Add($"reloaded: {ws?.Count} widgets; " + string.Join("; ", ws?.Select(w => $"{w?["type"]}:{w?["page"]}") ?? Array.Empty<string>()));
        }
        File.WriteAllLines(outPath, lines);
    }
}

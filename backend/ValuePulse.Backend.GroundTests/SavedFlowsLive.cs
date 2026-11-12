using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;

namespace GroundTests;

/// Creates and SAVES (so they show in the app): two saved queries over Airline 360, then dashboards built from the
/// product, from each query, and from product + query, through the real DashboardHub and BiController.SaveBoard.
/// Each saved board is read back and filtered. Only runs when SAVED_OUT is set.
public class SavedFlowsLive
{
    private static ClaimsPrincipal Principal() => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"),
        new Claim("scope", "products:productQuery"), new Claim("scope", "explorer:queryExecute"), new Claim("scope", "explorer:querySave"),
        new Claim("scope", "explorer:queriesList"), new Claim("scope", "bi:biBoardCreate"), new Claim("scope", "bi:biBoardUpdate"), new Claim("scope", "bi:biBoardDetailsRead"),
    }, "test"));

    private static T Controller<T>(IServiceProvider sp) where T : ControllerBase
    {
        var c = ActivatorUtilities.CreateInstance<T>(sp);
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(), RequestServices = sp } };
        return c;
    }

    private static JsonNode? Data(IActionResult r)
    {
        if (r is not ObjectResult o || o.Value == null) return null;
        var n = JsonNode.Parse(JsonSerializer.Serialize(o.Value));
        return n is JsonObject obj ? (obj["data"] ?? obj) : null; // an error message is not a board
    }

    private static string Status(IActionResult r) => r is ObjectResult o ? $"{o.StatusCode ?? 200} {(o.StatusCode >= 400 ? JsonSerializer.Serialize(o.Value) : "")}" : r.GetType().Name;

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("SAVED_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var dir = Path.GetDirectoryName(Path.GetFullPath(outPath))!;
        var log = new List<object>();
        var only = Environment.GetEnvironmentVariable("SAVED_ONLY"); // run one scenario by key

        using var f = new DashboardLive.Factory();

        // ---- 1. saved queries (reused when they already exist)
        var queries = new[]
        {
            ("Daily Flight Performance by Airport", "Flights, on-time, delayed and cancelled flights, delay minutes and load factor per day, departure airport and route (Airline 360).", File.ReadAllText(Path.Combine(dir, "q1.sql"))),
            ("Monthly Disruption KPIs by Airport", "Disruption events, affected flights and disruption minutes per month, disruption type, severity and affected airport (with city and hub type). Airline 360.", File.ReadAllText(Path.Combine(dir, "q3.sql"))),
            ("Monthly Maintenance KPIs by Fleet", "Maintenance events, cost, downtime hours, parts replaced and MEL items per month, check type, aircraft model and station (with city). Airline 360.", File.ReadAllText(Path.Combine(dir, "q4.sql"))),
            ("Route Network Capacity", "Every route with route type, origin and destination city, distance, weekly frequency, reference route revenue (the route table's own revenue figure, not booking revenue) and average load factor. Airline 360.", File.ReadAllText(Path.Combine(dir, "q5.sql"))),
            ("Monthly Booking Revenue by Channel", "Bookings, ticket and ancillary revenue and checked bags per month, booking channel, fare class and booking status (Airline 360).", File.ReadAllText(Path.Combine(dir, "q2.sql"))),
        };
        var queryIds = new List<long>();
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            foreach (var (name, note, sql) in queries)
            {
                var existing = await db.Explorers.Where(e => e.Name == name && e.CompanyId == 2).Select(e => (long?)e.Id).FirstOrDefaultAsync();
                if (existing != null)
                {
                    var row = await db.Explorers.AsNoTracking().FirstAsync(e => e.Id == existing.Value);
                    if (row.Input != sql)
                    {
                        var upd = Controller<ValuePulse.Backend.API.Controllers.ExplorerController>(scope.ServiceProvider);
                        await upd.Update(existing.Value, new ValuePulse.Backend.Models.API.Explorer.ExplorerCreateModel
                        {
                            Name = name, Note = note, Pinned = true, Input = sql,
                            Source = new ValuePulse.Backend.Models.API.Explorer.ExplorerSourceModel { From = "product", Entity = "18" },
                        });
                        var after = await db.Explorers.AsNoTracking().FirstAsync(e => e.Id == existing.Value);
                        log.Add(new { step = "query", name, id = existing, updated = true, dimensions = after.Semantic?.Dimensions?.Select(d => d.Name), measures = after.Semantic?.Measures?.Select(m => m.Name) });
                    }
                    else log.Add(new { step = "query", name, id = existing, reused = true });
                    queryIds.Add(existing.Value); continue;
                }
                var ctl = Controller<ValuePulse.Backend.API.Controllers.ExplorerController>(scope.ServiceProvider);
                var sw = Stopwatch.StartNew();
                var res = await ctl.Create(new ValuePulse.Backend.Models.API.Explorer.ExplorerCreateModel
                {
                    Name = name, Note = note, Pinned = true, Input = sql,
                    Source = new ValuePulse.Backend.Models.API.Explorer.ExplorerSourceModel { From = "product", Entity = "18" },
                });
                var saved = await db.Explorers.AsNoTracking().Where(e => e.Name == name && e.CompanyId == 2).FirstOrDefaultAsync();
                queryIds.Add(saved!.Id);
                log.Add(new
                {
                    step = "query", name, id = saved.Id, seconds = Math.Round(sw.Elapsed.TotalSeconds, 1),
                    dimensions = saved.Semantic?.Dimensions?.Select(d => d.Name),
                    measures = saved.Semantic?.Measures?.Select(m => m.Name),
                    columns = saved.Semantic?.Columns?.Count,
                });
            }
        }

        // ---- 2. dashboards
        var scenarios = new (string key, string prompt, List<SourceRequest> sources)[]
        {
            ("product", "Commercial performance for a revenue manager: bookings, ticket and ancillary revenue by channel, fare class and route, with monthly trends",
                new() { new() { From = "product", Entity = "18" } }),
            ("query-flights", "Airport punctuality for a station manager: on-time rate, delayed and cancelled flights and delay minutes by departure airport, route and month",
                new() { new() { From = "query", Entity = queryIds[0].ToString() } }),
            ("query-bookings", "Booking revenue mix: revenue, ancillary revenue and bookings by channel and fare class over time",
                new() { new() { From = "query", Entity = queryIds[4].ToString() } }),
            ("product+query", "Network health: flight punctuality and disruptions from the product, together with booking revenue by channel from the saved query",
                new() { new() { From = "product", Entity = "18" }, new() { From = "query", Entity = queryIds[4].ToString() } }),
            ("ops", "Airline Operations Command Center for the VP of Operations and duty managers. Build four pages: (1) Overview — the headline KPIs across punctuality, disruptions and maintenance with monthly trends; (2) Punctuality — on-time rate, delayed and cancelled flights and delay minutes by month, departure city, hub type, route and delay reason; (3) Disruptions — events, affected flights and average disruption minutes by month, type, severity and affected city; (4) Fleet & Maintenance — maintenance events, cost, downtime hours and MEL items by month, check type, aircraft model and station city. Every KPI comes from the saved queries. Each page starts with its KPI cards.",
                new() { new() { From = "query", Entity = queryIds[0].ToString() }, new() { From = "query", Entity = queryIds[1].ToString() }, new() { From = "query", Entity = queryIds[2].ToString() } }),
            ("network360", "Network Operations 360 for the Chief Operating Officer. Build four pages: (1) Overview — headline KPIs for on-time performance, delay rate, cancellation rate, disruption events and maintenance cost, with monthly trends; (2) Punctuality & Network — on-time performance and delay rate by month, by departure city and hub type, by route type and by aircraft model (use the product's flight data and its lookups to airport, route and aircraft); (3) Disruptions — disruption events, affected flights and average disruption minutes by month, type, severity and affected city (from the saved disruption query); (4) Fleet & Maintenance — maintenance events, cost, downtime hours and MEL items by month, check type, aircraft model and station city (from the saved maintenance query). Each page starts with its KPI cards. Keep breakdowns to six categories or fewer per chart; prefer stacked bars over many thin grouped bars.",
                new() { new() { From = "product", Entity = "18" }, new() { From = "query", Entity = queryIds[1].ToString() }, new() { From = "query", Entity = queryIds[2].ToString() } }),
            ("explorer360", "Airline Network Explorer for the COO. Pages: (1) Network Flows — how flights and passengers flow between cities; (2) When Things Happen — when maintenance starts and when bookings are made during the week (weekday by hour); (3) Fleet & Maintenance Mix — how maintenance events break down by status and check type, and maintenance cost by aircraft; (4) Relationships — how route distance relates to load factor and how passenger miles relate to bookings. Each page starts with its KPI cards.",
                new() { new() { From = "product", Entity = "18" } }),
            ("commercial", "Commercial & Network Performance for the Chief Commercial Officer. Build three pages: (1) Overview — headline KPIs for ticket revenue, ancillary revenue and its share, bookings and average revenue per booking, with monthly trends; (2) Channels & Fare Classes — revenue and bookings by booking channel and fare class over time, cancellations and no-shows by booking status; (3) Route Network — reference route revenue (label it as such; it is not booking revenue), weekly frequency and average load factor by route type and origin city, top routes by revenue, distance versus load factor. Every KPI comes from the saved queries. Each page starts with its KPI cards.",
                new() { new() { From = "query", Entity = queryIds[4].ToString() }, new() { From = "query", Entity = queryIds[3].ToString() } }),
        };

        foreach (var (key, prompt, sources) in scenarios)
        {
            if (!string.IsNullOrEmpty(only) && only != key) continue;
            var entry = new Dictionary<string, object?> { ["scenario"] = key, ["prompt"] = prompt, ["sources"] = sources.Select(s => $"{s.From}:{s.Entity}") };
            log.Add(entry);
            using var scope = f.Services.CreateScope();
            var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
            hub.Context = new DashboardLive.CallerCtx("products:productQuery explorer:queryExecute");
            hub.Groups = new DashboardLive.FakeGroups();
            var sw = Stopwatch.StartNew();
            BoardFull? board;
            try
            {
                board = await hub.CreateDashboard(new BoardRequest { SessionId = "saved-" + key + "-" + Guid.NewGuid().ToString("N")[..6], UserPrompt = prompt, Sources = sources });
            }
            catch (Exception ex) { entry["error"] = ex.GetType().Name + ": " + ex.Message; continue; }
            entry["generateSeconds"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
            entry["name"] = board?.Name;
            entry["widgets"] = board?.Widgets?.Select(w => new
            {
                w.Name, w.Type, w.Page,
                rows = JsonNode.Parse(JsonSerializer.Serialize((object)w))?["view"]?["dataset"]?["source"]?.AsArray().Count,
                error = JsonNode.Parse(JsonSerializer.Serialize((object)w))?["view"]?["error"]?.ToString(),
            });
            entry["pages"] = board?.Pages?.Select(p => p.Name);
            entry["filtersGenerated"] = board?.Filters?.Count ?? 0;
            if (board?.Widgets == null || board.Widgets.Count == 0) { entry["error"] ??= "no widgets"; continue; }

            // save the way the builder's Save button does: board payload, sources as {from, entity id}
            var node = JsonNode.Parse(JsonSerializer.Serialize(board, new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles }))!.AsObject();
            node.Remove("sources"); node.Remove("id"); node.Remove("semantics");
            var request = node.Deserialize<BoardGenRequest>()!;
            request.Sources = sources.Select(s => new SourceGenDto { From = s.From, Entity = s.Entity!.ToString()! }).ToList();
            var bi = Controller<ValuePulse.Backend.API.Controllers.BiController>(scope.ServiceProvider);
            var replace = Environment.GetEnvironmentVariable("SAVED_REPLACE");
            var saved = string.IsNullOrEmpty(replace) ? await bi.SaveBoard(request) : await bi.UpdateBoard(replace, request);
            var savedData = Data(saved);
            var id = savedData?["id"]?.ToString();
            entry["saveStatus"] = Status(saved);
            entry["boardId"] = id;
            if (id == null) continue;

            // read back like opening it in the app, then apply a filter
            var details = Data(await bi.GetBoardDetails(id));
            File.WriteAllText(outPath + "." + key.Replace("+", "-") + ".board.json", details?.ToJsonString() ?? "null");
            entry["reload"] = new
            {
                widgets = details?["widgets"]?.AsArray().Count,
                filters = details?["filters"]?.AsArray().Select(x => x?["label"]?.ToString()),
                pages = details?["pages"]?.AsArray().Count,
                sources = details?["sources"]?.AsArray().Select(s => s?["from"]?.ToString() + ":" + (s?["entity"]?["name"] ?? s?["entity"])?.ToString()),
                emptyWidgets = details?["widgets"]?.AsArray().Where(w => w?["type"]?.ToString() != "html" && w?["type"]?.ToString() != "kpi" && (w?["view"]?["dataset"]?["source"]?.AsArray().Count ?? 0) == 0).Select(w => w?["name"]?.ToString()),
            };
            var stored = JsonNode.Parse(JsonSerializer.Serialize(board.Filters ?? new List<object>()))!.AsArray();
            var list = stored.FirstOrDefault(x => x?["options"]?.AsArray().Count > 1 && x?["type"]?.ToString() != "date");
            if (list != null)
            {
                var fid = list["id"]!.ToString();
                var o0 = list["options"]![0]!; var value = (o0 is JsonObject ? (o0["id"] ?? o0["value"])?.ToString() : o0.ToString())!;
                var filtered = Data(await bi.FilterBoard(id, new Dictionary<string, List<string>> { [fid] = new() { value } }));
                entry["filterTest"] = new
                {
                    filter = list["label"]?.ToString(), value,
                    widgets = filtered?["widgets"]?.AsArray().Count,
                    sample = filtered?["widgets"]?.AsArray().Take(3).Select(w => w?["name"] + " = " + (w?["view"]?["dataset"]?["source"]?.ToJsonString() ?? w?["option"]?.ToJsonString())?[..Math.Min(160, (w?["view"]?["dataset"]?["source"]?.ToJsonString() ?? w?["option"]?.ToJsonString() ?? "").Length)]),
                    failed = filtered?["widgets"]?.AsArray().Where(w => w?["view"]?["error"] != null || (w?["type"]?.ToString() != "html" && w?["type"]?.ToString() != "kpi" && (w?["view"]?["dataset"]?["source"]?.AsArray().Count ?? 0) == 0)).Select(w => w?["name"]?.ToString() + " " + w?["view"]?["error"]),
                };
            }
            File.WriteAllText(outPath, JsonSerializer.Serialize(log, new JsonSerializerOptions { WriteIndented = true }));
        }
        File.WriteAllText(outPath, JsonSerializer.Serialize(log, new JsonSerializerOptions { WriteIndented = true }));
    }
}

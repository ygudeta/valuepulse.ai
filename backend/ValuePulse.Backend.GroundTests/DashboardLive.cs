using ValuePulse.Backend.Models.API.BI.Input;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using System.Security.Claims;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.API.Services.Auth;

namespace GroundTests;

/// Live dashboard generation through the real DashboardHub.CreateDashboard (local Postgres, shared Arango/Qdrant,
/// Databricks, Anthropic). Records every AI call and every progress message. Only runs when DASH_OUT is set.
/// Nothing is saved: the hub keeps the board in the in-memory session only.
public class DashboardLive
{
    public static readonly ConcurrentQueue<(DateTime at, AiUsageLogEntry e)> Calls = new();
    public static readonly ConcurrentQueue<(DateTime at, string method, string json)> Events = new();

    private sealed class Me : ICurrentUserContext { public long UserId => 2; public long CompanyId => 2; public long RoleId => 2; }

    private sealed class RecordingUsage : IAiUsageLogger
    {
        public Task LogAsync(AiUsageLogEntry entry, CancellationToken ct = default) { Calls.Enqueue((DateTime.UtcNow, entry)); return Task.CompletedTask; }
    }

    private sealed class Proxy : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default)
        {
            string json;
            try { json = JsonSerializer.Serialize(args.FirstOrDefault(), new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles }); }
            catch (Exception ex) { json = "<" + ex.GetType().Name + ">"; }
            Events.Enqueue((DateTime.UtcNow, method, json));
            return Task.CompletedTask;
        }
    }
    private sealed class FakeClients : IHubClients
    {
        private static readonly Proxy P = new();
        public IClientProxy All => P;
        public IClientProxy AllExcept(IReadOnlyList<string> e) => P;
        public IClientProxy Client(string c) => P;
        public IClientProxy Clients(IReadOnlyList<string> c) => P;
        public IClientProxy Group(string g) => P;
        public IClientProxy GroupExcept(string g, IReadOnlyList<string> e) => P;
        public IClientProxy Groups(IReadOnlyList<string> g) => P;
        public IClientProxy User(string u) => P;
        public IClientProxy Users(IReadOnlyList<string> u) => P;
    }
    internal sealed class FakeGroups : IGroupManager
    {
        public Task AddToGroupAsync(string c, string g, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveFromGroupAsync(string c, string g, CancellationToken ct = default) => Task.CompletedTask;
    }
    private sealed class HubCtx : IHubContext<DashboardHub>
    {
        public IHubClients Clients { get; } = new FakeClients();
        public IGroupManager Groups { get; } = new FakeGroups();
    }
    internal sealed class CallerCtx(string? scope = null) : HubCallerContext
    {
        public override string ConnectionId => "dash-live";
        public override string? UserIdentifier => "2";
        public override ClaimsPrincipal? User => new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }.Concat((scope ?? "products:productQuery").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => new Claim("scope", x))), "test"));
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => default;
        public override void Abort() { }
    }

    internal sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b)
        {
            b.UseEnvironment("Development");
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IHostedService>();
                s.RemoveAll<ICurrentUserContext>(); s.AddScoped<ICurrentUserContext, Me>();
                s.RemoveAll<IAiUsageLogger>(); s.AddSingleton<IAiUsageLogger, RecordingUsage>();
                s.RemoveAll<IHubContext<DashboardHub>>(); s.AddSingleton<IHubContext<DashboardHub>, HubCtx>();
            });
        }
    }

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("DASH_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var prompt = Environment.GetEnvironmentVariable("DASH_PROMPT") is { Length: > 0 } p0 ? p0 : "Flight operations performance: on-time rate, delays and disruption causes by airport and route";
        var product = Environment.GetEnvironmentVariable("DASH_PRODUCT") ?? "18";

        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
        hub.Context = new CallerCtx();
        hub.Groups = new FakeGroups();

        var start = DateTime.UtcNow;
        var sw = Stopwatch.StartNew();
        BoardFull? board = null; string? error = null;
        try
        {
            board = await hub.CreateDashboard(new BoardRequest
            {
                SessionId = "dash-live-" + Guid.NewGuid().ToString("N")[..8],
                UserPrompt = prompt,
                Sources = new List<SourceRequest> { new() { From = "product", Entity = product } },
            });
        }
        catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
        var total = sw.Elapsed.TotalSeconds;

        var calls = Calls.ToArray().Select(c => new
        {
            endS = Math.Round((c.at - start).TotalSeconds, 1),
            component = c.e.Context.ComponentId,
            tier = c.e.Context.TierKey,
            model = c.e.Context.ModelId,
            company = c.e.Context.CompanyId,
            ok = c.e.Succeeded,
            latencyS = Math.Round(c.e.LatencyMs / 1000.0, 1),
            input = c.e.Usage?.InputTokens,
            output = c.e.Usage?.OutputTokens,
            cacheRead = c.e.Usage?.CacheReadTokens,
        }).ToList();
        var events = Events.ToArray().Select(e =>
        {
            string? step = null, status = null; string? data = null;
            try
            {
                using var d = JsonDocument.Parse(e.json);
                if (d.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (d.RootElement.TryGetProperty("step", out var s)) step = s.ToString();
                    if (d.RootElement.TryGetProperty("status", out var st)) status = st.ToString();
                    if (d.RootElement.TryGetProperty("data", out var da) && da.ValueKind is JsonValueKind.String) data = da.GetString();
                    else if (d.RootElement.TryGetProperty("data", out var da2) && da2.ValueKind is JsonValueKind.Array)
                        data = string.Join(" | ", da2.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : (x.TryGetProperty("title", out var t) ? "W:" + t + (x.TryGetProperty("metrics", out var ms) && ms.ValueKind == JsonValueKind.Array ? " {" + string.Join(",", ms.EnumerateArray().Select(mm => mm.TryGetProperty("id", out var mid) ? mid.ToString() : "?")) + "}" : "") : x.GetRawText()[..Math.Min(80, x.GetRawText().Length)])));
                }
            }
            catch { }
            return new { atS = Math.Round((e.at - start).TotalSeconds, 1), e.method, step, status, data };
        }).ToList();

        var widgets = board?.Widgets?.Select(w => new { w.Name, w.Type, chart = w.Config?.ChartType }).ToList();
        var report = new
        {
            prompt, product, totalSeconds = Math.Round(total, 1), error,
            boardTitle = board?.Name,
            widgetCount = widgets?.Count ?? 0,
            widgets,
            filters = board?.Filters?.Count ?? 0,
            llm = new
            {
                calls = calls.Count,
                inputTokens = calls.Sum(c => c.input ?? 0),
                outputTokens = calls.Sum(c => c.output ?? 0),
                byComponent = calls.GroupBy(c => c.component).Select(g => new { component = g.Key, n = g.Count(), input = g.Sum(c => c.input ?? 0), output = g.Sum(c => c.output ?? 0), maxLatencyS = g.Max(c => c.latencyS) }),
            },
            calls, events,
        };
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        // widgets as the UI receives them ("dash-widgets")
        File.WriteAllText(outPath + ".pages.json", JsonSerializer.Serialize(new { pages = board?.Pages, filters = board?.Filters }));
        File.WriteAllText(outPath + ".widgets.json", JsonSerializer.Serialize(board?.Widgets, new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles }));
        // raw ReceiveFlowState payloads (what the UI receives), for the build-trace view
        File.WriteAllText(outPath + ".flow.json", "[" + string.Join(",\n", Events.ToArray().Where(e => e.method == "ReceiveFlowState").Select(e => e.json)) + "]");
    }

    /// Edit-flow checks through the real hub: access denial, session expiry signal, RestoreSession, and that a
    /// restored session accepts layout sync again. Generates one dashboard (needs DASH_EDIT_OUT).
    [Fact]
    public async Task EditFlow()
    {
        var outPath = Environment.GetEnvironmentVariable("DASH_EDIT_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        using var f = new Factory();
        var sources = new List<SourceRequest> { new() { From = "product", Entity = "18" } };

        // 1. No productQuery scope -> refused before any AI call.
        using (var scope = f.Services.CreateScope())
        {
            var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
            hub.Context = new CallerCtx(scope: "products:productsList"); hub.Groups = new FakeGroups();
            try { await hub.CreateDashboard(new BoardRequest { SessionId = "edit-deny", UserPrompt = "x", Sources = sources }); log.Add("1 deny: NOT refused (bad)"); }
            catch (HubException ex) { log.Add("1 deny: " + ex.Message); }
        }

        var session = "edit-" + Guid.NewGuid().ToString("N")[..8];
        BoardFull board;
        using (var scope = f.Services.CreateScope())
        {
            var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
            hub.Context = new CallerCtx(); hub.Groups = new FakeGroups();
            board = await hub.CreateDashboard(new BoardRequest { SessionId = session, UserPrompt = "Three KPIs for flight on-time rate, cancellations and average delay", Sources = sources });
            log.Add($"2 generated: {board.Widgets?.Count} widgets");
        }
        var placements = board.Widgets!.Select(w => new WidgetLayoutPatch { Id = w.Id, Grid = w.Grid }).ToList();

        // 3. Session lost (restart / 2h idle).
        var memory = f.Services.GetRequiredService<Valuepulse.Backend.Agents.Session.IMemoryService>();
        await memory.RemoveStateAsync(session);
        using (var scope = f.Services.CreateScope())
        {
            var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
            hub.Context = new CallerCtx(); hub.Groups = new FakeGroups();
            try { await hub.SyncWidgetLayouts(session, placements); log.Add("3 sync after loss: no error (bad)"); }
            catch (HubException ex) { log.Add("3 sync after loss: " + ex.Message); }
            try { await hub.CreateDashboard(new BoardRequest { SessionId = session, UserPrompt = "add a route chart", Sources = sources, WidgetPlacements = placements }); log.Add("3 create after loss: no error (bad)"); }
            catch (HubException ex) { log.Add("3 create after loss: " + ex.Message); }
        }

        // 4. Client restores from the board it holds (same JSON the UI sends), then sync works again.
        var json = JsonSerializer.Serialize(board, new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles });
        File.WriteAllLines(outPath, log);
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        node.Remove("sources"); node.Remove("semantics"); node.Remove("filters"); node.Remove("globalFilterCandidates");
        BoardGenRequest gen;
        try { gen = node.Deserialize<BoardGenRequest>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!; }
        catch (Exception ex)
        {
            // Find the widget field the client-shape DTO rejects, then drop it.
            log.Add("4 note: server->client JSON shape differs: " + ex.Message.Split('\n')[0]);
            foreach (var w in node["widgets"]!.AsArray()) foreach (var k in new[] { "metrics", "dimensions", "measures", "config", "option", "series", "query", "filters" }) w!.AsObject().Remove(k);
            gen = node.Deserialize<BoardGenRequest>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        }
        gen.Sources = new List<SourceGenDto> { new() { From = "product", Entity = "18" } };
        using (var scope = f.Services.CreateScope())
        {
            var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
            hub.Context = new CallerCtx(); hub.Groups = new FakeGroups();
            log.Add("4 restore: " + await hub.RestoreSession(gen, session));
            var st = await memory.GetStateAsync(session);
            log.Add($"4 session board widgets: {st?.ActiveContext?.Board?.Widgets?.Count}, tenant {st?.ActiveContext?.TenantId}, views {st?.ActiveContext?.SemanticViews?.Count}");
            await hub.SyncWidgetLayouts(session, placements);
            log.Add("4 sync after restore: ok");
        }
        File.WriteAllLines(outPath, log);
    }

    /// Business context the planner receives for a product (no AI calls). Needs DASH_KNOW_OUT.
    [Fact]
    public async Task Knowledge()
    {
        var outPath = Environment.GetEnvironmentVariable("DASH_KNOW_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var sm = scope.ServiceProvider.GetRequiredService<Valuepulse.Backend.Agents.Session.ISessionManager>();
        var ctx = await sm.GetActiveContextForRequestAsync(new Valuepulse.Backend.Agents.Pipeline.UserMessageRequest
        {
            SessionId = "know-" + Guid.NewGuid().ToString("N")[..6], RequestType = "Dashboard", TenantId = 2, UserId = 2,
            Sources = new List<SourceRequest> { new() { From = "product", Entity = Environment.GetEnvironmentVariable("DASH_PRODUCT") ?? "18" } },
        }, "know");
        var svc = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Hubs.Dashboard.DashboardBusinessContextService>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var k = await svc.LoadAsync(ctx);
        var loadMs = sw.ElapsedMilliseconds;
        k.EnrichViews(ctx.SemanticViews);
        var prompt = "Flight operations performance: on-time rate, delays and disruption causes by airport and route";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"load {loadMs} ms; glossaries table={k.TableGlossaries.Count} product={k.ProductGlossaries.Count}; savedKpis={k.SavedKpis.Count}; metrics={k.Metrics.Count}; ontology={k.OntologyStatus}");
        sb.AppendLine("named tables for prompt: " + string.Join(", ", k.TablesMentionedIn(prompt).Select(t => k.TableNames.GetValueOrDefault(t) ?? t)));
        sb.AppendLine("kpi measures added: " + ctx.SemanticViews.Sum(v => v.Measures.Count(m => m.Name.StartsWith("kpi_"))) + "; tagged business measures: " + ctx.SemanticViews.Sum(v => v.Measures.Count(m => m.BusinessSource != null)));
        sb.AppendLine("--- METRICS ---");
        foreach (var m in k.Metrics) sb.AppendLine($"{m.Name} | {m.Source} | {m.MeasureId} | {m.Formula}");
        var rendered = k.Render(ctx.SemanticViews.Select(v => v.TableId).ToList());
        sb.AppendLine($"--- RENDER ({rendered.Length} chars) ---");
        sb.AppendLine(rendered);
        File.WriteAllText(outPath, sb.ToString());
    }

    /// The ontology exactly as GET /products/{id}/ontology returns it (fixture for UI checks). Needs DASH_ONTO_OUT.
    [Fact]
    public async Task OntologyApi()
    {
        var outPath = Environment.GetEnvironmentVariable("DASH_ONTO_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var arango = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var grounding = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.OntologyGrounding>();
        var o = await arango.GetOntologyByProductIdAsync("18");
        var graph = await grounding.DecorateAsync(ValuePulse.Backend.API.Service.OntologyEditService.ToGraph(o), o);
        File.WriteAllText(outPath, JsonSerializer.Serialize(graph, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }
}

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

using ValuePulse.Backend.API.Hubs;
using Valuepulse.Backend.Agents.Pipeline;

/// <summary>Live PulseIQ question through the real AgentHub. Only runs when CHAT_OUT is set; writes the answer JSON.</summary>
public class ChatLive
{
    private sealed class Me : ICurrentUserContext { public long UserId => 2; public long CompanyId => 2; public long RoleId => 2; }
    private sealed class Proxy : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default) => Task.CompletedTask;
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
    private sealed class CallerClients : IHubCallerClients
    {
        private static readonly Proxy P = new();
        private sealed class SP : ISingleClientProxy { public Task SendCoreAsync(string m, object?[] a, CancellationToken ct = default) => Task.CompletedTask; public Task<T> InvokeCoreAsync<T>(string m, object?[] a, CancellationToken ct = default) => Task.FromResult(default(T)!); }
        public ISingleClientProxy Caller { get; } = new SP();
        IClientProxy IHubCallerClients<IClientProxy>.Caller => Caller;
        public IClientProxy Others => P;
        public IClientProxy All => P;
        public IClientProxy AllExcept(IReadOnlyList<string> e) => P;
        public IClientProxy Client(string c) => P;
        public IClientProxy Clients(IReadOnlyList<string> c) => P;
        public IClientProxy Group(string g) => P;
        public IClientProxy GroupExcept(string g, IReadOnlyList<string> e) => P;
        public IClientProxy Groups(IReadOnlyList<string> g) => P;
        public IClientProxy OthersInGroup(string g) => P;
        public IClientProxy User(string u) => P;
        public IClientProxy Users(IReadOnlyList<string> u) => P;
    }
    private sealed class HubCtx : IHubContext<AgentHub>
    {
        public IHubClients Clients { get; } = new FakeClients();
        public IGroupManager Groups { get; } = new DashboardLive.FakeGroups();
    }
    private sealed class Factory : WebApplicationFactory<ValuePulse.Backend.Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b)
        {
            b.UseEnvironment("Development");
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IHostedService>();
                s.RemoveAll<ICurrentUserContext>(); s.AddScoped<ICurrentUserContext, Me>();
                s.RemoveAll<IHubContext<AgentHub>>(); s.AddSingleton<IHubContext<AgentHub>, HubCtx>();
            });
        }
    }

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CHAT_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var prompt = Environment.GetEnvironmentVariable("CHAT_PROMPT") is { Length: > 0 } p0 ? p0 : "show me revenue per airport";
        var product = long.Parse(Environment.GetEnvironmentVariable("CHAT_PRODUCT") ?? "18");

        using var f = new Factory();
        using var scope = f.Services.CreateScope();
        var hub = ActivatorUtilities.CreateInstance<AgentHub>(scope.ServiceProvider);
        hub.Context = new DashboardLive.CallerCtx();
        hub.Groups = new DashboardLive.FakeGroups();
        hub.Clients = new CallerClients();
        if (Environment.GetEnvironmentVariable("CHAT_CONTEXT_ONLY") == "1")
        {
            // removed-table check: mark route_airport removed, load the product context and search filter, restore
            var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
            var sessions = scope.ServiceProvider.GetRequiredService<Valuepulse.Backend.Agents.Session.ISessionManager>();
            var search = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.InternalSearchService>();
            const string aql = "FOR t IN Table FILTER t.fullName == 'industry.airlines.route_airport' UPDATE t WITH { removedAt: @at } IN Table OPTIONS { keepNull: false } RETURN t._key";
            async Task<string> Ctx(string label)
            {
                var req = new Valuepulse.Backend.Agents.Pipeline.UserMessageRequest { SessionId = "ctx-" + Guid.NewGuid().ToString("N")[..8], Message = "x", ProductId = product, UserId = 2, TenantId = 2 };
                var ctx = await sessions.GetActiveContextForRequestAsync(req, req.SessionId);
                var names = ctx.ScopedMetadata.Select(t => t.TableVertex?.Name).ToList();
                return $"{label}: {names.Count} tables, route_airport present: {names.Contains("route_airport")}";
            }
            var log = new List<string> { await Ctx("before") };
            var keys = await graph.QueryAsync<string>(aql, new Dictionary<string, object> { { "at", DateTime.UtcNow } });
            try
            {
                log.Add($"marked removed: {string.Join(",", keys)}");
                log.Add(await Ctx("while removed"));
                var filter = typeof(ValuePulse.Backend.API.Service.InternalSearchService).GetMethod("WithoutRemovedTablesAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var docs = new List<ValuePulse.Backend.Connectors.VectorDB.UniversalSearchDocument>
                {
                    new() { Id = keys.First(), Type = "Table", Name = "route_airport" },
                    new() { Id = "c1", Type = "Column", Name = "airport_code", AdditionalPayload = new() { { "parent_full_name", "industry.airlines.route_airport" } } },
                    new() { Id = "x", Type = "Table", Name = "flight", AdditionalPayload = new() { { "full_name", "industry.airlines.flight" } } },
                };
                var kept = await (Task<List<ValuePulse.Backend.Connectors.VectorDB.UniversalSearchDocument>>)filter.Invoke(search, new object[] { docs })!;
                log.Add("search keeps: " + string.Join(", ", kept.Select(d => d.Type + ":" + d.Name)));
            }
            finally
            {
                await graph.QueryAsync<string>(aql, new Dictionary<string, object> { { "at", null! } });
            }
            log.Add(await Ctx("restored"));
            File.WriteAllLines(outPath, log);
            return;
        }
        string json;
        try
        {
            var result = await hub.ProcessUserMessage(new UserMessageRequest
            {
                SessionId = "chat-live-" + Guid.NewGuid().ToString("N")[..8],
                Message = prompt,
                ProductId = product,
                UserId = 2,
                TenantId = 2,
                Mode = Environment.GetEnvironmentVariable("CHAT_MODE"),
            });
            json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        }
        catch (Exception ex) { json = "ERROR " + ex; }
        File.WriteAllText(outPath, json);
    }

    /// <summary>BIRD benchmark: each item of BENCH_IN asked on its 360 product (3 at a time); SQL + result table to BENCH_OUT.</summary>
    [Fact]
    public async Task BirdBench()
    {
        var input = Environment.GetEnvironmentVariable("BENCH_IN");
        var outPath = Environment.GetEnvironmentVariable("BENCH_OUT");
        if (string.IsNullOrWhiteSpace(input) || string.IsNullOrWhiteSpace(outPath)) return;
        var items = JsonDocument.Parse(File.ReadAllText(input)).RootElement.EnumerateArray().ToList();
        using var f = new Factory();
        var gate = new SemaphoreSlim(3);
        var results = new ConcurrentDictionary<int, object>();
        static IEnumerable<JsonElement> Walk(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Object) { yield return e; foreach (var p in e.EnumerateObject()) foreach (var x in Walk(p.Value)) yield return x; }
            else if (e.ValueKind == JsonValueKind.Array) foreach (var v in e.EnumerateArray()) foreach (var x in Walk(v)) yield return x;
        }
        await Task.WhenAll(items.Select(async item =>
        {
            await gate.WaitAsync();
            var id = item.GetProperty("id").GetInt32();
            var sw = Stopwatch.StartNew();
            try
            {
                using var scope = f.Services.CreateScope();
                var hub = ActivatorUtilities.CreateInstance<AgentHub>(scope.ServiceProvider);
                hub.Context = new DashboardLive.CallerCtx();
                hub.Groups = new DashboardLive.FakeGroups();
                hub.Clients = new CallerClients();
                var evidence = item.GetProperty("evidence").GetString();
                var message = item.GetProperty("question").GetString() + (string.IsNullOrWhiteSpace(evidence) ? "" : $"\n\nHint: {evidence}");
                var result = await hub.ProcessUserMessage(new UserMessageRequest
                {
                    SessionId = "bird-" + id + "-" + Guid.NewGuid().ToString("N")[..6],
                    Message = message,
                    ProductId = item.GetProperty("product").GetInt64(),
                    UserId = 2,
                    TenantId = 2,
                });
                var doc = JsonDocument.Parse(JsonSerializer.Serialize(result, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
                var all = Walk(doc.RootElement).ToList();
                var table = all.FirstOrDefault(e => e.TryGetProperty("type", out var t) && t.GetString() == "table");
                var sql = all.FirstOrDefault(e => e.TryGetProperty("type", out var t) && t.GetString() == "sql");
                // a single figure may come back as a KPI tile instead of a table
                var kpi = all.FirstOrDefault(e => e.TryGetProperty("type", out var t) && t.GetString() == "kpis");
                var kpiRows = kpi.ValueKind == JsonValueKind.Object && kpi.TryGetProperty("data", out var kd) && kd.ValueKind == JsonValueKind.Array
                    ? kd.EnumerateArray().Select(k => new[] { k.TryGetProperty("value", out var v) ? v.ToString() : "" }).ToList()
                    : null;
                var text = all.Where(e => e.TryGetProperty("type", out var t) && (t.GetString() == "html" || t.GetString() == "markdown") && e.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetProperty("data").GetString()).FirstOrDefault();
                results[id] = new
                {
                    id,
                    seconds = Math.Round(sw.Elapsed.TotalSeconds, 1),
                    sql = sql.ValueKind == JsonValueKind.Object ? sql.GetProperty("data").GetString() : null,
                    columns = table.ValueKind == JsonValueKind.Object ? table.GetProperty("data").GetProperty("columns").Clone() : default(JsonElement?),
                    rows = table.ValueKind == JsonValueKind.Object ? table.GetProperty("data").GetProperty("rows").Clone()
                        : kpiRows != null ? JsonSerializer.SerializeToElement(kpiRows) : default(JsonElement?),
                    text,
                };
            }
            catch (Exception ex) { results[id] = new { id, seconds = Math.Round(sw.Elapsed.TotalSeconds, 1), error = ex.Message }; }
            finally { gate.Release(); }
        }));
        File.WriteAllText(outPath, JsonSerializer.Serialize(results.OrderBy(k => k.Key).Select(k => k.Value), new JsonSerializerOptions { WriteIndented = true }));
    }
}

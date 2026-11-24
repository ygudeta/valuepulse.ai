using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Models.API.AIModels;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.Models.DB;
using Valuepulse.Backend.Agents.Pipeline;

namespace GroundTests;

/// <summary>
/// ContextLift T3/T4: run research questions and dashboard briefs inside ValuePulse with every AI component on ONE model.
/// SWAP_PROVIDER (provider id), SWAP_MODEL, SWAP_TASKS (json: [{id, kind: research|board, product, prompt}]),
/// SWAP_OUT (folder), SWAP_REPEATS (default 1). Snapshots company 2's model overrides first and restores them exactly.
/// </summary>
public class ModelSwapLive
{
    private sealed class Proxy : IClientProxy { public Task SendCoreAsync(string m, object?[] a, CancellationToken ct = default) => Task.CompletedTask; }
    private sealed class SP : ISingleClientProxy { public Task SendCoreAsync(string m, object?[] a, CancellationToken ct = default) => Task.CompletedTask; public Task<T> InvokeCoreAsync<T>(string m, object?[] a, CancellationToken ct = default) => Task.FromResult(default(T)!); }
    private sealed class Callers : IHubCallerClients
    {
        private static readonly Proxy P = new();
        public ISingleClientProxy Caller { get; } = new SP();
        IClientProxy IHubCallerClients<IClientProxy>.Caller => Caller;
        public IClientProxy Others => P; public IClientProxy All => P;
        public IClientProxy AllExcept(IReadOnlyList<string> e) => P; public IClientProxy Client(string c) => P;
        public IClientProxy Clients(IReadOnlyList<string> c) => P; public IClientProxy Group(string g) => P;
        public IClientProxy GroupExcept(string g, IReadOnlyList<string> e) => P; public IClientProxy Groups(IReadOnlyList<string> g) => P;
        public IClientProxy OthersInGroup(string g) => P; public IClientProxy User(string u) => P; public IClientProxy Users(IReadOnlyList<string> u) => P;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles };

    [Fact]
    public async Task Run()
    {
        var outDir = Environment.GetEnvironmentVariable("SWAP_OUT");
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);
        var providerId = Environment.GetEnvironmentVariable("SWAP_PROVIDER")!;
        var model = Environment.GetEnvironmentVariable("SWAP_MODEL")!;
        var repeats = int.Parse(Environment.GetEnvironmentVariable("SWAP_REPEATS") ?? "1");
        var tasks = JsonDocument.Parse(File.ReadAllText(Environment.GetEnvironmentVariable("SWAP_TASKS")!)).RootElement.EnumerateArray().ToList();

        // SWAP_VARIANT: legacy = research planner as before (no certified KPIs); certified = new catalog + certified KPIs
        var variant = Environment.GetEnvironmentVariable("SWAP_VARIANT") ?? "current";
        ValuePulse.Backend.API.Hubs.ChatResearchService.LegacyCatalog = variant == "legacy";
        Valuepulse.Backend.Agents.Pipeline.SessionManager.AttachCertifiedKpis = variant != "legacy";
        using var f = new DashboardLive.Factory();
        async Task In(Func<IServiceProvider, Task> run) { using var s = f.Services.CreateScope(); await run(s.ServiceProvider); }

        // 1. snapshot overrides (restored exactly at the end, even on failure)
        List<AiComponentModelSelectionDb> snapshot = new();
        if (Environment.GetEnvironmentVariable("SWAP_RESTORE_FROM") is { Length: > 0 } restoreFrom)
            // the run script keeps the original snapshot, so a killed task never becomes the new "original"
            snapshot = JsonSerializer.Deserialize<List<AiComponentModelSelectionDb>>(File.ReadAllText(restoreFrom)) ?? new();
        else
            await In(async sp => snapshot = await sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>()
                .AiComponentModelSelections.AsNoTracking().Where(x => x.CompanyId == 2).ToListAsync());
        File.WriteAllText(Path.Combine(outDir, "_overrides-snapshot.json"), JsonSerializer.Serialize(snapshot.Select(x => new { x.ComponentId, x.ProviderId, x.ModelId, x.Settings })));
        var log = new List<string> { $"snapshot: {snapshot.Count} overrides" };
        try
        {
            // 2. provider key (OpenAI) from the environment, never logged
            if (providerId == "wfrdzzmkiy" && Environment.GetEnvironmentVariable("OPENAI_API_KEY") is { Length: > 0 } key)
                await In(sp => sp.GetRequiredService<AiModelCatalogService>().SaveProviderSettingsAsync(2, 2, providerId, new() { { "api-key", key } }));

            // 3. every generative component (not embeddings) on the model under test
            IReadOnlyList<AiComponentDto> comps = Array.Empty<AiComponentDto>();
            await In(async sp => comps = await sp.GetRequiredService<AiModelCatalogService>().GetComponentsAsync(2));
            var set = 0;
            foreach (var c in comps.Where(c => !c.Tier.Key.Contains("4") && !c.Id.Contains("embed", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    await In(sp => sp.GetRequiredService<AiModelCatalogService>().CreateComponentSelectionAsync(2, c.Id,
                        new AiComponentModelSelectionPayload { ProviderId = providerId, ModelId = model, Settings = new() { { "maxTokens", 16000 } } }));
                    set++;
                }
                catch (Exception ex) { log.Add($"skip {c.Id}: {ex.Message}"); }
            }
            log.Add($"set {set} components to {providerId}/{model}");

            // 4. tasks
            var only = Environment.GetEnvironmentVariable("SWAP_ONLY");
            var repIndex = Environment.GetEnvironmentVariable("SWAP_REPEAT_INDEX");
            foreach (var t in tasks.Where(t => string.IsNullOrEmpty(only) || t.GetProperty("id").GetString() == only))
            for (var rep = 0; rep < repeats; rep++)
            {
                if (repIndex is { Length: > 0 } && rep != int.Parse(repIndex)) continue;
                var id = t.GetProperty("id").GetString()!;
                var kind = t.GetProperty("kind").GetString()!;
                var product = t.GetProperty("product").GetInt64();
                var prompt = t.GetProperty("prompt").GetString()!;
                var before = DashboardLive.Calls.Count;
                var start = DateTime.UtcNow;
                var sw = Stopwatch.StartNew();
                object? result = null; string? error = null;
                var limit = TimeSpan.FromMinutes(kind == "research" ? 20 : 30);
                var work = Task.Run(async () =>
                {
                    using var scope = f.Services.CreateScope();
                    if (kind == "research")
                    {
                        var hub = ActivatorUtilities.CreateInstance<AgentHub>(scope.ServiceProvider);
                        hub.Context = new DashboardLive.CallerCtx(); hub.Groups = new DashboardLive.FakeGroups(); hub.Clients = new Callers();
                        result = await hub.ProcessUserMessage(new UserMessageRequest
                        {
                            SessionId = $"clb-{id}-{rep}-" + Guid.NewGuid().ToString("N")[..6], Message = prompt, ProductId = product,
                            UserId = 2, TenantId = 2, Mode = "research",
                        });
                    }
                    else
                    {
                        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
                        hub.Context = new DashboardLive.CallerCtx(); hub.Groups = new DashboardLive.FakeGroups();
                        var board = await hub.CreateDashboard(new BoardRequest
                        {
                            SessionId = $"clb-{id}-{rep}-" + Guid.NewGuid().ToString("N")[..6], UserPrompt = prompt,
                            Sources = new List<SourceRequest> { new() { From = "product", Entity = product.ToString() } },
                        });
                        result = new { board?.Id, board?.Name, board?.Pages, board?.Filters, board?.Widgets };
                    }
                });
                try
                {
                    // a hung task is recorded as a timeout and the run moves on (its threads are abandoned)
                    if (await Task.WhenAny(work, Task.Delay(limit)).ConfigureAwait(false) != work) error = $"timeout after {limit.TotalMinutes} min";
                    else await work;
                }
                catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
                var seconds = Math.Round(sw.Elapsed.TotalSeconds, 1);
                var calls = DashboardLive.Calls.ToArray().Skip(before).Select(c => new
                {
                    component = c.e.Context.ComponentId, model = c.e.Context.ModelId, provider = c.e.Context.ProviderId, ok = c.e.Succeeded,
                    error = c.e.ErrorCode, latencyMs = c.e.LatencyMs, input = c.e.Usage?.InputTokens, output = c.e.Usage?.OutputTokens,
                    cacheRead = c.e.Usage?.CacheReadTokens,
                }).ToList();
                var record = new { id, kind, product, prompt, repeat = rep, providerId, model, seconds, error, startedUtc = start, calls, result };
                File.WriteAllText(Path.Combine(outDir, $"{id}-r{rep}.json"), JsonSerializer.Serialize(record, Json));
                log.Add($"{id} r{rep}: {seconds}s, {calls.Count} calls ({calls.Count(c => !c.ok)} failed), models [{string.Join(",", calls.Select(c => c.model).Distinct())}] {error}");
                File.AppendAllLines(Path.Combine(outDir, "_log.txt"), log); log.Clear();
            }
        }
        finally
        {
            // 5. restore exactly
            await In(async sp =>
            {
                var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
                db.AiComponentModelSelections.RemoveRange(db.AiComponentModelSelections.Where(x => x.CompanyId == 2));
                await db.SaveChangesAsync();
                foreach (var x in snapshot)
                    db.AiComponentModelSelections.Add(new AiComponentModelSelectionDb { CompanyId = 2, ComponentId = x.ComponentId, ProviderId = x.ProviderId, ModelId = x.ModelId, Settings = x.Settings });
                await db.SaveChangesAsync();
            });
            log.Add("restored overrides");
            File.AppendAllLines(Path.Combine(outDir, "_log.txt"), log); log.Clear();
        }
    }
}

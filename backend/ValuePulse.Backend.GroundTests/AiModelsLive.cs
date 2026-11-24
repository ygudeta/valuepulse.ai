using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.AIModels;

namespace GroundTests;

/// <summary>AI Models page data + resolver precedence for company 2. Runs when AIM_OUT is set. Restores what it changes.</summary>
public class AiModelsLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("AIM_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        var log = new List<string>();
        async Task<T> In<T>(Func<IServiceProvider, Task<T>> run) { using var s = f.Services.CreateScope(); return await run(s.ServiceProvider); }
        string Row(AiComponentDto c) => $"{c.Section.Label,-18} {c.Name,-36} {c.Model?.Name,-26} [{c.Source}] {c.SourceLabel,-28} max={c.MaxTokens?.ToString() ?? "auto"} used={c.Usage.Requests} req {c.Usage.InputTokens + c.Usage.OutputTokens} tok ${c.Usage.Cost:0.####} last={c.Usage.LastModel}";
        Task<AiModelRequestContext> Resolve(string comp) => In(sp => sp.GetRequiredService<IAiModelSelectionResolver>().ResolveChatAsync(new AiModelRequestContext { CompanyId = 2, ComponentId = comp }));

        var list = await In(sp => sp.GetRequiredService<AiModelCatalogService>().GetComponentsAsync(2));
        log.Add("PAGE:"); log.AddRange(list.Select(Row));
        if (Environment.GetEnvironmentVariable("AIM_JSON") is { Length: > 0 } jsonPath) { File.WriteAllText(jsonPath, System.Text.Json.JsonSerializer.Serialize(list)); return; }

        var r = await Resolve("sql-generation-tool"); log.Add($"\nRESOLVE sql-generation-tool: {r.ModelId} max={r.MaxTokens}");
        // override max tokens only, then a company default, then clean up
        await In(sp => sp.GetRequiredService<AiModelCatalogService>().CreateComponentSelectionAsync(2, "sql-generation-tool", new AiComponentModelSelectionPayload { Settings = new() { { "maxTokens", 3000 } } }));
        r = await Resolve("sql-generation-tool"); log.Add($"max-tokens override: {r.ModelId} max={r.MaxTokens}");
        await In(sp => sp.GetRequiredService<AiModelCatalogService>().CreateComponentSelectionAsync(2, "system-wide", new AiComponentModelSelectionPayload { Model = "claude-haiku-5-5" }));
        r = await Resolve("sql-generation-tool"); log.Add($"+ company default haiku: {r.ModelId} max={r.MaxTokens}");
        var r2 = await Resolve("ontology-agent"); log.Add($"  ontology-agent now: {r2.ModelId}");
        list = await In(sp => sp.GetRequiredService<AiModelCatalogService>().GetComponentsAsync(2));
        log.Add("  page: " + Row(list.First(c => c.Id == "sql-generation-tool")));
        log.Add("  page: " + Row(list.First(c => c.Id == "system-wide")));
        await In(async sp => { await sp.GetRequiredService<AiModelCatalogService>().DeleteComponentSelectionAsync(2, "system-wide"); return 0; });
        await In(async sp => { await sp.GetRequiredService<AiModelCatalogService>().DeleteComponentSelectionAsync(2, "sql-generation-tool"); return 0; });
        r = await Resolve("sql-generation-tool"); log.Add($"restored: {r.ModelId} max={r.MaxTokens}");
        File.WriteAllLines(outPath, log);
    }
}

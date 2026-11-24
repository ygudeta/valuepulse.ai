using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Connectors.AI;

namespace GroundTests;

/// <summary>Live provider directory for company 2: Databricks endpoints via the connection, local servers, one Databricks call. AIP_OUT.</summary>
public class AiProvidersLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("AIP_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var dir = scope.ServiceProvider.GetRequiredService<AiProviderDirectory>();
        var catalog = scope.ServiceProvider.GetRequiredService<AiModelCatalogService>();
        var log = new List<string>();
        var providers = await catalog.GetProvidersAsync(2);
        if (Environment.GetEnvironmentVariable("AIP_JSON") is { Length: > 0 } pj)
        {
            File.WriteAllText(pj, System.Text.Json.JsonSerializer.Serialize(providers));
            File.WriteAllText(pj.Replace(".json", "-dbx.json"), System.Text.Json.JsonSerializer.Serialize(await catalog.GetModelsAsync(2, AiProviderIds.Databricks)));
            File.WriteAllText(pj.Replace(".json", "-ant.json"), System.Text.Json.JsonSerializer.Serialize(await catalog.GetModelsAsync(2, "bkx4e4x0gr")));
            File.WriteAllText(pj.Replace(".json", "-olm.json"), System.Text.Json.JsonSerializer.Serialize(await catalog.GetModelsAsync(2, AiProviderIds.Ollama)));
            return;
        }
        log.Add("providers (first 10): " + string.Join(", ", providers.Take(10).Select(p => $"{p.Name}[{p.Status}]")));
        var dbx = await catalog.GetModelsAsync(2, AiProviderIds.Databricks);
        log.Add($"databricks endpoints: {dbx.Count}: " + string.Join(", ", dbx.Select(m => m.Id)));
        log.Add("databricks test: " + (await dir.TestAsync(2, AiProviderIds.Databricks)).Message);
        log.Add("ollama test: " + (await dir.TestAsync(2, AiProviderIds.Ollama)).Message);
        log.Add("fireworks models: " + (await catalog.GetModelsAsync(2, "sqpiwmaczz")).Count + ", baseten: " + (await catalog.GetModelsAsync(2, "spguw8qcjt")).Count);
        var pick = dbx.FirstOrDefault(m => m.Id.Contains("llama") || m.Id.Contains("gpt-oss") || m.Id.Contains("claude"));
        if (pick != null)
        {
            var ai = scope.ServiceProvider.GetRequiredService<OpenAIService>();
            var answer = await ai.GetChatCompletionAsync("Reply with exactly: OK", new AiModelRequestContext
            { CompanyId = 2, ComponentId = "chat-tool", ProviderId = AiProviderIds.Databricks, ModelId = pick.Id, MaxTokens = 50 });
            log.Add($"call via {pick.Id}: '{answer.Trim()[..Math.Min(60, answer.Trim().Length)]}'");
        }
        var olm = await catalog.GetModelsAsync(2, AiProviderIds.Ollama);
        log.Add("ollama models: " + string.Join(", ", olm.Select(m => m.Id)));
        if (olm.Count > 0)
        {
            var ai2 = scope.ServiceProvider.GetRequiredService<OpenAIService>();
            var a2 = await ai2.GetChatCompletionAsync("Reply with exactly: OK", new AiModelRequestContext
            { CompanyId = 2, ComponentId = "chat-tool", ProviderId = AiProviderIds.Ollama, ModelId = olm[0].Id, MaxTokens = 300 });
            log.Add($"call via ollama {olm[0].Id}: '{a2.Trim()[..Math.Min(60, a2.Trim().Length)]}'");
        }
        // an override to a Databricks endpoint: saved, routed with the connection's workspace, removed
        await catalog.CreateComponentSelectionAsync(2, "summary-tool", new ValuePulse.Backend.Models.API.AIModels.AiComponentModelSelectionPayload { ProviderId = AiProviderIds.Databricks, Model = "databricks-claude-sonnet-5-5" });
        try
        {
            var r = await scope.ServiceProvider.GetRequiredService<IAiModelSelectionResolver>().ResolveChatAsync(new AiModelRequestContext { CompanyId = 2, ComponentId = "summary-tool" });
            log.Add($"override resolves to: {r.ProviderId} {r.ModelId} endpoint={r.Endpoint} key={(string.IsNullOrEmpty(r.ProviderSettings.GetValueOrDefault("token")) ? "missing" : "from connection")}");
            var row = (await catalog.GetComponentsAsync(2)).First(c => c.Id == "summary-tool");
            log.Add($"page shows: {row.Model?.Name} [{row.Source}] provider={row.Provider?.Name}");
        }
        finally { await catalog.DeleteComponentSelectionAsync(2, "summary-tool"); }
        File.WriteAllLines(outPath, log);
    }
}

using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.AIModels;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.AiModels;

/// <summary>
/// What can only be known by asking the provider: Databricks serving endpoints in the company's workspace, models
/// loaded in a local Ollama / LM Studio server, and whether a provider's saved settings actually work.
/// </summary>
public sealed class AiProviderDirectory
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly AppDbContext _db;
    private readonly AiLocalModelCatalog _catalog;
    private readonly AiProviderRuntimeOptions _runtime;
    private readonly ILogger<AiProviderDirectory> _logger;

    public AiProviderDirectory(AppDbContext db, AiLocalModelCatalog catalog, Microsoft.Extensions.Options.IOptions<AiProviderRuntimeOptions> runtime, ILogger<AiProviderDirectory> logger)
    {
        _db = db;
        _catalog = catalog;
        _runtime = runtime.Value;
        _logger = logger;
    }

    /// <summary>
    /// Databricks host and token from the company's Databricks connection, used when the provider has no settings
    /// of its own (the same workspace the data comes from).
    /// </summary>
    public static async Task<Dictionary<string, string?>?> DatabricksFromConnectionAsync(AppDbContext db, long companyId, CancellationToken ct = default)
    {
        var connections = await db.Connections.AsNoTracking()
            .Where(c => c.CompanyId == companyId && c.PlatformName != null && c.PlatformName.ToLower() == "databricks")
            .OrderBy(c => c.Id)
            .ToListAsync(ct);
        var c = connections.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.Resource?.Host) && !string.IsNullOrWhiteSpace(x.Auth?.Credentials?.Password));
        return c == null ? null : new Dictionary<string, string?> { ["host"] = c.Resource.Host, ["token"] = c.Auth.Credentials.Password, ["source"] = $"connection:{c.Id}" };
    }

    /// <summary>The settings a provider runs with for this company: its saved settings, else (Databricks) the company's connection.</summary>
    public async Task<Dictionary<string, string?>> SettingsAsync(long companyId, string providerId, CancellationToken ct = default)
    {
        var saved = await _db.AiProviderConfigurations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.CompanyId == companyId && c.ProviderId == providerId, ct);
        var settings = new Dictionary<string, string?>(saved?.Settings ?? new());
        if (providerId == AiProviderIds.Databricks && (Missing(settings, "host") || Missing(settings, "token")))
        {
            var fromConnection = await DatabricksFromConnectionAsync(_db, companyId, ct);
            if (fromConnection != null)
                foreach (var (k, v) in fromConnection)
                    if (Missing(settings, k)) settings[k] = v;
        }
        return settings;
    }

    /// <summary>Models the provider itself reports, or null for providers listed from the catalog.</summary>
    public async Task<List<AiModelDto>?> LiveModelsAsync(long companyId, string providerId, CancellationToken ct = default)
    {
        if (!AiProviderIds.IsLive(providerId)) return null;
        var settings = await SettingsAsync(companyId, providerId, ct);
        try
        {
            return providerId == AiProviderIds.Databricks
                ? await DatabricksEndpointsAsync(settings, ct)
                : await LocalModelsAsync(providerId, settings, ct);
        }
        catch (Exception ex)
        {
            _logger.LogInformation("Could not list models for provider {Provider}: {Message}", LogSafe.Clean(providerId), ex.Message);
            return new List<AiModelDto>();
        }
    }

    /// <summary>Checks the saved settings by listing the provider's models (no tokens are spent).</summary>
    public async Task<(bool Ok, string Message)> TestAsync(long companyId, string providerId, CancellationToken ct = default)
    {
        try
        {
            if (AiProviderIds.IsLive(providerId))
            {
                var models = await LiveModelsAsync(companyId, providerId, ct) ?? new();
                return models.Count > 0
                    ? (true, $"Connected: {models.Count} model{(models.Count == 1 ? "" : "s")} available.")
                    : (false, providerId == AiProviderIds.Databricks
                        ? "No chat serving endpoints were found in the workspace (check the workspace URL and token)."
                        : "The local server didn't answer or has no models loaded.");
            }

            var settings = await SettingsAsync(companyId, providerId, ct);
            var runtime = AiProviderRuntimeCatalog.Resolve(providerId, _runtime, settings);
            var key = settings.GetValueOrDefault(runtime.ApiKeySettingKey);
            if (string.IsNullOrWhiteSpace(key)) return (false, "Add the provider's key first.");
            using var request = runtime.Kind switch
            {
                AiProviderKind.Anthropic => new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/v1/models"),
                AiProviderKind.OpenAi or AiProviderKind.OpenAiCompatible when !string.IsNullOrWhiteSpace(runtime.Endpoint) => new HttpRequestMessage(HttpMethod.Get, runtime.Endpoint!.TrimEnd('/') + "/models"),
                _ => null
            };
            if (request == null) return (true, "Saved. This provider can only be checked by using it.");
            if (runtime.Kind == AiProviderKind.Anthropic) { request.Headers.Add("x-api-key", key); request.Headers.Add("anthropic-version", "2023-06-01"); }
            else request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await Http.SendAsync(request, ct);
            return response.IsSuccessStatusCode
                ? (true, "Connected: the key works.")
                : (false, $"The provider refused the key ({(int)response.StatusCode}).");
        }
        catch (Exception ex)
        {
            return (false, "Could not reach the provider: " + ex.Message);
        }
    }

    /// <summary>Whether the provider can be used now: saved settings, a Databricks connection, or a local server that answers.</summary>
    public async Task<string?> StatusAsync(long companyId, string providerId, CancellationToken ct = default)
    {
        if (providerId == AiProviderIds.Databricks)
        {
            var s = await SettingsAsync(companyId, providerId, ct);
            return Missing(s, "host") || Missing(s, "token") ? null : s.ContainsKey("source") ? "connected" : "configured";
        }
        if (AiProviderIds.IsKeyless(providerId))
        {
            var settings = await SettingsAsync(companyId, providerId, ct);
            var runtime = AiProviderRuntimeCatalog.Resolve(providerId, _runtime, settings);
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(1.5));
                using var r = await Http.GetAsync(runtime.Endpoint!.TrimEnd('/') + "/models", cts.Token);
                return r.IsSuccessStatusCode ? "running" : "offline";
            }
            catch { return "offline"; }
        }
        return null;
    }

    private async Task<List<AiModelDto>> DatabricksEndpointsAsync(Dictionary<string, string?> settings, CancellationToken ct)
    {
        if (Missing(settings, "host") || Missing(settings, "token")) return new();
        var host = AiProviderIds.DatabricksServingUrl(settings["host"]!).Replace("/serving-endpoints", "");
        using var request = new HttpRequestMessage(HttpMethod.Get, host + "/api/2.0/serving-endpoints");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings["token"]);
        using var response = await Http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var models = new List<AiModelDto>();
        if (!doc.RootElement.TryGetProperty("endpoints", out var endpoints)) return models;
        foreach (var e in endpoints.EnumerateArray())
        {
            var name = e.TryGetProperty("name", out var n) ? n.GetString() : null;
            var task = e.TryGetProperty("task", out var t) ? t.GetString() : null;
            var ready = !e.TryGetProperty("state", out var st) || !st.TryGetProperty("ready", out var r) || r.GetString() == "READY";
            if (string.IsNullOrWhiteSpace(name) || task != "llm/v1/chat" || !ready) continue;
            models.Add(Describe(AiProviderIds.Databricks, name!, "Databricks"));
        }
        return models.OrderBy(m => m.Name).ToList();
    }

    private async Task<List<AiModelDto>> LocalModelsAsync(string providerId, Dictionary<string, string?> settings, CancellationToken ct)
    {
        var runtime = AiProviderRuntimeCatalog.Resolve(providerId, _runtime, settings);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(3));
        using var response = await Http.GetAsync(runtime.Endpoint!.TrimEnd('/') + "/models", cts.Token);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var label = providerId == AiProviderIds.Ollama ? "Ollama" : "LM Studio";
        return doc.RootElement.TryGetProperty("data", out var data)
            ? data.EnumerateArray()
                .Select(m => m.TryGetProperty("id", out var id) ? id.GetString() : null)
                .Where(id => !string.IsNullOrWhiteSpace(id) && !id!.Contains("embed", StringComparison.OrdinalIgnoreCase))
                .Select(id => Describe(providerId, id!, label))
                .OrderBy(m => m.Name).ToList()
            : new();
    }

    /// <summary>Catalog details (prices, limits) when the model is known; otherwise just its name. Id = what the provider calls it.</summary>
    private AiModelDto Describe(string providerId, string modelId, string label)
    {
        var known = _catalog.TryGetModel(providerId, modelId);
        return new AiModelDto
        {
            Id = modelId,
            Name = known?.Name ?? $"{label}: {Readable(modelId)}",
            Description = known?.Description ?? $"{label} model {modelId}.",
            Costs = known?.Costs ?? new AiModelCostsDto(),
            Limits = known?.Limits ?? new AiModelLimitsDto(),
            Image = known?.Image,
        };
    }

    /// <summary>"databricks-claude-sonnet-5-5" → "Claude Sonnet 5.5", "llama-4-maverick" → "Llama 4 Maverick", "gpt-oss:20b" → "Gpt Oss 20b".</summary>
    public static string Readable(string modelId)
    {
        var id = modelId.StartsWith("databricks-", StringComparison.OrdinalIgnoreCase) ? modelId["databricks-".Length..] : modelId;
        var words = System.Text.RegularExpressions.Regex.Split(id, @"[-_:/ ]+").Where(w => w.Length > 0).ToList();
        var outWords = new List<string>();
        for (var i = 0; i < words.Count; i++)
        {
            var w = words[i];
            // consecutive single numbers are a version: 5 5 → 5.5
            if (w.All(char.IsDigit) && outWords.Count > 0 && outWords[^1].All(c => char.IsDigit(c) || c == '.') && w.Length <= 2 && outWords[^1].Split('.').Last().Length <= 2 && !outWords[^1].Contains('.') )
            { outWords[^1] += "." + w; continue; }
            outWords.Add(w.All(char.IsDigit) ? w : char.ToUpperInvariant(w[0]) + w[1..]);
        }
        return string.Join(" ", outWords);
    }

    private static bool Missing(Dictionary<string, string?> s, string key) => !s.TryGetValue(key, out var v) || string.IsNullOrWhiteSpace(v);
}

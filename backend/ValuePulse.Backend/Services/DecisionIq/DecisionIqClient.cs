using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ValuePulse.Backend.API.Services.DecisionIq;

/// <summary>HTTP client for the DecisionIQ solver service (decisioniq_api, FastAPI + PuLP + HiGHS). Config: DecisionIq:BaseUrl.</summary>
public sealed class DecisionIqClient
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static (DateTime At, List<JsonElement> Specs)? _cache;
    private readonly HttpClient _http;

    public DecisionIqClient(HttpClient http) => _http = http;

    /// <summary>Template specs; cached for five minutes (they only change when the service is redeployed).</summary>
    public async Task<List<JsonElement>> GetTemplatesAsync(CancellationToken ct = default)
    {
        if (_cache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(5)) return c.Specs;
        await Gate.WaitAsync(ct);
        try
        {
            if (_cache is { } c2 && DateTime.UtcNow - c2.At < TimeSpan.FromMinutes(5)) return c2.Specs;
            var specs = await _http.GetFromJsonAsync<List<JsonElement>>("templates", ct) ?? new();
            _cache = (DateTime.UtcNow, specs);
            return specs;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Decision rule shapes and rule packs (served by the solver, which is what enforces them).</summary>
    public async Task<JsonElement> GetRuleCatalogAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<JsonElement>("rules", ct);

    public async Task<JsonElement> PostAsync(string path, JsonObject body, CancellationToken ct = default)
    {
        using var resp = await _http.PostAsJsonAsync(path, body, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new DecisionIqException(502, $"DecisionIQ service returned {(int)resp.StatusCode}: {Truncate(text, 300)}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public async Task<JsonElement> GetTemplateSourceAsync(string templateId, CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync($"templates/{Uri.EscapeDataString(templateId)}/source", ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new DecisionIqException((int)resp.StatusCode == 404 ? 404 : 502, $"Template source not available: {Truncate(body, 200)}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    public async Task<JsonElement> SolveAsync(JsonObject request, CancellationToken ct = default)
    {
        using var resp = await _http.PostAsJsonAsync("solve", request, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new DecisionIqException(502, $"DecisionIQ service returned {(int)resp.StatusCode}: {Truncate(body, 400)}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}

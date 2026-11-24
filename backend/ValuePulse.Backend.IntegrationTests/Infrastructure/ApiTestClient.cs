using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ValuePulse.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// Thin wrapper around HttpClient that provides convenience methods
/// for JSON API calls and structured response inspection.
/// </summary>
public class ApiTestClient
{
    private readonly HttpClient _http;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public ApiTestClient(HttpClient http)
    {
        _http = http;
    }

    // ── GET ─────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<T>> GetAsync<T>(string url)
    {
        var res = await _http.GetAsync(url);
        return await ParseAsync<T>(res);
    }

    public async Task<ApiResponse<JsonNode>> GetRawAsync(string url)
    {
        var res = await _http.GetAsync(url);
        return await ParseRawAsync(res);
    }

    // ── POST ────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<T>> PostAsync<T>(string url, object body)
    {
        var res = await _http.PostAsJsonAsync(url, body, JsonOpts);
        return await ParseAsync<T>(res);
    }

    public async Task<ApiResponse<JsonNode>> PostRawAsync(string url, object body)
    {
        var res = await _http.PostAsJsonAsync(url, body, JsonOpts);
        return await ParseRawAsync(res);
    }

    // ── PUT ─────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<T>> PutAsync<T>(string url, object body)
    {
        var res = await _http.PutAsJsonAsync(url, body, JsonOpts);
        return await ParseAsync<T>(res);
    }

    // ── DELETE ──────────────────────────────────────────────────────────────

    public async Task<HttpResponseMessage> DeleteAsync(string url)
        => await _http.DeleteAsync(url);

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static async Task<ApiResponse<T>> ParseAsync<T>(HttpResponseMessage res)
    {
        var body = await res.Content.ReadAsStringAsync();
        T? data = default;
        string? error = null;

        if (res.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(body))
        {
            try { data = JsonSerializer.Deserialize<T>(body, JsonOpts); }
            catch (JsonException ex) { error = $"Deserialization failed: {ex.Message}"; }
        }
        else if (!res.IsSuccessStatusCode)
        {
            error = body;
        }

        return new ApiResponse<T>(res.StatusCode, body, data, error);
    }

    private static async Task<ApiResponse<JsonNode>> ParseRawAsync(HttpResponseMessage res)
    {
        var body = await res.Content.ReadAsStringAsync();
        JsonNode? node = null;
        string? error = null;

        if (res.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(body))
        {
            try { node = JsonNode.Parse(body); }
            catch { error = "Invalid JSON"; }
        }
        else { error = body; }

        return new ApiResponse<JsonNode>(res.StatusCode, body, node, error);
    }
}

/// <summary>Typed API response wrapper.</summary>
public record ApiResponse<T>(
    HttpStatusCode StatusCode,
    string RawBody,
    T? Data,
    string? Error)
{
    public bool IsSuccess => (int)StatusCode >= 200 && (int)StatusCode < 300;

    /// <summary>Throws with detail if not successful.</summary>
    public ApiResponse<T> AssertSuccess()
    {
        if (!IsSuccess)
            throw new InvalidOperationException(
                $"Expected success but got {(int)StatusCode}: {Error ?? RawBody}");
        return this;
    }
}

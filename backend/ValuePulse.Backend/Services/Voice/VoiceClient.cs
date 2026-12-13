using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace ValuePulse.Backend.API.Services.Voice;

public sealed record SidecarRequest(string Engine, string Text, string? Voice, string? Description, double Speed, string? Reference);
public sealed record Speech(byte[] Audio, string Engine, int GenerationMs, int FirstAudioMs, double AudioSeconds, bool FellBack = false, string? FallbackReason = null);

/// <summary>The sidecar is down, too slow or answered with an error: the caller shows the reason (never silence).</summary>
public sealed class VoiceException : Exception
{
    public int Status { get; }
    public VoiceException(int status, string message) : base(message) => Status = status;
}

/// <summary>HTTP client for the voice sidecar (backend/voice_api). Config: Voice:BaseUrl (default http://localhost:8765).</summary>
public sealed class VoiceClient
{
    private readonly HttpClient _http;
    public VoiceClient(HttpClient http) => _http = http;

    /// <summary>Null when the sidecar is not reachable.</summary>
    public async Task<JsonElement?> HealthAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            return await _http.GetFromJsonAsync<JsonElement>("health", cts.Token);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    public async Task<Speech> SpeakAsync(SidecarRequest r, CancellationToken ct = default)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await _http.PostAsJsonAsync("speak", new { engine = r.Engine, text = r.Text, voice = r.Voice, description = r.Description, speed = r.Speed, reference = r.Reference }, ct);
        }
        catch (HttpRequestException)
        {
            throw new VoiceException(503, "The voice service is not running on this deployment.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new VoiceException(503, "The voice service took too long to answer.");
        }
        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
            {
                var detail = await ReadDetailAsync(resp, ct);
                var status = (int)resp.StatusCode;
                throw new VoiceException(status is 400 or 404 or 422 ? status : 503, detail ?? "The voice service could not speak that.");
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length < 44) throw new VoiceException(503, "The voice service returned no audio.");
            return new Speech(bytes, Header(resp, "X-Engine") ?? r.Engine, (int)Num(resp, "X-Generation-Ms"), (int)Num(resp, "X-First-Audio-Ms"), Num(resp, "X-Audio-Seconds"));
        }
    }

    public async Task PutReferenceAsync(string key, byte[] wav, CancellationToken ct = default)
    {
        try
        {
            using var content = new ByteArrayContent(wav);
            using var resp = await _http.PutAsync($"references/{key}", content, ct);
            if (!resp.IsSuccessStatusCode) throw new VoiceException(resp.StatusCode == System.Net.HttpStatusCode.BadRequest ? 400 : 503, await ReadDetailAsync(resp, ct) ?? "The clip could not be stored.");
        }
        catch (HttpRequestException)
        {
            throw new VoiceException(503, "The voice service is not running on this deployment.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new VoiceException(503, "The voice service did not answer, so the clip was not confirmed as stored.");
        }
    }

    /// <summary>
    /// Erases a stored reference clip. Succeeds only when the sidecar confirms the clip is gone (a clip that is already
    /// absent counts); an unreachable sidecar or an error throws, so callers never report an erasure that did not happen.
    /// </summary>
    public async Task DeleteReferenceAsync(string key, CancellationToken ct = default)
    {
        try
        {
            using var resp = await _http.DeleteAsync($"references/{key}", ct);
            if (!resp.IsSuccessStatusCode && resp.StatusCode != System.Net.HttpStatusCode.NotFound)
                throw new VoiceException(503, "The voice service could not remove the recording. It is still stored; try again.");
        }
        catch (HttpRequestException)
        {
            throw new VoiceException(503, "The voice service is not running, so the recording could not be removed. It is still stored; start the service and try again.");
        }
        catch (TaskCanceledException)
        {
            throw new VoiceException(503, "The voice service did not answer, so the recording could not be removed. It is still stored; try again.");
        }
    }

    private static string? Header(HttpResponseMessage r, string name) => r.Headers.TryGetValues(name, out var v) ? v.FirstOrDefault() : null;
    private static double Num(HttpResponseMessage r, string name) =>
        double.TryParse(Header(r, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    private static async Task<string?> ReadDetailAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try
        {
            var j = await resp.Content.ReadFromJsonAsync<JsonElement>(ct);
            return j.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { return null; }
    }
}

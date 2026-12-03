using System.Net.Http.Headers;

namespace ValuePulse.Backend.API.Services.BoardDelivery;

/// <summary>
/// Server-side rendering of a deck: the .pptx WorkFiles builds (native charts) converted to PDF by Gotenberg's LibreOffice
/// route (a sidecar, <c>Render:GotenbergUrl</c>). Optional: without it, or when it fails, callers attach the .pptx.
/// </summary>
public sealed class DeckRenderer
{
    private readonly HttpClient _http;
    private readonly string? _url;
    private readonly ILogger<DeckRenderer> _log;

    public DeckRenderer(HttpClient http, IConfiguration cfg, ILogger<DeckRenderer> log)
    {
        _http = http;
        _http.Timeout = TimeSpan.FromSeconds(90);
        _url = cfg["Render:GotenbergUrl"]?.TrimEnd('/');
        _log = log;
    }

    public bool Available => !string.IsNullOrWhiteSpace(_url);

    /// <summary>The PDF of a .pptx, or null when no renderer is configured or it failed (the reason is logged).</summary>
    public async Task<byte[]?> PdfAsync(byte[] pptx, string fileName, CancellationToken ct)
    {
        if (!Available) return null;
        try
        {
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(pptx);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.presentationml.presentation");
            form.Add(file, "files", Path.ChangeExtension(fileName, ".pptx"));
            using var res = await _http.PostAsync($"{_url}/forms/libreoffice/convert", form, ct);
            if (!res.IsSuccessStatusCode)
            {
                _log.LogWarning("Deck PDF: renderer answered {Status}: {Body}", (int)res.StatusCode, (await res.Content.ReadAsStringAsync(ct))[..Math.Min(300, (int)(res.Content.Headers.ContentLength ?? 300))]);
                return null;
            }
            return await res.Content.ReadAsByteArrayAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning("Deck PDF: renderer unavailable: {Message}", ex.Message);
            return null;
        }
    }
}

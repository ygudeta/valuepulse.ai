using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Spoken questions for PulseIQ: a recorded clip becomes text (OpenAI speech-to-text). The company's data product
/// names are passed as a hint so names like "Airline 360" come out right. Browsers without recording support fall back
/// to their own speech recognition in the client.
/// </summary>
[ApiController]
[Route("ai")]
public class AiAudioController : ControllerBase
{
    private const long MaxBytes = 25L * 1024 * 1024;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    private readonly IConfiguration _config;
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly ILogger<AiAudioController> _log;

    private readonly ValuePulse.Backend.API.Services.Auth.AgentAiGate? _gate;

    public AiAudioController(IConfiguration config, AppDbContext db, ICurrentUserContext user, ILogger<AiAudioController> log,
        ValuePulse.Backend.API.Services.Auth.AgentAiGate? gate = null)
    {
        _config = config; _db = db; _user = user; _log = log; _gate = gate;
    }

    [HttpPost("transcribe")]
    [RequestSizeLimit(MaxBytes)]
    public async Task<IActionResult> Transcribe([FromForm] IFormFile? audio, [FromForm] string? language, CancellationToken ct)
    {
        // a paid AI call: an agent at its daily budget is refused before anything is read or sent
        if (_gate != null) await _gate.CheckAsync(_user.UserId);
        if (audio == null || audio.Length == 0) return BadRequest(new { message = "No audio was recorded." });
        if (audio.Length > MaxBytes) return BadRequest(new { message = "The recording is too long (25 MB at most)." });
        var key = _config["OpenAI:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? _config["OpenAi:Key"];
        if (string.IsNullOrWhiteSpace(key))
            return StatusCode(503, new { message = "Voice questions need an OpenAI key on the server.", fallback = true });

        var names = await _db.Products.AsNoTracking().Where(p => p.CompanyId == _user.CompanyId)
            .OrderByDescending(p => p.Kit == "360").Select(p => p.Name).Take(40).ToListAsync(ct);
        var hint = "A business user asks a data analyst a question" + (names.Count > 0 ? $" about: {string.Join(", ", names)}." : ".");

        using var form = new MultipartFormDataContent();
        var file = new StreamContent(audio.OpenReadStream());
        file.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(audio.ContentType) ? "audio/webm" : audio.ContentType.Split(';')[0]);
        var ext = audio.ContentType?.Contains("mp4") == true ? "mp4" : audio.ContentType?.Contains("ogg") == true ? "ogg" : audio.ContentType?.Contains("wav") == true ? "wav" : "webm";
        form.Add(file, "file", $"question.{ext}");
        form.Add(new StringContent(_config["OpenAI:TranscribeModel"] ?? "gpt-4o-mini-transcribe"), "model");
        form.Add(new StringContent(hint), "prompt");
        if (!string.IsNullOrWhiteSpace(language) && language.Length <= 5) form.Add(new StringContent(language.Split('-')[0]), "language");

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/audio/transcriptions") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        try
        {
            var started = DateTime.UtcNow;
            using var res = await Http.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                _log.LogWarning("Transcription failed: {Status} {Body}", (int)res.StatusCode, body.Length > 300 ? body[..300] : body);
                return StatusCode(502, new { message = "The voice service could not transcribe this clip.", fallback = true });
            }
            using var doc = JsonDocument.Parse(body);
            var text = doc.RootElement.TryGetProperty("text", out var t) ? t.GetString()?.Trim() : null;
            return Ok(new { text = text ?? "", ms = (int)(DateTime.UtcNow - started).TotalMilliseconds });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Transcription failed");
            return StatusCode(502, new { message = "The voice service could not be reached.", fallback = true });
        }
    }
}

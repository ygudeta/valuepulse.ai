using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Voice;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Natural voices for agents. POST /voice/speak turns text into audio on the local voice sidecar (no text leaves the
/// deployment); each agent (an integration) has a voice profile that admins edit. Everyone signed in can hear voices and
/// see which voice an agent has (read-only); changing a profile needs role administration, and the status update (it
/// states the agent's role and secrets) needs the same access as the integrations list.
/// </summary>
[ApiController]
public sealed class VoiceController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly VoiceService _voice;
    private readonly VoiceClient _client;
    private readonly ICurrentUserContext _current;
    private readonly AccessEventLog _audit;

    public VoiceController(AppDbContext db, VoiceService voice, VoiceClient client, ICurrentUserContext current, AccessEventLog audit)
    {
        _db = db;
        _voice = voice;
        _client = client;
        _current = current;
        _audit = audit;
    }

    public sealed record ReferencePayload(string? Audio, bool? RightsConfirmed);
    public sealed record StatusPayload(bool? Fallback);

    private bool CanView => DirectoryGuard.Has(User, "users", "usersList") || DirectoryGuard.Has(User, "roles", "rolesList");
    private bool CanEdit => DirectoryGuard.Has(User, "roles", "roleUpdate");
    private IActionResult NoEdit() => StatusCode(403, new { message = "Only people who manage roles can change an agent's voice." });
    private IActionResult Fail(VoiceException e) => StatusCode(e.Status, new { message = e.Message, reason = e.Message });
    private Task<bool> AgentExists(long id) => _db.Users.AnyAsync(u => u.Id == id && u.CompanyId == _current.CompanyId && u.Kind == "service" && u.Status != "deleted");

    [HttpGet("/voice/engines")]
    public async Task<IActionResult> Engines(CancellationToken ct) => Ok(await _voice.EnginesAsync(ct));

    /// <summary>The company's agents by id and name only, for the read-only Voice tab of people who cannot open the
    /// integrations list (no client id, role, owner or secrets).</summary>
    [HttpGet("/voice/agents")]
    public async Task<IActionResult> Agents() => Ok(await _db.ServicePrincipals.AsNoTracking()
        .Where(p => p.CompanyId == _current.CompanyId)
        .Join(_db.Users.Where(u => u.CompanyId == _current.CompanyId && u.Kind == "service" && u.Status != "deleted"), p => p.UserId, u => u.Id, (p, u) => u)
        .OrderBy(u => u.Name)
        .Select(u => new { id = u.Id.ToString(), name = u.Name })
        .ToListAsync());

    /// <summary>Audio (WAV) for the text; the headers say which engine spoke, how long it took and how long the audio is.</summary>
    [HttpPost("/voice/speak")]
    public async Task<IActionResult> Speak([FromBody] SpeakPayload p, CancellationToken ct)
    {
        var (req, accent, problem) = await _voice.ResolveAsync(_current.CompanyId, p);
        if (problem != null) return BadRequest(new { message = problem, reason = problem });
        try
        {
            var s = await _voice.SpeakAsync(req, p.Text ?? "", p.Fallback ?? false, accent, ct);
            if (s.Engine == req.Engine && req.Reference != null) await AuditClonedAsync(p.AgentId!.Value);
            Expose(s);
            return File(s.Audio, "audio/wav");
        }
        catch (VoiceException e) { return Fail(e); }
    }

    /// <summary>Use of a cloned (reference clip) voice is recorded: who and which agent, never the text.</summary>
    private Task AuditClonedAsync(long agentId) =>
        _audit.WriteAsync(_current.CompanyId, "ServicePrincipal", agentId.ToString(), _current.UserId, "sp.voice.cloned.speak", true, "service", collapse: false);

    private void Expose(Speech s)
    {
        Response.Headers["X-Voice-Engine"] = s.Engine;
        Response.Headers["X-Generation-Ms"] = s.GenerationMs.ToString(CultureInfo.InvariantCulture);
        Response.Headers["X-First-Audio-Ms"] = s.FirstAudioMs.ToString(CultureInfo.InvariantCulture);
        Response.Headers["X-Audio-Seconds"] = s.AudioSeconds.ToString("0.00", CultureInfo.InvariantCulture);
        Response.Headers["X-AI-Voice"] = "true";
        if (s.FellBack) Response.Headers["X-Voice-Fallback"] = Uri.EscapeDataString(s.FallbackReason ?? "fallback");
        Response.Headers["Access-Control-Expose-Headers"] = "X-Voice-Engine, X-Generation-Ms, X-First-Audio-Ms, X-Audio-Seconds, X-AI-Voice, X-Voice-Fallback";
    }

    [HttpGet("/access/integrations/{id:long}/voice")]
    public async Task<IActionResult> GetProfile(long id)
    {
        if (!await AgentExists(id)) return NotFound();
        return Ok(new { profile = VoiceService.ProfileJson(await _voice.GetAsync(_current.CompanyId, id)), canEdit = CanEdit, canStatus = CanView });
    }

    [HttpPut("/access/integrations/{id:long}/voice")]
    public async Task<IActionResult> SaveProfile(long id, [FromBody] ProfilePayload p)
    {
        if (!CanEdit) return NoEdit();
        if (!await AgentExists(id)) return NotFound();
        if (_voice.Validate(p) is { } problem) return BadRequest(new { message = problem });
        var row = await _voice.SaveAsync(_current.CompanyId, id, _current.UserId, p);
        await _audit.WriteAsync(_current.CompanyId, "ServicePrincipal", id.ToString(), _current.UserId, "sp.voice.set", true, "service",
            detail: $"{row.Engine}/{row.Voice ?? "described"} {row.Accent} x{row.Speed:0.0}", collapse: false);
        return Ok(new { profile = VoiceService.ProfileJson(row), canEdit = true, canStatus = CanView });
    }

    /// <summary>A spoken status update built from the agent's own data (about 10 seconds), returned with its text.</summary>
    [HttpPost("/access/integrations/{id:long}/voice/status-update")]
    public async Task<IActionResult> StatusUpdate(long id, [FromBody] StatusPayload? p, CancellationToken ct)
    {
        if (!CanView) return StatusCode(403, new { message = "You don't have access to integrations." });
        var text = await _voice.StatusTextAsync(_current.CompanyId, id);
        if (text == null) return NotFound();
        var (req, accent, problem) = await _voice.ResolveAsync(_current.CompanyId, new SpeakPayload(text, null, null, null, null, id, null));
        if (problem != null) return BadRequest(new { message = problem });
        try
        {
            var s = await _voice.SpeakAsync(req, text, p?.Fallback ?? true, accent, ct);
            if (s.Engine == req.Engine && req.Reference != null) await AuditClonedAsync(id);
            return Ok(new
            {
                text, engine = s.Engine, generationMs = s.GenerationMs, firstAudioMs = s.FirstAudioMs, audioSeconds = s.AudioSeconds,
                aiVoice = true, fellBack = s.FellBack, fallbackReason = s.FallbackReason, audio = Convert.ToBase64String(s.Audio), mime = "audio/wav",
            });
        }
        catch (VoiceException e) { return Fail(e); }
    }

    /// <summary>
    /// A reference clip for a zero-shot voice. The admin must confirm the organisation has the written right to use the
    /// recording; the clip is kept by the voice sidecar inside the deployment. There is no option to name a person to copy.
    /// </summary>
    [HttpPut("/access/integrations/{id:long}/voice/reference")]
    public async Task<IActionResult> SetReference(long id, [FromBody] ReferencePayload? p)
    {
        if (!CanEdit) return NoEdit();
        if (!await AgentExists(id)) return NotFound();
        if (p?.RightsConfirmed != true) return BadRequest(new { message = "Confirm that your organisation has the written right to use this recording." });
        byte[] wav;
        try { wav = Convert.FromBase64String((p.Audio ?? "").Contains(',') ? p.Audio![(p.Audio.IndexOf(',') + 1)..] : p.Audio ?? ""); }
        catch (FormatException) { return BadRequest(new { message = "That file could not be read." }); }
        if (wav.Length < 44 || wav.Length > 4 * 1024 * 1024 || wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F' || wav[8] != 'W' || wav[9] != 'A' || wav[10] != 'V' || wav[11] != 'E')
            return BadRequest(new { message = "Use a WAV recording of up to 4 MB." });
        // the flag is saved before the clip is sent, so a stored clip is never unknown to erasure
        var key = VoiceService.ReferenceKey(_current.CompanyId, id);
        var had = (await _voice.GetAsync(_current.CompanyId, id))?.HasReference ?? false;
        await _voice.SetReferenceFlagAsync(_current.CompanyId, id, _current.UserId, true);
        try { await _client.PutReferenceAsync(key, wav); }
        catch (VoiceException e)
        {
            // the sidecar may have stored it anyway: clear the flag only once it confirms there is nothing left to erase
            if (!had)
            {
                try
                {
                    await _client.DeleteReferenceAsync(key);
                    await _voice.SetReferenceFlagAsync(_current.CompanyId, id, _current.UserId, false);
                }
                catch (VoiceException) { /* the flag stays set, so deleting the agent still asks for erasure; the upload error is returned below */ }
            }
            return Fail(e);
        }
        await _audit.WriteAsync(_current.CompanyId, "ServicePrincipal", id.ToString(), _current.UserId, "sp.voice.reference", true, "service", detail: "reference clip stored, rights confirmed", collapse: false);
        return Ok(new { profile = VoiceService.ProfileJson(await _voice.GetAsync(_current.CompanyId, id)), canEdit = true });
    }

    [HttpDelete("/access/integrations/{id:long}/voice/reference")]
    public async Task<IActionResult> RemoveReference(long id)
    {
        if (!CanEdit) return NoEdit();
        if (!await AgentExists(id)) return NotFound();
        // the flag is cleared and the audit line written only once the sidecar confirmed the clip is gone
        try { await _client.DeleteReferenceAsync(VoiceService.ReferenceKey(_current.CompanyId, id)); }
        catch (VoiceException e) { return Fail(e); }
        await _voice.SetReferenceFlagAsync(_current.CompanyId, id, _current.UserId, false);
        await _audit.WriteAsync(_current.CompanyId, "ServicePrincipal", id.ToString(), _current.UserId, "sp.voice.reference.remove", true, "service", collapse: false);
        return Ok(new { profile = VoiceService.ProfileJson(await _voice.GetAsync(_current.CompanyId, id)), canEdit = true });
    }
}

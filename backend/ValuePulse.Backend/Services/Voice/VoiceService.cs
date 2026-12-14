using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Voice;

public sealed record ProfilePayload(string? Engine, string? Voice, string? Description, string? Accent, double? Speed);
public sealed record SpeakPayload(string? Text, string? Engine, string? Voice, string? Description, double? Speed, long? AgentId, bool? Fallback);

/// <summary>Voice profiles (validation and storage) and speaking with the slow-engine fallback to Kokoro.</summary>
public sealed class VoiceService
{
    public const int MaxText = 600, MaxDescription = 300;
    public const double MinSpeed = 0.5, MaxSpeed = 2.0;

    private readonly AppDbContext _db;
    private readonly VoiceClient _client;
    private readonly IConfiguration _config;

    public VoiceService(AppDbContext db, VoiceClient client, IConfiguration config)
    {
        _db = db;
        _client = client;
        _config = config;
    }

    private double SlowEngineSeconds => double.TryParse(_config["Voice:SlowEngineSeconds"], out var s) && s > 0 ? s : 20;
    public bool OrpheusConfirmed => string.Equals(_config["Voice:Orpheus:LicenceConfirmed"], "true", StringComparison.OrdinalIgnoreCase);

    // ---- engines and what is turned on

    public (bool Enabled, string? Reason) EngineState(string id)
    {
        if (VoiceCatalog.Find(id) == null) return (false, "Unknown engine.");
        if (id == "orpheus" && !OrpheusConfirmed) return (false, VoiceCatalog.OrpheusOffReason);
        return (true, null);
    }

    // ---- profiles

    /// <summary>Returns the first problem with the values, or null. Nothing is saved when this is not null.</summary>
    public string? Validate(ProfilePayload p)
    {
        var engine = p.Engine?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(engine) || VoiceCatalog.Find(engine) == null) return "Pick one of the offered engines.";
        var (enabled, reason) = EngineState(engine);
        if (!enabled) return reason + ".";
        if (p.Speed is { } sp && (double.IsNaN(sp) || sp < MinSpeed || sp > MaxSpeed)) return $"Speed must be between {MinSpeed:0.0} and {MaxSpeed:0.0}.";
        if (p.Description is { } d && d.Length > MaxDescription) return $"The voice description can be at most {MaxDescription} characters.";
        if (p.Accent is { } a && Array.IndexOf(VoiceCatalog.Accents, a.Trim().ToLowerInvariant()) < 0) return "Pick one of the listed accents.";
        if (!string.IsNullOrWhiteSpace(p.Voice) && VoiceCatalog.FindVoice(engine, p.Voice.Trim()) == null) return "That voice is not offered by this engine.";
        if (engine == "qwen" && string.IsNullOrWhiteSpace(p.Description) && string.IsNullOrWhiteSpace(p.Voice)) return "Describe the voice you want, or pick a designed voice.";
        return null;
    }

    public async Task<AgentVoiceProfileDB?> GetAsync(long companyId, long agentId)
    {
        return await _db.AgentVoiceProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == agentId && x.CompanyId == companyId);
    }

    public async Task<AgentVoiceProfileDB> SaveAsync(long companyId, long agentId, long byUser, ProfilePayload p)
    {
        var row = await _db.AgentVoiceProfiles.FirstOrDefaultAsync(x => x.UserId == agentId && x.CompanyId == companyId);
        if (row == null) _db.AgentVoiceProfiles.Add(row = new AgentVoiceProfileDB { UserId = agentId, CompanyId = companyId });
        row.Engine = p.Engine!.Trim().ToLowerInvariant();
        row.Voice = string.IsNullOrWhiteSpace(p.Voice) ? null : p.Voice.Trim();
        row.Description = string.IsNullOrWhiteSpace(p.Description) ? null : p.Description.Trim();
        row.Accent = (p.Accent ?? "american").Trim().ToLowerInvariant();
        row.Speed = p.Speed ?? 1.0;
        row.UpdatedBy = byUser;
        row.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return row;
    }

    public async Task SetReferenceFlagAsync(long companyId, long agentId, long byUser, bool has)
    {
        var row = await _db.AgentVoiceProfiles.FirstOrDefaultAsync(x => x.UserId == agentId && x.CompanyId == companyId);
        if (row == null) _db.AgentVoiceProfiles.Add(row = new AgentVoiceProfileDB { UserId = agentId, CompanyId = companyId, Engine = "chatterbox", Voice = "reference", Accent = "other" });
        row.HasReference = has;
        row.UpdatedBy = byUser;
        row.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    /// <summary>
    /// Erases everything voice-related for an agent that is being deleted: the reference clip in the sidecar first (this
    /// throws VoiceException if the sidecar cannot confirm it, so the caller can stop and nothing is left orphaned),
    /// then the profile row.
    /// </summary>
    public async Task EraseAsync(long companyId, long agentId, CancellationToken ct = default)
    {
        var row = await _db.AgentVoiceProfiles.FirstOrDefaultAsync(x => x.UserId == agentId && x.CompanyId == companyId, ct);
        if (row == null) return;
        if (row.HasReference) await _client.DeleteReferenceAsync(ReferenceKey(companyId, agentId), ct);
        _db.AgentVoiceProfiles.Remove(row);
        await _db.SaveChangesAsync(ct);
    }

    public static string ReferenceKey(long companyId, long agentId) => $"c{companyId}-a{agentId}";

    /// <summary>Requests that make the sidecar generate audio; they have their own, lower rate limit.</summary>
    public static bool IsSpeechRequest(string method, string? path)
    {
        if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) return false;
        var p = (path ?? "").TrimEnd('/');
        return p.Equals("/voice/speak", StringComparison.OrdinalIgnoreCase) || p.EndsWith("/voice/status-update", StringComparison.OrdinalIgnoreCase);
    }

    public static object ProfileJson(AgentVoiceProfileDB? p) => p == null
        ? new { engine = VoiceCatalog.DefaultEngine, voice = "af_heart", description = (string?)null, accent = "american", speed = 1.0, hasReference = false, saved = false, updatedAt = (DateTime?)null }
        : new { engine = p.Engine, voice = p.Voice, description = p.Description, accent = p.Accent, speed = p.Speed, hasReference = p.HasReference, saved = true, updatedAt = (DateTime?)p.UpdatedAt };

    // ---- speaking

    private static string KokoroVoiceFor(string? accent) => accent == "british" ? "bf_emma" : "af_heart";

    /// <summary>The settings a request resolves to: an explicit engine wins, otherwise the agent's saved profile, otherwise the default.</summary>
    public async Task<(SidecarRequest Req, string? Accent, string? Problem)> ResolveAsync(long companyId, SpeakPayload p)
    {
        (SidecarRequest, string?, string?) Refuse(string problem) => (null!, null, problem);
        var text = (p.Text ?? "").Trim();
        if (text.Length == 0) return Refuse("Give the text to speak.");
        if (text.Length > MaxText) return Refuse($"The text can be at most {MaxText} characters.");
        if (p.Speed is { } sp && (double.IsNaN(sp) || sp < MinSpeed || sp > MaxSpeed)) return Refuse($"Speed must be between {MinSpeed:0.0} and {MaxSpeed:0.0}.");
        AgentVoiceProfileDB? profile = null;
        if (p.AgentId is long agent)
        {
            if (!await _db.ServicePrincipals.AsNoTracking().AnyAsync(s => s.UserId == agent && s.CompanyId == companyId)) return Refuse("That agent was not found.");
            profile = await GetAsync(companyId, agent);
        }
        var engine = (p.Engine ?? (p.Voice == null ? profile?.Engine : null) ?? VoiceCatalog.DefaultEngine).Trim().ToLowerInvariant();
        if (VoiceCatalog.Find(engine) == null) return Refuse("Pick one of the offered engines.");
        var (enabled, reason) = EngineState(engine);
        if (!enabled) return Refuse(reason + ".");
        var fromProfile = profile != null && profile.Engine == engine && p.Engine == null;
        var voice = p.Voice ?? (fromProfile ? profile!.Voice : null);
        if (voice != null && VoiceCatalog.FindVoice(engine, voice) == null) return Refuse("That voice is not offered by this engine.");
        var description = p.Description ?? (fromProfile ? profile!.Description : null) ?? (voice == null ? null : VoiceCatalog.FindVoice(engine, voice)?.Description);
        if (description != null && description.Length > MaxDescription) return Refuse($"The voice description can be at most {MaxDescription} characters.");
        if (engine == "kokoro") voice ??= KokoroVoiceFor(profile?.Accent);
        string? reference = null;
        if (engine == "chatterbox" && voice == "reference")
        {
            if (p.AgentId == null || !(profile?.HasReference ?? false)) return Refuse("This voice needs a reference clip: upload one on the agent's Voice tab first.");
            reference = ReferenceKey(companyId, p.AgentId.Value);
        }
        // The accent a Kokoro stand-in must keep: that of a voice named in the request, else the agent's saved one, else
        // that of the voice itself. A reference clip has no listed accent, so the saved one applies.
        var voiceAccent = voice == null ? null : VoiceCatalog.FindVoice(engine, voice)?.Accent;
        var named = p.Voice != null && Array.IndexOf(VoiceCatalog.Accents, voiceAccent) >= 0;
        var accent = named ? voiceAccent : profile?.Accent ?? voiceAccent;
        var speed = p.Speed ?? (fromProfile ? profile!.Speed : 1.0);
        var normalised = EmotionTags.Normalise(text, engine).Text;
        if (normalised.Length == 0) return Refuse("Nothing to speak after removing the tags.");
        return (new SidecarRequest(engine, normalised, voice, description, speed, reference), accent, null);
    }

    /// <summary>
    /// Speaks. A slower engine (real-time factor above 1 in the speed report) that is not done within the limit is replaced
    /// by Kokoro for that line, and the result says so; pass fallback=false to wait for the chosen engine (previews do).
    /// </summary>
    public async Task<Speech> SpeakAsync(SidecarRequest req, string rawText, bool allowFallback, string? accent, CancellationToken ct)
    {
        var slow = VoiceCatalog.Find(req.Engine)?.Slow ?? false;
        if (!slow || !allowFallback) return await _client.SpeakAsync(req, ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(SlowEngineSeconds));
        string why;
        try { return await _client.SpeakAsync(req, limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { why = $"{VoiceCatalog.Find(req.Engine)!.Name} took longer than {SlowEngineSeconds:0} s"; }
        catch (VoiceException e) when (e.Status == 503) { why = $"{VoiceCatalog.Find(req.Engine)!.Name} is not available"; }
        var kokoro = new SidecarRequest("kokoro", EmotionTags.Normalise(rawText, "kokoro").Text, KokoroVoiceFor(accent), null, req.Speed, null);
        var s = await _client.SpeakAsync(kokoro, ct);
        return s with { FellBack = true, FallbackReason = why + "; Kokoro spoke this line." };
    }

    // ---- sidecar state for the engine list

    public async Task<object> EnginesAsync(CancellationToken ct)
    {
        var health = await _client.HealthAsync(ct);
        var up = health != null;
        bool Avail(string id) =>
            up && health!.Value.TryGetProperty("engines", out var e) && e.TryGetProperty(id, out var x) && x.TryGetProperty("available", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.True;
        var engines = VoiceCatalog.Engines.Select(e =>
        {
            var (enabled, reason) = EngineState(e.Id);
            return new
            {
                id = e.Id, name = e.Name, licence = e.Licence, source = e.Source, kind = e.Kind, enabled,
                reason = !enabled ? reason : !up ? "Voice service is not running." : Avail(e.Id) ? null : "Model files are not installed.",
                ready = enabled && up && Avail(e.Id),
            };
        });
        var voices = VoiceCatalog.Voices.Select(v => new { engine = v.Engine, id = v.Id, label = v.Label, accent = v.Accent, gender = v.Gender, description = v.Description });
        return new { sidecar = up ? "up" : "down", defaultEngine = VoiceCatalog.DefaultEngine, sentence = VoiceCatalog.PreviewSentence, accents = VoiceCatalog.Accents, engines, voices, maxText = MaxText, maxDescription = MaxDescription };
    }

    // ---- status update

    /// <summary>A short status line built from the agent's real data in this company (about 10 seconds when spoken).</summary>
    public async Task<string?> StatusTextAsync(long companyId, long agentId)
    {
        var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == agentId && p.CompanyId == companyId);
        if (sp == null) return null;
        var user = await _db.Users.AsNoTracking().Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == agentId && u.Status != "deleted");
        if (user == null) return null;
        var now = DateTime.UtcNow;
        var secrets = await _db.ServicePrincipalSecrets.AsNoTracking().CountAsync(s => s.UserId == agentId && s.RevokedAt == null && s.ExpiresAt > now);
        // speak the short name only ("Atlas", not "Atlas · Factory Manager (AI agent)"): the title made updates run long
        var shortName = ValuePulse.Backend.API.Services.Auth.AgentRules.Split(user.Name).ShortName;
        var name = shortName.Length > 40 ? shortName[..40] : shortName;
        var role = user.Role?.Name is { Length: > 0 } r ? $"the {(r.Length > 40 ? r[..40] : r).Replace(" · ", " ")} role" : "its assigned role";
        var seen = sp.LastUsedAt is { } l
            ? (now - l).TotalDays < 1 ? "was last used today" : $"was last used {(int)(now - l).TotalDays} {((int)(now - l).TotalDays == 1 ? "day" : "days")} ago"
            : "have not been used yet";
        var state = user.Status == "active" ? "active" : "switched off";
        // about 30 words: Kokoro speaks this in roughly 10 to 13 seconds
        return $"Hello, this is {name} with a short status update. I am {state}, working with {role}. " +
               $"I have {secrets} active {(secrets == 1 ? "secret" : "secrets")} and {seen}. That is my update.";
    }
}

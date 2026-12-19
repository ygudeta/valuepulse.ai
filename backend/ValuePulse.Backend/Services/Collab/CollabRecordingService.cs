using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.AIModels;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

public sealed record CollabSegment(double Start, double End, string Text);

/// <summary>
/// CollabIQ recordings: the Companion (browser extension) or the CollabIQ page uploads a meeting's video plus a small
/// audio track. The video is saved as a WorkIQ file in "CollabIQ Recordings" on the company's storage; the audio is
/// transcribed (OpenAI speech-to-text, with timestamps); Claude writes the notes, saved as a WorkIQ document next to the
/// video; and, when the recording belongs to a CollabIQ meeting, the meeting's chat thread gets the links.
/// </summary>
public sealed partial class CollabRecordingService
{
    public const long MaxVideoBytes = 2L * 1024 * 1024 * 1024;
    private const long MaxTranscribeBytes = 25L * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    private readonly AppDbContext _db;
    private readonly WorkIqService _files;
    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _cfg;
    private readonly ILogger<CollabRecordingService> _log;

    public CollabRecordingService(AppDbContext db, WorkIqService files, IServiceScopeFactory scopes, IConfiguration cfg, ILogger<CollabRecordingService> log)
    { _db = db; _files = files; _scopes = scopes; _cfg = cfg; _log = log; }

    // ---- Companion keys ----

    public async Task<object> NewKeyAsync(long companyId, long userId, CancellationToken ct)
    {
        const string abc = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        var raw = "cq_" + string.Concat(RandomNumberGenerator.GetBytes(32).Select(b => abc[b % abc.Length]));
        _db.CollabCompanionKeys.Add(new CollabCompanionKeyDb { CompanyId = companyId, UserId = userId, KeyHash = Hash(raw), Prefix = raw[..7] });
        await _db.SaveChangesAsync(ct);
        return new { key = raw };
    }

    public async Task<List<object>> KeysAsync(long companyId, long userId, CancellationToken ct) =>
        (await _db.CollabCompanionKeys.Where(k => k.CompanyId == companyId && k.UserId == userId && k.RevokedAt == null)
            .OrderByDescending(k => k.CreatedDate).ToListAsync(ct))
        .Select(k => (object)new { id = k.Id, prefix = k.Prefix, createdDate = Utc(k.CreatedDate), lastUsedAt = k.LastUsedAt == null ? (DateTime?)null : Utc(k.LastUsedAt.Value) }).ToList();

    public async Task RevokeKeyAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        var k = await _db.CollabCompanionKeys.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId && x.UserId == userId, ct)
            ?? throw new CollabException(404, "Key not found.");
        k.RevokedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Who a Companion key belongs to, or null.</summary>
    public async Task<(long CompanyId, long UserId, string Name)?> CheckKeyAsync(string? raw, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(raw) || !raw.StartsWith("cq_")) return null;
        var h = Hash(raw.Trim());
        var k = await _db.CollabCompanionKeys.FirstOrDefaultAsync(x => x.KeyHash == h && x.RevokedAt == null, ct);
        if (k == null) return null;
        // a key only works while its person is active and may use the Companion (role, team or added permission)
        var person = await _db.Users.AsNoTracking().Where(u => u.Id == k.UserId && u.CompanyId == k.CompanyId).Select(u => new { u.Status }).FirstOrDefaultAsync(ct);
        if (person == null || !string.Equals(person.Status, "active", StringComparison.OrdinalIgnoreCase)) return null;
        using var accessScope = _scopes.CreateScope();
        var access = await accessScope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.EffectiveAccessService>().ForUserAsync(k.UserId);
        if (access == null || !access.Has("collabiq", "collabCompanion")) return null;
        k.LastUsedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        var name = await _db.Users.Where(u => u.Id == k.UserId).Select(u => u.Name ?? u.Email).FirstOrDefaultAsync(ct) ?? "";
        return (k.CompanyId, k.UserId, name);
    }

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    // ---- upload ----

    public async Task<object> UploadAsync(long companyId, long userId, string? title, DateTime? startedAt, int duration, string source, string? sourceUrl,
        IFormFile video, IFormFile? audio, Guid? meetingId, CancellationToken ct, IFormFile? thumb = null, IFormFile? camera = null,
        string? notesTo = null, string? language = null)
    {
        if (video.Length == 0) throw new CollabException(400, "The recording is empty.");
        if (video.Length > MaxVideoBytes) throw new CollabException(413, "Recordings are limited to 2 GB.");
        var start = DateTime.SpecifyKind((startedAt ?? DateTime.UtcNow).ToUniversalTime(), DateTimeKind.Utc);
        title = Clean(title);
        // a meeting captured by the Companion during one of the user's CollabIQ meetings belongs to it (a screen video
        // recorded in the page is the person's own, even if a meeting happens to be on)
        if (meetingId == null && source == "companion")
        {
            var at = DateTime.SpecifyKind(start.AddMinutes(2), DateTimeKind.Unspecified);
            var emails = await EmailsAsync(companyId, userId, ct);
            var around = await _db.CollabMeetings.Where(m => m.CompanyId == companyId && m.Status != "cancelled" && m.StartsAt <= at.AddMinutes(10) && m.EndsAt >= at).ToListAsync(ct);
            meetingId = around.FirstOrDefault(m => m.OrganizerUserId == userId || m.Attendees.Any(a => emails.Contains(a.Email)))?.Id;
            if (meetingId != null && (title.Length == 0 || title == "Recording")) title = around.First(m => m.Id == meetingId).Title;
        }
        if (title.Length == 0) title = "Recording";

        var folder = await CollabFolders.GetAsync(_db, _files, companyId, userId, CollabFolders.Recordings, ct);
        var stamp = start.ToString("yyyy-MM-dd HH.mm");
        Guid videoId, audioId = Guid.Empty;
        await using (var s = video.OpenReadStream())
            videoId = (await _files.CreateFileAsync(companyId, userId, folder, $"{title} · {stamp}{(video.ContentType?.StartsWith("audio") == true ? " (audio)" : "")}.webm", s, ct, MaxVideoBytes,
                video.ContentType?.StartsWith("audio") == true ? "audio/webm" : "video/webm")).Id;
        if (audio is { Length: > 0 })
        {
            var sub = await CollabFolders.GetAsync(_db, _files, companyId, userId, CollabFolders.Media, ct);
            await using var s = audio.OpenReadStream();
            audioId = (await _files.CreateFileAsync(companyId, userId, sub, $"{title} · {stamp} (audio).webm", s, ct, 200L * 1024 * 1024, "audio/webm")).Id;
        }
        Guid? thumbId = null;
        if (thumb is { Length: > 0 and < 5_000_000 })
        {
            var sub = await CollabFolders.GetAsync(_db, _files, companyId, userId, CollabFolders.Media, ct);
            await using var s = thumb.OpenReadStream();
            thumbId = (await _files.CreateFileAsync(companyId, userId, sub, $"{title} · {stamp} (thumbnail).jpg", s, ct, 5_000_000, "image/jpeg")).Id;
        }
        Guid? cameraId = null;
        if (camera is { Length: > 0 })
        {
            var sub = await CollabFolders.GetAsync(_db, _files, companyId, userId, CollabFolders.Media, ct);
            await using var s = camera.OpenReadStream();
            cameraId = (await _files.CreateFileAsync(companyId, userId, sub, $"{title} · {stamp} (camera).webm", s, ct, MaxVideoBytes, "video/webm")).Id;
        }
        var r = new CollabRecordingDb
        {
            ThumbFileId = thumbId, CameraFileId = cameraId,
            Id = Guid.NewGuid(), CompanyId = companyId, UserId = userId, MeetingId = meetingId, Title = title, Source = source,
            SourceUrl = sourceUrl?.Length > 1000 ? sourceUrl[..1000] : sourceUrl, StartedAt = start, DurationSeconds = Math.Max(0, duration),
            VideoFileId = videoId, AudioFileId = audioId == Guid.Empty ? null : audioId, Status = "transcribing",
            NotesTo = notesTo is "host" or "everyone" ? notesTo : null,
            Language = string.IsNullOrWhiteSpace(language) || language == "auto" ? null : language.Trim().ToLowerInvariant()[..Math.Min(language.Trim().Length, 16)],
        };
        _db.CollabRecordings.Add(r);
        await _db.SaveChangesAsync(ct);
        Process(r.Id);
        return Dto(r);
    }

    private async Task<HashSet<string>> EmailsAsync(long companyId, long userId, CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var login = await _db.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        if (login != null) set.Add(login.ToLowerInvariant());
        var box = await _db.CollabMailboxes.Where(x => x.UserId == userId && x.CompanyId == companyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
        if (box != null) set.Add(box);
        return set;
    }


    private static string Clean(string? t)
    {
        var s = (t ?? "").Trim();
        foreach (var suffix in new[] { " | Microsoft Teams", " - Google Meet", " | Jitsi Meet", " - Zoom" })
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) s = s[..^suffix.Length].Trim();
        return s.Length > 200 ? s[..200] : s;
    }

    // ---- processing (in the background) ----

    public void Process(Guid id) => _ = Task.Run(async () =>
    {
        using var scope = _scopes.CreateScope();
        var self = scope.ServiceProvider.GetRequiredService<CollabRecordingService>();
        try { await self.RunAsync(id, CancellationToken.None); }
        catch (Exception ex) { _log.LogError(ex, "CollabIQ recording {Id} failed", id); }
    });

    private async Task RunAsync(Guid id, CancellationToken ct)
    {
        var r = await _db.CollabRecordings.FirstAsync(x => x.Id == id, ct);
        try
        {
            r.Status = "transcribing"; r.Error = null; await _db.SaveChangesAsync(ct);
            var segments = await TranscribeAsync(r, ct);
            r.Transcript = JsonSerializer.Serialize(segments, Json);
            r.Status = "summarizing"; await _db.SaveChangesAsync(ct);

            var notes = await NotesAsync(r, segments, ct);
            r.Summary = notes.Summary;
            r.NotesJson = JsonSerializer.Serialize(notes, Json);
            // a recording named after the tab or "Recording" gets the AI title (Loom-style); meeting names stay
            if (!string.IsNullOrWhiteSpace(notes.Title) && r.MeetingId == null && (r.Title is "Recording" or "Instant meeting" || System.Text.RegularExpressions.Regex.IsMatch(r.Title, @"^(screen|window|web-contents)[:/]|localhost|^Entire screen", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                r.Title = notes.Title!.Trim().Trim('"');
            var folder = await CollabFolders.GetAsync(_db, _files, r.CompanyId, r.UserId, CollabFolders.Notes, ct);
            var doc = NotesDoc(r, notes, segments);
            // processed again: the new notes replace the old document (which goes to WorkIQ's trash)
            if (r.NotesFileId is Guid old && await _db.WorkIqFiles.FirstOrDefaultAsync(f => f.Id == old, ct) is { } oldFile) oldFile.TrashedAt = DateTime.UtcNow;
            using (var ms = new MemoryStream(WorkFiles.Docx(doc)))
                r.NotesFileId = (await _files.CreateFileAsync(r.CompanyId, r.UserId, folder, $"Notes · {r.Title} · {Utc(r.StartedAt):yyyy-MM-dd HH.mm}.docx", ms, ct)).Id;
            r.Status = "ready"; await _db.SaveChangesAsync(ct);

            if (r.MeetingId is Guid mid)
            {
                var chat = _scopes.CreateScope().ServiceProvider.GetRequiredService<CollabChatService>();
                var thread = await chat.MeetingThreadAsync(r.CompanyId, mid, ct);
                await chat.PostSystemAsync(r.CompanyId, thread, $"Recording and notes are ready.\n\n{notes.Summary}",
                    new List<CollabLink> { new("recording", r.Id.ToString(), r.Title), new("file", r.NotesFileId!.Value.ToString(), "Meeting notes") }, ct);
            }
            if (r.NotesTo != null) await EmailNotesAsync(r, notes, CancellationToken.None);
        }
        catch (Exception ex)
        {
            r.Status = "failed"; r.Error = ex is CollabException ? ex.Message : $"Processing failed: {ex.Message}";
            await _db.SaveChangesAsync(CancellationToken.None);
            if (ex is not CollabException) throw;
        }
    }

    private static string LanguageName(string code)
    {
        try { return System.Globalization.CultureInfo.GetCultureInfo(code).EnglishName; } catch { return code; }
    }

    /// <summary>"Send notes to": the organizer (host) or everyone invited get the notes by email from the person who
    /// took them (their CollabIQ mailbox).</summary>
    private async Task EmailNotesAsync(CollabRecordingDb r, Notes notes, CancellationToken ct)
    {
        try
        {
            if (r.MeetingId is not Guid mid) return;
            var meeting = await _db.CollabMeetings.FirstOrDefaultAsync(m => m.Id == mid, ct);
            if (meeting == null) return;
            var to = new List<string>();
            var organizerBox = await _db.CollabMailboxes.Where(x => x.UserId == meeting.OrganizerUserId && x.CompanyId == r.CompanyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
            if (organizerBox != null) to.Add(organizerBox);
            if (r.NotesTo == "everyone") to.AddRange(meeting.Attendees.Select(a => a.Email));
            var mine = await _db.CollabMailboxes.Where(x => x.UserId == r.UserId && x.CompanyId == r.CompanyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
            to = to.Where(x => !string.Equals(x, mine, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (to.Count == 0 || mine == null) return;
            string e(string x) => System.Net.WebUtility.HtmlEncode(x);
            var html = new StringBuilder($"<p>Notes from <b>{e(meeting.Title)}</b>, taken by PulseIQ.</p><h3>Summary</h3><p>{e(notes.Summary)}</p>");
            if (notes.Decisions.Count > 0) html.Append("<h3>Decisions</h3><ul>").Append(string.Concat(notes.Decisions.Select(d => $"<li>{e(d)}</li>"))).Append("</ul>");
            if (notes.ActionItems.Count > 0)
                html.Append("<h3>Action items</h3><ul>").Append(string.Concat(notes.ActionItems.Select(a =>
                    $"<li>{e(a.Task)}{(a.Owner != null ? $" — <b>{e(a.Owner)}</b>" : "")}{(a.Due != null ? $" ({e(a.Due)})" : "")}</li>"))).Append("</ul>");
            if (notes.Questions.Count > 0) html.Append("<h3>Open questions</h3><ul>").Append(string.Concat(notes.Questions.Select(q => $"<li>{e(q)}</li>"))).Append("</ul>");
            if (_cfg["Collab:AppUrl"] is { Length: > 0 } app)
                html.Append($"<p><a href=\"{app.TrimEnd('/')}/collab/recordings?r={r.Id}\">Open the recording, transcript and full notes in CollabIQ</a></p>");
            var mail = _scopes.CreateScope().ServiceProvider.GetRequiredService<CollabMailService>();
            await mail.SendAsync(r.CompanyId, r.UserId, new CollabSendInput { Automated = true,To = to, Subject = $"Notes: {meeting.Title}", Html = html.ToString() }, ct);
        }
        catch (Exception ex) { _log.LogWarning("CollabIQ: notes for {Id} not emailed: {Message}", r.Id, ex.Message); }
    }

    private async Task<List<CollabSegment>> TranscribeAsync(CollabRecordingDb r, CancellationToken ct)
    {
        var key = _cfg["OpenAI:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? _cfg["OpenAi:Key"];
        if (string.IsNullOrWhiteSpace(key)) throw new CollabException(503, "Transcripts need a speech-to-text key (OpenAI) on the server.");
        var fileId = r.AudioFileId ?? r.VideoFileId ?? throw new CollabException(400, "Nothing to transcribe.");
        // runs in the background with nobody signed in: an agent's own recording counts against its budget
        using (var budget = _scopes.CreateScope())
            if (budget.ServiceProvider.GetService<ValuePulse.Backend.API.Services.Auth.AgentSpend>() is { } spend)
                await spend.EnsureWithinBudgetAsync(r.UserId);
        var (content, _, _) = await _files.ReadAsync(r.CompanyId, r.UserId, fileId, ct);
        using var buffer = new MemoryStream();
        await using (content) await content.CopyToAsync(buffer, ct);
        if (buffer.Length > MaxTranscribeBytes)
            throw new CollabException(413, "This recording's audio is over 25 MB (about 1¾ hours); long recordings aren't transcribed yet.");
        if (buffer.Length < 2000) return new();
        buffer.Position = 0;

        using var form = new MultipartFormDataContent();
        var (ext, mime) = Sniff(buffer.GetBuffer());
        var file = new StreamContent(buffer);
        file.Headers.ContentType = new MediaTypeHeaderValue(mime);
        form.Add(file, "file", "meeting." + ext);
        // whisper-1 is the model that returns timestamped segments
        form.Add(new StringContent(_cfg["Collab:TranscribeModel"] ?? "whisper-1"), "model");
        form.Add(new StringContent("verbose_json"), "response_format");
        form.Add(new StringContent("segment"), "timestamp_granularities[]");
        form.Add(new StringContent($"A business meeting: {r.Title}."), "prompt");
        if (r.Language is { Length: 2 } lang) form.Add(new StringContent(lang), "language");
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/audio/transcriptions") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var res = await Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            _log.LogWarning("CollabIQ transcription failed: {Status} {Body}", (int)res.StatusCode, body.Length > 300 ? body[..300] : body);
            throw new CollabException(502, "The speech-to-text service couldn't transcribe this recording.");
        }
        using var doc = JsonDocument.Parse(body);
        var list = new List<CollabSegment>();
        if (doc.RootElement.TryGetProperty("segments", out var segs) && segs.ValueKind == JsonValueKind.Array)
            foreach (var s in segs.EnumerateArray())
            {
                var text = s.GetProperty("text").GetString()?.Trim() ?? "";
                // Whisper invents words on silence and noise ("Thanks for watching", other languages). Its own rule: a
                // segment is silence when it's likely not speech AND the words are an unsure guess (no_speech_prob alone
                // is high on clear synthetic or studio speech); very repetitive text is a looping hallucination
                var noSpeech = s.TryGetProperty("no_speech_prob", out var ns) ? ns.GetDouble() : 0;
                var logProb = s.TryGetProperty("avg_logprob", out var lp) ? lp.GetDouble() : 0;
                var ratio = s.TryGetProperty("compression_ratio", out var cr) ? cr.GetDouble() : 1;
                if ((noSpeech > 0.6 && logProb < -0.7) || logProb < -1.2 || ratio > 2.4)
                {
                    _log.LogInformation("CollabIQ transcript: dropped as likely not speech ({NoSpeech:0.00}/{LogProb:0.00}): {Text}", noSpeech, logProb, text.Length > 80 ? text[..80] : text);
                    continue;
                }
                if (text.Length > 0) list.Add(new CollabSegment(Math.Round(s.GetProperty("start").GetDouble(), 1), Math.Round(s.GetProperty("end").GetDouble(), 1), text));
            }
        else if (doc.RootElement.TryGetProperty("text", out var t) && t.GetString() is { Length: > 0 } all)
            list.Add(new CollabSegment(0, r.DurationSeconds, all.Trim()));
        return list;
    }

    /// <summary>The audio's real format from its first bytes (uploads can be labelled wrongly).</summary>
    private static (string Ext, string Mime) Sniff(byte[] b)
    {
        if (b.Length >= 4 && b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return ("webm", "audio/webm");
        if (b.Length >= 12 && b[4] == (byte)'f' && b[5] == (byte)'t' && b[6] == (byte)'y' && b[7] == (byte)'p') return ("m4a", "audio/mp4");
        if (b.Length >= 4 && b[0] == (byte)'O' && b[1] == (byte)'g' && b[2] == (byte)'g' && b[3] == (byte)'S') return ("ogg", "audio/ogg");
        if (b.Length >= 4 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F') return ("wav", "audio/wav");
        if (b.Length >= 4 && b[0] == (byte)'f' && b[1] == (byte)'L' && b[2] == (byte)'a' && b[3] == (byte)'C') return ("flac", "audio/flac");
        if (b.Length >= 3 && ((b[0] == (byte)'I' && b[1] == (byte)'D' && b[2] == (byte)'3') || (b[0] == 0xFF && (b[1] & 0xE0) == 0xE0))) return ("mp3", "audio/mpeg");
        return ("webm", "audio/webm");
    }

    private sealed class Notes
    {
        public string? Title { get; set; }
        public List<Chapter> Chapters { get; set; } = new();
        public string Summary { get; set; } = "";
        public List<string> Decisions { get; set; } = new();
        public List<ActionItem> ActionItems { get; set; } = new();
        public List<string> Questions { get; set; } = new();
        public List<string> Topics { get; set; } = new();
    }
    private sealed class ActionItem { public string Task { get; set; } = ""; public string? Owner { get; set; } public string? Due { get; set; } public double? At { get; set; } }
    private sealed class Chapter { public double Start { get; set; } public string Title { get; set; } = ""; }

    private async Task<Notes> NotesAsync(CollabRecordingDb r, List<CollabSegment> segments, CancellationToken ct)
    {
        if (segments.Count == 0) return new Notes { Summary = "No speech was detected in this recording." };
        var words = segments.Sum(x => x.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        if (words < 25) return new Notes { Summary = "Too little was said in this recording to write notes. The transcript is below." };
        var meeting = r.MeetingId == null ? null : await _db.CollabMeetings.Where(m => m.Id == r.MeetingId).Select(m => new { m.Agenda, m.Attendees }).FirstOrDefaultAsync(ct);
        var sb = new StringBuilder();
        sb.AppendLine("You write meeting notes from a transcript. Be accurate: only state what was said. Use the speakers' own terms for products, metrics and names.");
        sb.AppendLine("Write about the meeting, not about the transcript: never comment on its length, language or quality. Write in the language the meeting was held in. If nothing of substance was discussed, the summary says so in one sentence.");
        sb.AppendLine("Return JSON only, no prose around it, with this shape:");
        sb.AppendLine("{\"title\": \"a short specific title, 3-8 words\", \"summary\": \"3-6 sentences: purpose, main points, outcome\", \"chapters\": [{\"start\": seconds, \"title\": \"2-5 words\"}], \"decisions\": [\"…\"], \"actionItems\": [{\"task\": \"…\", \"owner\": \"name or null\", \"due\": \"date/when or null\", \"at\": seconds}], \"questions\": [\"open questions left unanswered\"], \"topics\": [\"short topic labels\"]}");
        sb.AppendLine("Chapters: where the topic changes, using the transcript's [m:ss] times, first one at 0; 2-8 of them for recordings over a minute, else one.");
        sb.AppendLine("Empty arrays are fine. Don't invent owners or dates.");
        if (r.Language != null) sb.AppendLine($"Write the notes in this language: {LanguageName(r.Language)}.");
        sb.AppendLine($"\nMeeting: {r.Title}");
        if (meeting?.Agenda is { } ag) sb.AppendLine($"Agenda:\n{ag}");
        if (meeting?.Attendees is { Count: > 0 } at) sb.AppendLine("Invited: " + string.Join(", ", at.Select(a => a.Name ?? a.Email)));
        sb.AppendLine("\nTranscript:");
        foreach (var s in segments) sb.AppendLine($"[{Clock(s.Start)}] {s.Text}");
        var text = sb.ToString();
        if (text.Length > 400_000) text = text[..400_000];

        var ai = _scopes.CreateScope().ServiceProvider.GetRequiredService<OpenAIService>();
        var raw = await ai.GetChatCompletionAsync(text, new AiModelRequestContext
        {
            CompanyId = r.CompanyId, UserId = r.UserId, ComponentId = "collab-notes", ComponentName = "CollabIQ Meeting Notes", TierKey = "tier2", MaxTokens = 4000,
        }, ct);
        var json = raw.Trim();
        var a = json.IndexOf('{'); var b = json.LastIndexOf('}');
        if (a >= 0 && b > a) json = json[a..(b + 1)];
        try { return JsonSerializer.Deserialize<Notes>(json, Json) ?? new Notes { Summary = raw.Trim() }; }
        catch { return new Notes { Summary = raw.Trim() }; }
    }

    private static WorkDoc NotesDoc(CollabRecordingDb r, Notes n, List<CollabSegment> segments)
    {
        string Bullets(IEnumerable<string> items, string empty) { var l = items.Where(x => !string.IsNullOrWhiteSpace(x)).ToList(); return l.Count == 0 ? empty : string.Join("\n", l.Select(x => "- " + x)); }
        var doc = new WorkDoc
        {
            Kind = "document", Format = "docx", Title = r.Title,
            Subtitle = "Meeting notes by CollabIQ", Date = Utc(r.StartedAt).ToString("dddd d MMMM yyyy, HH:mm 'UTC'"),
        };
        doc.Sections.Add(new WorkSection { Heading = "Summary", Markdown = n.Summary });
        if (n.Chapters.Count > 1) doc.Sections.Add(new WorkSection { Heading = "Chapters", Markdown = string.Join("\n", n.Chapters.Select(c => $"- **{Clock(c.Start)}** {c.Title}")) });
        doc.Sections.Add(new WorkSection { Heading = "Decisions", Markdown = Bullets(n.Decisions, "No decisions were recorded.") });
        doc.Sections.Add(new WorkSection
        {
            Heading = "Action items",
            Markdown = n.ActionItems.Count == 0 ? "No action items were recorded."
                : string.Join("\n", n.ActionItems.Select(x => $"- {x.Task}" + (x.Owner is { Length: > 0 } o ? $" — **{o}**" : "") + (x.Due is { Length: > 0 } d ? $" (due {d})" : ""))),
        });
        if (n.Questions.Count > 0) doc.Sections.Add(new WorkSection { Heading = "Open questions", Markdown = Bullets(n.Questions, "") });
        doc.Sections.Add(new WorkSection { Heading = "Transcript", Markdown = string.Join("\n\n", segments.Select(s => $"**{Clock(s.Start)}** {s.Text}")) });
        return doc;
    }

    private static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    // ---- reading ----

    public async Task<List<object>> ListAsync(long companyId, long userId, CancellationToken ct)
    {
        var emails = await EmailsAsync(companyId, userId, ct);
        var rows = await _db.CollabRecordings.Where(x => x.CompanyId == companyId).OrderByDescending(x => x.StartedAt).Take(300).ToListAsync(ct);
        // mine, and recordings of meetings I was in
        var meetingIds = rows.Where(x => x.UserId != userId && x.MeetingId != null).Select(x => x.MeetingId!.Value).Distinct().ToList();
        var mine = (await _db.CollabMeetings.Where(m => meetingIds.Contains(m.Id)).ToListAsync(ct))
            .Where(m => m.OrganizerUserId == userId || m.Attendees.Any(a => emails.Contains(a.Email))).Select(m => m.Id).ToHashSet();
        var names = await _db.Users.Where(u => rows.Select(x => x.UserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
        var counts = await _db.CollabRecordingComments.Where(c => rows.Select(x => x.Id).Contains(c.RecordingId)).GroupBy(c => c.RecordingId)
            .Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var seen = rows.Where(x => x.UserId == userId || x.Visibility == "company" || (x.MeetingId != null && mine.Contains(x.MeetingId.Value))).ToList();
        var cuts = await CollabTrims.ForAsync(_db, seen.Select(x => x.Id), ct);
        var cutIds = cuts.Keys.ToList();
        var cached = await _db.CollabRecordingTrimSummaries.AsNoTracking().Where(x => cutIds.Contains(x.RecordingId)).ToDictionaryAsync(x => x.RecordingId, ct);
        return seen
            .Select(x => (object)new { recording = cuts.TryGetValue(x.Id, out var cut) ? Dto(x, true, cached.GetValueOrDefault(x.Id) is { } c && c.TrimKey == CollabTrims.Key(cut) ? c.Summary : null) : Dto(x), owner = names.GetValueOrDefault(x.UserId), comments = counts.GetValueOrDefault(x.Id), mine = x.UserId == userId }).ToList();
    }

    public async Task<object> GetAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        var cuts = await CutsAsync(r.Id, ct);
        var transcript = CollabTrims.Apply(Segments(r), cuts);
        var shown = await NotesForAsync(r, cuts, ct);
        JsonElement? notes = shown.NotesJson == null ? null : JsonSerializer.Deserialize<JsonElement>(shown.NotesJson);
        var owner = await _db.Users.Where(u => u.Id == r.UserId).Select(u => u.Name ?? u.Email).FirstOrDefaultAsync(ct);
        var meeting = r.MeetingId == null ? null : await _db.CollabMeetings.Where(m => m.Id == r.MeetingId).Select(m => new { m.Id, m.Title }).FirstOrDefaultAsync(ct);
        var comments = await CommentsAsync(r.Id, ct, cuts);
        return new
        {
            recording = shown.Trimmed ? Dto(r, true, shown.Summary) : Dto(r), transcript, notes, owner, mine = r.UserId == userId, meeting, comments, viewers = await ViewersAsync(r, userId, ct),
            trims = await TrimStateAsync(r, userId, ct), summaryPending = shown.Pending,
        };
    }

    public async Task<CollabRecordingDb> VisibleAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await _db.CollabRecordings.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct) ?? throw new CollabException(404, "Recording not found.");
        if (r.UserId == userId || r.Visibility == "company") return r;
        if (r.MeetingId is Guid mid)
        {
            var emails = await EmailsAsync(companyId, userId, ct);
            var m = await _db.CollabMeetings.FirstOrDefaultAsync(x => x.Id == mid, ct);
            if (m != null && (m.OrganizerUserId == userId || m.Attendees.Any(a => emails.Contains(a.Email)))) return r;
        }
        throw new CollabException(403, "This recording isn't shared with you.");
    }

    /// <summary>The video (stored as a WorkIQ file owned by whoever recorded it).</summary>
    public async Task<(Stream Content, string ContentType)> VideoAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        var (content, _, type) = await _files.ReadAsync(r.CompanyId, r.UserId, r.VideoFileId ?? throw new CollabException(404, "No video."), ct);
        if (content.CanSeek) return (content, type);
        var ms = new MemoryStream();
        await using (content) await content.CopyToAsync(ms, ct);
        ms.Position = 0;
        return (ms, type);
    }

    public async Task<object> RetryAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        if (r.UserId != userId) throw new CollabException(403, "Only the person who recorded it can do that.");
        r.Status = "transcribing"; r.Error = null;
        await _db.SaveChangesAsync(ct);
        Process(r.Id);
        return Dto(r);
    }

    public async Task DeleteAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        if (r.UserId != userId) throw new CollabException(403, "Only the person who recorded it can delete it.");
        // the files go to WorkIQ's trash, where they can still be restored
        var ids = new[] { r.VideoFileId, r.AudioFileId, r.NotesFileId, r.ThumbFileId, r.CameraFileId }.Where(x => x != null).Select(x => x!.Value).ToList();
        _db.CollabRecordingComments.RemoveRange(_db.CollabRecordingComments.Where(c => c.RecordingId == r.Id));
        _db.CollabRecordingViews.RemoveRange(_db.CollabRecordingViews.Where(v => v.RecordingId == r.Id));
        _db.CollabRecordingTrims.RemoveRange(_db.CollabRecordingTrims.Where(v => v.RecordingId == r.Id));
        _db.CollabRecordingClips.RemoveRange(_db.CollabRecordingClips.Where(v => v.RecordingId == r.Id));
        _db.CollabRecordingTrimSummaries.RemoveRange(_db.CollabRecordingTrimSummaries.Where(v => v.RecordingId == r.Id));
        foreach (var f in await _db.WorkIqFiles.Where(f => ids.Contains(f.Id)).ToListAsync(ct)) f.TrashedAt = DateTime.UtcNow;
        _db.CollabRecordings.Remove(r);
        await _db.SaveChangesAsync(ct);
    }

    // ---- viewing, comments, sharing, asking ----

    public async Task<(Stream Content, string ContentType)> CameraAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        var (content, _, type) = await _files.ReadAsync(r.CompanyId, r.UserId, r.CameraFileId ?? throw new CollabException(404, "No camera."), ct);
        if (content.CanSeek) return (content, type);
        var ms = new MemoryStream();
        await using (content) await content.CopyToAsync(ms, ct);
        ms.Position = 0;
        return (ms, type);
    }

    public async Task<(Stream Content, string ContentType)> ThumbAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        var (content, _, type) = await _files.ReadAsync(r.CompanyId, r.UserId, r.ThumbFileId ?? throw new CollabException(404, "No thumbnail."), ct);
        return (content, type);
    }

    private async Task<List<object>> CommentsAsync(Guid id, CancellationToken ct, List<CollabRange>? cuts = null)
    {
        var rows = await _db.CollabRecordingComments.Where(c => c.RecordingId == id).OrderBy(c => c.AtSeconds).ThenBy(c => c.Id).ToListAsync(ct);
        cuts ??= await CutsAsync(id, ct);
        if (cuts.Count > 0) rows = rows.Where(c => !CollabTrims.IsCut(c.AtSeconds, cuts)).ToList();
        var names = await _db.Users.Where(u => rows.Select(x => x.UserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
        return rows.Select(c => (object)new { id = c.Id, userId = c.UserId, author = names.GetValueOrDefault(c.UserId) ?? "Someone", at = c.AtSeconds, body = c.Body, emoji = c.Emoji, createdAt = Utc(c.CreatedAt) }).ToList();
    }

    public async Task<List<object>> CommentAsync(long companyId, long userId, Guid id, double at, string? body, string? emoji, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        body = string.IsNullOrWhiteSpace(body) ? null : body.Trim();
        emoji = string.IsNullOrWhiteSpace(emoji) ? null : emoji.Trim();
        if (body == null && emoji == null) throw new CollabException(400, "Write a comment or pick an emoji.");
        if (body?.Length > 4000) throw new CollabException(400, "Comments are limited to 4,000 characters.");
        _db.CollabRecordingComments.Add(new CollabRecordingCommentDb { RecordingId = r.Id, UserId = userId, AtSeconds = Math.Max(0, Math.Round(at, 1)), Body = body, Emoji = emoji?.Length > 32 ? emoji[..32] : emoji });
        await _db.SaveChangesAsync(ct);
        return await CommentsAsync(r.Id, ct);
    }

    public async Task<List<object>> DeleteCommentAsync(long companyId, long userId, Guid id, long commentId, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        var c = await _db.CollabRecordingComments.FirstOrDefaultAsync(x => x.Id == commentId && x.RecordingId == r.Id, ct) ?? throw new CollabException(404, "Comment not found.");
        if (c.UserId != userId && r.UserId != userId) throw new CollabException(403, "You can only delete your own comments.");
        _db.CollabRecordingComments.Remove(c);
        await _db.SaveChangesAsync(ct);
        return await CommentsAsync(r.Id, ct);
    }

    /// <summary>Someone watched (the owner's own views don't count).</summary>
    public async Task<object> ViewAsync(long companyId, long userId, Guid id, double watched, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        if (r.UserId == userId) return new { ok = true };
        var v = await _db.CollabRecordingViews.FirstOrDefaultAsync(x => x.RecordingId == id && x.UserId == userId, ct);
        if (v == null) { _db.CollabRecordingViews.Add(new CollabRecordingViewDb { RecordingId = id, UserId = userId, WatchedSeconds = watched }); r.ViewCount++; }
        else { v.LastViewedAt = DateTime.UtcNow; v.WatchedSeconds = Math.Max(v.WatchedSeconds, watched); }
        await _db.SaveChangesAsync(ct);
        return new { ok = true };
    }

    private async Task<List<object>> ViewersAsync(CollabRecordingDb r, long userId, CancellationToken ct)
    {
        if (r.UserId != userId) return new();
        var rows = await _db.CollabRecordingViews.Where(v => v.RecordingId == r.Id).OrderByDescending(v => v.LastViewedAt).ToListAsync(ct);
        var names = await _db.Users.Where(u => rows.Select(x => x.UserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
        return rows.Select(v => (object)new { name = names.GetValueOrDefault(v.UserId), at = Utc(v.LastViewedAt), watched = Math.Min(1, r.DurationSeconds > 0 ? v.WatchedSeconds / r.DurationSeconds : 0) }).ToList();
    }

    public async Task<object> UpdateAsync(long companyId, long userId, Guid id, string? title, string? visibility, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        if (r.UserId != userId) throw new CollabException(403, "Only the person who recorded it can change it.");
        if (!string.IsNullOrWhiteSpace(title)) r.Title = title.Trim().Length > 300 ? title.Trim()[..300] : title.Trim();
        if (visibility is "private" or "company") r.Visibility = visibility;
        await _db.SaveChangesAsync(ct);
        var cuts = await CutsAsync(r.Id, ct);
        return cuts.Count == 0 ? Dto(r) : Dto(r, true, (await NotesForAsync(r, cuts, ct)).Summary);
    }

    /// <summary>Ask the recording: an answer from the transcript, citing [m:ss] moments.</summary>
    public async Task<object> AskAsync(long companyId, long userId, Guid id, string question, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        question = (question ?? "").Trim();
        if (question.Length == 0) throw new CollabException(400, "Ask a question.");
        var segments = await TrimmedSegmentsAsync(r, ct);
        if (segments.Count == 0) throw new CollabException(409, "This recording has no transcript yet.");
        var sb = new StringBuilder();
        sb.AppendLine("Answer the question using only this recording's transcript. Be brief (1-4 sentences or a short list).");
        sb.AppendLine("After each fact, cite the moment as [m:ss] exactly as written in the transcript. If the transcript doesn't say, answer: \"The recording doesn't cover that.\"");
        sb.AppendLine($"\nRecording: {r.Title}\nTranscript:");
        foreach (var x in segments) sb.AppendLine($"[{Clock(x.Start)}] {x.Text}");
        sb.AppendLine($"\nQuestion: {question}");
        var ai = _scopes.CreateScope().ServiceProvider.GetRequiredService<OpenAIService>();
        var answer = await ai.GetChatCompletionAsync(sb.ToString().Length > 400_000 ? sb.ToString()[..400_000] : sb.ToString(), new AiModelRequestContext
        {
            CompanyId = companyId, UserId = userId, ComponentId = "collab-notes", ComponentName = "CollabIQ Meeting Notes", TierKey = "tier2", MaxTokens = 800,
        }, ct);
        return new { answer = answer.Trim() };
    }

    private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);

    /// <param name="trimmed">ranges are skipped: the original summary and the notes document (which holds the full transcript) are not shown</param>
    private static object Dto(CollabRecordingDb r, bool trimmed = false, string? trimmedSummary = null) => new
    {
        id = r.Id, title = r.Title, source = r.Source, sourceUrl = r.SourceUrl, startedAt = Utc(r.StartedAt), durationSeconds = r.DurationSeconds,
        meetingId = r.MeetingId, videoFileId = r.VideoFileId, notesFileId = trimmed ? null : r.NotesFileId, summary = trimmed ? trimmedSummary : r.Summary, status = r.Status, error = r.Error,
        createdDate = Utc(r.CreatedDate), userId = r.UserId, hasThumb = r.ThumbFileId != null, hasCamera = r.CameraFileId != null, visibility = r.Visibility, viewCount = r.ViewCount,
    };
}

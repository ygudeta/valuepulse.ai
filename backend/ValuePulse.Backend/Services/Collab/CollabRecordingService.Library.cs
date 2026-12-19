using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Collab;

public sealed record CollabRange(double Start, double End);

/// <summary>The one place where a trim (skipped ranges) is applied to a recording's text. Transcript, search, Ask,
/// summary and the AI answers all go through here, so a cut minute cannot come back through another door.</summary>
public static class CollabTrims
{
    public static List<CollabRange> Merge(IEnumerable<CollabRange> ranges)
    {
        var list = new List<CollabRange>();
        foreach (var r in ranges.OrderBy(x => x.Start))
        {
            if (list.Count > 0 && r.Start <= list[^1].End) list[^1] = new CollabRange(list[^1].Start, Math.Max(list[^1].End, r.End));
            else list.Add(r);
        }
        return list;
    }

    /// <summary>Lines that touch a skipped range are left out.</summary>
    public static List<CollabSegment> Apply(List<CollabSegment> segments, List<CollabRange> cuts) =>
        cuts.Count == 0 ? segments : segments.Where(s => !cuts.Any(c => s.Start < c.End && s.End > c.Start)).ToList();

    public static bool IsCut(double at, List<CollabRange> cuts) => cuts.Any(c => at >= c.Start && at < c.End);

    public static string Key(List<CollabRange> cuts) => string.Join(";", cuts.Select(c => $"{c.Start:0.##}-{c.End:0.##}"));

    /// <summary>The active (not undone) ranges of each recording, merged.</summary>
    public static async Task<Dictionary<Guid, List<CollabRange>>> ForAsync(ValuePulse.Backend.Repository.AppDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new();
        var rows = await db.CollabRecordingTrims.AsNoTracking().Where(t => list.Contains(t.RecordingId) && t.UndoneAt == null).ToListAsync(ct);
        return rows.GroupBy(t => t.RecordingId).ToDictionary(g => g.Key, g => Merge(g.Select(t => new CollabRange(t.StartSeconds, t.EndSeconds))));
    }

    /// <summary>
    /// The notes (summary and action items) other features may show for a recording: the stored ones when nothing is
    /// skipped; for a trimmed recording only the notes written from its trimmed transcript (for the current trims), and
    /// nothing while those are not (yet) written. The same rule as the recording's own page.
    /// </summary>
    public static async Task<(string? Summary, string? NotesJson)> NotesAsync(ValuePulse.Backend.Repository.AppDbContext db, CollabRecordingDb r, List<CollabRange> cuts, CancellationToken ct)
    {
        if (cuts.Count == 0) return (r.Summary, r.NotesJson);
        var t = await db.CollabRecordingTrimSummaries.AsNoTracking().FirstOrDefaultAsync(x => x.RecordingId == r.Id, ct);
        return t != null && t.TrimKey == Key(cuts) ? (t.Summary, t.NotesJson) : (null, null);
    }
}

public sealed partial class CollabRecordingService
{
    private static readonly ConcurrentDictionary<string, bool> Summarizing = new();

    // ---- who may see what, as a query ----

    /// <summary>Recordings the person may see, as a database query: their own, company-wide ones and those of meetings
    /// they organised or were invited to. Search and lists start from this, so others' recordings are never loaded.</summary>
    private async Task<IQueryable<CollabRecordingDb>> VisibleQueryAsync(long companyId, long userId, CancellationToken ct)
    {
        var emails = await EmailsAsync(companyId, userId, ct);
        var withMeeting = await _db.CollabRecordings.Where(x => x.CompanyId == companyId && x.MeetingId != null && x.UserId != userId && x.Visibility != "company")
            .Select(x => x.MeetingId!.Value).Distinct().ToListAsync(ct);
        var mine = (await _db.CollabMeetings.Where(m => withMeeting.Contains(m.Id)).ToListAsync(ct))
            .Where(m => m.OrganizerUserId == userId || m.Attendees.Any(a => emails.Contains(a.Email))).Select(m => m.Id).ToList();
        return _db.CollabRecordings.Where(x => x.CompanyId == companyId &&
            (x.UserId == userId || x.Visibility == "company" || (x.MeetingId != null && mine.Contains(x.MeetingId.Value))));
    }

    // ---- trims ----

    public async Task<List<CollabRange>> CutsAsync(Guid id, CancellationToken ct) =>
        (await CollabTrims.ForAsync(_db, new[] { id }, ct)).GetValueOrDefault(id) ?? new();

    private static List<CollabSegment> Segments(CollabRecordingDb r) =>
        r.Transcript == null ? new() : JsonSerializer.Deserialize<List<CollabSegment>>(r.Transcript, Json) ?? new();

    /// <summary>The transcript with the skipped ranges removed (for Ask, search and the AI answers).</summary>
    public async Task<List<CollabSegment>> TrimmedSegmentsAsync(CollabRecordingDb r, CancellationToken ct) =>
        CollabTrims.Apply(Segments(r), await CutsAsync(r.Id, ct));

    public async Task<object> TrimsAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        return await TrimStateAsync(r, userId, ct);
    }

    private async Task<object> TrimStateAsync(CollabRecordingDb r, long userId, CancellationToken ct)
    {
        var rows = await _db.CollabRecordingTrims.AsNoTracking().Where(t => t.RecordingId == r.Id && t.UndoneAt == null).OrderBy(t => t.StartSeconds).ToListAsync(ct);
        return new { trims = rows.Select(t => new { id = t.Id, start = t.StartSeconds, end = t.EndSeconds }).ToList(), canTrim = r.UserId == userId };
    }

    private async Task<CollabRecordingDb> OwnedAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        if (r.UserId != userId) throw new CollabException(403, "Only the person who recorded it can trim it.");
        return r;
    }

    public async Task<object> AddTrimAsync(long companyId, long userId, Guid id, double start, double end, CancellationToken ct)
    {
        var r = await OwnedAsync(companyId, userId, id, ct);
        start = Math.Round(start, 1); end = Math.Round(end, 1);
        if (double.IsNaN(start) || double.IsNaN(end) || start < 0 || end <= start) throw new CollabException(400, "The end of a trim must come after its start.");
        if (r.DurationSeconds > 0 && start >= r.DurationSeconds) throw new CollabException(400, "That range is after the end of the recording.");
        if (r.DurationSeconds > 0) end = Math.Min(end, r.DurationSeconds);
        _db.CollabRecordingTrims.Add(new CollabRecordingTrimDb { RecordingId = r.Id, StartSeconds = start, EndSeconds = end, CreatedBy = userId });
        await _db.SaveChangesAsync(ct);
        return await TrimStateAsync(r, userId, ct);
    }

    /// <summary>Undo the latest trim.</summary>
    public async Task<object> UndoTrimAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await OwnedAsync(companyId, userId, id, ct);
        var last = await _db.CollabRecordingTrims.Where(t => t.RecordingId == r.Id && t.UndoneAt == null).OrderByDescending(t => t.Id).FirstOrDefaultAsync(ct);
        if (last != null) { last.UndoneAt = DateTime.UtcNow; await _db.SaveChangesAsync(ct); }
        return await TrimStateAsync(r, userId, ct);
    }

    /// <summary>Restore original: every trim is undone.</summary>
    public async Task<object> RestoreTrimsAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var r = await OwnedAsync(companyId, userId, id, ct);
        var now = DateTime.UtcNow;
        foreach (var t in await _db.CollabRecordingTrims.Where(t => t.RecordingId == r.Id && t.UndoneAt == null).ToListAsync(ct)) t.UndoneAt = now;
        await _db.SaveChangesAsync(ct);
        return await TrimStateAsync(r, userId, ct);
    }

    /// <summary>The summary and notes to show: the stored ones, or (when ranges are skipped) ones written from the
    /// trimmed transcript. While those are being written nothing of the original is shown.</summary>
    private async Task<(string? Summary, string? NotesJson, bool Trimmed, bool Pending)> NotesForAsync(CollabRecordingDb r, List<CollabRange> cuts, CancellationToken ct)
    {
        if (cuts.Count == 0) return (r.Summary, r.NotesJson, false, false);
        var key = CollabTrims.Key(cuts);
        var cached = await _db.CollabRecordingTrimSummaries.AsNoTracking().FirstOrDefaultAsync(x => x.RecordingId == r.Id, ct);
        if (cached != null && cached.TrimKey == key) return (cached.Summary, cached.NotesJson, true, false);
        if (r.Status == "ready") StartResummary(r.Id, key);
        return (r.Status == "ready" ? "Updating the summary for the trimmed recording…" : null, null, true, r.Status == "ready");
    }

    private void StartResummary(Guid id, string key)
    {
        if (!Summarizing.TryAdd($"{id}:{key}", true)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var self = scope.ServiceProvider.GetRequiredService<CollabRecordingService>();
                await self.ResummaryAsync(id, key);
            }
            catch (Exception ex) { _log.LogWarning("CollabIQ: trimmed summary for {Id} failed: {Message}", id, ex.Message); }
            finally { Summarizing.TryRemove($"{id}:{key}", out _); }
        });
    }

    private async Task ResummaryAsync(Guid id, string key)
    {
        var r = await _db.CollabRecordings.FirstAsync(x => x.Id == id);
        var cuts = await CutsAsync(id, CancellationToken.None);
        if (CollabTrims.Key(cuts) != key) return;
        var segments = CollabTrims.Apply(Segments(r), cuts);
        string? summary; string? notesJson;
        try
        {
            var notes = await NotesAsync(r, segments, CancellationToken.None);
            summary = notes.Summary; notesJson = JsonSerializer.Serialize(notes, Json);
        }
        catch (Exception ex)
        {
            _log.LogWarning("CollabIQ: notes for trimmed recording {Id} failed: {Message}", id, ex.Message);
            summary = "A summary of the trimmed recording couldn't be written."; notesJson = null;
        }
        var row = await _db.CollabRecordingTrimSummaries.FirstOrDefaultAsync(x => x.RecordingId == id);
        if (row == null) _db.CollabRecordingTrimSummaries.Add(row = new CollabRecordingTrimSummaryDb { RecordingId = id });
        row.TrimKey = key; row.Summary = summary; row.NotesJson = notesJson; row.CreatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    // ---- search across recordings ----

    public async Task<object> SearchAsync(long companyId, long userId, string? query, CancellationToken ct)
    {
        var q = (query ?? "").Trim();
        if (q.Length < 2) return new { query = q, results = new List<object>() };
        if (q.Length > 200) q = q[..200];
        var tokens = q.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Match(string? text) => !string.IsNullOrWhiteSpace(text) && (text.Contains(q, StringComparison.OrdinalIgnoreCase)
            || tokens.All(t => text.Contains(t, StringComparison.OrdinalIgnoreCase)));

        // the visibility rule is part of the query: recordings the person may not see are never read
        var rows = await (await VisibleQueryAsync(companyId, userId, ct)).OrderByDescending(x => x.StartedAt).Take(500).ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToList();
        var cuts = await CollabTrims.ForAsync(_db, ids, ct);
        var comments = (await _db.CollabRecordingComments.AsNoTracking().Where(c => ids.Contains(c.RecordingId) && c.Body != null).ToListAsync(ct))
            .GroupBy(c => c.RecordingId).ToDictionary(g => g.Key, g => g.ToList());
        var summaries = await _db.CollabRecordingTrimSummaries.AsNoTracking().Where(x => ids.Contains(x.RecordingId)).ToDictionaryAsync(x => x.RecordingId, ct);
        var owners = await _db.Users.AsNoTracking().Where(u => rows.Select(x => x.UserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);

        var results = new List<(CollabRecordingDb R, List<object> Hits)>();
        foreach (var r in rows)
        {
            var cut = cuts.GetValueOrDefault(r.Id) ?? new();
            var hits = new List<object>();
            if (Match(r.Title)) hits.Add(new { where = "title", at = (double?)null, text = r.Title });
            foreach (var s in CollabTrims.Apply(Segments(r), cut).Where(s => Match(s.Text)).Take(12))
                hits.Add(new { where = "transcript", at = (double?)s.Start, text = s.Text });
            string? notesJson = r.NotesJson;
            if (cut.Count > 0) notesJson = summaries.TryGetValue(r.Id, out var cached) && cached.TrimKey == CollabTrims.Key(cut) ? cached.NotesJson : null;
            foreach (var (text, at) in NoteLines(notesJson).Where(x => Match(x.Text)).Take(6))
                hits.Add(new { where = "notes", at, text });
            foreach (var c in (comments.GetValueOrDefault(r.Id) ?? new()).Where(c => !CollabTrims.IsCut(c.AtSeconds, cut) && Match(c.Body)).Take(6))
                hits.Add(new { where = "comment", at = (double?)c.AtSeconds, text = c.Body });
            if (hits.Count > 0) results.Add((r, hits));
        }
        return new
        {
            query = q,
            results = results.OrderByDescending(x => x.Hits.Count).ThenByDescending(x => x.R.StartedAt).Take(50).Select(x => new
            {
                id = x.R.Id, title = x.R.Title, startedAt = Utc(x.R.StartedAt), durationSeconds = x.R.DurationSeconds,
                owner = owners.GetValueOrDefault(x.R.UserId), hits = x.Hits,
            }).ToList(),
        };
    }

    private static IEnumerable<(string Text, double? At)> NoteLines(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) yield break;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); } catch (JsonException) { yield break; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) yield break;
            var lines = new List<(string, double?)>();
            if (root.TryGetProperty("summary", out var sum) && sum.ValueKind == JsonValueKind.String) lines.Add((sum.GetString()!, null));
            foreach (var key in new[] { "decisions", "questions", "topics" })
                if (root.TryGetProperty(key, out var arr) && arr.ValueKind == JsonValueKind.Array)
                    foreach (var e in arr.EnumerateArray()) if (e.ValueKind == JsonValueKind.String) lines.Add((e.GetString()!, null));
            if (root.TryGetProperty("actionItems", out var ai) && ai.ValueKind == JsonValueKind.Array)
                foreach (var e in ai.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("task", out var t) && t.ValueKind == JsonValueKind.String)
                        lines.Add((t.GetString()!, e.TryGetProperty("at", out var at) && at.ValueKind == JsonValueKind.Number ? at.GetDouble() : null));
            if (root.TryGetProperty("chapters", out var ch) && ch.ValueKind == JsonValueKind.Array)
                foreach (var e in ch.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String)
                        lines.Add((t.GetString()!, e.TryGetProperty("start", out var st) && st.ValueKind == JsonValueKind.Number ? st.GetDouble() : null));
            foreach (var l in lines) yield return l;
        }
    }

    // ---- clips ----

    /// <summary>Who in the channel can and cannot play a clip of this recording (checked with the recording's own rule).</summary>
    public async Task<object> ClipAudienceAsync(long companyId, long userId, Guid id, Guid channelId, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        using var scope = _scopes.CreateScope();
        var chat = scope.ServiceProvider.GetRequiredService<CollabChatService>();
        await chat.EnsureVisibleAsync(companyId, userId, channelId, ct);
        var channel = await _db.CollabChannels.AsNoTracking().FirstAsync(c => c.Id == channelId && c.CompanyId == companyId, ct);
        var members = await _db.CollabChannelMembers.AsNoTracking().Where(m => m.ChannelId == channelId).Select(m => m.UserId).ToListAsync(ct);
        var names = await _db.Users.AsNoTracking().Where(u => members.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
        var meeting = r.MeetingId == null ? null : await _db.CollabMeetings.AsNoTracking().FirstOrDefaultAsync(m => m.Id == r.MeetingId, ct);
        var can = new List<object>(); var cannot = new List<object>();
        foreach (var uid in members.Where(m => m != userId))
        {
            var ok = r.UserId == uid || r.Visibility == "company";
            if (!ok && meeting != null)
            {
                var emails = await EmailsAsync(companyId, uid, ct);
                ok = meeting.OrganizerUserId == uid || meeting.Attendees.Any(a => emails.Contains(a.Email));
            }
            (ok ? can : cannot).Add(new { id = uid, name = names.GetValueOrDefault(uid) ?? "Someone" });
        }
        return new { canPlay = can, cannotPlay = cannot, visibility = r.Visibility, channelName = channel.Name, isPublic = channel.Kind == "channel" && !channel.Private, kind = channel.Kind };
    }

    public async Task<object> CreateClipAsync(long companyId, long userId, Guid id, double start, double end, Guid channelId, string? note, CancellationToken ct)
    {
        var r = await VisibleAsync(companyId, userId, id, ct);
        start = Math.Round(start, 1); end = Math.Round(end, 1);
        if (double.IsNaN(start) || double.IsNaN(end) || start < 0 || end <= start) throw new CollabException(400, "The end of a clip must come after its start.");
        if (r.DurationSeconds > 0 && start >= r.DurationSeconds) throw new CollabException(400, "That range is after the end of the recording.");
        if (r.DurationSeconds > 0) end = Math.Min(end, r.DurationSeconds);
        if (end - start > 3600) throw new CollabException(400, "Clips are limited to one hour.");
        var cuts = await CutsAsync(r.Id, ct);
        if (cuts.Any(c => start >= c.Start && end <= c.End)) throw new CollabException(400, "That range has been trimmed out of the recording.");
        using var scope = _scopes.CreateScope();
        var chat = scope.ServiceProvider.GetRequiredService<CollabChatService>();
        await chat.EnsureVisibleAsync(companyId, userId, channelId, ct);
        var clip = new CollabRecordingClipDb { Id = Guid.NewGuid(), RecordingId = r.Id, StartSeconds = start, EndSeconds = end, ChannelId = channelId, CreatedBy = userId };
        _db.CollabRecordingClips.Add(clip);
        await _db.SaveChangesAsync(ct);
        // the card carries only the clip id; its title and media come from the recording's own access check at view time
        var body = string.IsNullOrWhiteSpace(note) ? "Shared a clip" : note.Trim();
        var (message, mid) = await chat.PostWithLinksAsync(companyId, userId, channelId, body, new List<CollabLink> { new("clip", clip.Id.ToString(), "Clip") }, ct);
        clip.MessageId = mid;
        await _db.SaveChangesAsync(ct);
        return new { id = clip.Id, start, end, message };
    }

    public async Task<object> GetClipAsync(long companyId, long userId, Guid clipId, CancellationToken ct)
    {
        var clip = await _db.CollabRecordingClips.AsNoTracking().FirstOrDefaultAsync(c => c.Id == clipId, ct) ?? throw new CollabException(404, "Clip not found.");
        var r = await VisibleAsync(companyId, userId, clip.RecordingId, ct); // the recording's rule, nothing wider
        var cuts = await CutsAsync(r.Id, ct);
        var lines = CollabTrims.Apply(Segments(r), cuts).Where(s => s.End > clip.StartSeconds && s.Start < clip.EndSeconds).ToList();
        var by = await _db.Users.AsNoTracking().Where(u => u.Id == clip.CreatedBy).Select(u => u.Name ?? u.Email).FirstOrDefaultAsync(ct);
        return new
        {
            id = clip.Id, recordingId = r.Id, title = r.Title, start = clip.StartSeconds, end = clip.EndSeconds, durationSeconds = r.DurationSeconds,
            hasCamera = r.CameraFileId != null, cuts = cuts.Select(c => new { start = c.Start, end = c.End }).ToList(), transcript = lines, sharedBy = by,
        };
    }
}

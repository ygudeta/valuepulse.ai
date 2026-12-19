using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public sealed record SourceRow(string? Hash, string? Title, long? ProjectId, long? AssigneeId, string? DueDate);
public sealed record RecordingItemsInput(List<SourceRow>? Rows);
public sealed record MessageItemInput(string? Title, string? Description, long? ProjectId, long? AssigneeId, string? DueDate);
public sealed record ChatContextInput(List<long>? MessageIds);
public sealed record AnswerItemInput(string? Kind, string? SourceId, int? Second, string? Text, string? Cite, string? Owner, string? DueText, string? Title, string? Description, long? ProjectId, long? AssigneeId, string? DueDate);

/// <summary>
/// Turns action items of a recording and chat messages into work items, and shows where an item came from.
/// Everything is made through <see cref="WorkTrackerService"/> (its validation, permissions, history and audit); this
/// service adds the source link, the duplicate guard and the source visibility rule.
/// </summary>
public sealed class WorkSourceService(AppDbContext db, WorkTrackerService work, CollabRecordingService recordings, CollabChatService chat,
    ValuePulse.Backend.API.Services.Wiki.WikiService? wiki = null, ValuePulse.Backend.API.Services.WorkIq.WorkIqService? files = null)
{
    public const string FromRecording = "recording";
    public const string FromMessage = "message";
    private static readonly TimeSpan StaleClaim = TimeSpan.FromMinutes(2);
    private static readonly Regex KeyRx = new(@"(?<![A-Za-z0-9-])([A-Za-z][A-Za-z0-9]{1,9})-(\d{1,7})(?![A-Za-z0-9-])", RegexOptions.Compiled);
    public const int MaxPreviews = 5;

    // ------------------------------------------------------------------ the action items of a recording

    private sealed record Parsed(string Task, string? Owner, string? Due, int? At, string Hash);

    public static string Normalise(string? text)
    {
        var decomposed = (text ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    public static string HashOf(string? text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalise(text)))).ToLowerInvariant()[..32];

    private static List<Parsed> ParseNotes(string? notesJson)
    {
        var list = new List<Parsed>();
        if (string.IsNullOrWhiteSpace(notesJson)) return list;
        try
        {
            using var doc = JsonDocument.Parse(notesJson);
            if (!doc.RootElement.TryGetProperty("actionItems", out var items) || items.ValueKind != JsonValueKind.Array) return list;
            var seen = new HashSet<string>();
            foreach (var x in items.EnumerateArray())
            {
                string? S(string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;
                var task = S("task");
                if (task == null || Normalise(task).Length == 0) continue;
                var hash = HashOf(task);
                if (!seen.Add(hash)) continue; // the same sentence twice is one action item
                int? at = x.TryGetProperty("at", out var a) && a.ValueKind == JsonValueKind.Number ? (int)Math.Max(0, Math.Floor(a.GetDouble())) : null;
                list.Add(new Parsed(task, S("owner"), S("due"), at, hash));
            }
        }
        catch (JsonException) { }
        return list;
    }

    private async Task<(CollabRecordingDb Recording, List<Parsed> Items)> OpenRecordingAsync(WorkActor a, Guid id, CancellationToken ct)
    {
        try
        {
            var r = await recordings.VisibleAsync(a.CompanyId, a.UserId, id, ct);
            return (r, ParseNotes(await TrimmedNotesAsync(r, ct)));
        }
        catch (CollabException e) { throw new WorkTrackerException(e.Status, e.Status == 404 ? "Recording not found." : "This recording isn't shared with you."); }
    }

    /// <summary>
    /// The notes action items may come from: the stored ones, or, when ranges of the recording are skipped (trimmed), only
    /// the notes written from the trimmed transcript. While those are not (yet) written, nothing: cut minutes never reach
    /// the work tracker (the same rule as the library and the meeting brief).
    /// </summary>
    private async Task<string?> TrimmedNotesAsync(CollabRecordingDb r, CancellationToken ct)
    {
        var cuts = await ValuePulse.Backend.API.Services.Collab.CollabTrims.ForAsync(db, new List<Guid> { r.Id }, ct);
        if (!cuts.TryGetValue(r.Id, out var cut) || cut.Count == 0) return r.NotesJson;
        var t = await db.CollabRecordingTrimSummaries.AsNoTracking().FirstOrDefaultAsync(x => x.RecordingId == r.Id, ct);
        return t != null && t.TrimKey == ValuePulse.Backend.API.Services.Collab.CollabTrims.Key(cut) ? t.NotesJson : null;
    }

    /// <summary>The review table: one row per action item, with the item already made from it (if any), and the choices to pick from.</summary>
    public async Task<object> RecordingItemsAsync(WorkActor a, Guid recordingId, CancellationToken ct)
    {
        await work.RequireReadAsync(a, ct);
        var (r, items) = await OpenRecordingAsync(a, recordingId, ct);
        var assignees = await AssigneeChoicesAsync(a, ct);
        var made = await ExistingAsync(a, FromRecording, recordingId.ToString(), items.Select(i => i.Hash).ToList(), ct);
        var started = r.StartedAt;
        var rows = new List<object>();
        foreach (var i in items)
        {
            var match = MatchAssignee(i.Owner, assignees);
            var due = ParseDue(i.Due, started);
            made.TryGetValue(i.Hash, out var item);
            rows.Add(new
            {
                hash = i.Hash, task = i.Task, owner = i.Owner, dueText = i.Due, dueDate = due, at = i.At,
                assigneeId = match.Id?.ToString(), assigneeName = match.Name, assigneeKind = match.Kind, ownerNotMatched = match.NotMatched,
                dueUnclear = i.Due != null && due == null,
                created = item,
            });
        }
        var projects = (await db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == a.CompanyId && !p.Archived).OrderBy(p => p.Name).ToListAsync(ct))
            .Select(WorkTrackerService.ProjectView).ToList();
        return new
        {
            recording = new { id = r.Id.ToString(), title = r.Title },
            canCreate = a.CanWrite, rows, projects,
            assignees = assignees.Select(x => new { id = x.Id.ToString(), name = x.Name, kind = x.Kind }).ToList(),
        };
    }

    public async Task<object> CreateFromRecordingAsync(WorkActor a, Guid recordingId, RecordingItemsInput input, CancellationToken ct)
    {
        await work.RequireWriteAsync(a, "item.create.source", ct);
        var (r, items) = await OpenRecordingAsync(a, recordingId, ct);
        var rows = input.Rows ?? new();
        if (rows.Count == 0) throw new WorkTrackerException(400, "Check at least one action item.");
        if (rows.Count > 50) throw new WorkTrackerException(400, "Create at most 50 items at a time.");
        var results = new List<object>();
        foreach (var row in rows)
        {
            var parsed = items.FirstOrDefault(i => i.Hash == row.Hash);
            if (parsed == null) { results.Add(new { hash = row.Hash, ok = false, error = "That action item is no longer in the notes." }); continue; }
            var description = new StringBuilder($"From the meeting \"{r.Title}\"" + (parsed.At is int s ? $" at {Clock(s)}" : "") + ".");
            description.Append($"\n\nAction item: {parsed.Task}");
            if (parsed.Owner != null) description.Append($"\nOwner in the notes: {parsed.Owner}");
            if (parsed.Due != null) description.Append($"\nDue in the notes: {parsed.Due}");
            var created = await CreateOneAsync(a, FromRecording, recordingId.ToString(), parsed.Hash, parsed.At,
                new ItemInput(ProjectId: row.ProjectId, Title: Title(row.Title ?? parsed.Task), Description: description.ToString(), Type: "Task", Status: "Backlog",
                    AssigneeId: row.AssigneeId is > 0 ? row.AssigneeId : null, DueDate: row.DueDate), "Created from meeting notes", ct);
            results.Add(new { hash = row.Hash, ok = created.Error == null, error = created.Error, existing = created.Existing, created = created.Item });
        }
        return new { results };
    }

    // ------------------------------------------------------------------ a chat message

    private async Task<CollabMessageDb> OpenMessageAsync(WorkActor a, long messageId, CancellationToken ct)
    {
        var m = await db.CollabMessages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == messageId && !x.Deleted, ct)
                ?? throw new WorkTrackerException(404, "Message not found.");
        try { await chat.EnsureVisibleAsync(a.CompanyId, a.UserId, m.ChannelId, ct); }
        catch (CollabException e) { throw new WorkTrackerException(e.Status == 403 ? 404 : e.Status, "Message not found."); } // same answer as a message that isn't there
        return m;
    }

    /// <summary>What the "Create item" form is filled with, and whether the message already has an item.</summary>
    public async Task<object> MessageFormAsync(WorkActor a, long messageId, CancellationToken ct)
    {
        await work.RequireReadAsync(a, ct);
        var m = await OpenMessageAsync(a, messageId, ct);
        var plain = CollabChatService.PlainText(m.Body ?? "");
        var made = await ExistingAsync(a, FromMessage, messageId.ToString(), new() { "" }, ct);
        var projects = (await db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == a.CompanyId && !p.Archived).OrderBy(p => p.Name).ToListAsync(ct))
            .Select(WorkTrackerService.ProjectView).ToList();
        var assignees = await AssigneeChoicesAsync(a, ct);
        var first = plain.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return new
        {
            canCreate = a.CanWrite, title = Cut(first, 120), description = Cut(plain, 8000), created = made.GetValueOrDefault(""), projects,
            assignees = assignees.Select(x => new { id = x.Id.ToString(), name = x.Name, kind = x.Kind }).ToList(),
        };
    }

    public async Task<object> CreateFromMessageAsync(WorkActor a, long messageId, MessageItemInput input, CancellationToken ct)
    {
        await work.RequireWriteAsync(a, "item.create.source", ct);
        var m = await OpenMessageAsync(a, messageId, ct);
        var plain = CollabChatService.PlainText(m.Body ?? "");
        var created = await CreateOneAsync(a, FromMessage, messageId.ToString(), "", null,
            new ItemInput(ProjectId: input.ProjectId, Title: Title(input.Title ?? plain), Description: Cut(input.Description ?? plain, 8000), Type: "Task", Status: "Backlog",
                AssigneeId: input.AssigneeId is > 0 ? input.AssigneeId : null, DueDate: input.DueDate), "Created from a chat message", ct);
        if (created.Error != null) throw new WorkTrackerException(created.Existing != null ? 409 : 400, created.Error);
        return new { created = created.Item };
    }

    // ------------------------------------------------------------------ an action item of a PulseIQ answer

    public const string FromWiki = "wiki", FromFile = "file", FromMail = "mail";

    /// <summary>The cited source must be one this person may open now; the answer's own claim about it is never trusted.</summary>
    private async Task RequireAnswerSourceAsync(WorkActor a, string? kind, string? sourceId, CancellationToken ct)
    {
        var missing = new WorkTrackerException(404, "That source isn't available to you.");
        if (string.IsNullOrWhiteSpace(sourceId) || sourceId.Length > 40) throw missing;
        switch (kind)
        {
            case FromRecording when Guid.TryParse(sourceId, out var rid):
                try { await recordings.VisibleAsync(a.CompanyId, a.UserId, rid, ct); } catch (CollabException) { throw missing; }
                break;
            case FromMessage when long.TryParse(sourceId, out var mid):
                await OpenMessageAsync(a, mid, ct);
                break;
            case FromWiki when long.TryParse(sourceId, out var pid) && wiki != null:
                if (!(await wiki.VisiblePagesAsync(a.CompanyId, a.UserId, new[] { pid }, ct)).Contains(pid)) throw missing;
                break;
            case FromFile when Guid.TryParse(sourceId, out var fid) && files != null:
                if (!(await files.VisibleAsync(a.CompanyId, a.UserId, new[] { fid }, ct)).Contains(fid)) throw missing;
                break;
            case FromMail: // the asker's own mail: the id is only a label for the duplicate guard
                break;
            default: throw missing;
        }
    }

    /// <summary>What the review form is filled with for an action item of an answer, and the item already made from it (if any).</summary>
    public async Task<object> AnswerFormAsync(WorkActor a, string? kind, string? sourceId, string? text, string? owner, string? dueText, CancellationToken ct)
    {
        await work.RequireReadAsync(a, ct);
        await RequireAnswerSourceAsync(a, kind, sourceId, ct);
        var task = (text ?? "").Trim();
        if (Normalise(task).Length == 0) throw new WorkTrackerException(400, "There is no action item to add.");
        var assignees = await AssigneeChoicesAsync(a, ct);
        var match = MatchAssignee(owner, assignees);
        var made = await ExistingAsync(a, kind!, sourceId!, new() { HashOf(task) }, ct);
        var projects = (await db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == a.CompanyId && !p.Archived).OrderBy(p => p.Name).ToListAsync(ct))
            .Select(WorkTrackerService.ProjectView).ToList();
        return new
        {
            canCreate = a.CanWrite, title = Title(task), description = AnswerDescription(null, task, owner, dueText), created = made.GetValueOrDefault(HashOf(task)), projects,
            assigneeId = match.Id?.ToString(), dueDate = ParseDue(dueText, DateTime.UtcNow),
            assignees = assignees.Select(x => new { id = x.Id.ToString(), name = x.Name, kind = x.Kind }).ToList(),
        };
    }

    private static string AnswerDescription(string? cite, string task, string? owner, string? dueText)
    {
        var sb = new StringBuilder("From a PulseIQ answer" + (string.IsNullOrWhiteSpace(cite) ? "." : $": {Cut(cite!.Trim(), 300)}."));
        sb.Append($"\n\nAction item: {Cut(task, 1000)}");
        if (!string.IsNullOrWhiteSpace(owner)) sb.Append($"\nOwner in the sources: {Cut(owner.Trim(), 100)}");
        if (!string.IsNullOrWhiteSpace(dueText)) sb.Append($"\nDate in the sources: {Cut(dueText.Trim(), 100)}");
        return sb.ToString();
    }

    /// <summary>Created only when this is called (the person pressed Confirm); a second press shows the item that exists.</summary>
    public async Task<object> CreateFromAnswerAsync(WorkActor a, AnswerItemInput input, CancellationToken ct)
    {
        await work.RequireWriteAsync(a, "item.create.source", ct);
        await RequireAnswerSourceAsync(a, input.Kind, input.SourceId, ct);
        var task = (input.Text ?? "").Trim();
        if (Normalise(task).Length == 0) throw new WorkTrackerException(400, "There is no action item to add.");
        var created = await CreateOneAsync(a, input.Kind!, input.SourceId!, HashOf(task), input.Second,
            new ItemInput(ProjectId: input.ProjectId, Title: Title(input.Title ?? task), Description: Cut(input.Description ?? AnswerDescription(input.Cite, task, input.Owner, input.DueText), 8000),
                Type: "Task", Status: "Backlog", AssigneeId: input.AssigneeId is > 0 ? input.AssigneeId : null, DueDate: input.DueDate), "Created from a PulseIQ answer", ct);
        if (created.Error != null) throw new WorkTrackerException(created.Existing != null ? 409 : 400, created.Error);
        return new { created = created.Item };
    }

    // ------------------------------------------------------------------ the guard and the creation

    private sealed record Made(object? Item, object? Existing, string? Error);

    private async Task<Made> CreateOneAsync(WorkActor a, string kind, string sourceId, string hash, int? second, ItemInput input, string historyLine, CancellationToken ct)
    {
        // a project the caller names must exist and not be archived; the Work service says so in its own words
        var claim = await ClaimAsync(a, kind, sourceId, hash, second, ct);
        if (claim.Existing != null) return new Made(null, claim.Existing, claim.Existing.Key is { } k ? $"Already created as {k}." : "This is being created right now. Try again in a moment.");
        var claimId = claim.ClaimId;
        try
        {
            var view = await work.CreateAsync(a, input, ct);
            var itemId = long.Parse(JsonSerializer.SerializeToElement(view).GetProperty("id").GetString()!, CultureInfo.InvariantCulture);
            db.ChangeTracker.Clear();
            var row = await db.WorkItemSources.FirstAsync(x => x.Id == claimId, ct);
            row.ItemId = itemId;
            db.WorkItemEvents.Add(new WorkItemEventDb
            {
                CompanyId = a.CompanyId, ItemId = itemId, ProjectId = input.ProjectId, ActorId = a.UserId, ActorKind = a.Kind, AuthMethod = a.Credential,
                Type = "field", Field = "source", NewValue = historyLine, AtUtc = DateTime.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            return new Made((await CardsAsync(a, new List<long> { itemId }, ct)).GetValueOrDefault(itemId), null, null);
        }
        catch (Exception e) when (e is WorkTrackerException || WorkTrackerException.From(e) != null)
        {
            db.ChangeTracker.Clear();
            db.WorkItemSources.RemoveRange(await db.WorkItemSources.Where(x => x.Id == claimId && x.ItemId == null).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
            var refused = e as WorkTrackerException ?? work.Refuse(e);
            if (refused.Status == 403) throw refused; // a refusal is the caller's answer, not a row error
            return new Made(null, null, refused.Message);
        }
    }

    private sealed record Claim(long ClaimId, ExistingSource? Existing);
    public sealed record ExistingSource(string? Key, string? Status, string? ItemId, string? Title);

    private async Task<Claim> ClaimAsync(WorkActor a, string kind, string sourceId, string hash, int? second, CancellationToken ct)
    {
        var old = await db.WorkItemSources.FirstOrDefaultAsync(x => x.CompanyId == a.CompanyId && x.Kind == kind && x.SourceId == sourceId && x.TextHash == hash, ct);
        if (old != null)
        {
            var item = old.ItemId is long id ? await db.WorkItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.DeletedAt == null, ct) : null;
            var stale = old.ItemId == null && DateTime.UtcNow - old.CreatedAt > StaleClaim;
            if (item != null) return new Claim(0, (await CardsAsync(a, new List<long> { item.Id }, ct)).Values.Select(ToExisting).First());
            if (old.ItemId == null && !stale) return new Claim(0, new ExistingSource(null, null, null, null));
            db.WorkItemSources.Remove(old); // the item was deleted, or the claim was left behind: the source may produce an item again
            await db.SaveChangesAsync(ct);
        }
        var row = new WorkItemSourceDb { CompanyId = a.CompanyId, Kind = kind, SourceId = sourceId, TextHash = hash, Second = second, CreatedBy = a.UserId };
        db.WorkItemSources.Add(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (WorkTrackerException.From(e)?.Status == 409)
        {
            db.Entry(row).State = EntityState.Detached;
            var other = await db.WorkItemSources.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == a.CompanyId && x.Kind == kind && x.SourceId == sourceId && x.TextHash == hash, ct);
            if (other?.ItemId is long id && (await CardsAsync(a, new List<long> { id }, ct)).Values.FirstOrDefault() is { } card) return new Claim(0, ToExisting(card));
            return new Claim(0, new ExistingSource(null, null, null, null));
        }
        return new Claim(row.Id, null);
    }

    private static ExistingSource ToExisting(ItemCard c) => new(c.Key, c.Status, c.Id, c.Title);

    public sealed record ItemCard(string Id, string Key, string Title, string Status, string? ProjectName, object? Assignee);

    /// <summary>key, title, status and assignee of items, for the callers who may read Work. Nobody else gets any.</summary>
    public async Task<Dictionary<long, ItemCard>> CardsAsync(WorkActor a, List<long> itemIds, CancellationToken ct)
    {
        if (!a.CanRead || itemIds.Count == 0) return new();
        var items = await db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && i.DeletedAt == null && itemIds.Contains(i.Id)).ToListAsync(ct);
        var projects = await db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == a.CompanyId).ToDictionaryAsync(p => p.Id, ct);
        var who = items.Where(i => i.AssigneeId != null).Select(i => i.AssigneeId!.Value).Distinct().ToList();
        var people = await db.Users.AsNoTracking().Where(u => u.CompanyId == a.CompanyId && who.Contains(u.Id)).Select(u => new { u.Id, u.Name, u.Kind }).ToDictionaryAsync(u => u.Id, ct);
        return items.ToDictionary(i => i.Id, i => new ItemCard(i.Id.ToString(CultureInfo.InvariantCulture), $"{projects.GetValueOrDefault(i.ProjectId)?.Key}-{i.Number}", i.Title, i.Status,
            projects.GetValueOrDefault(i.ProjectId)?.Name,
            i.AssigneeId is long x && people.TryGetValue(x, out var p) ? new { id = x.ToString(CultureInfo.InvariantCulture), name = p.Name, kind = p.Kind == "service" ? "agent" : "person" } : null));
    }

    private async Task<Dictionary<string, ExistingSource>> ExistingAsync(WorkActor a, string kind, string sourceId, List<string> hashes, CancellationToken ct)
    {
        var rows = await db.WorkItemSources.AsNoTracking().Where(x => x.CompanyId == a.CompanyId && x.Kind == kind && x.SourceId == sourceId && x.ItemId != null && hashes.Contains(x.TextHash)).ToListAsync(ct);
        var cards = await CardsAsync(a, rows.Select(x => x.ItemId!.Value).ToList(), ct);
        return rows.Where(x => cards.ContainsKey(x.ItemId!.Value)).ToDictionary(x => x.TextHash, x => ToExisting(cards[x.ItemId!.Value]));
    }

    // ------------------------------------------------------------------ who the owner is

    public sealed record Choice(long Id, string Name, string Kind);

    private async Task<List<Choice>> AssigneeChoicesAsync(WorkActor a, CancellationToken ct)
    {
        var rows = await db.Users.AsNoTracking().Where(u => u.CompanyId == a.CompanyId && u.Status == "active" && u.Kind != "support"
            && (u.Kind != "service" || u.Name.ToLower().EndsWith("(ai agent)"))).OrderBy(u => u.Name).Select(u => new { u.Id, u.Name, u.Kind }).ToListAsync(ct);
        return rows.Select(u => new Choice(u.Id, u.Name, u.Kind == "service" ? "agent" : "person")).ToList();
    }

    private static string PersonName(string name) => Normalise(Regex.Replace(name, @"\(ai agent\)\s*$", "", RegexOptions.IgnoreCase));

    /// <summary>Exactly one person or agent: matched. No owner: unassigned. None or several: unassigned and flagged. Never a guess.</summary>
    public static (long? Id, string? Name, string? Kind, bool NotMatched) MatchAssignee(string? owner, List<Choice> choices)
    {
        var wanted = Normalise(owner);
        if (wanted.Length == 0) return (null, null, null, false);
        var full = choices.Where(c => PersonName(c.Name) == wanted || Normalise(c.Name) == wanted).ToList();
        if (full.Count == 0 && !wanted.Contains(' '))
            full = choices.Where(c => PersonName(c.Name).Split(' ')[0] == wanted).ToList(); // a first name counts only when it fits one account
        return full.Count == 1 ? (full[0].Id, full[0].Name, full[0].Kind, false) : (null, null, null, true);
    }

    // ------------------------------------------------------------------ due dates

    private static readonly string[] DateFormats = { "yyyy-MM-dd", "yyyy/MM/dd", "d MMM yyyy", "d MMMM yyyy", "MMM d yyyy", "MMMM d yyyy", "MMM d, yyyy", "MMMM d, yyyy", "d MMM", "d MMMM", "MMM d", "MMMM d" };

    /// <summary>A date when the text is clearly one (an ISO date, a day and a month, today, tomorrow, a weekday); otherwise null.</summary>
    public static string? ParseDue(string? text, DateTime startedUtc)
    {
        var t = Regex.Replace((text ?? "").Trim().ToLowerInvariant(), @"(?<=\d)(st|nd|rd|th)\b", "");
        t = Regex.Replace(t, @"^(by|before|on)\s+", "").Trim().TrimEnd('.');
        if (t.Length == 0) return null;
        var start = startedUtc.Date;
        string F(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (t == "today") return F(start);
        if (t == "tomorrow") return F(start.AddDays(1));
        var next = t.StartsWith("next ", StringComparison.Ordinal);
        var day = next ? t[5..] : t;
        if (Enum.TryParse<DayOfWeek>(day, true, out var dow) && Enum.IsDefined(dow) && day.All(char.IsLetter))
        {
            var delta = ((int)dow - (int)start.DayOfWeek + 7) % 7;
            if (delta == 0 || next) delta += 7;
            return F(start.AddDays(delta));
        }
        if (DateTime.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            var hasYear = t.Any(ch => char.IsDigit(ch)) && Regex.IsMatch(t, @"\b\d{4}\b");
            if (!hasYear)
            {
                d = new DateTime(start.Year, d.Month, d.Day);
                if (d < start.AddDays(-1)) d = d.AddYears(1);
            }
            return F(d);
        }
        return null;
    }

    private static string Clock(int s) => $"{s / 60}:{s % 60:00}";
    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];
    private static string Title(string s) => Cut(Regex.Replace(s.Trim().Split('\n')[0], @"\s+", " "), 120).Trim();

    // ------------------------------------------------------------------ where an item came from

    /// <summary>
    /// The source of an item, or null. The answer is null both when there is none and when this viewer may not open it,
    /// so a private meeting or channel is not revealed. Checked at every read.
    /// </summary>
    public async Task<object?> SourceOfAsync(WorkActor a, long itemId, CancellationToken ct)
    {
        var s = await db.WorkItemSources.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == a.CompanyId && x.ItemId == itemId, ct);
        if (s == null) return null;
        try
        {
            if (s.Kind == FromRecording && Guid.TryParse(s.SourceId, out var rid))
            {
                var r = await recordings.VisibleAsync(a.CompanyId, a.UserId, rid, ct);
                var label = $"From meeting {r.Title}" + (s.Second is int sec ? $" at {Clock(sec)}" : "");
                return new { kind = FromRecording, label, recordingId = rid.ToString(), second = s.Second };
            }
            if (s.Kind == FromMessage && long.TryParse(s.SourceId, out var mid))
            {
                var m = await db.CollabMessages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == mid && !x.Deleted, ct);
                if (m == null) return null;
                await chat.EnsureVisibleAsync(a.CompanyId, a.UserId, m.ChannelId, ct);
                return new { kind = FromMessage, label = "From a chat message", channelId = m.ChannelId.ToString(), messageId = mid.ToString(CultureInfo.InvariantCulture) };
            }
        }
        catch (CollabException) { }
        return null;
    }

    // ------------------------------------------------------------------ chat: cards under messages and typed keys

    /// <summary>
    /// For the messages on screen: the card of the item made from the message, and a preview for each typed key. Both are
    /// decided for this reader now; without Work access, or for a key that is not there, there is no entry at all.
    /// </summary>
    public async Task<object> ChatContextAsync(WorkActor a, Guid channelId, List<long> messageIds, CancellationToken ct)
    {
        try { await chat.EnsureVisibleAsync(a.CompanyId, a.UserId, channelId, ct); }
        catch (CollabException e) { throw new WorkTrackerException(e.Status, e.Status == 404 ? "Conversation not found." : "You're not in this conversation."); }
        var ids = (messageIds ?? new()).Distinct().Take(200).ToList();
        if (!a.CanRead || ids.Count == 0) return new { canCreate = false, messages = new Dictionary<string, object>() };
        var messages = await db.CollabMessages.AsNoTracking().Where(m => m.ChannelId == channelId && !m.Deleted && ids.Contains(m.Id)).Select(m => new { m.Id, m.Body }).ToListAsync(ct);
        var keyed = messages.ToDictionary(m => m.Id, m => KeyRx.Matches(m.Body ?? "").Select(x => x.Value.ToUpperInvariant()).Distinct().Take(MaxPreviews).ToList());

        var strings = ids.Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        var sources = await db.WorkItemSources.AsNoTracking().Where(x => x.CompanyId == a.CompanyId && x.Kind == FromMessage && x.ItemId != null && strings.Contains(x.SourceId)).ToListAsync(ct);
        var wanted = keyed.Values.SelectMany(k => k).Distinct().ToList();
        var byKey = new Dictionary<string, long>();
        if (wanted.Count > 0)
        {
            var projects = await db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == a.CompanyId).ToListAsync(ct);
            foreach (var k in wanted)
            {
                var parts = k.Split('-');
                var p = projects.FirstOrDefault(x => x.Key == parts[0]);
                if (p == null || !int.TryParse(parts[1], out var n)) continue;
                var id = await db.WorkItems.AsNoTracking().Where(i => i.ProjectId == p.Id && i.Number == n && i.DeletedAt == null).Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
                if (id != null) byKey[k] = id.Value;
            }
        }
        var cards = await CardsAsync(a, sources.Select(s => s.ItemId!.Value).Concat(byKey.Values).Distinct().ToList(), ct);
        var result = new Dictionary<string, object>();
        foreach (var m in messages)
        {
            var made = sources.FirstOrDefault(s => s.SourceId == m.Id.ToString(CultureInfo.InvariantCulture));
            var card = made?.ItemId is long iid ? cards.GetValueOrDefault(iid) : null;
            var previews = keyed[m.Id].Where(byKey.ContainsKey).Select(k => cards.GetValueOrDefault(byKey[k])).Where(c => c != null).ToList();
            if (card != null || previews.Count > 0) result[m.Id.ToString(CultureInfo.InvariantCulture)] = new { card, previews };
        }
        return new { canCreate = a.CanWrite, messages = result };
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.CodeMaps;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Memory;

/// <summary>A link from a note: another note, a file, a wiki page or a repository file (of a code map).</summary>
public sealed record MemoryLink(string Type, string Target, long? MapId = null);
public sealed record MemoryPayload(long? AgentId, string? Title, string? Type, string? Text, List<string>? Tags, List<MemoryLink>? Links, string? SourceTask);
/// <summary>Who is asking: the account, whether it is an agent, and whether it administers the company.</summary>
public sealed record MemoryCaller(long CompanyId, long UserId, bool IsAgent, bool IsAdmin);

/// <summary>
/// Agent memory. An agent reads and writes its own notes; the person responsible for it and company admins do too.
/// Everyone else, other agents included, gets "not found". A note a person edited can only get suggestions from the agent.
/// </summary>
public sealed class AgentMemoryService
{
    private static readonly string[] Types = { "lesson", "feedback", "gotcha", "decision" };
    private static readonly string[] LinkTypes = { "note", "file", "page", "repo" };
    private static readonly HashSet<string> Stop = new("the and for with from that this into your our are was has have will not but its can all new use add fix update task before after about then than when what how".Split(' '));
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const int RecallNotes = 20, RecallChars = 24_000, RestoreDays = 30;

    private readonly AppDbContext _db;
    private readonly AccessEventLog _audit;
    private readonly AccessTeamService? _teams;

    public AgentMemoryService(AppDbContext db, AccessEventLog audit, AccessTeamService? teams = null) { _db = db; _audit = audit; _teams = teams; }

    private static WorkIqException NotFound() => new(404, "Memory not found.");

    /// <summary>The agents whose memory the caller may see.</summary>
    public async Task<List<object>> AgentsAsync(MemoryCaller c, CancellationToken ct)
    {
        var agents = await AgentRules.Agents(_db, c.CompanyId).AsNoTracking().ToListAsync(ct);
        var ids = agents.Select(a => a.Id).ToList();
        var owners = await _db.ServicePrincipals.AsNoTracking().Where(s => ids.Contains(s.UserId))
            .ToDictionaryAsync(s => s.UserId, s => s.OwnerUserId, ct);
        var visible = agents.Where(a => c.IsAgent ? a.Id == c.UserId : c.IsAdmin || owners.GetValueOrDefault(a.Id) == c.UserId).ToList();
        var names = await NamesAsync(owners.Values.Where(v => v != null).Select(v => v!.Value), ct);
        return visible.OrderBy(a => a.Name)
            .Select(a => (object)new { id = a.Id, name = a.Name, owner = names.GetValueOrDefault(owners.GetValueOrDefault(a.Id) ?? 0) }).ToList();
    }

    /// <summary>The agent the caller may act on, or "not found".</summary>
    private async Task<long> AgentAsync(MemoryCaller c, long? agentId, CancellationToken ct)
    {
        var id = agentId ?? (c.IsAgent ? c.UserId : 0);
        if (c.IsAgent && id != c.UserId) throw NotFound();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == c.CompanyId, ct);
        if (user == null || !AgentRules.IsAgent(user)) throw NotFound();
        if (!c.IsAgent && !c.IsAdmin && !await _db.ServicePrincipals.AnyAsync(s => s.UserId == id && s.OwnerUserId == c.UserId, ct)) throw NotFound();
        return id;
    }

    private async Task<AgentMemoryDb> NoteAsync(MemoryCaller c, long id, bool deleted, CancellationToken ct)
    {
        var note = await _db.AgentMemories.FirstOrDefaultAsync(m => m.Id == id && m.CompanyId == c.CompanyId, ct) ?? throw NotFound();
        await AgentAsync(c, note.AgentUserId, ct);
        if ((note.DeletedAt != null) != deleted) throw NotFound();
        return note;
    }

    public async Task<List<object>> ListAsync(MemoryCaller c, long? agentId, string? q, string? tag, bool deleted, CancellationToken ct)
    {
        var agent = await AgentAsync(c, agentId, ct);
        var since = DateTime.UtcNow.AddDays(-RestoreDays);
        var notes = await _db.AgentMemories.AsNoTracking()
            .Where(m => m.CompanyId == c.CompanyId && m.AgentUserId == agent && (deleted ? m.DeletedAt > since : m.DeletedAt == null))
            .OrderByDescending(m => m.UpdatedAt).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q))
            notes = notes.Where(m => $"{m.Title}\n{m.Text}\n{m.Tags}".Contains(q.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (!string.IsNullOrWhiteSpace(tag))
            notes = notes.Where(m => TagList(m).Contains(tag.Trim().ToLowerInvariant())).ToList();
        await AuditViewAsync(c, agent, "memory.list", ct);
        return await DtosAsync(notes, ct);
    }

    public async Task<object> GetAsync(MemoryCaller c, long id, CancellationToken ct)
    {
        var note = await NoteAsync(c, id, false, ct);
        await AuditAsync(c, "memory.read", note, ct);
        return (await DtosAsync(new() { note }, ct))[0];
    }

    public async Task<object> CreateAsync(MemoryCaller c, MemoryPayload p, CancellationToken ct)
    {
        var agent = await AgentAsync(c, p.AgentId, ct);
        var note = new AgentMemoryDb { CompanyId = c.CompanyId, AgentUserId = agent, CreatedBy = c.UserId, UpdatedBy = c.UserId };
        await ApplyAsync(note, await CleanAsync(agent, c.CompanyId, p, null, ct), ct);
        if (!c.IsAgent) { note.EditedByPersonId = c.UserId; note.EditedByPersonAt = DateTime.UtcNow; }
        _db.AgentMemories.Add(note);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(c, "memory.create", note, ct);
        return (await DtosAsync(new() { note }, ct))[0];
    }

    public async Task<object> UpdateAsync(MemoryCaller c, long id, MemoryPayload p, CancellationToken ct)
    {
        var note = await NoteAsync(c, id, false, ct);
        var next = await CleanAsync(note.AgentUserId, c.CompanyId, p, note, ct);
        if (c.IsAgent && note.EditedByPersonId != null)
            note.SuggestionJson = JsonSerializer.Serialize(next, Json); // the person's text stays
        else
        {
            await ApplyAsync(note, next, ct);
            note.Version++; note.UpdatedBy = c.UserId; note.UpdatedAt = DateTime.UtcNow;
            if (!c.IsAgent) { note.EditedByPersonId = c.UserId; note.EditedByPersonAt = DateTime.UtcNow; }
        }
        await _db.SaveChangesAsync(ct);
        await AuditAsync(c, note.SuggestionJson != null && c.IsAgent ? "memory.suggest" : "memory.update", note, ct);
        return (await DtosAsync(new() { note }, ct))[0];
    }

    public async Task<object> DecideAsync(MemoryCaller c, long id, bool accept, CancellationToken ct)
    {
        var note = await NoteAsync(c, id, false, ct);
        if (c.IsAgent) throw new WorkIqException(403, "A person decides on suggestions.");
        if (note.SuggestionJson == null) throw new WorkIqException(409, "There is no suggestion on this note.");
        if (accept)
        {
            await ApplyAsync(note, JsonSerializer.Deserialize<MemoryPayload>(note.SuggestionJson, Json)!, ct);
            note.Version++; note.UpdatedBy = c.UserId; note.UpdatedAt = DateTime.UtcNow;
            note.EditedByPersonId = c.UserId; note.EditedByPersonAt = DateTime.UtcNow;
        }
        note.SuggestionJson = null;
        await _db.SaveChangesAsync(ct);
        await AuditAsync(c, accept ? "memory.accept" : "memory.dismiss", note, ct);
        return (await DtosAsync(new() { note }, ct))[0];
    }

    public async Task DeleteAsync(MemoryCaller c, long id, CancellationToken ct)
    {
        var note = await NoteAsync(c, id, false, ct);
        note.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await AuditAsync(c, "memory.delete", note, ct);
    }

    public async Task<object> RestoreAsync(MemoryCaller c, long id, CancellationToken ct)
    {
        var note = await NoteAsync(c, id, true, ct);
        if (note.DeletedAt < DateTime.UtcNow.AddDays(-RestoreDays)) throw NotFound();
        note.DeletedAt = null;
        await _db.SaveChangesAsync(ct);
        await AuditAsync(c, "memory.restore", note, ct);
        return (await DtosAsync(new() { note }, ct))[0];
    }

    /// <summary>The note still holds after the linked file changed.</summary>
    public async Task<object> ConfirmAsync(MemoryCaller c, long id, CancellationToken ct)
    {
        var note = await NoteAsync(c, id, false, ct);
        note.NeedsChecking = null;
        await _db.SaveChangesAsync(ct);
        await AuditAsync(c, "memory.confirm", note, ct);
        return (await DtosAsync(new() { note }, ct))[0];
    }

    /// <summary>The notes that apply to a task, best first, and a receipt of what was given.</summary>
    public async Task<object> RecallAsync(MemoryCaller c, string task, CancellationToken ct)
    {
        if (!c.IsAgent) throw new WorkIqException(403, "Only an agent recalls its memory.");
        var agent = await AgentAsync(c, c.UserId, ct);
        task = (task ?? "").Trim();
        if (task.Length == 0) throw new WorkIqException(400, "Say what the task is.");
        if (task.Length > 500) task = task[..500];
        Refuse(task);
        var words = Words(task);
        var notes = await _db.AgentMemories.Where(m => m.CompanyId == c.CompanyId && m.AgentUserId == agent && m.DeletedAt == null).ToListAsync(ct);
        var maps = await _db.CodeMaps.AsNoTracking().Where(m => m.CompanyId == c.CompanyId).ToListAsync(ct);
        var open = new HashSet<long>();
        foreach (var m in maps)
            if (await CodeMapAccess.RankAsync(_db, _teams, m, agent, ct) > 0) open.Add(m.Id);
        var ranked = notes
            // a note about a repository the agent can no longer see stays out
            .Where(n => Links(n).All(l => l.Type != "repo" || l.MapId == null || open.Contains(l.MapId.Value)))
            .Select(n =>
            {
                var strong = Words($"{n.Title} {n.Tags.Replace(',', ' ')} {string.Join(' ', Links(n).Select(l => l.Target))}");
                var weak = Words(n.Text);
                return (Note: n, Score: words.Sum(w => (strong.Contains(w) ? 3 : 0) + (weak.Contains(w) ? 1 : 0)));
            })
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).ThenByDescending(x => x.Note.UpdatedAt).ToList();
        var given = new List<AgentMemoryDb>();
        var chars = 0;
        foreach (var (n, _) in ranked)
        {
            if (given.Count >= RecallNotes || chars + n.Text.Length > RecallChars) break;
            given.Add(n); chars += n.Text.Length; n.LastUsedAt = DateTime.UtcNow;
        }
        var read = new AgentMemoryReadDb
        {
            CompanyId = c.CompanyId, AgentUserId = agent, Task = task, Matched = ranked.Count,
            ItemsJson = JsonSerializer.Serialize(given.Select(n => new { id = n.Id, version = n.Version, title = n.Title, type = n.Type, text = n.Text }), Json),
        };
        _db.AgentMemoryReads.Add(read);
        await _db.SaveChangesAsync(ct);
        // ids only: what a note or task says stays behind the memory's own access rule, not in the company audit log
        await _audit.WriteAsync(c.CompanyId, "memoryrecall", agent.ToString(), c.UserId, "memory.recall", true, null, collapse: false, ct: ct);
        return new { readId = read.Id, notes = await DtosAsync(given, ct), matched = ranked.Count, more = ranked.Count > given.Count };
    }

    public async Task<List<object>> ReadsAsync(MemoryCaller c, long? agentId, CancellationToken ct)
    {
        var agent = await AgentAsync(c, agentId, ct);
        var reads = await _db.AgentMemoryReads.AsNoTracking().Where(r => r.CompanyId == c.CompanyId && r.AgentUserId == agent)
            .OrderByDescending(r => r.At).Take(100).ToListAsync(ct);
        await AuditViewAsync(c, agent, "memory.receipts", ct);
        return reads.Select(r => (object)new { id = r.Id, task = r.Task, at = Utc(r.At), matched = r.Matched, notes = JsonSerializer.Deserialize<JsonElement>(r.ItemsJson) }).ToList();
    }

    // ---- helpers ----

    private static void Refuse(params string?[] texts)
    {
        if (SecretScan.Find(texts) is { } what)
            throw new WorkIqException(400, $"Not saved: the text looks like it holds {what}. Remove the secret and try again.");
    }

    private async Task<MemoryPayload> CleanAsync(long agent, long companyId, MemoryPayload p, AgentMemoryDb? old, CancellationToken ct)
    {
        var title = (p.Title ?? old?.Title ?? "").Trim();
        var text = (p.Text ?? old?.Text ?? "").Trim();
        var type = (p.Type ?? old?.Type ?? "lesson").Trim().ToLowerInvariant();
        var tags = (p.Tags ?? (old == null ? new() : TagList(old))).Select(t => (t ?? "").Trim().ToLowerInvariant().Replace(",", ""))
            .Where(t => t.Length is > 0 and <= 40).Distinct().Take(20).ToList();
        var links = p.Links ?? (old == null ? new() : Links(old));
        var source = (p.SourceTask ?? old?.SourceTask)?.Trim();
        if (title.Length is 0 or > 200) throw new WorkIqException(400, "Give the note a title of up to 200 characters.");
        if (text.Length is 0 or > 8000) throw new WorkIqException(400, "Write the note, up to 8,000 characters.");
        if (!Types.Contains(type)) throw new WorkIqException(400, "The type is lesson, feedback, gotcha or decision.");
        if (links.Count > 20 || links.Any(l => l == null || !LinkTypes.Contains(l.Type) || string.IsNullOrWhiteSpace(l.Target) || l.Target.Length > 400))
            throw new WorkIqException(400, "A link has a type (note, file, page or repo) and a target; up to 20 links.");
        if (source?.Length > 500) source = source[..500];
        Refuse(new[] { title, text, source }.Concat(tags).Concat(links.Select(l => l.Target)).ToArray());
        foreach (var l in links.Where(l => l.Type == "repo" && l.MapId != null))
        {
            var map = await _db.CodeMaps.AsNoTracking().FirstOrDefaultAsync(m => m.Id == l.MapId && m.CompanyId == companyId, ct);
            if (map == null || await CodeMapAccess.RankAsync(_db, _teams, map, agent, ct) == 0)
                throw new WorkIqException(404, "Code map not found. The agent needs to be on the map's access list.");
        }
        return new MemoryPayload(agent, title, type, text, tags, links, source);
    }

    private static Task ApplyAsync(AgentMemoryDb note, MemoryPayload p, CancellationToken ct)
    {
        note.Title = p.Title!; note.Type = p.Type!; note.Text = p.Text!;
        note.Tags = string.Join(',', p.Tags!); note.LinksJson = JsonSerializer.Serialize(p.Links, Json); note.SourceTask = p.SourceTask;
        return Task.CompletedTask;
    }

    private static List<string> TagList(AgentMemoryDb m) => m.Tags.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
    private static List<MemoryLink> Links(AgentMemoryDb m) => JsonSerializer.Deserialize<List<MemoryLink>>(m.LinksJson, Json) ?? new();
    private static HashSet<string> Words(string s) =>
        Regex.Split(s.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+").Where(w => w.Length > 2 && !Stop.Contains(w)).ToHashSet();
    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await _db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
    }

    private async Task<List<object>> DtosAsync(List<AgentMemoryDb> notes, CancellationToken ct)
    {
        var names = await NamesAsync(notes.SelectMany(n => new[] { n.CreatedBy, n.EditedByPersonId ?? 0 }), ct);
        return notes.Select(n => (object)new
        {
            id = n.Id, agentId = n.AgentUserId, title = n.Title, type = n.Type, text = n.Text, tags = TagList(n), links = Links(n),
            sourceTask = n.SourceTask, version = n.Version, author = names.GetValueOrDefault(n.CreatedBy), createdAt = Utc(n.CreatedAt),
            updatedAt = Utc(n.UpdatedAt), editedBy = n.EditedByPersonId is { } e ? names.GetValueOrDefault(e) : null,
            lastUsedAt = n.LastUsedAt is { } u ? Utc(u) : (DateTime?)null, deletedAt = n.DeletedAt is { } d ? Utc(d) : (DateTime?)null,
            needsChecking = n.NeedsChecking,
            suggestion = n.SuggestionJson == null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(n.SuggestionJson),
        }).ToList();
    }

    /// <summary>Notes or read receipts seen in bulk: who, whose and when, never what they say.</summary>
    private Task AuditViewAsync(MemoryCaller c, long agent, string action, CancellationToken ct) =>
        _audit.WriteAsync(c.CompanyId, "agentmemory", agent.ToString(), c.UserId, action, true, null, collapse: false, ct: ct);

    private Task AuditAsync(MemoryCaller c, string action, AgentMemoryDb note, CancellationToken ct) =>
        _audit.WriteAsync(c.CompanyId, "memory", note.Id.ToString(), c.UserId, action, true, null, collapse: false, ct: ct);
}

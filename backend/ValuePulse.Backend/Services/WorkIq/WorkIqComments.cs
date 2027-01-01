using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// Docs-style comments on WorkIQ files: threads anchored to a place in the file, replies, resolve / reopen, edit and
/// delete your own, @mentions and assignment, with CollabIQ emails to the people involved. Anyone who can comment on
/// the file sees and writes comments; viewers don't see them (as in Docs). The owner can delete anyone's comment.
/// </summary>
public sealed class WorkIqComments
{
    private readonly AppDbContext _db;
    private readonly WorkIqService _svc;
    private readonly WorkIqNotify _notify;

    // looked up when needed: the agent service answers comments through this class
    private readonly IServiceProvider? _services;
    private Agents.AgentEventService? _agentEvents => _services?.GetService<Agents.AgentEventService>();

    public WorkIqComments(AppDbContext db, WorkIqService svc, WorkIqNotify notify, IServiceProvider? services = null) { _db = db; _svc = svc; _notify = notify; _services = services; }

    public sealed class PersonDto { public long Id { get; set; } public string Name { get; set; } = ""; public string Email { get; set; } = ""; }
    public sealed class CommentDto
    {
        public Guid Id { get; set; }
        public PersonDto Author { get; set; } = new();
        public string Text { get; set; } = "";
        public DateTime CreatedDate { get; set; }
        public DateTime? EditedAt { get; set; }
        public bool Mine { get; set; }
        public bool CanDelete { get; set; }
        public List<PersonDto> Mentions { get; set; } = new();
    }
    public sealed class ThreadDto
    {
        public Guid Id { get; set; }
        public JsonNode? Anchor { get; set; }
        public bool Resolved { get; set; }
        public PersonDto? ResolvedBy { get; set; }
        public DateTime? ResolvedAt { get; set; }
        public PersonDto? Assignee { get; set; }
        public List<CommentDto> Comments { get; set; } = new();
        /// <summary>For the person asking: assigned to them or mentions them.</summary>
        public bool ForYou { get; set; }
        /// <summary>Stored inside the file (written in Word/Excel/PowerPoint or a PDF annotation): shown, not changed here.</summary>
        public bool InFile { get; set; }
    }
    public sealed class CreateInput
    {
        public string Text { get; set; } = "";
        public Guid? ParentId { get; set; }
        public JsonNode? Anchor { get; set; }
        public List<long>? Mentions { get; set; }
        public long? AssigneeId { get; set; }
    }
    public sealed class CreateResult
    {
        public ThreadDto Thread { get; set; } = new();
        /// <summary>People mentioned who can't open the file yet (the UI offers to share with them).</summary>
        public List<PersonDto> NoAccess { get; set; } = new();
        public int Emailed { get; set; }
    }

    private async Task<int> RankAsync(long companyId, long userId, Guid fileId, int need, CancellationToken ct)
    {
        await _svc.RequireAsync(companyId, userId, fileId, need, ct);
        return need;
    }

    public async Task<List<ThreadDto>> ListAsync(long companyId, long userId, Guid fileId, CancellationToken ct)
    {
        await RankAsync(companyId, userId, fileId, WorkIqService.Commenter, ct);
        var ownerId = await _db.WorkIqFiles.Where(f => f.Id == fileId).Select(f => f.OwnerUserId).FirstAsync(ct);
        var rows = await _db.WorkIqComments.AsNoTracking().Where(c => c.FileId == fileId && c.CompanyId == companyId && c.DeletedAt == null)
            .OrderBy(c => c.CreatedDate).ToListAsync(ct);
        var ids = rows.Select(r => r.AuthorId).Concat(rows.Where(r => r.AssigneeId != null).Select(r => r.AssigneeId!.Value))
            .Concat(rows.Where(r => r.ResolvedBy != null).Select(r => r.ResolvedBy!.Value)).Concat(rows.SelectMany(r => MentionIds(r.Mentions))).Distinct().ToList();
        var people = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => new PersonDto { Id = u.Id, Name = u.Name, Email = u.Email }, ct);
        PersonDto P(long id) => people.GetValueOrDefault(id) ?? new PersonDto { Id = id, Name = "Former member" };
        CommentDto C(WorkIqCommentDb r) => new()
        {
            Id = r.Id, Author = P(r.AuthorId), Text = r.Text, CreatedDate = r.CreatedDate, EditedAt = r.EditedAt,
            Mine = r.AuthorId == userId, CanDelete = r.AuthorId == userId || ownerId == userId,
            Mentions = MentionIds(r.Mentions).Select(P).ToList(),
        };
        var threads = new List<ThreadDto>();
        foreach (var t in rows.Where(r => r.ParentId == null))
        {
            var replies = rows.Where(r => r.ParentId == t.Id).ToList();
            var th = new ThreadDto
            {
                Id = t.Id, Anchor = Parse(t.Anchor), Resolved = t.Resolved, ResolvedAt = t.ResolvedAt,
                ResolvedBy = t.ResolvedBy == null ? null : P(t.ResolvedBy.Value), Assignee = t.AssigneeId == null ? null : P(t.AssigneeId.Value),
                Comments = new[] { t }.Concat(replies).Select(C).ToList(),
            };
            th.ForYou = t.AssigneeId == userId || new[] { t }.Concat(replies).Any(r => MentionIds(r.Mentions).Contains(userId));
            threads.Add(th);
        }
        // comments stored in the file itself, so every comment is in one list
        try
        {
            var (f, bytes) = await _svc.BytesForCommentsAsync(companyId, userId, fileId, ct);
            var i = 0;
            foreach (var c in WorkIqFileComments.Read(fileId, f.Version, f.Name, bytes))
            {
                var key = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes($"{fileId}|{i++}|{c.Author}|{c.Text}"));
                var anchor = new JsonObject { ["kind"] = c.Kind, ["label"] = c.Label };
                if (c.Quote != null) anchor["quote"] = c.Quote;
                if (c.Block != null) anchor["block"] = c.Block;
                if (c.Sheet != null) anchor["sheet"] = c.Sheet;
                if (c.Range != null) anchor["range"] = c.Range;
                if (c.Slide != null) anchor["slide"] = c.Slide;
                if (c.Page != null) anchor["page"] = c.Page;
                var th = new ThreadDto { Id = new Guid(key), Anchor = anchor, Resolved = c.Resolved, InFile = true };
                th.Comments.Add(new CommentDto { Id = th.Id, Author = new PersonDto { Name = c.Author.Length > 0 ? c.Author : "Unknown" }, Text = c.Text, CreatedDate = c.Date ?? f.CreatedDate });
                foreach (var r in c.Replies)
                    th.Comments.Add(new CommentDto { Id = Guid.NewGuid(), Author = new PersonDto { Name = r.Author.Length > 0 ? r.Author : "Unknown" }, Text = r.Text, CreatedDate = r.Date ?? c.Date ?? f.CreatedDate });
                threads.Add(th);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not WorkIqException) { _services?.GetService<ILogger<WorkIqComments>>()?.LogWarning(ex, "WorkIQ in-file comments of file {FileId} could not be read", fileId); }
        return threads;
    }

    public async Task<CreateResult> CreateAsync(long companyId, long userId, Guid fileId, CreateInput input, CancellationToken ct)
    {
        await RankAsync(companyId, userId, fileId, WorkIqService.Commenter, ct);
        var text = (input.Text ?? "").Trim();
        if (text.Length == 0) throw new WorkIqException(400, "Write a comment first.");
        if (text.Length > 8000) throw new WorkIqException(400, "That comment is too long.");
        WorkIqCommentDb? thread = null;
        if (input.ParentId != null)
        {
            thread = await _db.WorkIqComments.FirstOrDefaultAsync(c => c.Id == input.ParentId && c.FileId == fileId && c.ParentId == null && c.DeletedAt == null, ct)
                     ?? throw new WorkIqException(404, "That comment was deleted.");
            if (thread.Resolved) { thread.Resolved = false; thread.ResolvedBy = null; thread.ResolvedAt = null; }   // replying reopens, as in Docs
        }
        // mentions and the assignee: people in the company
        var wanted = (input.Mentions ?? new()).Concat(input.AssigneeId != null ? new[] { input.AssigneeId.Value } : Array.Empty<long>()).Distinct().Take(20).ToList();
        var valid = await _db.Users.AsNoTracking().Where(u => wanted.Contains(u.Id) && u.CompanyId == companyId)
            .Select(u => new PersonDto { Id = u.Id, Name = u.Name, Email = u.Email }).ToListAsync(ct);
        var mentionIds = valid.Select(v => v.Id).Where(id => input.Mentions?.Contains(id) == true || id == input.AssigneeId).ToList();
        var anchor = input.Anchor?.ToJsonString();
        if (anchor != null && anchor.Length > 4000) anchor = null;
        var row = new WorkIqCommentDb
        {
            Id = Guid.NewGuid(), CompanyId = companyId, FileId = fileId, ParentId = thread?.Id, AuthorId = userId, Text = text,
            Anchor = thread == null ? anchor : null, Mentions = mentionIds.Count > 0 ? string.Join(',', mentionIds) : null,
        };
        var target = thread ?? row;
        if (input.AssigneeId != null && valid.Any(v => v.Id == input.AssigneeId)) target.AssigneeId = input.AssigneeId;
        _db.WorkIqComments.Add(row);
        await _db.SaveChangesAsync(ct);
        var about = await _db.WorkIqFiles.AsNoTracking().FirstAsync(f => f.Id == fileId, ct);
        if (about.Kind == WorkIqDrawingFile.Kind) await _svc.AuditDrawingAsync(companyId, userId, fileId, about.Name, "drawing.comment", about.Version, ct);

        // who can't open it yet (Docs asks to share with them)
        var noAccess = new List<PersonDto>();
        foreach (var p in valid)
        {
            try { await _svc.RequireAsync(companyId, p.Id, fileId, WorkIqService.Commenter, ct); }
            catch (WorkIqException) { noAccess.Add(p); }
        }
        var emailed = await NotifyAsync(companyId, userId, fileId, target.Id, row, thread, valid.Where(v => !noAccess.Contains(v)).Select(v => v.Id).ToList(), target.AssigneeId, ct);
        // a comment assigned to an AI agent that can open the file wakes it
        if (_agentEvents != null && input.AssigneeId is long assigned && valid.Any(v => v.Id == assigned) && noAccess.All(v => v.Id != assigned))
            await _agentEvents.OnAssignedAsync(companyId, assigned, new Agents.AgentTrigger("assignment", userId, Agents.AgentEventService.Plain(text), text,
                $"/workiq/file/{fileId}?comment={target.Id}", "comment", target.Id.ToString(), fileId.ToString(), SourceId: row.Id.ToString()));
        var all = await ListAsync(companyId, userId, fileId, ct);
        return new CreateResult { Thread = all.First(t => t.Id == target.Id), NoAccess = noAccess, Emailed = emailed };
    }

    /// <summary>Emails (CollabIQ): mentioned/assigned people, the file's owner and the thread's other participants.</summary>
    private async Task<int> NotifyAsync(long companyId, long authorId, Guid fileId, Guid threadId, WorkIqCommentDb row, WorkIqCommentDb? thread,
        List<long> mentioned, long? assignee, CancellationToken ct)
    {
        var ownerId = await _db.WorkIqFiles.Where(f => f.Id == fileId).Select(f => f.OwnerUserId).FirstAsync(ct);
        var participants = thread == null ? new List<long>()
            : await _db.WorkIqComments.Where(c => (c.Id == thread.Id || c.ParentId == thread.Id) && c.DeletedAt == null).Select(c => c.AuthorId).Distinct().ToListAsync(ct);
        var anchor = Parse((thread ?? row).Anchor);
        var quote = anchor?["quote"]?.ToString() ?? anchor?["label"]?.ToString();
        var threadText = thread?.Text;
        var sent = 0;
        var done = new HashSet<long> { authorId };
        async Task Send(long to, string why)
        {
            if (!done.Add(to)) return;
            if (await _notify.CommentAsync(companyId, authorId, to, fileId, threadId, why, quote, threadText, row.Text, ct) == null) sent++;
        }
        if (assignee != null && mentioned.Contains(assignee.Value)) await Send(assignee.Value, "assigned");
        foreach (var m in mentioned) await Send(m, "mentioned");
        foreach (var p in participants) await Send(p, "replied");
        await Send(ownerId, thread == null ? "commented" : "replied");
        return sent;
    }

    public async Task EditAsync(long companyId, long userId, Guid fileId, Guid commentId, string text, CancellationToken ct)
    {
        await RankAsync(companyId, userId, fileId, WorkIqService.Commenter, ct);
        var c = await _db.WorkIqComments.FirstOrDefaultAsync(x => x.Id == commentId && x.FileId == fileId && x.DeletedAt == null, ct)
                ?? throw new WorkIqException(404, "That comment was deleted.");
        if (c.AuthorId != userId) throw new WorkIqException(403, "You can only edit your own comments.");
        text = (text ?? "").Trim();
        if (text.Length == 0) throw new WorkIqException(400, "Write a comment first.");
        c.Text = text.Length > 8000 ? text[..8000] : text;
        c.EditedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        if (_agentEvents != null) await _agentEvents.OnSourceEditedAsync(companyId, "comment", c.Id.ToString(), c.Text);
    }

    public async Task DeleteAsync(long companyId, long userId, Guid fileId, Guid commentId, CancellationToken ct)
    {
        await RankAsync(companyId, userId, fileId, WorkIqService.Commenter, ct);
        var c = await _db.WorkIqComments.FirstOrDefaultAsync(x => x.Id == commentId && x.FileId == fileId && x.DeletedAt == null, ct)
                ?? throw new WorkIqException(404, "That comment was deleted.");
        var ownerId = await _db.WorkIqFiles.Where(f => f.Id == fileId).Select(f => f.OwnerUserId).FirstAsync(ct);
        if (c.AuthorId != userId && ownerId != userId) throw new WorkIqException(403, "You can only delete your own comments.");
        var now = DateTime.UtcNow;
        c.DeletedAt = now;
        if (c.ParentId == null)   // a thread goes with its replies
            await _db.WorkIqComments.Where(x => x.ParentId == c.Id && x.DeletedAt == null).ExecuteUpdateAsync(u => u.SetProperty(x => x.DeletedAt, now), ct);
        await _db.SaveChangesAsync(ct);
        if (_agentEvents != null) await _agentEvents.OnSourceRemovedAsync(companyId, "comment", c.Id.ToString());
    }

    public async Task ResolveAsync(long companyId, long userId, Guid fileId, Guid threadId, bool resolved, CancellationToken ct)
    {
        await RankAsync(companyId, userId, fileId, WorkIqService.Commenter, ct);
        var t = await _db.WorkIqComments.FirstOrDefaultAsync(x => x.Id == threadId && x.FileId == fileId && x.ParentId == null && x.DeletedAt == null, ct)
                ?? throw new WorkIqException(404, "That comment was deleted.");
        t.Resolved = resolved;
        t.ResolvedBy = resolved ? userId : null;
        t.ResolvedAt = resolved ? DateTime.UtcNow : null;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Open comment counts per file (the file list's comment badge).</summary>
    public async Task<int> OpenCountAsync(Guid fileId, CancellationToken ct) =>
        await _db.WorkIqComments.CountAsync(c => c.FileId == fileId && c.ParentId == null && !c.Resolved && c.DeletedAt == null, ct);

    private static List<long> MentionIds(string? s) =>
        string.IsNullOrWhiteSpace(s) ? new List<long>() : s.Split(',').Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).ToList();

    private static JsonNode? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json); } catch (JsonException) { return null; }
    }
}

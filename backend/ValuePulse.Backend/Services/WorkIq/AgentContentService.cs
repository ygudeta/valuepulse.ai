using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>What an agent sends. Title, markdown and the work item (a CollabIQ message id) it belongs to.</summary>
public sealed class AgentContentInput
{
    public string? Title { get; set; }
    public string? Markdown { get; set; }
    /// <summary>Wiki pages only: a parent page in the team space.</summary>
    [JsonPropertyName("parent_id")]
    public long? ParentId { get; set; }
    [JsonPropertyName("work_item")]
    public long? WorkItem { get; set; }
    /// <summary>Updates only: the version the change was made from.</summary>
    public int? Version { get; set; }
}

public sealed record AgentContentResult(string Id, int Version, string Url, int? Slides = null);

/// <summary>A refused or failed agent content call: the HTTP status to answer, and the current version on a conflict.</summary>
public sealed class AgentContentException(int status, string message, int? version = null) : Exception(message)
{
    public int Status { get; } = status;
    public int? Version { get; } = version;
}

/// <summary>
/// AI agents write documents, decks and wiki pages as themselves. Content lands in the team space of the agent's role
/// (a wiki space and a WorkIQ folder of that name, edited by the role's agents and company admins), can be linked under a
/// work item, and every write and refusal is in the audit log (never the content).
/// </summary>
public sealed class AgentContentService
{
    public const int MaxMarkdown = 200_000, MaxTableColumns = 30, MaxTableCells = 5_000;
    public const string AgentSuffix = "(AI agent)", RolePrefix = "Agent · ";
    public const string Document = "document", Deck = "deck", WikiPage = "wiki_page";

    private readonly AppDbContext _db;
    private readonly WorkIqService _files;
    private readonly WikiService _wiki;
    private readonly CollabChatService _chat;
    private readonly AccessEventLog _audit;
    private readonly ICurrentUserContext _me;

    public AgentContentService(AppDbContext db, WorkIqService files, WikiService wiki, CollabChatService chat, AccessEventLog audit, ICurrentUserContext me)
    { _db = db; _files = files; _wiki = wiki; _chat = chat; _audit = audit; _me = me; }

    private sealed record Agent(long Id, long CompanyId, string Name, long RoleId, string Team);

    public Task<AgentContentResult> CreateAsync(string kind, AgentContentInput input, ClaimsPrincipal user, CancellationToken ct) =>
        GuardAsync("create", kind, "-", user, agent => CreateCoreAsync(agent, kind, input, user, ct), ct);

    public Task<AgentContentResult> UpdateAsync(string kind, string id, AgentContentInput input, ClaimsPrincipal user, CancellationToken ct) =>
        GuardAsync("update", kind, id, user, agent => UpdateCoreAsync(agent, kind, id, input, user, ct), ct);

    // ---- who may call, and what gets recorded when they may not ----

    private async Task<AgentContentResult> GuardAsync(string action, string kind, string id, ClaimsPrincipal user, Func<Agent, Task<AgentContentResult>> run, CancellationToken ct)
    {
        try { return await run(await AgentAsync(user, ct)); }
        catch (Exception e) when (e is AgentContentException or WorkIqException or CollabException)
        {
            var status = e switch { AgentContentException a => a.Status, WorkIqException w => w.Status, CollabException c => c.Status, _ => 400 };
            await AuditAsync(action, kind, id, false, $"{status} {e.Message}", ct);
            throw e as AgentContentException ?? new AgentContentException(status, e.Message);
        }
    }

    private async Task<Agent> AgentAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == _me.UserId && x.CompanyId == _me.CompanyId, ct);
        var role = u == null ? null : await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == u.RoleId && r.CompanyId == u.CompanyId, ct);
        if (u == null || role == null || u.Kind != "service" || !(u.Name ?? "").TrimEnd().EndsWith(AgentSuffix, StringComparison.Ordinal)
            || !role.Name.StartsWith(RolePrefix, StringComparison.Ordinal))
            throw new AgentContentException(403, "Only AI agents can use this. People write in the WorkIQ editors.");
        if (!JwtScopeClaims.HasScope(user, "workiq", "workiqAccess") || !JwtScopeClaims.HasScope(user, "workiq", "workiqFileCreate"))
            throw new AgentContentException(403, "Your role needs WorkIQ access and 'creating files and folders'.");
        return new Agent(u.Id, u.CompanyId, u.Name!, role.Id, role.Name);
    }

    private Task AuditAsync(string action, string kind, string id, bool allowed, string detail, CancellationToken ct) =>
        _audit.WriteAsync(_me.CompanyId, kind, id, _me.UserId, $"agent.{action}", allowed, "agent", detail: detail.Length > 400 ? detail[..400] : detail, collapse: false, ct: ct);

    private static string NameDetail(string title) => JsonSerializer.Serialize(new Dictionary<string, string> { [AuditChangesFilter.NameKey] = title });

    private static (string Title, string Markdown) Check(string? title, string? markdown)
    {
        title = AgentMarkdown.Normalize(title).Replace('\n', ' ').Trim();
        if (title.Length == 0) throw new AgentContentException(400, "title is required.");
        if (title.Length > 200) throw new AgentContentException(400, "title is limited to 200 characters.");
        return (title, CheckMarkdown(markdown));
    }

    private static string CheckMarkdown(string? markdown)
    {
        if (markdown == null) throw new AgentContentException(400, "markdown is required.");
        if (markdown.Length > MaxMarkdown) throw new AgentContentException(400, $"markdown is limited to {MaxMarkdown:N0} characters.");
        CheckTables(markdown);
        return markdown;
    }

    /// <summary>Office tables pad every row to the widest one, so the text limit alone doesn't bound what gets built.</summary>
    private static void CheckTables(string markdown)
    {
        var cells = 0L;
        foreach (var table in AgentMarkdown.Parse(markdown).Where(b => b.Kind == AgentMarkdown.Kind.Table))
        {
            var columns = table.Rows!.Max(r => r.Count);
            if (columns > MaxTableColumns) throw new AgentContentException(400, $"A table is limited to {MaxTableColumns} columns.");
            cells += (long)columns * table.Rows!.Count;
            if (cells > MaxTableCells)
                throw new AgentContentException(400, $"Tables are limited to {MaxTableCells:N0} cells in total (rows × the widest row).");
        }
    }

    private static List<string> Slides(string markdown)
    {
        var parts = AgentMarkdown.SplitSlides(markdown);
        if (parts.Count > AgentOfficeFiles.MaxSlides) throw new AgentContentException(400, $"A deck is limited to {AgentOfficeFiles.MaxSlides} slides.");
        return parts;
    }

    /// <summary>Before anything is written: a work item the agent can't see refuses the whole call.</summary>
    private async Task CheckWorkItemAsync(Agent a, long? workItem, ClaimsPrincipal user, CancellationToken ct)
    {
        if (workItem == null) return;
        if (!JwtScopeClaims.HasScope(user, "collabiq", "collabAccess")) throw new AgentContentException(404, "Work item not found.");
        await _chat.LinkTargetAsync(a.CompanyId, a.Id, workItem.Value, ct);
    }

    private async Task LinkAsync(Agent a, long? workItem, string kind, string id, string title, CancellationToken ct)
    {
        if (workItem == null) return;
        var link = new CollabLink(kind == WikiPage ? WikiPage : "file", id, title);
        if (await _chat.AddLinkAsync(a.CompanyId, a.Id, workItem.Value, link, ct))
            await AuditAsync("link", kind, id, true, JsonSerializer.Serialize(new Dictionary<string, object> { [AuditChangesFilter.NameKey] = title, ["workItem"] = workItem }), ct);
    }

    // ---- create ----

    private async Task<AgentContentResult> CreateCoreAsync(Agent a, string kind, AgentContentInput input, ClaimsPrincipal user, CancellationToken ct)
    {
        var (title, markdown) = Check(input.Title, input.Markdown);
        var parts = kind == Deck ? Slides(markdown) : null;
        await CheckWorkItemAsync(a, input.WorkItem, user, ct);

        AgentContentResult result;
        if (kind == WikiPage)
        {
            var space = await TeamSpaceAsync(a, ct);
            var page = await _wiki.CreatePageAsync(a.CompanyId, a.Id, false, space, input.ParentId, title, "guide", AgentMarkdown.Html(markdown), ct);
            result = new AgentContentResult(page.Id.ToString(), page.Version, $"/workiq/wiki/page/{page.Id}");
        }
        else
        {
            var folder = await TeamFolderAsync(a, ct);
            var bytes = kind == Deck ? AgentOfficeFiles.Pptx(title, parts!, a.Name) : AgentOfficeFiles.Docx(title, markdown, a.Name);
            var file = await _files.CreateFileAsync(a.CompanyId, a.Id, folder, title + (kind == Deck ? ".pptx" : ".docx"), new MemoryStream(bytes), ct);
            result = new AgentContentResult(file.Id.ToString(), file.Version, $"/workiq/file/{file.Id}", parts?.Count);
        }
        await AuditAsync("create", kind, result.Id, true, NameDetail(title), ct);
        await LinkAsync(a, input.WorkItem, kind, result.Id, title, ct);
        return result;
    }

    // ---- update ----

    private static AgentContentException Stale(int current) => new(409, $"It changed since version you read: the current version is {current}.", current);

    /// <summary>A save that lost to another one after our version check: the same answer as a stale version.</summary>
    private static async Task<T> IfUnchangedAsync<T>(Func<Task<T>> save, Func<Task<AgentContentException>> stale)
    {
        try { return await save(); }
        catch (WorkIqException e) when (e.Status == 409) { throw await stale(); }
    }

    private async Task<AgentContentResult> UpdateCoreAsync(Agent a, string kind, string id, AgentContentInput input, ClaimsPrincipal user, CancellationToken ct)
    {
        if (kind is not (Document or Deck or WikiPage)) throw new AgentContentException(400, "kind must be document, deck or wiki_page.");
        var markdown = CheckMarkdown(input.Markdown);
        var newTitle = input.Title == null ? null : Check(input.Title, markdown).Title;
        var version = input.Version ?? throw new AgentContentException(400, "version is required: the version you changed.");
        var parts = kind == Deck ? Slides(markdown) : null;
        await CheckWorkItemAsync(a, input.WorkItem, user, ct);

        AgentContentResult result;
        string title;
        if (kind == WikiPage)
        {
            if (!long.TryParse(id, out var pageId)) throw new AgentContentException(404, "Page not found.");
            var page = await _wiki.GetPageAsync(a.CompanyId, a.Id, false, pageId, ct);
            if (page.Role is not ("editor" or "owner")) throw new AgentContentException(403, "You need edit access to this page.");
            if (page.Version != version) throw Stale(page.Version);
            var saved = await IfUnchangedAsync(
                () => _wiki.SavePageAsync(a.CompanyId, a.Id, false, pageId, newTitle, AgentMarkdown.Html(markdown), null, null, null, null, false, ct, version),
                async () => Stale((await _wiki.GetPageAsync(a.CompanyId, a.Id, false, pageId, ct)).Version));
            title = saved.Title;
            result = new AgentContentResult(id, saved.Version, $"/workiq/wiki/page/{pageId}");
        }
        else
        {
            if (!Guid.TryParse(id, out var fileId)) throw new AgentContentException(404, "File not found.");
            var row = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fileId && f.CompanyId == a.CompanyId && f.TrashedAt == null, ct)
                      ?? throw new AgentContentException(404, "File not found.");
            var visible = await _files.VisibleAsync(a.CompanyId, a.Id, new[] { fileId }, ct);
            var file = visible.Count == 0 ? null : await _files.GetAsync(a.CompanyId, a.Id, fileId, ct);
            if (file == null || file.Role is not ("editor" or "owner")) throw new AgentContentException(403, "You need edit access to this file.");
            var ext = kind == Deck ? ".pptx" : ".docx";
            if (!row.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) throw new AgentContentException(400, $"That file is not a {kind}.");
            if (file.Version != version) throw Stale(file.Version);
            title = newTitle ?? Path.GetFileNameWithoutExtension(row.Name);
            var bytes = kind == Deck ? AgentOfficeFiles.Pptx(title, parts!, a.Name) : AgentOfficeFiles.Docx(title, markdown, a.Name);
            var saved = await IfUnchangedAsync(
                () => _files.SaveContentAsync(a.CompanyId, a.Id, fileId, new MemoryStream(bytes), ct, version),
                async () => Stale((await _files.GetAsync(a.CompanyId, a.Id, fileId, ct)).Version));
            if (newTitle != null) await _files.UpdateAsync(a.CompanyId, a.Id, fileId, title + ext, null, null, false, null, ct);
            result = new AgentContentResult(id, saved.Version, $"/workiq/file/{fileId}", parts?.Count);
        }
        await AuditAsync("update", kind, id, true, NameDetail(title), ct);
        await LinkAsync(a, input.WorkItem, kind, id, title, ct);
        return result;
    }

    // ---- the team space: chosen from the caller's role, never from input ----

    /// <summary>Agents holding the role, and company admins (with whether each is an admin).</summary>
    private async Task<List<(long Id, bool Admin)>> EditorsAsync(Agent a, CancellationToken ct)
    {
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == a.CompanyId).ToListAsync(ct);
        var admin = roles.Where(r => r.Scopes != null && r.Scopes.TryGetValue("company", out var p) && p.Contains("companyUpdate")).Select(r => r.Id).ToHashSet();
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == a.CompanyId && u.Status == "active").Select(u => new { u.Id, u.RoleId, u.Kind }).ToListAsync(ct);
        return users.Where(u => (u.RoleId == a.RoleId && u.Kind == "service") || (admin.Contains(u.RoleId) && u.Kind != "service" && u.Kind != "support"))
            .Select(u => (u.Id, admin.Contains(u.RoleId))).ToList();
    }

    /// <summary>Accounts holding the agent's role: a space or folder of the team is one that such an agent made.</summary>
    private IQueryable<long> TeamAgents(Agent a) =>
        _db.Users.Where(u => u.CompanyId == a.CompanyId && u.Kind == "service" && u.RoleId == a.RoleId).Select(u => u.Id);

    private async Task<long> TeamSpaceAsync(Agent a, CancellationToken ct)
    {
        var mates = TeamAgents(a);
        var id = await _db.WikiSpaces.Where(s => s.CompanyId == a.CompanyId && s.ArchivedAt == null && s.Name == a.Team && mates.Contains(s.OwnerUserId))
            .OrderBy(s => s.Id).Select(s => (long?)s.Id).FirstOrDefaultAsync(ct);
        if (id != null) return id.Value; // membership is the owners' to manage from here on
        var space = await _wiki.SaveSpaceAsync(a.CompanyId, a.Id, false, null, a.Team, $"What the {a.Team} agents write.", null, null, "company", ct);
        await _wiki.SetMemberAsync(a.CompanyId, a.Id, false, space.Id, 0, "editor", ct, a.RoleId);
        return space.Id;
    }

    private async Task<Guid> TeamFolderAsync(Agent a, CancellationToken ct)
    {
        var mates = TeamAgents(a);
        var existing = await _db.WorkIqFiles.AsNoTracking()
            .Where(f => f.CompanyId == a.CompanyId && f.ParentId == null && f.Kind == "folder" && f.Name == a.Team && f.TrashedAt == null && mates.Contains(f.OwnerUserId))
            .OrderBy(f => f.CreatedDate).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
        if (existing is Guid id)
        {
            // sharing is the owners' to manage from here on: what a person removed is never given back
            var visible = await _files.VisibleAsync(a.CompanyId, a.Id, new[] { id }, ct);
            var role = visible.Count == 0 ? null : (await _files.GetAsync(a.CompanyId, a.Id, id, ct)).Role;
            if (role is not ("editor" or "owner"))
                throw new AgentContentException(403, $"You can't edit the team folder '{a.Team}'. Ask a company admin to share it with you.");
            return id;
        }

        var folderId = (await _files.CreateFolderAsync(a.CompanyId, a.Id, null, a.Team, ct)).Id;
        foreach (var (userId, admin) in await EditorsAsync(a, ct))
            if (userId != a.Id)
                await _files.SetShareAsync(a.CompanyId, a.Id, folderId, userId, admin ? "owner" : "editor", ct);
        return folderId;
    }
}

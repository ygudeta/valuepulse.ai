using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Memory;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.CodeMaps;

public sealed record MapAccessEntry(long? UserId, string? TeamKey, string Role);
public sealed record MapConnectPayload(string? Name, string? Url, string? Branch, string? Token);
public sealed record MapChange(string Key, string Title, string Kind, string Change, long WikiPageId, long PageId, bool Suggested, List<MapCommit> Commits, string? Before, string? After);
public sealed record MapCommit(string Sha, string Subject);

/// <summary>Connects repositories and keeps their map pages up to date.</summary>
public sealed class CodeMapService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<long, SemaphoreSlim> Locks = new();
    private readonly AppDbContext _db;
    private readonly WikiService _wiki;
    private readonly GitRepo _git;
    private readonly AccessEventLog _audit;
    private readonly IDataProtector _protector;
    private readonly AccessTeamService? _teams;
    private readonly ILogger<CodeMapService> _log;

    public CodeMapService(AppDbContext db, WikiService wiki, GitRepo git, AccessEventLog audit, IDataProtectionProvider protection,
        ILogger<CodeMapService> log, AccessTeamService? teams = null)
    {
        _db = db; _wiki = wiki; _git = git; _audit = audit; _log = log; _teams = teams;
        _protector = protection.CreateProtector("ValuePulse.CodeMaps.Token.v1");
    }

    private static DateTime? Utc(DateTime? d) => d is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    /// <summary>The map, if the person may see it at the needed level; otherwise "not found" (or "view only").</summary>
    private async Task<(CodeMapDb Map, int Rank)> MapAsync(long companyId, long userId, long id, int need, CancellationToken ct)
    {
        var map = await _db.CodeMaps.FirstOrDefaultAsync(m => m.Id == id && m.CompanyId == companyId && m.DeletedAt == null, ct);
        var rank = map == null ? 0 : await CodeMapAccess.RankAsync(_db, _teams, map, userId, ct);
        if (rank == 0) throw new WorkIqException(404, "Code map not found.");
        if (rank < need) throw new WorkIqException(403, "You can read this code map but not change it.");
        return (map!, rank);
    }

    public async Task<List<object>> ListAsync(long companyId, long userId, CancellationToken ct)
    {
        var maps = await _db.CodeMaps.AsNoTracking().Where(m => m.CompanyId == companyId && m.DeletedAt == null).OrderBy(m => m.Name).ToListAsync(ct);
        var list = new List<object>();
        foreach (var m in maps)
        {
            var rank = await CodeMapAccess.RankAsync(_db, _teams, m, userId, ct);
            if (rank > 0) list.Add(Dto(m, rank));
        }
        return list;
    }

    private static object Dto(CodeMapDb m, int rank) => new
    {
        id = m.Id, name = m.Name, url = m.RepoUrl, branch = m.Branch, hasToken = m.TokenProtected != null, spaceId = m.WikiSpaceId,
        commit = m.LastCommit, checkedAt = Utc(m.LastCheckedAt), status = m.Status, error = m.Error, canEdit = rank >= CodeMapAccess.Editor,
    };

    public async Task<object> GetAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        var (map, rank) = await MapAsync(companyId, userId, id, CodeMapAccess.Viewer, ct);
        var pages = await _db.CodeMapPages.AsNoTracking().Where(p => p.CodeMapId == id).ToListAsync(ct);
        var last = await _db.CodeMapRefreshes.AsNoTracking().Where(r => r.CodeMapId == id).OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        var access = await _db.CodeMapAccess.AsNoTracking().Where(a => a.CodeMapId == id).ToListAsync(ct);
        var ids = access.Where(a => a.UserId != null).Select(a => a.UserId!.Value).Append(map.CreatedBy).ToList();
        var names = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        await _audit.WriteAsync(companyId, "codemap", id.ToString(), userId, "codemap.read", true, null, ct: ct);
        return new
        {
            map = Dto(map, rank),
            createdBy = names.GetValueOrDefault(map.CreatedBy),
            access = access.Select(a => new { userId = a.UserId, teamKey = a.TeamKey, role = a.Role, name = a.UserId is { } u ? names.GetValueOrDefault(u) : null }),
            pages = pages.OrderBy(p => p.Key.StartsWith("module:") ? 1 : 0).ThenBy(p => p.Key)
                .Select(p => new { id = p.Id, title = p.Title, wikiPageId = p.WikiPageId, commit = p.Commit, suggested = p.SuggestionHtml != null, drawing = p.DiagramSvg != null }),
            lastRefresh = last == null ? null : new
            {
                at = Utc(last.At), from = last.FromCommit, to = last.ToCommit, status = last.Status, error = last.Error, trigger = last.Trigger,
                changes = JsonSerializer.Deserialize<JsonElement>(last.ChangesJson),
            },
        };
    }

    public async Task<object> ConnectAsync(long companyId, long userId, MapConnectPayload p, CancellationToken ct)
    {
        var url = (p.Url ?? "").Trim();
        var branch = string.IsNullOrWhiteSpace(p.Branch) ? "main" : p.Branch.Trim();
        if (url.Length is 0 or > 500) throw new WorkIqException(400, "Give the repository's https:// address.");
        if (branch.Length > 200 || branch.StartsWith('-') || branch.Any(c => char.IsWhiteSpace(c) || c is '~' or '^' or ':' or '?' or '*' or '['))
            throw new WorkIqException(400, "That is not a branch name.");
        await _git.CheckAsync(url, ct);
        var name = string.IsNullOrWhiteSpace(p.Name) ? url.TrimEnd('/').Split('/')[^1].Replace(".git", "") : p.Name.Trim();
        if (name.Length > 100) name = name[..100];
        if (SecretScan.Find(name, url) != null) throw new WorkIqException(400, "Keep tokens out of the name and address; use the token box.");

        var map = new CodeMapDb
        {
            CompanyId = companyId, CreatedBy = userId, Name = name, RepoUrl = url, Branch = branch,
            TokenProtected = string.IsNullOrWhiteSpace(p.Token) ? null : _protector.Protect(p.Token.Trim()),
        };
        var space = new WikiSpaceDb { CompanyId = companyId, OwnerUserId = userId, Name = $"Code map: {name}", Description = "Kept up to date from the repository.", Visibility = "restricted" };
        _db.WikiSpaces.Add(space);
        await _db.SaveChangesAsync(ct);
        map.WikiSpaceId = space.Id;
        _db.CodeMaps.Add(map);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(companyId, "codemap", map.Id.ToString(), userId, "codemap.connect", true, null, collapse: false, ct: ct);
        return Dto(map, CodeMapAccess.Editor);
    }

    public async Task SetAccessAsync(long companyId, long userId, long id, List<MapAccessEntry> entries, CancellationToken ct)
    {
        var (map, _) = await MapAsync(companyId, userId, id, CodeMapAccess.Editor, ct);
        var teamKeys = _teams == null ? new HashSet<string>() : (await _teams.ListAsync(companyId)).Select(t => t.Key).ToHashSet();
        var rows = new List<CodeMapAccessDb>();
        foreach (var e in entries.Take(200))
        {
            if (e.Role is not ("viewer" or "editor")) throw new WorkIqException(400, "Access is viewer or editor.");
            if (e.UserId is { } u)
            {
                if (!await _db.Users.AnyAsync(x => x.Id == u && x.CompanyId == companyId, ct)) throw new WorkIqException(404, "Person not found.");
            }
            else if (e.TeamKey == null || !teamKeys.Contains(e.TeamKey)) throw new WorkIqException(404, "Team not found.");
            rows.Add(new CodeMapAccessDb { CodeMapId = id, UserId = e.UserId, TeamKey = e.UserId == null ? e.TeamKey : null, Role = e.Role });
        }
        _db.CodeMapAccess.RemoveRange(_db.CodeMapAccess.Where(a => a.CodeMapId == id));
        _db.CodeMapAccess.AddRange(rows);
        await _db.SaveChangesAsync(ct);
        var who = string.Join(", ", rows.Select(r => $"{(r.UserId is { } u ? "user " + u : r.TeamKey)}={r.Role}"));
        await _audit.WriteAsync(companyId, "codemap", id.ToString(), userId, "codemap.share", true, null, detail: who, collapse: false, ct: ct);
    }

    /// <summary>Who an editor can add: active people and AI agents (not other integrations, not the support account).</summary>
    public async Task<List<object>> CandidatesAsync(long companyId, long userId, long id, string? q, CancellationToken ct)
    {
        var (map, _) = await MapAsync(companyId, userId, id, CodeMapAccess.Editor, ct);
        var text = (q ?? "").Trim().ToLower();
        if (text.Length == 0) return new();
        var suffix = AgentRules.Suffix.ToLower();
        var found = await _db.Users.AsNoTracking()
            .Where(u => u.CompanyId == companyId && u.Status == "active" && u.Id != map.CreatedBy && u.Kind != "support"
                        && (u.Kind != "service" ? u.Name.ToLower().Contains(text) || u.Email.ToLower().Contains(text)
                            : u.Name.ToLower().EndsWith(suffix) && u.Name.ToLower().Contains(text)))
            .OrderBy(u => u.Name).Take(20).Select(u => new { u.Id, u.Name }).ToListAsync(ct);
        return found.Select(u => (object)new { id = u.Id, name = u.Name }).ToList();
    }

    public async Task DeleteAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        var (map, _) = await MapAsync(companyId, userId, id, CodeMapAccess.Editor, ct);
        map.DeletedAt = DateTime.UtcNow;
        map.TokenProtected = null;
        var space = await _db.WikiSpaces.FirstOrDefaultAsync(s => s.Id == map.WikiSpaceId, ct);
        if (space != null) space.ArchivedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(companyId, "codemap", id.ToString(), userId, "codemap.delete", true, null, collapse: false, ct: ct);
    }

    public async Task<object> RefreshAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        await MapAsync(companyId, userId, id, CodeMapAccess.Editor, ct);
        await _audit.WriteAsync(companyId, "codemap", id.ToString(), userId, "codemap.refresh", true, null, collapse: false, ct: ct);
        await BuildAsync(id, "manual", ct);
        _db.ChangeTracker.Clear();
        return await GetAsync(companyId, userId, id, ct);
    }

    /// <summary>The background check: rebuilds only when the branch has a new commit.</summary>
    public async Task CheckAsync(long id, CancellationToken ct)
    {
        var map = await _db.CodeMaps.FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, ct);
        if (map == null) return;
        try
        {
            var head = await _git.HeadAsync(map.RepoUrl, map.Branch, Token(map), ct);
            if (head == map.LastCommit && map.Status == "ok")
            {
                map.LastCheckedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
                return;
            }
        }
        catch (WorkIqException ex) { await FailAsync(map, "auto", ex.Message, ct); return; }
        catch (CryptographicException ex)
        {
            _log.LogError(ex, "code map {Map} token cannot be read", id);
            await FailAsync(map, "auto", "The saved read token can no longer be read. Connect the repository again.", ct);
            return;
        }
        await BuildAsync(id, "auto", ct);
    }

    private string? Token(CodeMapDb map) => map.TokenProtected == null ? null : _protector.Unprotect(map.TokenProtected);

    private async Task FailAsync(CodeMapDb map, string trigger, string reason, CancellationToken ct)
    {
        // a background check that keeps failing the same way is listed once
        if (trigger != "auto" || map.Status != "failed" || map.Error != reason)
            _db.CodeMapRefreshes.Add(new CodeMapRefreshDb { CodeMapId = map.Id, FromCommit = map.LastCommit, Status = "failed", Error = reason, Trigger = trigger });
        map.Status = "failed"; map.Error = reason; map.LastCheckedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    private async Task BuildAsync(long id, string trigger, CancellationToken ct)
    {
        var gate = Locks.GetOrAdd(id, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(ct);
        try
        {
            var map = await _db.CodeMaps.FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, ct);
            if (map == null) return;
            await _db.Entry(map).ReloadAsync(ct);
            try
            {
                var snapshot = await _git.ReadAsync(map.RepoUrl, map.Branch, Token(map), CodeAnalyzer.WantsText, ct);
                // nothing new: the last list of changes stays
                if (snapshot.Commit == map.LastCommit && map.Status == "ok")
                {
                    map.LastCheckedAt = DateTime.UtcNow;
                    await _db.SaveChangesAsync(ct);
                }
                else await WriteAsync(map, snapshot, trigger, ct);
            }
            catch (WorkIqException ex) { await FailAsync(map, trigger, ex.Message, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "code map {Map} refresh failed", id);
                _db.ChangeTracker.Clear();
                map = await _db.CodeMaps.FirstAsync(m => m.Id == id, ct);
                await FailAsync(map, trigger, "The refresh stopped unexpectedly. Try again.", ct);
            }
        }
        finally { gate.Release(); }
    }

    private static string WithCommit(string html, string commit) => html + $"<p><em>Built from commit {commit[..8]}</em></p>";

    private async Task WriteAsync(CodeMapDb map, RepoSnapshot snapshot, string trigger, CancellationToken ct)
    {
        var (actor, space) = (map.CreatedBy, map.WikiSpaceId!.Value);
        var pages = CodeAnalyzer.Analyze(snapshot.Files);
        var existing = await _db.CodeMapPages.Where(p => p.CodeMapId == map.Id).ToListAsync(ct);
        var since = snapshot.History.TakeWhile(c => c.Sha != map.LastCommit).ToList();
        if (map.LastCommit == null) since = snapshot.History.Take(1).ToList();
        List<MapCommit> Commits(IEnumerable<string> sources)
        {
            var set = sources.ToHashSet();
            return since.Where(c => c.Files.Any(set.Contains)).Take(20).Select(c => new MapCommit(c.Sha, c.Subject)).ToList();
        }
        var changes = new List<MapChange>();

        foreach (var page in pages)
        {
            var old = existing.FirstOrDefault(p => p.Key == page.Key);
            var changed = old == null || old.SourcesHash != page.SourcesHash || old.GeneratedHtml != page.Html;
            var drawingChange = page.Diagram == null ? null : old?.DiagramSource == null ? "added" : old.DiagramSource != page.Diagram.Source ? "changed" : "unchanged";
            string? before = null;
            var suggested = old?.SuggestionHtml != null;
            var commits = changed ? Commits(page.Sources.Concat(old == null ? new() : JsonSerializer.Deserialize<List<string>>(old.SourcesJson)!)) : new();
            var row = old;
            if (row == null)
            {
                var parent = page.Key.StartsWith("module:") ? existing.FirstOrDefault(p => p.Key == "architecture")?.WikiPageId : null;
                var created = await _wiki.CreatePageAsync(map.CompanyId, actor, false, space, parent, page.Title, page.Key == "architecture" ? "overview" : "reference",
                    WithCommit(page.Html, snapshot.Commit), ct);
                row = new CodeMapPageDb { CodeMapId = map.Id, Key = page.Key, Title = page.Title, WikiPageId = created.Id };
                row.WrittenHtml = await _db.WikiPages.AsNoTracking().Where(w => w.Id == created.Id).Select(w => w.ContentHtml).FirstAsync(ct);
                _db.CodeMapPages.Add(row);
                existing.Add(row);
            }
            else if (changed)
            {
                before = WikiService.TextOf(row.GeneratedHtml);
                var wikiPage = await _db.WikiPages.AsNoTracking().FirstOrDefaultAsync(w => w.Id == row.WikiPageId && w.TrashedAt == null, ct);
                var html = WithCommit(page.Html, snapshot.Commit);
                suggested = false;
                row.SuggestionHtml = null;
                if (wikiPage == null || wikiPage.ContentHtml != row.WrittenHtml)
                {
                    // a person changed (or removed) the page: theirs stays, the new version is offered
                    row.SuggestionHtml = html;
                    suggested = true;
                }
                else
                {
                    await _wiki.SavePageAsync(map.CompanyId, actor, false, row.WikiPageId, null, html, null, null, null, null, false, ct);
                    row.WrittenHtml = await _db.WikiPages.AsNoTracking().Where(w => w.Id == row.WikiPageId).Select(w => w.ContentHtml).FirstAsync(ct);
                }
            }
            if (changed)
            {
                row.GeneratedHtml = page.Html; row.SourcesHash = page.SourcesHash; row.SourcesJson = JsonSerializer.Serialize(page.Sources); row.Commit = snapshot.Commit;
                row.DiagramSvg = page.Diagram?.Svg; row.DiagramSource = page.Diagram?.Source; row.DiagramDescription = page.Diagram?.Description;
            }
            await _db.SaveChangesAsync(ct);
            var change = old == null ? "added" : changed ? "changed" : "unchanged";
            changes.Add(new MapChange(page.Key, page.Title, "page", change, row.WikiPageId, row.Id, suggested, commits,
                change == "changed" ? before : null, change == "changed" ? WikiService.TextOf(page.Html) : null));
            if (drawingChange != null)
                changes.Add(new MapChange(page.Key, page.Title + " diagram", "drawing", drawingChange, row.WikiPageId, row.Id, false,
                    drawingChange == "unchanged" ? new() : commits, null, null));
        }

        foreach (var gone in existing.Where(e => pages.All(p => p.Key != e.Key)).ToList())
        {
            var wikiPage = await _db.WikiPages.AsNoTracking().FirstOrDefaultAsync(w => w.Id == gone.WikiPageId && w.TrashedAt == null, ct);
            // a page a person wrote on is kept, no longer refreshed
            if (wikiPage != null && wikiPage.ContentHtml == gone.WrittenHtml)
                await _wiki.DeletePageAsync(map.CompanyId, actor, false, gone.WikiPageId, ct);
            changes.Add(new MapChange(gone.Key, gone.Title, "page", "removed", gone.WikiPageId, gone.Id, false,
                Commits(JsonSerializer.Deserialize<List<string>>(gone.SourcesJson)!), WikiService.TextOf(gone.GeneratedHtml), null));
            _db.CodeMapPages.Remove(gone);
        }

        var files = snapshot.Files.ToDictionary(f => f.Path, f => f.Sha);
        var previous = JsonSerializer.Deserialize<Dictionary<string, string>>(map.FilesJson) ?? new();
        await FlagNotesAsync(map, previous.Where(f => files.GetValueOrDefault(f.Key) != f.Value).Select(f => f.Key).ToList(), snapshot.Commit, ct);

        _db.CodeMapRefreshes.Add(new CodeMapRefreshDb
        {
            CodeMapId = map.Id, FromCommit = map.LastCommit, ToCommit = snapshot.Commit, Trigger = trigger, ChangesJson = JsonSerializer.Serialize(changes, Json),
        });
        map.LastCommit = snapshot.Commit; map.FilesJson = JsonSerializer.Serialize(files); map.Status = "ok"; map.Error = null; map.LastCheckedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Notes that point at a changed file need checking, for agents that can see this map.</summary>
    private async Task FlagNotesAsync(CodeMapDb map, List<string> changed, string commit, CancellationToken ct)
    {
        if (changed.Count == 0) return;
        var notes = await _db.AgentMemories.Where(n => n.CompanyId == map.CompanyId && n.DeletedAt == null && n.LinksJson.Contains("repo")).ToListAsync(ct);
        foreach (var note in notes)
        {
            var links = JsonSerializer.Deserialize<List<MemoryLink>>(note.LinksJson, Json) ?? new();
            var hit = links.Where(l => l.Type == "repo" && (l.MapId == null || l.MapId == map.Id))
                .SelectMany(l => changed.Where(f => f == l.Target || f.StartsWith(l.Target.TrimEnd('/') + "/", StringComparison.Ordinal))).FirstOrDefault();
            if (hit != null && await CodeMapAccess.RankAsync(_db, _teams, map, note.AgentUserId, ct) > 0)
                note.NeedsChecking = $"{hit} changed in commit {commit[..8]}";
        }
    }

    // ---- what a wiki page of a map shows ----

    private async Task<(CodeMapDb Map, int Rank, CodeMapPageDb Page)> PageAsync(long companyId, long userId, System.Linq.Expressions.Expression<Func<CodeMapPageDb, bool>> which, int need, CancellationToken ct)
    {
        var page = await _db.CodeMapPages.FirstOrDefaultAsync(which, ct) ?? throw new WorkIqException(404, "Code map page not found.");
        var (map, rank) = await MapAsync(companyId, userId, page.CodeMapId, need, ct);
        return (map, rank, page);
    }

    private static object PageDto(CodeMapDb map, int rank, CodeMapPageDb p) => new
    {
        id = p.Id, mapId = map.Id, mapName = map.Name, title = p.Title, wikiPageId = p.WikiPageId, commit = p.Commit, canEdit = rank >= CodeMapAccess.Editor,
        svg = p.DiagramSvg, source = p.DiagramSource, description = p.DiagramDescription,
        suggestion = p.SuggestionHtml == null ? null : WikiService.TextOf(p.SuggestionHtml),
    };

    /// <summary>The map page behind a wiki page, or null when the wiki page is not one (or the person can't see it).</summary>
    public async Task<object?> ByWikiPageAsync(long companyId, long userId, long wikiPageId, CancellationToken ct)
    {
        try { var (map, rank, page) = await PageAsync(companyId, userId, p => p.WikiPageId == wikiPageId, CodeMapAccess.Viewer, ct); return PageDto(map, rank, page); }
        catch (WorkIqException ex) when (ex.Status == 404) { return null; }
    }

    public async Task<object> DrawingAsync(long companyId, long userId, long mapId, long pageId, CancellationToken ct)
    {
        var (map, rank, page) = await PageAsync(companyId, userId, p => p.Id == pageId && p.CodeMapId == mapId && p.DiagramSvg != null, CodeMapAccess.Viewer, ct);
        return PageDto(map, rank, page);
    }

    public async Task<object> DecideAsync(long companyId, long userId, long pageId, bool accept, CancellationToken ct)
    {
        var (map, rank, page) = await PageAsync(companyId, userId, p => p.Id == pageId, CodeMapAccess.Editor, ct);
        if (page.SuggestionHtml == null) throw new WorkIqException(409, "There is no suggestion on this page.");
        if (accept)
        {
            await _wiki.SavePageAsync(companyId, userId, false, page.WikiPageId, null, page.SuggestionHtml, null, null, null, null, false, ct);
            page.WrittenHtml = await _db.WikiPages.AsNoTracking().Where(w => w.Id == page.WikiPageId).Select(w => w.ContentHtml).FirstAsync(ct);
        }
        page.SuggestionHtml = null;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(companyId, "codemap", map.Id.ToString(), userId, accept ? "codemap.accept" : "codemap.dismiss", true, null, collapse: false, ct: ct);
        return PageDto(map, rank, page);
    }
}

/// <summary>Looks at each connected branch every five minutes.</summary>
public sealed class CodeMapWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<CodeMapWorker> _log;
    public CodeMapWorker(IServiceScopeFactory scopes, ILogger<CodeMapWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await CheckDueAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "code map check failed"); }
        }
    }

    /// <summary>One pass over the maps that are due. A map that fails does not hold back the others.</summary>
    public async Task CheckDueAsync(CancellationToken ct)
    {
        List<long> due;
        using (var scope = _scopes.CreateScope())
        {
            var before = DateTime.UtcNow.AddMinutes(-4.5);
            due = await scope.ServiceProvider.GetRequiredService<AppDbContext>().CodeMaps.AsNoTracking()
                .Where(m => m.DeletedAt == null && m.Status != "never" && m.LastCheckedAt < before).OrderBy(m => m.LastCheckedAt).Select(m => m.Id).ToListAsync(ct);
        }
        foreach (var id in due)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<CodeMapService>().CheckAsync(id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "code map {Map} check failed", id); }
        }
    }
}

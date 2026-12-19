using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Wiki;

/// <summary>One change as shown to the reader: its words (inserted and deleted stretches), its status, and whether it can be applied now.</summary>
public sealed record WikiSuggestionChangeDto(long Id, int Index, string Kind, string Label, string Status, string? Reason, List<WikiDiffSegment> Segments,
    bool FormatOnly, bool CanApply, string? DecidedBy, DateTime? DecidedAt, int? ResultVersion);

public sealed record WikiSuggestionDto(Guid Id, long PageId, long SuggesterId, string Suggester, bool Mine, int BaseVersion, int PageVersion, string? Note, bool AiDrafted,
    DateTime CreatedDate, bool Closed, int Open, List<WikiSuggestionChangeDto> Changes);

/// <summary>Open suggestions of a page: every one for editors and owners, only the person's own for anyone else.</summary>
public sealed record WikiSuggestionList(int OpenCount, bool CanReview, bool Verified, List<WikiSuggestionDto> Suggestions);

public sealed record WikiCompareChangeDto(int Index, string Kind, string Label, List<WikiDiffSegment> Segments, bool FormatOnly);
public sealed record WikiCompareDto(int From, int To, string FromTitle, string ToTitle, bool TitleChanged, int Added, int Removed, int Changed,
    List<WikiCompareChangeDto> Changes, List<WikiDiffItem> Items);

/// <summary>Suggest edit (readers propose, editors accept or reject each change) and Compare any two versions.</summary>
public sealed partial class WikiService
{
    private const int MaxOpenSuggestionsPerPerson = 20;
    private static readonly string[] OpenStates = { "open", "needs-review" };

    private static WikiDiffChange Back(WikiSuggestionChangeDb c) => new()
    {
        Index = c.Index, Kind = c.Kind, Label = c.Label, OriginalHtml = c.OriginalHtml, ProposedHtml = c.ProposedHtml, Anchors = WikiDiff.ParseAnchors(c.AnchorsJson),
    };

    /// <summary>Anyone who can read the page sends a suggestion: the page is not touched. Editors and followers are told.</summary>
    public async Task<WikiSuggestionDto> SuggestAsync(long companyId, long userId, bool admin, long pageId, string? html, string? note, int? baseVersion, CancellationToken ct)
    {
        var (p, space, _) = await PageAsync(companyId, userId, admin, pageId, Viewer, ct);
        if ((html?.Length ?? 0) > MaxDraftChars) throw new WorkIqException(413, "The suggestion is too large.");
        var proposed = Clean(html);
        var bv = Math.Clamp(baseVersion ?? p.Version, 1, p.Version);
        var baseHtml = bv == p.Version ? p.ContentHtml : (await _db.WikiPageVersions.AsNoTracking().FirstOrDefaultAsync(v => v.PageId == p.Id && v.Version == bv, ct))?.ContentHtml ?? p.ContentHtml;
        var diff = WikiDiff.Compare(baseHtml, proposed);
        if (diff.Changes.Count == 0) throw new WorkIqException(400, "There is nothing to suggest: the text is the same as the page.");
        if (diff.Changes.Count > WikiDiff.MaxChanges) throw new WorkIqException(413, "That is too many changes for one suggestion. Send them in smaller parts.");
        if (await _db.WikiSuggestions.CountAsync(s => s.PageId == p.Id && s.SuggesterId == userId && s.ClosedDate == null, ct) >= MaxOpenSuggestionsPerPerson)
            throw new WorkIqException(429, "You already have many open suggestions on this page. Wait for the editors to decide them.");
        var kind = await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Kind).FirstOrDefaultAsync(ct);
        var cleanNote = (note ?? "").Trim();
        var s = new WikiSuggestionDb
        {
            Id = Guid.NewGuid(), CompanyId = companyId, PageId = p.Id, SuggesterId = userId, BaseVersion = bv, ProposedHtml = proposed,
            Note = cleanNote.Length == 0 ? null : cleanNote[..Math.Min(500, cleanNote.Length)], AiDrafted = kind == "service",
        };
        _db.WikiSuggestions.Add(s);
        foreach (var c in diff.Changes)
            _db.WikiSuggestionChanges.Add(new WikiSuggestionChangeDb
            {
                SuggestionId = s.Id, Index = c.Index, Kind = c.Kind, Label = c.Label, OriginalHtml = c.OriginalHtml, ProposedHtml = c.ProposedHtml, AnchorsJson = c.Anchors == null ? null : WikiDiff.Json(c.Anchors),
            });
        await _db.SaveChangesAsync(ct);
        var comments = new WikiComments(_db, this);
        var who = new HashSet<long>(await comments.FollowersOfAsync(p, ct));
        await comments.NotifySuggestionAsync(companyId, space, userId, p.Id, "sg-new", s.AiDrafted ? "sent an AI-drafted edit suggestion" : "suggested an edit", who, ct);
        return (await BuildAsync(new[] { s }, p, userId, canReview: false, ct)).Single();
    }

    /// <summary>The page's suggestions the caller may see. The count is for editors and owners; others get only their own.</summary>
    public async Task<WikiSuggestionList> SuggestionsAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct)
    {
        var (p, _, rank) = await PageAsync(companyId, userId, admin, pageId, Viewer, ct);
        var review = rank >= Editor;
        var q = _db.WikiSuggestions.AsNoTracking().Where(s => s.PageId == p.Id);
        if (!review) q = q.Where(s => s.SuggesterId == userId);
        var rows = await q.OrderBy(s => s.ClosedDate != null).ThenByDescending(s => s.CreatedDate).Take(50).ToListAsync(ct);
        var list = await BuildAsync(rows, p, userId, review, ct);
        return new WikiSuggestionList(list.Count(s => !s.Closed), review, p.Verified, list);
    }

    private async Task<List<WikiSuggestionDto>> BuildAsync(IReadOnlyList<WikiSuggestionDb> rows, WikiPageDb p, long userId, bool canReview, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var changes = (await _db.WikiSuggestionChanges.AsNoTracking().Where(c => ids.Contains(c.SuggestionId)).OrderBy(c => c.Index).ToListAsync(ct)).ToLookup(c => c.SuggestionId);
        var people = rows.Select(r => r.SuggesterId).Concat(changes.SelectMany(g => g).Select(c => c.DecidedBy ?? 0)).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var list = new List<WikiSuggestionDto>();
        foreach (var r in rows)
        {
            var dtos = new List<WikiSuggestionChangeDto>();
            foreach (var c in changes[r.Id])
            {
                var d = Back(c);
                var status = c.Status; string? reason = c.Reason; var can = false;
                if (OpenStates.Contains(c.Status) && r.ClosedDate == null)
                {
                    // shown as it would be applied right now: the page may have moved on since the suggestion was made
                    var test = WikiSuggestApply.Apply(p.ContentHtml, d);
                    can = test.Applied; status = test.Applied ? "open" : "needs-review"; reason = test.Reason;
                }
                dtos.Add(new WikiSuggestionChangeDto(c.Id, c.Index, c.Kind, c.Label, status, reason, WikiDiff.Segments(d), WikiDiff.FormatOnly(d), can && canReview,
                    c.DecidedBy == null ? null : names.GetValueOrDefault(c.DecidedBy.Value), c.DecidedAt, c.ResultVersion));
            }
            list.Add(new WikiSuggestionDto(r.Id, r.PageId, r.SuggesterId, names.GetValueOrDefault(r.SuggesterId, "Someone"), r.SuggesterId == userId, r.BaseVersion, p.Version, r.Note, r.AiDrafted,
                r.CreatedDate, r.ClosedDate != null, dtos.Count(x => OpenStates.Contains(x.Status)), dtos));
        }
        return list;
    }

    /// <summary>
    /// An editor accepts one change. It is applied where its text is found exactly once; otherwise it is flagged
    /// "needs-review" and the page stays as it was. On a Verified page the editor must say whether it stays verified
    /// (<paramref name="verified"/> = "keep" or "recheck"). The new version names the suggester and the editor.
    /// </summary>
    public async Task<WikiSuggestionDto> AcceptChangeAsync(long companyId, long userId, bool admin, long pageId, Guid suggestionId, long changeId, string? verified, CancellationToken ct)
    {
        var (p, space, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        var (s, c) = await LoadAsync(p.Id, suggestionId, changeId, ct);
        if (p.Verified && verified is not ("keep" or "recheck")) throw new WorkIqException(400, "Choose whether the page stays verified.");
        var result = WikiSuggestApply.Apply(p.ContentHtml, Back(c));
        if (!result.Applied)
        {
            c.Status = "needs-review"; c.Reason = result.Reason;
            await _db.SaveChangesAsync(ct);
            return (await BuildAsync(new[] { s }, p, userId, true, ct)).Single();
        }
        var before = p.Version;
        c.Status = "accepted"; c.Reason = null; c.DecidedBy = userId; c.DecidedAt = DateTime.UtcNow; c.VerifiedChoice = p.Verified ? verified : null;
        var cleaned = Clean(result.Html);
        if (cleaned == p.ContentHtml) c.Reason = "The page already had this change.";
        else c.ResultVersion = before + 1;
        // one save: the new page version and the decision go in together, or neither does
        var page = await SavePageAsync(companyId, userId, admin, pageId, null, cleaned, null, null, null, null, false, ct, expectedVersion: before, versionNote: "suggestion", keepVerified: verified == "keep");
        _ = page;
        await CloseIfDoneAsync(s, ct);
        var comments = new WikiComments(_db, this);
        await comments.NotifySuggestionAsync(companyId, space, userId, p.Id, "sg-accepted", "accepted your suggested change", new[] { s.SuggesterId }, ct);
        var fresh = await _db.WikiPages.AsNoTracking().FirstAsync(x => x.Id == p.Id, ct);
        return (await BuildAsync(new[] { s }, fresh, userId, true, ct)).Single();
    }

    /// <summary>An editor rejects one change; the page is not touched. The suggester is told.</summary>
    public async Task<WikiSuggestionDto> RejectChangeAsync(long companyId, long userId, bool admin, long pageId, Guid suggestionId, long changeId, CancellationToken ct)
    {
        var (p, space, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        var (s, c) = await LoadAsync(p.Id, suggestionId, changeId, ct);
        c.Status = "rejected"; c.Reason = null; c.DecidedBy = userId; c.DecidedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await CloseIfDoneAsync(s, ct);
        await new WikiComments(_db, this).NotifySuggestionAsync(companyId, space, userId, p.Id, "sg-rejected", "did not accept your suggested change", new[] { s.SuggesterId }, ct);
        return (await BuildAsync(new[] { s }, p, userId, true, ct)).Single();
    }

    private async Task<(WikiSuggestionDb, WikiSuggestionChangeDb)> LoadAsync(long pageId, Guid suggestionId, long changeId, CancellationToken ct)
    {
        var s = await _db.WikiSuggestions.FirstOrDefaultAsync(x => x.Id == suggestionId && x.PageId == pageId, ct) ?? throw new WorkIqException(404, "Suggestion not found.");
        var c = await _db.WikiSuggestionChanges.FirstOrDefaultAsync(x => x.Id == changeId && x.SuggestionId == s.Id, ct) ?? throw new WorkIqException(404, "Change not found.");
        if (!OpenStates.Contains(c.Status)) throw new WorkIqException(409, "This change has already been decided.");
        return (s, c);
    }

    private async Task CloseIfDoneAsync(WikiSuggestionDb s, CancellationToken ct)
    {
        if (s.ClosedDate != null) return;
        if (await _db.WikiSuggestionChanges.AnyAsync(x => x.SuggestionId == s.Id && (x.Status == "open" || x.Status == "needs-review"), ct)) return;
        s.ClosedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>"Suggested by X, accepted by Y" for each page version an accepted suggestion made.</summary>
    private async Task<Dictionary<int, string>> SuggestionLinesAsync(long pageId, CancellationToken ct)
    {
        var rows = await (from c in _db.WikiSuggestionChanges.AsNoTracking()
                          join s in _db.WikiSuggestions.AsNoTracking() on c.SuggestionId equals s.Id
                          where s.PageId == pageId && c.ResultVersion != null
                          select new { Version = c.ResultVersion!.Value, s.SuggesterId, c.DecidedBy }).ToListAsync(ct);
        if (rows.Count == 0) return new();
        var ids = rows.Select(r => r.SuggesterId).Concat(rows.Select(r => r.DecidedBy ?? 0)).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return rows.GroupBy(r => r.Version).ToDictionary(g => g.Key, g =>
        {
            var r = g.First();
            return $"Suggested by {names.GetValueOrDefault(r.SuggesterId, "someone")}, accepted by {names.GetValueOrDefault(r.DecidedBy ?? 0, "an editor")}";
        });
    }

    /// <summary>Any two versions of the page, oldest first whichever order they were asked in. Anyone who can read the page may compare.</summary>
    public async Task<WikiCompareDto> CompareAsync(long companyId, long userId, bool admin, long pageId, int a, int b, CancellationToken ct)
    {
        var (p, _, _) = await PageAsync(companyId, userId, admin, pageId, Viewer, ct);
        if (a == b) throw new WorkIqException(400, "Pick two different versions to compare.");
        var from = Math.Min(a, b); var to = Math.Max(a, b);
        var rows = await _db.WikiPageVersions.AsNoTracking().Where(v => v.PageId == p.Id && (v.Version == from || v.Version == to)).ToListAsync(ct);
        var old = rows.FirstOrDefault(v => v.Version == from) ?? throw new WorkIqException(404, "Version not found.");
        var now = rows.FirstOrDefault(v => v.Version == to) ?? throw new WorkIqException(404, "Version not found.");
        var diff = WikiDiff.Compare(old.ContentHtml, now.ContentHtml);
        var changes = diff.Changes.Select(c => new WikiCompareChangeDto(c.Index, c.Kind, c.Label, WikiDiff.Segments(c), WikiDiff.FormatOnly(c))).ToList();
        return new WikiCompareDto(from, to, old.Title, now.Title, old.Title != now.Title, diff.Added, diff.Removed, diff.Changed, changes, diff.Items);
    }
}

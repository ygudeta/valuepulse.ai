using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>One wiki page or WorkIQ file read in full (bounded) for an answer.</summary>
    /// <param name="HitKind">the search result kind (wiki, document, spreadsheet, presentation, pdf): the source card's icon</param>
    public sealed record KnowledgeDoc(string Title, string Kind, string? Route, string Text, bool Verified, string? HitKind = null);

    /// <summary>
    /// Files & knowledge answers are written from the documents themselves, not from search snippets: the top wiki pages
    /// and WorkIQ files of a search (only those the person can open, checked again here) are read in full, up to a few
    /// thousand characters each, keeping the passages about the question when a document is longer.
    /// </summary>
    public static class KnowledgeReader
    {
        private static readonly string[] FileKinds = { "wiki", "document", "spreadsheet", "presentation", "pdf" };

        public static async Task<List<KnowledgeDoc>> ReadTopAsync(IServiceProvider sp, EverythingResults results, string question, long companyId, long userId,
            ClaimsPrincipal? user, int max = 4, int chars = 6000, CancellationToken ct = default)
        {
            var docs = new List<KnowledgeDoc>();
            // a role without WorkIQ access reads no wiki pages or WorkIQ files, even through PulseIQ
            if (user != null && !JwtScopeClaims.HasScope(user, "workiq", "workiqAccess")) return docs;
            var hits = results.Groups.SelectMany(g => g.Hits).Where(h => FileKinds.Contains(h.Kind)).Take(max).ToList();
            if (hits.Count == 0) return docs;

            static string? P(EverythingHit h, string key) => h.Doc?.AdditionalPayload != null && h.Doc.AdditionalPayload.TryGetValue(key, out var v) ? v?.ToString() : null;
            var pageIds = hits.Select(h => long.TryParse(P(h, "wiki_page_id"), out var id) ? id : (long?)null).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
            var fileIds = hits.Select(h => Guid.TryParse(P(h, "workiq_file_id"), out var g) ? g : (Guid?)null).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();

            var db = sp.GetRequiredService<AppDbContext>();
            var readablePages = pageIds.Count == 0 ? new HashSet<long>()
                : await sp.GetRequiredService<ValuePulse.Backend.API.Services.Wiki.WikiService>().VisiblePagesAsync(companyId, userId, pageIds, ct);
            var visibleFiles = fileIds.Count == 0 ? new HashSet<Guid>()
                : await sp.GetRequiredService<ValuePulse.Backend.API.Services.WorkIq.WorkIqService>().VisibleAsync(companyId, userId, fileIds, ct);
            var terms = InternalSearchService.SearchTerms(question);

            foreach (var h in hits)
            {
                try
                {
                    if (long.TryParse(P(h, "wiki_page_id"), out var pid))
                    {
                        if (!readablePages.Contains(pid)) continue;
                        var page = await db.WikiPages.AsNoTracking().Where(p => p.Id == pid && p.TrashedAt == null && p.Space!.CompanyId == companyId)
                            .Select(p => new { p.Title, p.ContentText, p.Verified }).FirstOrDefaultAsync(ct);
                        if (page == null || string.IsNullOrWhiteSpace(page.ContentText)) continue;
                        docs.Add(new KnowledgeDoc(page.Title, "Wiki page", h.Route ?? $"/workiq/wiki/page/{pid}", Focus(page.ContentText, terms, chars), page.Verified, h.Kind));
                    }
                    else if (Guid.TryParse(P(h, "workiq_file_id"), out var fid))
                    {
                        if (!visibleFiles.Contains(fid)) continue;
                        var f = await db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fid && x.CompanyId == companyId && x.TrashedAt == null, ct);
                        if (f == null || f.Kind == "folder" || f.StorageKey == null) continue;
                        var svc = sp.GetRequiredService<ValuePulse.Backend.API.Services.WorkIq.WorkIqService>();
                        string text;
                        await using (var content = await svc.OpenForIndexAsync(f, ct))
                        {
                            var ms = new MemoryStream();
                            await content.CopyToAsync(ms, ct);
                            ms.Position = 0;
                            text = ValuePulse.Backend.API.Services.WorkIq.WorkIqIndexer.Extract(f.Name, ms);
                        }
                        if (string.IsNullOrWhiteSpace(text)) continue;
                        docs.Add(new KnowledgeDoc(f.Name, h.Subtitle?.Split(" · ")[0] ?? "Document", h.Route ?? $"/workiq/file/{f.Id}", Focus(text, terms, chars), false, h.Kind));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // one unreadable file never blocks the answer; its snippet still shows in the results
                    Console.Error.WriteLine($"PulseIQ: reading {h.Name} for the answer failed: {ex.Message}");
                }
            }
            return Relevant(docs, terms);
        }

        /// <summary>
        /// Only the documents about the question: a search hit that shares one generic word ("plan") with the question
        /// isn't read into the answer (it would add an unrelated "Gap: the Q1 fare strategy…" line). Each document scores
        /// the question's words it contains (a word in its title counts twice); those under 60% of the best are dropped.
        /// </summary>
        public static List<KnowledgeDoc> Relevant(List<KnowledgeDoc> docs, IReadOnlyList<string> terms)
        {
            if (docs.Count <= 1 || terms.Count == 0) return docs;
            int Score(KnowledgeDoc d) =>
                terms.Count(t => (d.Title ?? "").Contains(t, StringComparison.OrdinalIgnoreCase)) * 2
                + terms.Count(t => (d.Text ?? "").Contains(t, StringComparison.OrdinalIgnoreCase));
            var scored = docs.Select(d => (d, s: Score(d))).ToList();
            var best = scored.Max(x => x.s);
            if (best == 0) return docs;
            var floor = Math.Max(1, (int)Math.Ceiling(best * 0.6));
            return scored.Where(x => x.s >= floor).Select(x => x.d).ToList();
        }

        /// <summary>
        /// The document's text within <paramref name="chars"/>: all of it when it fits; otherwise its opening and the
        /// paragraphs that mention the question's words most, in document order.
        /// </summary>
        public static string Focus(string text, IReadOnlyList<string> terms, int chars)
        {
            var t = Regex.Replace(text ?? "", @"[ \t]+", " ").Trim();
            if (t.Length <= chars) return t;
            var paragraphs = Regex.Split(t, @"\n+").Select((p, i) => (p: p.Trim(), i)).Where(x => x.p.Length > 0).ToList();
            int Hits(string p) => terms.Count(w => p.Contains(w, StringComparison.OrdinalIgnoreCase));
            var keep = new HashSet<int>();
            var used = 0;
            // the opening says what the document is
            foreach (var (p, i) in paragraphs)
            {
                if (used + p.Length > Math.Min(1200, chars / 4)) break;
                keep.Add(i); used += p.Length + 1;
            }
            foreach (var (p, i) in paragraphs.Where(x => !keep.Contains(x.i)).OrderByDescending(x => Hits(x.p)).ThenBy(x => x.i))
            {
                if (Hits(p) == 0 || used + p.Length > chars) continue;
                keep.Add(i); used += p.Length + 1;
            }
            var sb = new StringBuilder();
            var last = -1;
            foreach (var (p, i) in paragraphs.Where(x => keep.Contains(x.i)))
            {
                if (last >= 0 && i > last + 1) sb.AppendLine("…");
                sb.AppendLine(p.Length > chars ? p[..chars] : p);
                last = i;
            }
            var s = sb.ToString().Trim();
            return s.Length > chars ? s[..chars] : s;
        }
    }
}

using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// @mentions in comments written inside the file itself (the editors' own comment boxes: Word, Excel notes and threaded
/// comments, PowerPoint, PDF annotations): after a save, comments that weren't there before are read and the people
/// they @mention (by name, email or email name: "@Ana Analyst", "@ana.analyst", "@ana.analyst@acme.com") get the
/// same CollabIQ email as a WorkIQ panel comment. Runs in the background; a save never waits for it.
/// </summary>
public static class WorkIqMentionScan
{
    public static void Queue(IServiceProvider? services, long companyId, long authorId, Guid fileId, string fileName, byte[]? before, byte[] after, ILogger? log = null)
    {
        if (services == null) return;
        var scopes = services.GetService<IServiceScopeFactory>();
        if (scopes == null) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var added = New(Comments(fileName, before), Comments(fileName, after)).Where(t => t.Contains('@')).ToList();
                if (added.Count == 0) return;
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var svc = scope.ServiceProvider.GetRequiredService<WorkIqService>();
                var notify = scope.ServiceProvider.GetRequiredService<WorkIqNotify>();
                var people = await db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && u.Kind != "service" && u.Status == "active")
                    .Select(u => new { u.Id, u.Name, u.Email }).ToListAsync();
                foreach (var text in added)
                {
                    var sent = new HashSet<long> { authorId };
                    foreach (var at in Regex.Matches(text, @"(?<![\w.])@").Select(m => m.Index + 1))
                    {
                        var rest = text[at..];
                        // the longest match wins: a full name, a full email, or the part of the email before the @
                        var who = people
                            .Select(p => (p.Id, Len: Hit(rest, p.Name, true) ?? Hit(rest, p.Email, false) ?? Hit(rest, p.Email.Split('@')[0], false) ?? 0))
                            .Where(x => x.Len > 0).OrderByDescending(x => x.Len).FirstOrDefault();
                        if (who.Len == 0 || !sent.Add(who.Id)) continue;
                        try { await svc.RequireAsync(companyId, who.Id, fileId, WorkIqService.Viewer, CancellationToken.None); }
                        catch (WorkIqException) { continue; }   // can't open the file: nothing to send
                        await notify.CommentAsync(companyId, authorId, who.Id, fileId, Guid.Empty, "mentioned", null, null, text, CancellationToken.None);
                    }
                }
            }
            catch (Exception ex) { log?.LogWarning(ex, "WorkIQ mention scan failed for file {FileId}", fileId); }
        });
    }

    /// <summary>Length matched when <paramref name="text"/> starts with <paramref name="token"/> (then a word boundary).</summary>
    private static int? Hit(string text, string token, bool name)
    {
        token = token.Trim();
        if (token.Length < 2 || text.Length < token.Length || !text.StartsWith(token, StringComparison.OrdinalIgnoreCase)) return null;
        if (text.Length > token.Length && (char.IsLetterOrDigit(text[token.Length]) || (!name && text[token.Length] is '.' or '_' or '-' && text.Length > token.Length + 1 && char.IsLetterOrDigit(text[token.Length + 1]))))
            return null;
        return token.Length;
    }

    /// <summary>Comments in <paramref name="after"/> that weren't in <paramref name="before"/> (by text, counting repeats).</summary>
    private static IEnumerable<string> New(List<string> before, List<string> after)
    {
        var left = before.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        foreach (var t in after)
        {
            if (left.TryGetValue(t, out var n) && n > 0) { left[t] = n - 1; continue; }
            yield return t;
        }
    }

    public static List<string> Comments(string fileName, byte[]? bytes)
    {
        var list = new List<string>();
        if (bytes == null || bytes.Length == 0) return list;
        try
        {
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            if (ext == ".pdf")
            {
                using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
                foreach (var page in pdf.GetPages())
                    foreach (var a in page.ExperimentalAccess.GetAnnotations())
                        if (!string.IsNullOrWhiteSpace(a.Content)) list.Add(a.Content.Trim());
                return list;
            }
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            foreach (var e in zip.Entries)
            {
                var n = e.FullName;
                string? record = ext switch
                {
                    ".docx" when n.Equals("word/comments.xml", StringComparison.OrdinalIgnoreCase) => "comment",
                    ".xlsx" when Regex.IsMatch(n, @"^xl/comments\d*\.xml$", RegexOptions.IgnoreCase) => "comment",
                    ".xlsx" when n.StartsWith("xl/threadedComments/", StringComparison.OrdinalIgnoreCase) => "threadedComment",
                    ".pptx" when n.StartsWith("ppt/comments/", StringComparison.OrdinalIgnoreCase) => "cm",
                    _ => null,
                };
                if (record == null) continue;
                using var s = e.Open();
                var root = XDocument.Load(s).Root!;
                foreach (var c in root.Descendants().Where(x => x.Name.LocalName == record || (record == "cm" && x.Name.LocalName == "reply")))
                {
                    // text runs only (Word w:t, Excel t, PowerPoint p:text / a:t), not nested replies
                    var text = string.Join("",
                        c.Descendants().Where(x => x.Name.LocalName is "t" or "text" && !x.HasElements && x.Ancestors().TakeWhile(a => a != c).All(a => a.Name.LocalName != "reply" || c.Name.LocalName == "reply"))
                            .Select(x => x.Value));
                    if (!string.IsNullOrWhiteSpace(text)) list.Add(text.Trim());
                }
            }
        }
        catch (Exception) { /* unreadable: no mentions */ }
        return list;
    }
}

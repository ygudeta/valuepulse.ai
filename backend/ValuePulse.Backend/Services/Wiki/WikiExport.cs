using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Wiki;

public sealed record ExportFile(byte[] Bytes, string FileName, string ContentType, int Pages, int Omitted);
public sealed record ExportedPage(long Id, string Title, string Path, string Markdown);
public sealed record ExportSet(string RootTitle, List<ExportedPage> Pages, int Omitted, string Manifest);

/// <summary>Export of a page or a subtree to a Markdown zip or a PDF: only what the exporter can read, data blocks as a dated snapshot of the exporter's own result.</summary>
public sealed partial class WikiService
{
    public const int MaxExportPages = 200;
    public delegate Task<object?> BlockRunner(WikiDataBlockPayload payload);

    /// <summary>Runs a data block as this person with the same guards as the screen (null runner: every block reads "not available").</summary>
    public static BlockRunner RunnerFor(IServiceProvider sp, ClaimsPrincipal user, long companyId, CancellationToken ct) => async p =>
    {
        var repo = sp.GetRequiredService<ValuePulse.Backend.Services.RepositoryService>();
        return await WikiDataBlocks.RunAsync(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<IResourceAccessEvaluator>(), sp.GetRequiredService<ITableAccessGuard>(),
            repo.ReadTableRowsAsync, repo.TableExistsAsync, user, companyId, p, ct);
    };

    private static string Cell(JsonElement v) => v.ValueKind switch { JsonValueKind.Null or JsonValueKind.Undefined => "", JsonValueKind.String => v.GetString() ?? "", _ => v.ToString() };
    private static string MdCell(string s) => Regex.Replace(s, @"\s+", " ").Replace("|", "\\|").Trim();

    /// <summary>Replaces each live data block by a table of the exporter's own result and a "Snapshot taken" caption, or a note when they can't run it.</summary>
    private static async Task<string> SnapshotBlocksAsync(string html, BlockRunner? run, DateTime taken, int[] counts)
    {
        var rx = new Regex(@"<div\b[^>]*\bdata-live-block\b[^>]*>.*?</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        var sb = new StringBuilder();
        var last = 0;
        foreach (Match m in rx.Matches(html))
        {
            sb.Append(html, last, m.Index - last);
            last = m.Index + m.Length;
            string Attr(string a) => Regex.Match(m.Value, a + @"\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase) is { Success: true } x ? System.Net.WebUtility.HtmlDecode(x.Groups[1].Value) : "";
            var title = Attr("data-title");
            var payload = new WikiDataBlockPayload { Table = Attr("data-table"), Product = long.TryParse(Attr("data-product"), out var pr) ? pr : null, Display = Attr("data-display") is { Length: > 0 } d ? d : "table" };
            JsonElement? res = null;
            try { if (run != null && await run(payload) is { } o) res = JsonSerializer.SerializeToElement(o); } catch { res = null; }
            if (res is { } r && r.TryGetProperty("status", out var st) && st.GetString() == "ok" && r.TryGetProperty("columns", out var cols) && r.TryGetProperty("rows", out var rows))
            {
                counts[0]++;
                var h = System.Net.WebUtility.HtmlEncode(r.TryGetProperty("title", out var t) && t.GetString() is { Length: > 0 } tt ? tt : title);
                sb.Append($"<h4>{h}</h4><table><tr>");
                foreach (var c in cols.EnumerateArray()) sb.Append("<th>").Append(System.Net.WebUtility.HtmlEncode(c.TryGetProperty("name", out var n) ? n.GetString() : "")).Append("</th>");
                sb.Append("</tr>");
                foreach (var row in rows.EnumerateArray())
                {
                    sb.Append("<tr>");
                    foreach (var c in row.EnumerateArray()) sb.Append("<td>").Append(System.Net.WebUtility.HtmlEncode(Cell(c))).Append("</td>");
                    sb.Append("</tr>");
                }
                sb.Append($"</table><p><em>Snapshot taken {taken:yyyy-MM-dd HH:mm} UTC</em></p>");
            }
            else
            {
                counts[1]++;
                sb.Append("<p><em>Data not available to you</em></p>");
            }
        }
        sb.Append(html, last, html.Length - last);
        return sb.ToString();
    }

    /// <summary>The page html as Markdown (headings, emphasis, links, lists, tables); everything else is text.</summary>
    public static string ToMarkdown(string html)
    {
        var s = Regex.Replace(html ?? "", @"<(script|style)\b.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<img\b[^>]*>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<h([1-6])[^>]*>(.*?)</h\1>", m => "\n\n" + new string('#', m.Groups[1].Value[0] - '0') + " " + m.Groups[2].Value + "\n\n", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<(strong|b)\b[^>]*>(.*?)</\1>", "**$2**", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<(em|i)\b[^>]*>(.*?)</\1>", "*$2*", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<code\b[^>]*>(.*?)</code>", "`$1`", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<a\b[^>]*href\s*=\s*""([^""]*)""[^>]*>(.*?)</a>", "[$2]($1)", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<tr\b[^>]*>(.*?)</tr>", m =>
        {
            var cells = Regex.Matches(m.Groups[1].Value, @"<t[hd]\b[^>]*>(.*?)</t[hd]>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Select(c => c.Groups[1].Value).ToList();
            var header = Regex.IsMatch(m.Groups[1].Value, @"<th\b", RegexOptions.IgnoreCase);
            return "\n| " + string.Join(" | ", cells.Select(c => MdCell(Regex.Replace(c, "<[^>]+>", " ")))) + " |" + (header ? "\n|" + string.Concat(cells.Select(_ => " --- |")) : "");
        }, RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<li\b[^>]*>", "\n- ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"</?(p|div|ul|ol|blockquote|table|pre)\b[^>]*>|<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, "<[^>]+>", "");
        s = System.Net.WebUtility.HtmlDecode(s).Replace("\r", "");
        s = Regex.Replace(s, @"[ \t]+\n", "\n");
        return Regex.Replace(s, @"\n{3,}", "\n\n").Trim();
    }

    private static string Slug(string title)
    {
        var s = Regex.Replace(title ?? "", @"[^\p{L}\p{N}\-_ ]+", "").Trim().Replace(' ', '-');
        return s.Length == 0 ? "page" : s[..Math.Min(60, s.Length)];
    }

    /// <summary>Everything the person may export of this page (and its pages below): the Markdown of each, the paths in the zip and the manifest.</summary>
    public async Task<ExportSet> BuildExportAsync(long companyId, long userId, bool admin, long pageId, bool subtree, BlockRunner? run, CancellationToken ct)
    {
        var (root, space, _) = await PageAsync(companyId, userId, admin, pageId, Viewer, ct);
        var all = await _db.WikiPages.AsNoTracking().Where(x => x.SpaceId == space.Id && x.TrashedAt == null).ToListAsync(ct);
        var rootRow = all.First(x => x.Id == root.Id);
        var wanted = subtree ? SubtreeOf(rootRow, all) : new List<WikiPageDb> { rootRow };
        if (wanted.Count > MaxExportPages) throw new WorkIqException(413, $"That is {wanted.Count} pages; an export is limited to {MaxExportPages}. Export a smaller section.");
        // every page is checked again for this person (today rights are per space, so the pages below a readable page are readable too)
        var readable = new List<WikiPageDb>();
        foreach (var w in wanted) if (await CanViewPageAsync(companyId, userId, admin, w, ct)) readable.Add(w);
        var omitted = wanted.Count - readable.Count;
        var taken = DateTime.UtcNow;
        var counts = new int[2];
        var used = new Dictionary<string, int>();
        var paths = new Dictionary<long, string>();
        var pages = new List<ExportedPage>();
        foreach (var p in readable)
        {
            var folder = p.Id == rootRow.Id || !paths.TryGetValue(p.ParentId ?? 0, out var parentFolder) ? "" : parentFolder;
            var name = Slug(p.Title);
            var key = (folder + name).ToLowerInvariant();
            used[key] = used.GetValueOrDefault(key) + 1;
            if (used[key] > 1) name += "-" + used[key];
            var hasKids = readable.Any(x => x.ParentId == p.Id);
            paths[p.Id] = folder + name + "/";
            var path = hasKids || p.Id == rootRow.Id && readable.Count > 1 ? folder + name + "/" + name + ".md" : folder + name + ".md";
            var md = "# " + p.Title + "\n\n" + ToMarkdown(await SnapshotBlocksAsync(p.ContentHtml, run, taken, counts));
            pages.Add(new ExportedPage(p.Id, p.Title, path, md));
        }
        var man = new StringBuilder();
        man.AppendLine($"Export of \"{root.Title}\" from the space \"{space.Name}\"");
        man.AppendLine($"Taken {taken:yyyy-MM-dd HH:mm} UTC");
        man.AppendLine($"Pages included: {pages.Count}");
        man.AppendLine($"Pages left out because you cannot read them: {omitted}");
        man.AppendLine($"Data blocks shown as a snapshot of your own result: {counts[0]}");
        man.AppendLine($"Data blocks not available to you: {counts[1]}");
        man.AppendLine("Comments and suggestions are not included.");
        man.AppendLine();
        foreach (var p in pages) man.AppendLine("- " + p.Path);
        return new ExportSet(root.Title, pages, omitted, man.ToString());
    }

    public async Task<ExportFile> ExportAsync(long companyId, long userId, bool admin, long pageId, string? format, bool subtree, BlockRunner? run, CancellationToken ct)
    {
        format = (format ?? "md").ToLowerInvariant();
        if (format is not ("pdf" or "md")) throw new WorkIqException(400, "Format must be pdf or md.");
        var set = await BuildExportAsync(companyId, userId, admin, pageId, subtree, run, ct);
        var name = Slug(set.RootTitle);
        if (format == "pdf")
        {
            var pdf = new SimplePdf();
            foreach (var p in set.Pages) { pdf.AddMarkdown(p.Markdown); pdf.NewPage(); }
            pdf.AddMarkdown("# Export manifest\n\n" + set.Manifest);
            return new ExportFile(pdf.Build(), name + ".pdf", "application/pdf", set.Pages.Count, set.Omitted);
        }
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Add(string path, string text) { using var w = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Fastest).Open(), new UTF8Encoding(false)); w.Write(text); }
            foreach (var p in set.Pages) Add(p.Path, p.Markdown + "\n");
            Add("MANIFEST.txt", set.Manifest);
        }
        return new ExportFile(ms.ToArray(), name + ".zip", "application/zip", set.Pages.Count, set.Omitted);
    }
}

/// <summary>A small text-only PDF writer (A4, Helvetica), enough for exported pages: headings, wrapped paragraphs, lists and table rows.</summary>
public sealed class SimplePdf
{
    private const double W = 595, H = 842, Margin = 50;
    private readonly List<List<(string Text, bool Bold, int Size, double Y)>> _pages = new() { new() };
    private double _y = H - Margin;

    public void NewPage() { if (_pages[^1].Count > 0) { _pages.Add(new()); _y = H - Margin; } }

    public void Line(string text, bool bold = false, int size = 11)
    {
        var width = (int)((W - 2 * Margin) / (size * (bold ? 0.58 : 0.54)));
        foreach (var l in Wrap(text, width))
        {
            var lh = size * 1.4;
            if (_y - lh < Margin) { _pages.Add(new()); _y = H - Margin; }
            _y -= lh;
            _pages[^1].Add((l, bold, size, _y));
        }
    }

    private static IEnumerable<string> Wrap(string text, int width)
    {
        if (text.Length == 0) { yield return ""; yield break; }
        var cur = new StringBuilder();
        foreach (var word in text.Split(' '))
        {
            var w = word;
            while (w.Length > width) { if (cur.Length > 0) { yield return cur.ToString(); cur.Clear(); } yield return w[..width]; w = w[width..]; }
            if (cur.Length + w.Length + (cur.Length > 0 ? 1 : 0) > width) { yield return cur.ToString(); cur.Clear(); }
            if (cur.Length > 0) cur.Append(' ');
            cur.Append(w);
        }
        if (cur.Length > 0) yield return cur.ToString();
    }

    public void AddMarkdown(string md)
    {
        foreach (var raw in md.Split('\n'))
        {
            var h = Regex.Match(raw, @"^(#{1,6}) (.*)$");
            var plain = Regex.Replace(Regex.Replace(raw, @"\[([^\]]*)\]\([^)]*\)", "$1"), @"[*`]", "");
            if (h.Success) { var n = h.Groups[1].Length; Line("", false, 6); Line(Regex.Replace(h.Groups[2].Value, @"[*`]", ""), true, n == 1 ? 18 : n == 2 ? 14 : 12); }
            else Line(plain.StartsWith("- ") ? "• " + plain[2..] : plain);
        }
    }

    private static string Esc(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (c == '(' || c == ')' || c == '\\') sb.Append('\\').Append(c);
            else if (c == '•') sb.Append("\\225");
            else if (c < 32) sb.Append(' ');
            else if (c > 255) sb.Append('?');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public byte[] Build()
    {
        var enc = Encoding.Latin1;
        var objs = new List<byte[]>();
        var kids = new StringBuilder();
        var pages = _pages.Where(p => p.Count > 0).ToList();
        if (pages.Count == 0) pages.Add(new() { (" ", false, 11, H - Margin) });
        // 1 catalog, 2 pages, 3 font, 4 bold font, then (page, content) pairs
        for (var i = 0; i < pages.Count; i++) kids.Append($"{5 + 2 * i} 0 R ");
        objs.Add(enc.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"));
        objs.Add(enc.GetBytes($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>"));
        objs.Add(enc.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
        objs.Add(enc.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));
        for (var i = 0; i < pages.Count; i++)
        {
            var c = new StringBuilder();
            foreach (var (t, bold, size, y) in pages[i])
                c.Append($"BT /{(bold ? "F2" : "F1")} {size} Tf {Margin} {y:0.##} Td ({Esc(t)}) Tj ET\n");
            var content = enc.GetBytes(c.ToString());
            objs.Add(enc.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {W} {H}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {6 + 2 * i} 0 R >>"));
            objs.Add(enc.GetBytes($"<< /Length {content.Length} >>\nstream\n").Concat(content).Concat(enc.GetBytes("\nendstream")).ToArray());
        }
        using var ms = new MemoryStream();
        void Put(byte[] b) => ms.Write(b);
        Put(enc.GetBytes("%PDF-1.4\n"));
        var offsets = new List<long>();
        for (var i = 0; i < objs.Count; i++)
        {
            offsets.Add(ms.Position);
            Put(enc.GetBytes($"{i + 1} 0 obj\n")); Put(objs[i]); Put(enc.GetBytes("\nendobj\n"));
        }
        var xref = ms.Position;
        var x = new StringBuilder($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) x.Append($"{o:0000000000} 00000 n \n");
        x.Append($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        Put(enc.GetBytes(x.ToString()));
        return ms.ToArray();
    }
}

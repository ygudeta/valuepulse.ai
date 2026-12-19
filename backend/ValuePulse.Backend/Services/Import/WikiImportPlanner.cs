using System.Text;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.Import;

public sealed class PlanPage
{
    public int Index { get; set; }
    public int? ParentIndex { get; set; }
    public int Order { get; set; }
    public string Title { get; set; } = "";
    public string Html { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>True for a page made from a folder that had no page of its own.</summary>
    public bool FolderPage { get; set; }
}

public sealed class WikiPlan { public List<PlanPage> Pages { get; set; } = new(); }

public sealed class WikiImportReport
{
    public int Pages { get; set; }
    public int FolderPages { get; set; }
    public int Images { get; set; }
    public Dictionary<string, int> Cleaned { get; set; } = new();
    public List<SkippedEntry> Skipped { get; set; } = new();
    public List<UnresolvedRef> Unresolved { get; set; } = new();
    public List<string> Notes { get; set; } = new();
    public string Limits { get; set; } = "";
}

/// <summary>Turns the files of a zip into a tree of cleaned pages: folders are parents, links point at the new pages.</summary>
public static class WikiImportPlanner
{
    private static readonly string[] Docs = { ".html", ".htm", ".md", ".markdown" };
    public const int MaxFolderDepth = 32;
    private static readonly Regex ExportHashSuffix = new(@"\s+[0-9a-f]{32}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private sealed class Resolver(Dictionary<string, int> pages, Dictionary<string, byte[]> images, ZipLimits limits) : IImportResolver
    {
        public int? PageFor(string fromPath, string href)
        {
            var key = Resolve(fromPath, href);
            return key != null && pages.TryGetValue(key, out var i) ? i : null;
        }

        public string? ImageFor(string fromPath, string src, out string? why)
        {
            why = null;
            var key = Resolve(fromPath, src);
            if (key == null || !images.TryGetValue(key, out var bytes)) { why = "not found in the zip"; return null; }
            if (bytes.Length > limits.MaxImageBytes) { why = $"larger than {limits.MaxImageBytes >> 20} MB"; return null; }
            var ext = System.IO.Path.GetExtension(key).ToLowerInvariant();
            var mime = ext switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", ".webp" => "image/webp", _ => null };
            if (mime == null) { why = "not a picture type that is imported"; return null; }
            return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
        }

        private static string? Resolve(string from, string target)
        {
            var t = target;
            var cut = t.IndexOfAny(new[] { '#', '?' });
            if (cut >= 0) t = t[..cut];
            if (t.Length == 0) return null;
            try { t = Uri.UnescapeDataString(t); } catch (UriFormatException) { return null; }
            var parts = new List<string>(Dir(from).Split('/', StringSplitOptions.RemoveEmptyEntries));
            if (t.StartsWith('/')) parts.Clear();
            foreach (var seg in t.Replace('\\', '/').Split('/'))
            {
                if (seg is "" or ".") continue;
                if (seg == "..") { if (parts.Count == 0) return null; parts.RemoveAt(parts.Count - 1); }
                else parts.Add(seg);
            }
            return string.Join('/', parts).ToLowerInvariant();
        }
    }

    private static string Dir(string path) { var i = path.LastIndexOf('/'); return i < 0 ? "" : path[..i]; }
    private static string Stem(string path) => System.IO.Path.GetFileNameWithoutExtension(path);

    private static string TitleFromName(string name)
    {
        var t = ExportHashSuffix.Replace(name, "").Replace('_', ' ').Replace('-', ' ').Trim();
        return t.Length == 0 ? "Untitled page" : char.ToUpperInvariant(t[0]) + t[1..];
    }

    public static (WikiPlan Plan, WikiImportReport Report) Build(ZipContents zip, ZipLimits limits)
    {
        var report = new WikiImportReport { Skipped = new(zip.Skipped), Limits = limits.Describe() };
        var twin = zip.Files.GroupBy(f => f.Path.ToLowerInvariant(), StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (twin != null) throw new ImportRefusedException($"The zip holds two files with the same name (ignoring capital letters): {twin.First().Path}. Rename one and upload again.");
        var allDocs = zip.Files.Where(f => Docs.Contains(System.IO.Path.GetExtension(f.Path), StringComparer.OrdinalIgnoreCase)).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var images = zip.Files.Except(allDocs).ToDictionary(f => f.Path.ToLowerInvariant(), f => f.Bytes, StringComparer.Ordinal);
        if (allDocs.Count == 0) throw new ImportRefusedException("The zip holds no HTML or Markdown files to import.");
        // folders become nested pages, so a page is never placed deeper than MaxFolderDepth folders
        var docs = new List<ZipFileEntry>();
        foreach (var d in allDocs)
        {
            if (d.Path.Count(c => c == '/') > MaxFolderDepth) report.Skipped.Add(new SkippedEntry(d.Path.Length > 120 ? d.Path[..120] + "…" : d.Path, $"The file is inside more than {MaxFolderDepth} nested folders."));
            else docs.Add(d);
        }
        if (docs.Count == 0) throw new ImportRefusedException($"The zip's HTML and Markdown files are all inside more than {MaxFolderDepth} nested folders, so none can be imported.");

        // a folder's own page: a file beside it with the same name (as some wiki exports do), or an index / readme inside it
        var byPath = docs.ToDictionary(d => d.Path.ToLowerInvariant(), d => d, StringComparer.Ordinal);
        string? FolderDoc(string dir)
        {
            var name = dir.Contains('/') ? dir[(dir.LastIndexOf('/') + 1)..] : dir;
            var sibling = docs.FirstOrDefault(d => Dir(d.Path).Equals(Dir(dir), StringComparison.OrdinalIgnoreCase) && Stem(d.Path).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (sibling != null) return sibling.Path;
            var inside = docs.FirstOrDefault(d => Dir(d.Path).Equals(dir, StringComparison.OrdinalIgnoreCase) && Stem(d.Path).ToLowerInvariant() is "index" or "readme" or "home");
            return inside?.Path;
        }

        var folderDocOf = docs.SelectMany(d => Ancestors(d.Path)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(dir => (dir, doc: FolderDoc(dir))).Where(x => x.doc != null).ToDictionary(x => x.dir, x => x.doc!, StringComparer.OrdinalIgnoreCase);
        var consumed = folderDocOf.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var plan = new WikiPlan();
        var folderPage = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // folder -> page index
        var filePage = new Dictionary<string, int>(StringComparer.Ordinal);               // file (lower-case path) -> page index
        var nextOrder = new Dictionary<int, int>();                                       // parent index (-1 top) -> next order
        var source = new Dictionary<int, ZipFileEntry>();

        int Add(string path, string title, int? parent, bool folder, ZipFileEntry? file)
        {
            var key = parent ?? -1;
            var p = new PlanPage { Index = plan.Pages.Count, ParentIndex = parent, Order = nextOrder.GetValueOrDefault(key), Title = title, Path = path, FolderPage = folder };
            nextOrder[key] = p.Order + 1;
            plan.Pages.Add(p);
            if (file != null) { source[p.Index] = file; filePage[file.Path.ToLowerInvariant()] = p.Index; }
            return p.Index;
        }

        int? EnsureFolder(string dir)
        {
            if (dir.Length == 0) return null;
            if (folderPage.TryGetValue(dir, out var known)) return known;
            var parent = EnsureFolder(Dir(dir));
            var doc = folderDocOf.GetValueOrDefault(dir);
            // one file can be the own page of two folders (x/index.md for x and for x/index); it is placed once
            if (doc != null && filePage.ContainsKey(doc.ToLowerInvariant())) doc = null;
            int idx;
            var name = TitleFromName(dir.Contains('/') ? dir[(dir.LastIndexOf('/') + 1)..] : dir);
            if (doc != null) idx = Add(doc, name, parent, false, byPath[doc.ToLowerInvariant()]);
            else { idx = Add(dir + "/", name, parent, true, null); report.FolderPages++; }
            folderPage[dir] = idx;
            return idx;
        }

        foreach (var d in docs)
        {
            // a file that is a folder's own page is placed as that folder, even when nothing else is inside it
            if (consumed.Contains(d.Path))
            {
                foreach (var dir in folderDocOf.Where(x => x.Value.Equals(d.Path, StringComparison.OrdinalIgnoreCase)).Select(x => x.Key).OrderBy(x => x.Length))
                    EnsureFolder(dir);
                continue;
            }
            var parent = EnsureFolder(Dir(d.Path));
            Add(d.Path, TitleFromName(Stem(d.Path)), parent, false, d);
        }

        // content, now that every page has its place (links need the new pages' indexes)
        var resolver = new Resolver(filePage, images, limits);
        var counts = new CleanCounts();
        foreach (var p in plan.Pages)
        {
            if (p.FolderPage) { p.Html = "<p></p>"; continue; }
            var f = source[p.Index];
            var text = Decode(f.Bytes);
            var ext = System.IO.Path.GetExtension(f.Path).ToLowerInvariant();
            var mdNotes = new List<string>();
            var html = ext is ".md" or ".markdown" ? ImportMarkdown.ToHtml(StripFrontMatter(text), mdNotes) : text;
            var cleaned = ImportHtml.Clean(html, f.Path, resolver, counts);
            if (cleaned.Title.Length > 0) p.Title = cleaned.Title.Length > 200 ? cleaned.Title[..200] : cleaned.Title;
            p.Html = cleaned.Html;
            if (p.Html.Length > ImportHtml.MaxPageHtml) { p.Html = "<p></p>"; report.Notes.Add($"{f.Path}: the page is too large to import, so it was created empty."); }
            report.Images += cleaned.ImagesStored;
            report.Unresolved.AddRange(cleaned.Unresolved);
            report.Notes.AddRange(mdNotes.Concat(cleaned.Notes).Select(n => $"{f.Path}: {n}"));
        }
        // the first heading that became the title is not repeated in the body
        foreach (var p in plan.Pages.Where(x => !x.FolderPage))
            p.Html = Regex.Replace(p.Html, @"^\s*<h1[^>]*>.*?</h1>", "", RegexOptions.Singleline);
        report.Pages = plan.Pages.Count;
        if (plan.Pages.Count == 0) report.Notes.Add("No pages could be made from this zip, so importing it would create nothing.");
        else if (plan.Pages.Count(p => !p.FolderPage) < docs.Count) report.Notes.Add($"{docs.Count - plan.Pages.Count(p => !p.FolderPage)} file(s) could not be placed as pages.");
        report.Cleaned = counts.Items;
        return (plan, report);
    }

    private static IEnumerable<string> Ancestors(string path)
    {
        var d = Dir(path);
        while (d.Length > 0) { yield return d; d = Dir(d); }
    }

    private static string StripFrontMatter(string t)
    {
        if (!t.StartsWith("---")) return t;
        var end = t.IndexOf("\n---", 3, StringComparison.Ordinal);
        return end < 0 ? t : t[(end + 4)..].TrimStart('\r', '\n');
    }

    private static string Decode(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        return Encoding.UTF8.GetString(b);
    }
}

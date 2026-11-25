using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// Comments stored inside a file (written by Word/Excel/PowerPoint, the editors' own comment boxes, or PDF
/// annotations), read so the WorkIQ Comments panel shows every comment in one place. Read-only; cached per version.
/// </summary>
public static class WorkIqFileComments
{
    public sealed class Item
    {
        public string Author { get; set; } = "";
        public DateTime? Date { get; set; }
        public string Text { get; set; } = "";
        public string Kind { get; set; } = "file";   // word | cell | slide | page
        public string Label { get; set; } = "";
        public string? Quote { get; set; }
        public int? Block { get; set; }
        public string? Sheet { get; set; }
        public string? Range { get; set; }
        public int? Slide { get; set; }
        public int? Page { get; set; }
        public bool Resolved { get; set; }
        public List<(string Author, DateTime? Date, string Text)> Replies { get; } = new();
    }

    private static readonly ConcurrentDictionary<(Guid, int), List<Item>> Cache = new();

    public static List<Item> Read(Guid fileId, int version, string fileName, byte[] bytes)
    {
        if (Cache.TryGetValue((fileId, version), out var hit)) return hit;
        List<Item> items;
        try
        {
            items = Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".docx" => Word(bytes),
                ".xlsx" => Sheet(bytes),
                ".pptx" => Deck(bytes),
                ".pdf" => Pdf(bytes),
                _ => new List<Item>(),
            };
        }
        catch (Exception) { items = new List<Item>(); }
        if (Cache.Count > 500) Cache.Clear();
        Cache[(fileId, version)] = items;
        return items;
    }

    private static Dictionary<string, byte[]> Parts(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var d = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/')) continue;
            using var s = e.Open(); using var m = new MemoryStream(); s.CopyTo(m); d[e.FullName] = m.ToArray();
        }
        return d;
    }

    private static XElement Root(byte[] b) => XDocument.Parse(Encoding.UTF8.GetString(b).TrimStart('﻿')).Root!;
    private static string A(XElement e, string local) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == local)?.Value ?? "";
    private static DateTime? Date(string s) => DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    private static string Text(XElement e) => string.Concat(e.Descendants().Where(x => x.Name.LocalName == "t" || (x.Name.LocalName == "text" && !x.HasElements)).Select(x => x.Value)).Trim();
    private static string Clip(string s, int n = 160) => s.Length > n ? s[..n] + "…" : s;

    private static List<Item> Word(byte[] bytes)
    {
        var p = Parts(bytes);
        var list = new List<Item>();
        if (!p.TryGetValue("word/comments.xml", out var cx)) return list;
        // replies and "resolved" live in commentsExtended (keyed by the comment's last paragraph id)
        var ext = new Dictionary<string, (string? Parent, bool Done)>();
        if (p.TryGetValue("word/commentsExtended.xml", out var ex))
            foreach (var c in Root(ex).Elements().Where(e => e.Name.LocalName == "commentEx"))
                ext[A(c, "paraId")] = (A(c, "paraIdParent") is { Length: > 0 } par ? par : null, A(c, "done") == "1");
        // what each comment is on: the text between its range start and end in the body
        var quotes = new Dictionary<string, string>();
        var blocks = new Dictionary<string, int>();
        var blockText = new List<string>();
        if (p.TryGetValue("word/document.xml", out var dx))
        {
            var body = Root(dx).Elements().FirstOrDefault(e => e.Name.LocalName == "body");
            if (body != null)
            {
                var top = body.Elements().Where(e => e.Name.LocalName is "p" or "tbl").ToList();
                blockText = top.Select(b => Squash(string.Concat(b.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value)))).ToList();
                var open = new Dictionary<string, StringBuilder>();
                for (var i = 0; i < top.Count; i++)
                    foreach (var n in top[i].DescendantsAndSelf())
                    {
                        var ln = n.Name.LocalName;
                        if (ln == "commentRangeStart") { open[A(n, "id")] = new StringBuilder(); blocks.TryAdd(A(n, "id"), i); }
                        else if (ln == "commentRangeEnd" && open.Remove(A(n, "id"), out var sb)) quotes[A(n, "id")] = sb.ToString().Trim();
                        else if (ln == "t") foreach (var sb2 in open.Values) sb2.Append(n.Value);
                        else if (ln == "commentReference") blocks.TryAdd(A(n, "id"), i);
                    }
            }
        }
        var byPara = new Dictionary<string, Item>();
        foreach (var c in Root(cx).Elements().Where(e => e.Name.LocalName == "comment"))
        {
            var id = A(c, "id");
            var lastPara = c.Elements().LastOrDefault(e => e.Name.LocalName == "p");
            var paraId = lastPara == null ? "" : A(lastPara, "paraId");
            var text = string.Join("\n", c.Elements().Where(e => e.Name.LocalName == "p").Select(Text)).Trim();
            var info = ext.GetValueOrDefault(paraId);
            if (info.Parent != null && byPara.TryGetValue(info.Parent, out var parent))
            {
                parent.Replies.Add((A(c, "author"), Date(A(c, "date")), text));
                continue;
            }
            var q = quotes.GetValueOrDefault(id);
            // a point comment (no range): the paragraph it sits in
            if (string.IsNullOrWhiteSpace(q) && blocks.TryGetValue(id, out var bi) && bi < blockText.Count && blockText[bi].Length > 0) q = blockText[bi];
            var item = new Item
            {
                Author = A(c, "author"), Date = Date(A(c, "date")), Text = text, Kind = "word", Quote = q,
                Label = string.IsNullOrWhiteSpace(q) ? "" : $"\"{Clip(q)}\"", Block = blocks.TryGetValue(id, out var b) ? b : null, Resolved = info.Done,
            };
            list.Add(item);
            if (paraId.Length > 0) byPara[paraId] = item;
        }
        return list;
    }

    private static string Resolve(string from, string target)
    {
        if (target.StartsWith('/')) return target.TrimStart('/');
        var outp = new List<string>();
        foreach (var s in (Path.GetDirectoryName(from)!.Replace('\\', '/') + "/" + target).Split('/'))
        { if (s == "..") { if (outp.Count > 0) outp.RemoveAt(outp.Count - 1); } else if (s is not ("." or "")) outp.Add(s); }
        return string.Join('/', outp);
    }
    private static string RelsOf(string part) => $"{Path.GetDirectoryName(part)!.Replace('\\', '/')}/_rels/{Path.GetFileName(part)}.rels";

    private static List<Item> Sheet(byte[] bytes)
    {
        var p = Parts(bytes);
        var list = new List<Item>();
        var wb = Root(p["xl/workbook.xml"]);
        var wbRels = p.TryGetValue("xl/_rels/workbook.xml.rels", out var wr) ? Root(wr) : null;
        foreach (var sh in wb.Descendants().Where(e => e.Name.LocalName == "sheet"))
        {
            var rid = sh.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
            var target = wbRels?.Elements().FirstOrDefault(r => A(r, "Id") == rid)?.Attribute("Target")?.Value;
            if (target == null) continue;
            var sheetPath = Resolve("xl/workbook.xml", target);
            if (!p.TryGetValue(RelsOf(sheetPath), out var sr)) continue;
            foreach (var rel in Root(sr).Elements())
            {
                var type = A(rel, "Type");
                var part = Resolve(sheetPath, A(rel, "Target"));
                if (!p.TryGetValue(part, out var cb)) continue;
                var name = A(sh, "name");
                if (type.EndsWith("/comments"))
                {
                    var root = Root(cb);
                    var authors = root.Elements().FirstOrDefault(e => e.Name.LocalName == "authors")?.Elements().Select(e => e.Value).ToList() ?? new();
                    foreach (var c in root.Descendants().Where(e => e.Name.LocalName == "comment"))
                    {
                        var who = int.TryParse(A(c, "authorId"), out var ai) && ai < authors.Count ? authors[ai] : "";
                        if (who.StartsWith("tc=")) continue;   // the twin of a threaded comment (listed below)
                        var text = Text(c);
                        // notes written by WorkIQ start "Name:\n"
                        if (who.Length > 0 && text.StartsWith(who + ":")) text = text[(who.Length + 1)..].Trim();
                        list.Add(new Item { Author = who, Text = text, Kind = "cell", Sheet = name, Range = A(c, "ref"), Label = $"{name}!{A(c, "ref")}" });
                    }
                }
                else if (type.EndsWith("/threadedComment"))
                {
                    var persons = p.Where(kv => kv.Key.StartsWith("xl/persons/", StringComparison.OrdinalIgnoreCase))
                        .SelectMany(kv => Root(kv.Value).Elements()).ToDictionary(e => A(e, "id"), e => A(e, "displayName"));
                    var byId = new Dictionary<string, Item>();
                    foreach (var c in Root(cb).Elements().Where(e => e.Name.LocalName == "threadedComment"))
                    {
                        var text = Text(c);
                        var who = persons.GetValueOrDefault(A(c, "personId")) ?? "";
                        if (A(c, "parentId") is { Length: > 0 } parent && byId.TryGetValue(parent, out var pi)) { pi.Replies.Add((who, Date(A(c, "dT")), text)); continue; }
                        var it = new Item { Author = who, Date = Date(A(c, "dT")), Text = text, Kind = "cell", Sheet = name, Range = A(c, "ref"), Label = $"{name}!{A(c, "ref")}", Resolved = A(c, "done") == "1" };
                        byId[A(c, "id")] = it;
                        list.Add(it);
                    }
                }
            }
        }
        return list;
    }

    private static List<Item> Deck(byte[] bytes)
    {
        var p = Parts(bytes);
        var list = new List<Item>();
        var pres = Root(p["ppt/presentation.xml"]);
        var presRels = Root(p["ppt/_rels/presentation.xml.rels"]);
        var legacyAuthors = p.TryGetValue("ppt/commentAuthors.xml", out var ca)
            ? Root(ca).Elements().ToDictionary(e => A(e, "id"), e => A(e, "name")) : new();
        var modernAuthors = p.TryGetValue("ppt/authors.xml", out var ma)
            ? Root(ma).Elements().ToDictionary(e => A(e, "id"), e => A(e, "name")) : new();
        var ids = pres.Descendants().Where(e => e.Name.LocalName == "sldId").ToList();
        for (var i = 0; i < ids.Count; i++)
        {
            var rid = ids[i].Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0)?.Value;
            var target = presRels.Elements().FirstOrDefault(r => A(r, "Id") == rid)?.Attribute("Target")?.Value;
            if (target == null) continue;
            var slidePath = Resolve("ppt/presentation.xml", target);
            if (!p.TryGetValue(RelsOf(slidePath), out var sr)) continue;
            foreach (var rel in Root(sr).Elements().Where(r => A(r, "Type").EndsWith("/comments") || A(r, "Type").Contains("modernComment")))
            {
                if (!p.TryGetValue(Resolve(slidePath, A(rel, "Target")), out var cb)) continue;
                foreach (var c in Root(cb).Elements().Where(e => e.Name.LocalName == "cm"))
                {
                    var author = A(c, "authorId");
                    var who = legacyAuthors.GetValueOrDefault(author) ?? modernAuthors.GetValueOrDefault(author) ?? "";
                    var body = c.Elements().FirstOrDefault(e => e.Name.LocalName is "text" or "txBody");
                    var it = new Item
                    {
                        Author = who, Date = Date(A(c, "dt") is { Length: > 0 } d ? d : A(c, "created")), Text = body == null ? "" : (body.HasElements ? Text(body) : body.Value).Trim(),
                        Kind = "slide", Slide = i, Label = $"Slide {i + 1}", Resolved = A(c, "status") == "resolved",
                    };
                    foreach (var r in c.Descendants().Where(e => e.Name.LocalName == "reply"))
                    {
                        var rb = r.Elements().FirstOrDefault(e => e.Name.LocalName is "text" or "txBody");
                        it.Replies.Add((modernAuthors.GetValueOrDefault(A(r, "authorId")) ?? "", Date(A(r, "created")), rb == null ? "" : Text(rb)));
                    }
                    list.Add(it);
                }
            }
        }
        return list;
    }

    private static List<Item> Pdf(byte[] bytes)
    {
        var list = new List<Item>();
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        foreach (var page in pdf.GetPages())
            foreach (var a in page.ExperimentalAccess.GetAnnotations())
            {
                if (string.IsNullOrWhiteSpace(a.Content)) continue;
                var who = a.AnnotationDictionary.TryGet(UglyToad.PdfPig.Tokens.NameToken.T, out UglyToad.PdfPig.Tokens.StringToken? t) ? t.Data : "";
                list.Add(new Item { Author = who, Text = a.Content.Trim(), Kind = "page", Page = page.Number, Label = $"Page {page.Number}" });
            }
        return list;
    }

    // Regex kept for future quote cleanup
    private static readonly Regex Spaces = new(@"\s+");
    public static string Squash(string s) => Spaces.Replace(s, " ").Trim();
}

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using UglyToad.PdfPig;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// What a commenter (or a commenter link) may change in a file: comments, and nothing else. The saved file is compared
/// with the current one structurally, fail-closed:
/// • Office files (docx/xlsx/pptx): every package part must be byte-identical except comment parts; relationships may
///   only gain internal comment relationships; the body may only gain/lose comment anchors; content types may only gain
///   comment parts; existing comments (anyone's) must be unchanged; new Word comments carry the commenter's name.
/// • PDF: page content, images and non-comment annotations (links, form fields) must be identical; only markup
///   annotations (notes, highlights…) may be added, none removed; no new scripts, launch actions or embedded files.
/// </summary>
public static class WorkIqCommentGuard
{
    private static readonly Regex CommentPart = new(
        @"^(word/(comments|commentsExtended|commentsIds|commentsExtensible|people)\.xml|xl/comments\d*\.xml|xl/threadedComments/[^/]+\.xml|xl/persons/[^/]+\.xml|xl/drawings/vmlDrawing\d*\.vml|ppt/comments/[^/]+\.xml|ppt/commentAuthors\.xml|ppt/authors\.xml)$",
        RegexOptions.IgnoreCase);
    private static readonly Regex MetadataPart = new(@"^docProps/(core|app)\.xml$", RegexOptions.IgnoreCase);
    private static readonly Regex CommentRelType = new(@"(comments|commentsExtended|commentsIds|commentsExtensible|threadedComment|person|people|commentAuthors|authors|vmlDrawing)$", RegexOptions.IgnoreCase);

    /// <returns>null when the change is comments only; otherwise why not.</returns>
    public static string? Check(string fileName, byte[] before, byte[] after, string? commenterName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        try
        {
            return ext switch
            {
                ".docx" or ".xlsx" or ".pptx" => CheckPackage(before, after, commenterName),
                ".pdf" => CheckPdf(before, after),
                _ => "Comments can't be added to this kind of file.",
            };
        }
        catch (Exception)
        {
            return "That file can't be checked, so it wasn't saved.";
        }
    }

    // ------------------------------------------------------------------ Office packages

    private static Dictionary<string, byte[]> Parts(byte[] bytes)
    {
        var parts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/')) continue;
            if (e.Length > 200L * 1024 * 1024) throw new InvalidDataException("part too large");
            using var s = e.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            parts[e.FullName.TrimStart('/')] = m.ToArray();
        }
        return parts;
    }

    private static string? CheckPackage(byte[] before, byte[] after, string? commenter)
    {
        var a = Parts(before);
        var b = Parts(after);
        foreach (var name in a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase))
        {
            a.TryGetValue(name, out var x);
            b.TryGetValue(name, out var y);
            if (x != null && y != null && x.AsSpan().SequenceEqual(y)) continue;
            if (MetadataPart.IsMatch(name)) continue;   // modified date, statistics
            if (CommentPart.IsMatch(name))
            {
                var why = CheckCommentPart(name, x, y, commenter);
                if (why != null) return why;
                continue;
            }
            // the first comment on a sheet or slide brings its relationships file: fine if it only links comments
            if (x == null && y != null && name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                if (!RelsOk(Encoding.UTF8.GetBytes("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"/>"), y))
                    return "Only comments can be added to the file (links, templates and embedded objects can't change).";
                continue;
            }
            if (x == null) return $"A commenter can't add {name} to the file.";
            if (y == null) return $"A commenter can't remove {name} from the file.";
            if (name.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
            {
                if (!ContentTypesOk(x, y)) return "Only comments can be added to the file.";
                continue;
            }
            if (name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                if (!RelsOk(x, y)) return "Only comments can be added to the file (links, templates and embedded objects can't change).";
                continue;
            }
            // the body may only gain or lose comment anchors
            if (Regex.IsMatch(name, @"^(word/document\.xml|xl/worksheets/sheet\d+\.xml)$", RegexOptions.IgnoreCase))
            {
                if (StripAnchors(x) != StripAnchors(y)) return "You can comment on this file, but not change its content. Ask the owner for edit access.";
                continue;
            }
            return "You can comment on this file, but not change its content. Ask the owner for edit access.";
        }
        return commenter == null ? null : NewCommentAuthors(a, b, commenter);
    }

    private static IEnumerable<XElement> RecordsOf(XElement root) =>
        root.Elements().SelectMany(e => e.Name.LocalName is "authors" or "commentList" ? e.Elements() : new[] { e });
    private static string RecordKey(XElement e) => Regex.Replace(Norm(e), @"\slastIdx=""\d+""", "");
    private static readonly Regex AuthoredPart = new(@"^(xl/comments\d*\.xml|xl/threadedComments/[^/]+\.xml|ppt/comments/[^/]+\.xml)$", RegexOptions.IgnoreCase);

    /// <summary>Excel and PowerPoint comments name their author by id (xl persons, ppt comment authors): every comment
    /// a commenter adds must resolve to their own name, like Word's.</summary>
    private static string? NewCommentAuthors(Dictionary<string, byte[]> before, Dictionary<string, byte[]> after, string commenter)
    {
        XElement Root(byte[] x) => XDocument.Parse(Encoding.UTF8.GetString(x)).Root!;
        string A(XElement e, string n) => e.Attributes().FirstOrDefault(x => x.Name.LocalName == n)?.Value ?? "";
        var names = new Dictionary<string, string>();
        foreach (var (name, bytes) in after)
        {
            if (Regex.IsMatch(name, @"^xl/persons/[^/]+\.xml$", RegexOptions.IgnoreCase))
                foreach (var p in Root(bytes).Elements().Where(e => e.Name.LocalName == "person")) names["p:" + A(p, "id")] = A(p, "displayName");
            else if (name.Equals("ppt/commentAuthors.xml", StringComparison.OrdinalIgnoreCase))
                foreach (var p in Root(bytes).Elements().Where(e => e.Name.LocalName == "cmAuthor")) names["ca:" + A(p, "id")] = A(p, "name");
            else if (name.Equals("ppt/authors.xml", StringComparison.OrdinalIgnoreCase))
                foreach (var p in Root(bytes).Elements().Where(e => e.Name.LocalName == "author")) names["a:" + A(p, "id")] = A(p, "name");
        }
        var mine = commenter.Trim();
        foreach (var (name, bytes) in after.Where(kv => AuthoredPart.IsMatch(kv.Key)))
        {
            var root = Root(bytes);
            var old = before.TryGetValue(name, out var x) ? RecordsOf(Root(x)).Select(RecordKey).ToHashSet() : new HashSet<string>();
            var authorsList = root.Elements().FirstOrDefault(e => e.Name.LocalName == "authors")?.Elements().Select(e => e.Value).ToList() ?? new List<string>();
            foreach (var c in RecordsOf(root).Where(r => !old.Contains(RecordKey(r))))
            {
                string? author = c.Name.LocalName switch
                {
                    "comment" when int.TryParse(A(c, "authorId"), out var i) => i >= 0 && i < authorsList.Count ? authorsList[i] : null,
                    "threadedComment" => names.GetValueOrDefault("p:" + A(c, "personId")),
                    "cm" => int.TryParse(A(c, "authorId"), out _) ? names.GetValueOrDefault("ca:" + A(c, "authorId")) : names.GetValueOrDefault("a:" + A(c, "authorId")),
                    _ => "",   // authors list entries and other bookkeeping
                };
                if (author == "") continue;
                // a threaded comment's legacy twin is authored "tc={id}": the threaded one is checked
                if (author != null && author.StartsWith("tc=", StringComparison.OrdinalIgnoreCase)) continue;
                if (author == null || !string.Equals(author.Trim(), mine, StringComparison.OrdinalIgnoreCase))
                    return "Comments are added under your own name.";
            }
        }
        return null;
    }

    private static string StripAnchors(byte[] xml)
    {
        var s = Encoding.UTF8.GetString(xml);
        s = Regex.Replace(s, @"<w:commentRange(Start|End)\b[^>]*/>", "");
        s = Regex.Replace(s, @"<w:r\b[^>]*>(\s*<w:rPr>.*?</w:rPr>)?\s*<w:commentReference\b[^>]*/>\s*</w:r>", "", RegexOptions.Singleline);
        s = Regex.Replace(s, @"<w:commentReference\b[^>]*/>", "");
        s = Regex.Replace(s, @"<legacyDrawing\b[^>]*/>", "");
        s = Regex.Replace(s, @"(<worksheet\b[^>]*?)\s+xmlns:r=""http://schemas\.openxmlformats\.org/officeDocument/2006/relationships""", "$1");   // declared so a note can link
        s = Regex.Replace(s, @"<(w:p\b[^>]*?)>\s*</w:p>", "<$1/>");   // a paragraph left empty once its anchor is gone
        return Regex.Replace(s, @">\s+<", "><").Trim();
    }

    private static string Norm(XElement e) => Regex.Replace(e.ToString(SaveOptions.DisableFormatting), @"\s+", " ");

    private static bool ContentTypesOk(byte[] before, byte[] after)
    {
        var a = XDocument.Parse(Encoding.UTF8.GetString(before)).Root!.Elements().Select(Norm).ToHashSet();
        var bEls = XDocument.Parse(Encoding.UTF8.GetString(after)).Root!.Elements().ToList();
        var b = bEls.Select(Norm).ToHashSet();
        if (!a.IsSubsetOf(b)) return false;
        foreach (var e in bEls.Where(e => !a.Contains(Norm(e))))
        {
            if (e.Name.LocalName == "Default")
            {
                var ext = (string?)e.Attribute("Extension") ?? "";
                if (!ext.Equals("vml", StringComparison.OrdinalIgnoreCase)) return false;
                continue;
            }
            var part = ((string?)e.Attribute("PartName") ?? "").TrimStart('/');
            if (!CommentPart.IsMatch(part)) return false;
        }
        return true;
    }

    private static bool RelsOk(byte[] before, byte[] after)
    {
        static List<(string Id, string Type, string Target, string Mode)> Rels(byte[] x) =>
            XDocument.Parse(Encoding.UTF8.GetString(x)).Root!.Elements()
                .Select(e => ((string?)e.Attribute("Id") ?? "", (string?)e.Attribute("Type") ?? "", (string?)e.Attribute("Target") ?? "", (string?)e.Attribute("TargetMode") ?? "")).ToList();
        var a = Rels(before);
        var b = Rels(after);
        if (a.Any(r => !b.Contains(r))) return false;   // nothing existing may change or go
        foreach (var r in b.Where(r => !a.Contains(r)))
            if (!CommentRelType.IsMatch(r.Type) || r.Mode.Equals("External", StringComparison.OrdinalIgnoreCase) || r.Target.Contains("://")) return false;
        return true;
    }

    /// <summary>Existing comments (anyone's) must stay exactly as they were; Word comments added carry the commenter's name.</summary>
    private static string? CheckCommentPart(string name, byte[]? before, byte[]? after, string? commenter)
    {
        if (after == null) return before == null ? null : "Comments by others can't be removed.";
        if (name.EndsWith(".vml", StringComparison.OrdinalIgnoreCase)) return null;   // comment boxes' drawing
        var b = XDocument.Parse(Encoding.UTF8.GetString(after)).Root!;
        var a = before == null ? null : XDocument.Parse(Encoding.UTF8.GetString(before)).Root!;
        // records: the root's children, or one level down for container parts (xl comments: authors / commentList)
        static IEnumerable<XElement> Records(XElement root) =>
            root.Elements().SelectMany(e => e.Name.LocalName is "authors" or "commentList" ? e.Elements() : new[] { e });
        // PowerPoint authors carry a running "last comment index" that grows with every comment
        static string Key(XElement e) => Regex.Replace(Norm(e), @"\slastIdx=""\d+""", "");
        var afterKeys = Records(b).Select(Key).ToHashSet();
        if (a != null && Records(a).Any(r => !afterKeys.Contains(Key(r))))
            return "Comments by others can't be changed or removed.";
        if (commenter != null && name.Equals("word/comments.xml", StringComparison.OrdinalIgnoreCase))
        {
            var beforeKeys = a == null ? new HashSet<string>() : Records(a).Select(Key).ToHashSet();
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            foreach (var c in Records(b).Where(r => !beforeKeys.Contains(Key(r))))
            {
                var author = (string?)c.Attribute(w + "author") ?? "";
                if (!string.Equals(author.Trim(), commenter.Trim(), StringComparison.OrdinalIgnoreCase))
                    return "Comments are added under your own name.";
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ PDF

    private static readonly HashSet<string> Markup = new(StringComparer.OrdinalIgnoreCase)
        { "Text", "FreeText", "Highlight", "Underline", "Squiggly", "StrikeOut", "Caret", "Popup", "Ink", "Square", "Circle", "Line", "Polygon", "PolyLine", "Stamp" };

    private static string? CheckPdf(byte[] before, byte[] after)
    {
        using var a = PdfDocument.Open(before);
        using var b = PdfDocument.Open(after);
        if (a.NumberOfPages != b.NumberOfPages) return "A commenter can't add or remove pages.";
        for (var i = 1; i <= a.NumberOfPages; i++)
        {
            var pa = a.GetPage(i);
            var pb = b.GetPage(i);
            if (pa.Width != pb.Width || pa.Height != pb.Height) return "A commenter can't change the pages.";
            if (Hash(string.Join("\n", pa.Operations.Select(o => o.ToString()))) != Hash(string.Join("\n", pb.Operations.Select(o => o.ToString()))))
                return "You can comment on this PDF, but not change its content. Ask the owner for edit access.";
            var ia = pa.GetImages().Select(x => Hash(x.RawBytes.ToArray())).ToList();
            var ib = pb.GetImages().Select(x => Hash(x.RawBytes.ToArray())).ToList();
            if (!ia.SequenceEqual(ib)) return "A commenter can't change the PDF's images.";
            static string Anno(UglyToad.PdfPig.Annotations.Annotation x) =>
                $"{x.Type}|{x.Rectangle.Left:F1},{x.Rectangle.Bottom:F1},{x.Rectangle.Right:F1},{x.Rectangle.Top:F1}|{x.Content}";
            var aa = pa.ExperimentalAccess.GetAnnotations().ToList();
            var ab = pb.ExperimentalAccess.GetAnnotations().ToList();
            var afterAnnos = ab.Select(Anno).ToList();
            foreach (var x in aa)
            {
                var k = Anno(x);
                if (!afterAnnos.Remove(k)) return Markup.Contains(x.Type.ToString()) ? "Comments by others can't be changed or removed." : "A commenter can't change links or form fields.";
            }
            if (ab.Where(x => !aa.Select(Anno).Contains(Anno(x))).Any(x => !Markup.Contains(x.Type.ToString())))
                return "A commenter can only add comments and highlights, not links or form fields.";
        }
        // no new active content anywhere in the file
        foreach (var token in new[] { "/JavaScript", "/JS", "/Launch", "/EmbeddedFile", "/OpenAction", "/AA", "/SubmitForm", "/ImportData", "/RichMedia" })
            if (Count(after, token) > Count(before, token)) return "A commenter can't add scripts, actions or attachments to a PDF.";
        return null;
    }

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    private static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
    private static int Count(byte[] hay, string token)
    {
        var needle = Encoding.ASCII.GetBytes(token);
        int n = 0, i = 0;
        var span = hay.AsSpan();
        while (true)
        {
            var k = span[i..].IndexOf(needle);
            if (k < 0) return n;
            n++; i += k + needle.Length;
        }
    }
}

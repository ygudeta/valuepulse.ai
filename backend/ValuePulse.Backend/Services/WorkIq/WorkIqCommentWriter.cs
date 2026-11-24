using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>Where a comment goes: a Word body block (paragraph or table, 0-based), a sheet (index or name) and cell,
/// or a slide (0-based).</summary>
public sealed class WorkIqCommentAnchor
{
    public int? Block { get; set; }
    public string? Sheet { get; set; }
    public string? Cell { get; set; }
    public int? Slide { get; set; }
}

/// <summary>
/// Writes one comment into a stored Office file (Word comment, Excel note, PowerPoint comment) without touching anything
/// else, so commenters comment the way Docs lets them: the server adds the comment, the content stays as the owner left
/// it. The result still goes through <see cref="WorkIqCommentGuard"/> like any commenter save.
/// </summary>
public static class WorkIqCommentWriter
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string RelComments = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments";
    private const string RelVml = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing";
    private const string RelAuthors = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/commentAuthors";

    public static byte[] Add(string fileName, byte[] file, string author, string text, WorkIqCommentAnchor at)
    {
        var parts = Read(file);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        text = text.Trim();
        if (text.Length == 0) throw new WorkIqException(400, "Write a comment first.");
        if (text.Length > 4000) text = text[..4000];
        switch (ext)
        {
            case ".docx": Word(parts, author, text, at.Block ?? 0); break;
            case ".xlsx": Sheet(parts, author, text, at.Sheet, at.Cell); break;
            case ".pptx": Deck(parts, author, text, at.Slide ?? 0); break;
            default: throw new WorkIqException(400, "Comments can be added to Word, Excel and PowerPoint files here.");
        }
        return Write(parts);
    }

    // ------------------------------------------------------------------ Word

    private static void Word(Dictionary<string, byte[]> parts, string author, string text, int block)
    {
        var doc = Xml(parts, "word/document.xml");
        var body = doc.Root!.Element(W + "body")!;
        const string commentsPart = "word/comments.xml";
        var comments = parts.ContainsKey(commentsPart) ? Xml(parts, commentsPart) : new XDocument(new XElement(W + "comments", new XAttribute(XNamespace.Xmlns + "w", W)));
        var ids = comments.Root!.Elements(W + "comment").Select(c => (int?)c.Attribute(W + "id") ?? 0)
            .Concat(body.Descendants(W + "commentRangeStart").Select(c => (int?)c.Attribute(W + "id") ?? 0));
        var id = (ids.Any() ? ids.Max() : -1) + 1;
        comments.Root.Add(new XElement(W + "comment",
            new XAttribute(W + "id", id), new XAttribute(W + "author", author), new XAttribute(W + "date", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")),
            new XAttribute(W + "initials", Initials(author)),
            text.Split('\n').Select(line => new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), line.TrimEnd('\r')))))));
        // the anchor goes in as text, so the rest of the document stays byte for byte as it was
        parts["word/document.xml"] = Encoding.UTF8.GetBytes(AnchorWord(Encoding.UTF8.GetString(parts["word/document.xml"]), block, id));
        if (!parts.ContainsKey(commentsPart))
        {
            AddRel(parts, "word/_rels/document.xml.rels", RelComments, "comments.xml");
            AddOverride(parts, "/word/comments.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml");
        }
        parts[commentsPart] = Bytes(comments);
    }

    /// <summary>Puts a point comment at the start of body block <paramref name="block"/> (a table: its first
    /// paragraph), after the paragraph's properties.</summary>
    private static string AnchorWord(string xml, int block, int id)
    {
        var anchor = $"<w:commentRangeStart w:id=\"{id}\"/><w:commentRangeEnd w:id=\"{id}\"/><w:r><w:commentReference w:id=\"{id}\"/></w:r>";
        var bodyAt = xml.IndexOf("<w:body>", StringComparison.Ordinal);
        if (bodyAt < 0) bodyAt = xml.IndexOf("<w:body ", StringComparison.Ordinal);
        if (bodyAt < 0) throw new WorkIqException(400, "The document has no body.");
        var tag = new System.Text.RegularExpressions.Regex(@"<(/?)(w:[A-Za-z]+)\b[^>]*?(/?)>");
        var start = xml.IndexOf('>', bodyAt) + 1;
        int depth = 0, n = -1, pick = -1;
        var matches = tag.Matches(xml, start).ToList();
        int? firstPAny = null;
        for (var k = 0; k < matches.Count; k++)
        {
            var mm = matches[k];
            var close = mm.Groups[1].Value == "/"; var name = mm.Groups[2].Value; var self = mm.Groups[3].Value == "/";
            if (close && name == "w:body") break;
            if (!close && depth == 0 && (name == "w:p" || name == "w:tbl"))
            {
                n++;
                if (n == block) { pick = k; break; }
            }
            if (!close && name == "w:p" && firstPAny == null) firstPAny = k;
            if (!close && !self) depth++;
            else if (close) depth--;
        }
        var at = pick >= 0 ? pick : firstPAny ?? -1;
        if (at < 0)
        {
            // an empty body: a paragraph of its own before the section properties
            var sect = xml.IndexOf("<w:sectPr", start, StringComparison.Ordinal);
            var ins = sect >= 0 ? sect : xml.IndexOf("</w:body>", StringComparison.Ordinal);
            return xml.Insert(ins, $"<w:p>{anchor}</w:p>");
        }
        // a table: its first paragraph
        while (matches[at].Groups[2].Value != "w:p" && at + 1 < matches.Count) at++;
        var p = matches[at];
        if (p.Groups[3].Value == "/")   // <w:p/>
            return xml[..p.Index] + p.Value[..^2].TrimEnd() + ">" + anchor + "</w:p>" + xml[(p.Index + p.Length)..];
        var pos = p.Index + p.Length;
        var next = at + 1 < matches.Count ? matches[at + 1] : null;
        if (next != null && next.Groups[2].Value == "w:pPr" && next.Groups[1].Value == "")
        {
            if (next.Groups[3].Value == "/") pos = next.Index + next.Length;
            else
            {
                var endPPr = xml.IndexOf("</w:pPr>", next.Index, StringComparison.Ordinal);
                pos = endPPr + "</w:pPr>".Length;
            }
        }
        return xml.Insert(pos, anchor);
    }

    // ------------------------------------------------------------------ Excel (a note on the cell)

    private static void Sheet(Dictionary<string, byte[]> parts, string author, string text, string? sheet, string? cell)
    {
        cell = string.IsNullOrWhiteSpace(cell) ? "A1" : cell.Split(':')[0].Replace("$", "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(cell, @"^[A-Z]{1,3}[0-9]{1,7}$")) cell = "A1";
        var wb = Xml(parts, "xl/workbook.xml");
        var sheets = wb.Root!.Element(S + "sheets")!.Elements(S + "sheet").ToList();
        var pick = int.TryParse(sheet, out var si) && si >= 0 && si < sheets.Count ? sheets[si]
                   : sheets.FirstOrDefault(s => (string?)s.Attribute("name") == sheet) ?? sheets.First();
        var rid = (string)pick.Attribute(R + "id")!;
        var wbRels = Xml(parts, "xl/_rels/workbook.xml.rels");
        var sheetPath = Resolve("xl/workbook.xml", (string)wbRels.Root!.Elements(Rel + "Relationship").First(r => (string?)r.Attribute("Id") == rid).Attribute("Target")!);
        var sheetRelsPath = RelsOf(sheetPath);
        var sheetRels = parts.ContainsKey(sheetRelsPath) ? Xml(parts, sheetRelsPath) : new XDocument(new XElement(Rel + "Relationships"));

        // comments part: the sheet's own, or a new one
        var cRel = sheetRels.Root!.Elements(Rel + "Relationship").FirstOrDefault(r => (string?)r.Attribute("Type") == RelComments);
        string commentsPath;
        XDocument comments;
        if (cRel != null) { commentsPath = Resolve(sheetPath, (string)cRel.Attribute("Target")!); comments = Xml(parts, commentsPath); }
        else
        {
            var n = 1; while (parts.ContainsKey($"xl/comments{n}.xml")) n++;
            commentsPath = $"xl/comments{n}.xml";
            comments = new XDocument(new XElement(S + "comments", new XElement(S + "authors"), new XElement(S + "commentList")));
            AddRelTo(sheetRels, RelComments, $"../comments{n}.xml");
            AddOverride(parts, "/" + commentsPath, "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml");
        }
        var authors = comments.Root!.Element(S + "authors")!;
        var names = authors.Elements(S + "author").Select(a => a.Value).ToList();
        var authorId = names.IndexOf(author);
        if (authorId < 0) { authors.Add(new XElement(S + "author", author)); authorId = names.Count; }
        var list = comments.Root.Element(S + "commentList")!;
        if (list.Elements(S + "comment").Any(c => (string?)c.Attribute("ref") == cell))
            throw new WorkIqException(409, $"{cell} already has a note. Select another cell for your comment.");
        list.Add(new XElement(S + "comment", new XAttribute("ref", cell), new XAttribute("authorId", authorId),
            new XElement(S + "text", new XElement(S + "r", new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), $"{author}:\n{text}")))));
        parts[commentsPath] = Bytes(comments);

        // the note's box (VML) and the sheet's link to it
        var vRel = sheetRels.Root.Elements(Rel + "Relationship").FirstOrDefault(r => (string?)r.Attribute("Type") == RelVml);
        var (col, row) = CellIndex(cell);
        var shape = $"<v:shape id=\"_x0000_s{1025 + Random.Shared.Next(1, 60000)}\" type=\"#_x0000_t202\" style=\"position:absolute;margin-left:80pt;margin-top:2pt;width:160pt;height:60pt;z-index:1;visibility:hidden\" fillcolor=\"#ffffe1\" o:insetmode=\"auto\"><v:fill color2=\"#ffffe1\"/><v:shadow on=\"t\" color=\"black\" obscured=\"t\"/><v:path o:connecttype=\"none\"/><v:textbox style=\"mso-direction-alt:auto\"><div style=\"text-align:left\"></div></v:textbox><x:ClientData ObjectType=\"Note\"><x:MoveWithCells/><x:SizeWithCells/><x:Anchor>{col + 1}, 15, {row}, 2, {col + 3}, 15, {row + 4}, 16</x:Anchor><x:AutoFill>False</x:AutoFill><x:Row>{row}</x:Row><x:Column>{col}</x:Column></x:ClientData></v:shape>";
        if (vRel != null)
        {
            var vPath = Resolve(sheetPath, (string)vRel.Attribute("Target")!);
            var v = Encoding.UTF8.GetString(parts[vPath]);
            var at = v.LastIndexOf("</xml>", StringComparison.OrdinalIgnoreCase);
            parts[vPath] = Encoding.UTF8.GetBytes(at < 0 ? v + shape : v[..at] + shape + v[at..]);
        }
        else
        {
            var n = 1; while (parts.ContainsKey($"xl/drawings/vmlDrawing{n}.vml")) n++;
            parts[$"xl/drawings/vmlDrawing{n}.vml"] = Encoding.UTF8.GetBytes(
                "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\">"
                + "<o:shapelayout v:ext=\"edit\"><o:idmap v:ext=\"edit\" data=\"1\"/></o:shapelayout>"
                + "<v:shapetype id=\"_x0000_t202\" coordsize=\"21600,21600\" o:spt=\"202\" path=\"m,l,21600r21600,l21600,xe\"><v:stroke joinstyle=\"miter\"/><v:path gradientshapeok=\"t\" o:connecttype=\"rect\"/></v:shapetype>"
                + shape + "</xml>");
            var vid = AddRelTo(sheetRels, RelVml, $"../drawings/vmlDrawing{n}.vml");
            AddDefault(parts, "vml", "application/vnd.openxmlformats-officedocument.vmlDrawing");
            // <legacyDrawing r:id> in its place in the sheet (before legacyDrawingHF, picture, …, extLst), as text
            var sx = Encoding.UTF8.GetString(parts[sheetPath]);
            var m = System.Text.RegularExpressions.Regex.Match(sx, @"<(legacyDrawingHF|drawingHF|picture|oleObjects|controls|webPublishItems|tableParts|extLst)\b|</worksheet>");
            if (!m.Success) throw new WorkIqException(400, "The sheet couldn't be read.");
            var rp = System.Text.RegularExpressions.Regex.Match(sx, @"xmlns:(\w+)=""http://schemas.openxmlformats.org/officeDocument/2006/relationships""");
            var prefix = rp.Success ? rp.Groups[1].Value : "r";
            sx = sx.Insert(m.Index, $"<legacyDrawing {prefix}:id=\"{vid}\"/>");
            if (!rp.Success)
            {
                // the sheet never linked anything: declare the relationships namespace on its root
                var root = System.Text.RegularExpressions.Regex.Match(sx, @"<worksheet\b");
                sx = sx.Insert(root.Index + root.Length, " xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"");
            }
            parts[sheetPath] = Encoding.UTF8.GetBytes(sx);
        }
        parts[sheetRelsPath] = Bytes(sheetRels);
    }

    // ------------------------------------------------------------------ PowerPoint (a comment on the slide)

    private static void Deck(Dictionary<string, byte[]> parts, string author, string text, int slide)
    {
        var pres = Xml(parts, "ppt/presentation.xml");
        var presRels = Xml(parts, "ppt/_rels/presentation.xml.rels");
        var ids = pres.Root!.Element(P + "sldIdLst")?.Elements(P + "sldId").ToList() ?? new List<XElement>();
        if (ids.Count == 0) throw new WorkIqException(400, "This presentation has no slides to comment on.");
        var rid = (string)ids[Math.Clamp(slide, 0, ids.Count - 1)].Attribute(R + "id")!;
        var slidePath = Resolve("ppt/presentation.xml", (string)presRels.Root!.Elements(Rel + "Relationship").First(r => (string?)r.Attribute("Id") == rid).Attribute("Target")!);

        // the author (with a running comment index)
        const string authorsPath = "ppt/commentAuthors.xml";
        var authors = parts.ContainsKey(authorsPath) ? Xml(parts, authorsPath)
            : new XDocument(new XElement(P + "cmAuthorLst", new XAttribute(XNamespace.Xmlns + "p", P)));
        if (!parts.ContainsKey(authorsPath))
        {
            AddRel(parts, "ppt/_rels/presentation.xml.rels", RelAuthors, "commentAuthors.xml");
            AddOverride(parts, "/" + authorsPath, "application/vnd.openxmlformats-officedocument.presentationml.commentAuthors+xml");
        }
        var me = authors.Root!.Elements(P + "cmAuthor").FirstOrDefault(a => (string?)a.Attribute("name") == author);
        if (me == null)
        {
            var next = authors.Root.Elements(P + "cmAuthor").Select(a => (int?)a.Attribute("id") ?? 0).DefaultIfEmpty(-1).Max() + 1;
            me = new XElement(P + "cmAuthor", new XAttribute("id", next), new XAttribute("name", author), new XAttribute("initials", Initials(author)),
                new XAttribute("lastIdx", 0), new XAttribute("clrIdx", next % 8));
            authors.Root.Add(me);
        }
        var idx = ((int?)me.Attribute("lastIdx") ?? 0) + 1;
        me.SetAttributeValue("lastIdx", idx);
        parts[authorsPath] = Bytes(authors);

        // the slide's comments part
        var slideRelsPath = RelsOf(slidePath);
        var slideRels = parts.ContainsKey(slideRelsPath) ? Xml(parts, slideRelsPath) : new XDocument(new XElement(Rel + "Relationships"));
        var cRel = slideRels.Root!.Elements(Rel + "Relationship").FirstOrDefault(r => (string?)r.Attribute("Type") == RelComments);
        string cPath;
        XDocument list;
        if (cRel != null) { cPath = Resolve(slidePath, (string)cRel.Attribute("Target")!); list = Xml(parts, cPath); }
        else
        {
            var n = 1; while (parts.ContainsKey($"ppt/comments/comment{n}.xml")) n++;
            cPath = $"ppt/comments/comment{n}.xml";
            list = new XDocument(new XElement(P + "cmLst", new XAttribute(XNamespace.Xmlns + "p", P)));
            AddRelTo(slideRels, RelComments, $"../comments/comment{n}.xml");
            AddOverride(parts, "/" + cPath, "application/vnd.openxmlformats-officedocument.presentationml.comments+xml");
            parts[slideRelsPath] = Bytes(slideRels);
        }
        var y = 10 + list.Root!.Elements(P + "cm").Count() * 60;
        list.Root.Add(new XElement(P + "cm", new XAttribute("authorId", (string)me.Attribute("id")!), new XAttribute("dt", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fff")),
            new XAttribute("idx", idx), new XElement(P + "pos", new XAttribute("x", 10), new XAttribute("y", y)), new XElement(P + "text", text)));
        parts[cPath] = Bytes(list);
    }

    // ------------------------------------------------------------------ package helpers

    private static Dictionary<string, byte[]> Read(byte[] file)
    {
        using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        var d = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/')) continue;
            using var s = e.Open(); using var m = new MemoryStream(); s.CopyTo(m); d[e.FullName] = m.ToArray();
        }
        return d;
    }

    private static byte[] Write(Dictionary<string, byte[]> parts)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            // [Content_Types].xml first, as Office writes it
            foreach (var (name, bytes) in parts.OrderBy(p => p.Key == "[Content_Types].xml" ? 0 : 1))
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var s = e.Open(); s.Write(bytes);
            }
        }
        return ms.ToArray();
    }

    private static XDocument Xml(Dictionary<string, byte[]> parts, string name) =>
        parts.TryGetValue(name, out var b) ? XDocument.Parse(Encoding.UTF8.GetString(b).TrimStart('﻿'), LoadOptions.PreserveWhitespace)
        : throw new WorkIqException(400, $"The file is missing {name}.");

    private static byte[] Bytes(XDocument d)
    {
        d.Declaration ??= new XDeclaration("1.0", "UTF-8", "yes");
        using var ms = new MemoryStream();
        using (var w = System.Xml.XmlWriter.Create(ms, new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false })) d.Save(w);
        return ms.ToArray();
    }

    private static string RelsOf(string part) => $"{Path.GetDirectoryName(part)!.Replace('\\', '/')}/_rels/{Path.GetFileName(part)}.rels";

    private static string Resolve(string from, string target)
    {
        if (target.StartsWith('/')) return target.TrimStart('/');
        var segs = (Path.GetDirectoryName(from)!.Replace('\\', '/') + "/" + target).Split('/').ToList();
        var outp = new List<string>();
        foreach (var s in segs) { if (s == "..") { if (outp.Count > 0) outp.RemoveAt(outp.Count - 1); } else if (s != "." && s != "") outp.Add(s); }
        return string.Join('/', outp);
    }

    private static string AddRelTo(XDocument rels, string type, string target)
    {
        var used = rels.Root!.Elements(Rel + "Relationship").Select(r => (string?)r.Attribute("Id")).ToHashSet();
        var n = 1; while (used.Contains($"rIdC{n}")) n++;
        var id = $"rIdC{n}";
        rels.Root.Add(new XElement(Rel + "Relationship", new XAttribute("Id", id), new XAttribute("Type", type), new XAttribute("Target", target)));
        return id;
    }

    private static void AddRel(Dictionary<string, byte[]> parts, string relsPath, string type, string target)
    {
        var rels = parts.ContainsKey(relsPath) ? Xml(parts, relsPath) : new XDocument(new XElement(Rel + "Relationships"));
        AddRelTo(rels, type, target);
        parts[relsPath] = Bytes(rels);
    }

    private static void AddOverride(Dictionary<string, byte[]> parts, string partName, string type)
    {
        var ct = Xml(parts, "[Content_Types].xml");
        if (ct.Root!.Elements(Ct + "Override").Any(o => (string?)o.Attribute("PartName") == partName)) return;
        ct.Root.Add(new XElement(Ct + "Override", new XAttribute("PartName", partName), new XAttribute("ContentType", type)));
        parts["[Content_Types].xml"] = Bytes(ct);
    }

    private static void AddDefault(Dictionary<string, byte[]> parts, string ext, string type)
    {
        var ct = Xml(parts, "[Content_Types].xml");
        if (ct.Root!.Elements(Ct + "Default").Any(o => string.Equals((string?)o.Attribute("Extension"), ext, StringComparison.OrdinalIgnoreCase))) return;
        ct.Root.AddFirst(new XElement(Ct + "Default", new XAttribute("Extension", ext), new XAttribute("ContentType", type)));
        parts["[Content_Types].xml"] = Bytes(ct);
    }

    private static (int Col, int Row) CellIndex(string cell)
    {
        var col = 0; var i = 0;
        for (; i < cell.Length && char.IsLetter(cell[i]); i++) col = col * 26 + (cell[i] - 'A' + 1);
        return (col - 1, int.Parse(cell[i..]) - 1);
    }

    private static string Initials(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
}

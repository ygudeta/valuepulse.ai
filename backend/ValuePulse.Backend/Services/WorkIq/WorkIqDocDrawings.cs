using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// Pictures of drawings inside a Word document: an inline image with the drawing's description as alternative text and a
/// link to <c>/workiq/file/{id}?v={version}</c>. Only that paragraph (on insert) or that image (on refresh) changes.
/// </summary>
public static class WorkIqDocDrawings
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace WP = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace PIC = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CT = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string ImageType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string LinkType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";
    private const string DocumentPart = "word/document.xml", RelsPart = "word/_rels/document.xml.rels", TypesPart = "[Content_Types].xml";

    private static readonly Regex Link = new(@"/workiq/file/([0-9a-fA-F-]{36})\?v=(\d+)", RegexOptions.Compiled);
    private static readonly Regex InDescription = new(@"\(WorkIQ drawing ([0-9a-fA-F-]{36}), version (\d+)\)\s*$", RegexOptions.Compiled);

    public sealed record Embed(Guid DrawingId, int Version);

    private const long DefaultWidth = 5_486_400;   // 6 in, when the page doesn't say

    private static string Description(string name, string text, Guid id, int version) =>
        // a box label can hold characters a Word file can't
        new string($"{name}: {text} (WorkIQ drawing {id}, version {version})".Where(c => !char.IsControl(c) && c is not ('￾' or '￿')).ToArray());

    public static byte[] Insert(byte[] docx, Guid drawingId, int version, string name, string description, string url, byte[] png) =>
        Edit(docx, (zip, doc, rels) =>
        {
            var body = doc.Root?.Element(W + "body") ?? throw new WorkIqException(400, "This document has no body.");
            var (cx, cy) = Size(body, png);
            var image = AddImage(zip, rels, png);
            var link = AddRel(rels, LinkType, url, external: true);
            var next = doc.Descendants(WP + "docPr").Select(e => (long?)e.Attribute("id") ?? 0).DefaultIfEmpty(0).Max() + 1;
            var paragraph = new XElement(W + "p", new XElement(W + "r", new XElement(W + "drawing",
                new XElement(WP + "inline", new XAttribute("distT", 0), new XAttribute("distB", 0), new XAttribute("distL", 0), new XAttribute("distR", 0),
                    new XElement(WP + "extent", new XAttribute("cx", cx), new XAttribute("cy", cy)),
                    new XElement(WP + "docPr", new XAttribute("id", next), new XAttribute("name", $"Drawing: {name}"),
                        new XAttribute("descr", Description(name, description, drawingId, version)),
                        new XElement(A + "hlinkClick", new XAttribute(R + "id", link))),
                    new XElement(A + "graphic", new XElement(A + "graphicData", new XAttribute("uri", PIC.NamespaceName),
                        new XElement(PIC + "pic",
                            new XElement(PIC + "nvPicPr",
                                new XElement(PIC + "cNvPr", new XAttribute("id", 0), new XAttribute("name", "drawing.png")),
                                new XElement(PIC + "cNvPicPr")),
                            new XElement(PIC + "blipFill", new XElement(A + "blip", new XAttribute(R + "embed", image)),
                                new XElement(A + "stretch", new XElement(A + "fillRect"))),
                            new XElement(PIC + "spPr",
                                new XElement(A + "xfrm", new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)),
                                    new XElement(A + "ext", new XAttribute("cx", cx), new XAttribute("cy", cy))),
                                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))))))))));
            // the section settings must stay last in the body
            if (body.Elements(W + "sectPr").LastOrDefault() is { } sect) sect.AddBeforeSelf(paragraph);
            else body.Add(paragraph);
        });

    /// <summary>Replaces every picture of this drawing in the document with the new one.</summary>
    public static byte[] Refresh(byte[] docx, Guid drawingId, int version, string name, string description, string url, byte[] png) =>
        Edit(docx, (zip, doc, rels) =>
        {
            var found = Find(doc, rels).Where(f => f.Embed.DrawingId == drawingId).ToList();
            if (found.Count == 0) throw new WorkIqException(404, "That drawing isn't in this document.");
            var body = doc.Root!.Element(W + "body")!;
            var (cx, cy) = Size(body, png);
            var image = AddImage(zip, rels, png);
            var old = new HashSet<string>();
            foreach (var (frame, _) in found)
            {
                foreach (var blip in frame.Descendants(A + "blip"))
                {
                    if ((string?)blip.Attribute(R + "embed") is { } was) old.Add(was);
                    blip.SetAttributeValue(R + "embed", image);
                }
                foreach (var ext in frame.Elements(WP + "extent").Concat(frame.Descendants(A + "xfrm").Elements(A + "ext")))
                {
                    ext.SetAttributeValue("cx", cx);
                    ext.SetAttributeValue("cy", cy);
                }
                var pr = frame.Element(WP + "docPr")!;
                pr.SetAttributeValue("name", $"Drawing: {name}");
                pr.SetAttributeValue("descr", Description(name, description, drawingId, version));
                var click = pr.Element(A + "hlinkClick");
                var target = click == null ? null : Relationship(rels, (string?)click.Attribute(R + "id"));
                if (target != null) target.SetAttributeValue("Target", url);
                else
                {
                    click?.Remove();
                    pr.AddFirst(new XElement(A + "hlinkClick", new XAttribute(R + "id", AddRel(rels, LinkType, url, external: true))));
                }
            }
            // drop the replaced picture when nothing else (body, header, footer) points at it
            foreach (var id in old.Where(id => !doc.Descendants().Attributes().Any(a => a.Name.Namespace == R && a.Value == id)))
            {
                var rel = Relationship(rels, id);
                if (rel == null) continue;
                var target = (string?)rel.Attribute("Target") ?? "";
                rel.Remove();
                if (!rels.Root!.Elements(Rel + "Relationship").Any(x => (string?)x.Attribute("Target") == target)
                    && target.StartsWith("media/vpdrawing-"))
                    zip.GetEntry("word/" + target)?.Delete();
            }
        });

    public static List<Embed> List(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        return Find(Load(zip, DocumentPart), Load(zip, RelsPart)).Select(f => f.Embed).Distinct().ToList();
    }

    /// <summary>The picture the document currently shows for this drawing.</summary>
    public static byte[]? Image(byte[] docx, Guid drawingId)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        var rels = Load(zip, RelsPart);
        var frame = Find(Load(zip, DocumentPart), rels).FirstOrDefault(f => f.Embed.DrawingId == drawingId).Frame;
        var target = (string?)Relationship(rels, (string?)frame?.Descendants(A + "blip").FirstOrDefault()?.Attribute(R + "embed"))?.Attribute("Target");
        var entry = target == null ? null : zip.GetEntry(target.StartsWith('/') ? target[1..] : "word/" + target);
        if (entry == null || entry.Length > WorkIqDrawingFile.MaxPngBytes) return null;
        using var s = entry.Open();
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    // the link says which drawing and version; an editor that drops picture links still keeps the alternative text
    private static List<(XElement Frame, Embed Embed)> Find(XDocument doc, XDocument rels)
    {
        var found = new List<(XElement, Embed)>();
        foreach (var pr in doc.Descendants(WP + "docPr"))
        {
            var target = (string?)Relationship(rels, (string?)pr.Element(A + "hlinkClick")?.Attribute(R + "id"))?.Attribute("Target");
            var m = InDescription.Match((string?)pr.Attribute("descr") ?? "");
            if (!m.Success) m = Link.Match(target ?? "");
            if (m.Success && Guid.TryParse(m.Groups[1].Value, out var id) && int.TryParse(m.Groups[2].Value, out var v))
                found.Add((pr.Parent!, new Embed(id, v)));
        }
        return found;
    }

    private static XElement? Relationship(XDocument rels, string? id) =>
        id == null ? null : rels.Root?.Elements(Rel + "Relationship").FirstOrDefault(x => (string?)x.Attribute("Id") == id);

    private static string AddRel(XDocument rels, string type, string target, bool external)
    {
        var id = "rIdVp" + Guid.NewGuid().ToString("N")[..12];
        var x = new XElement(Rel + "Relationship", new XAttribute("Id", id), new XAttribute("Type", type), new XAttribute("Target", target));
        if (external) x.SetAttributeValue("TargetMode", "External");
        rels.Root!.Add(x);
        return id;
    }

    private static string AddImage(ZipArchive zip, XDocument rels, byte[] png)
    {
        var target = $"media/vpdrawing-{Guid.NewGuid():N}.png";
        using (var s = zip.CreateEntry("word/" + target).Open()) s.Write(png);
        return AddRel(rels, ImageType, target, external: false);
    }

    /// <summary>The picture at its own size (96 dpi), shrunk to the width between the page margins.</summary>
    private static (long, long) Size(XElement body, byte[] png)
    {
        var sect = body.Elements(W + "sectPr").LastOrDefault();
        long Twips(string element, string attribute) => long.TryParse((string?)sect?.Element(W + element)?.Attribute(W + attribute), out var n) ? n : 0;
        var room = (Twips("pgSz", "w") - Twips("pgMar", "left") - Twips("pgMar", "right")) * 635;
        if (room <= 0) room = DefaultWidth;
        var tall = (Twips("pgSz", "h") - Twips("pgMar", "top") - Twips("pgMar", "bottom")) * 635;
        if (tall <= 0) tall = DefaultWidth * 3 / 2;
        var (w, h) = WorkIqDrawingFile.PngSize(png);
        var cx = Math.Min(room, w * 9525L);
        // a tall drawing is fitted to the page's height as well, so it never runs off the page
        cx = Math.Min(cx, tall * w / h);
        return (Math.Max(1, cx), Math.Max(1, cx * h / w));
    }

    private static XDocument Load(ZipArchive zip, string part)
    {
        var entry = zip.GetEntry(part) ?? throw new WorkIqException(400, "This isn't a Word document WorkIQ can change.");
        using var s = entry.Open();
        return XDocument.Load(s, LoadOptions.PreserveWhitespace);
    }

    private static void Save(ZipArchive zip, string part, XDocument xml)
    {
        zip.GetEntry(part)?.Delete();
        using var s = zip.CreateEntry(part).Open();
        using var w = System.Xml.XmlWriter.Create(s, new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        xml.Save(w);
    }

    private static byte[] Edit(byte[] docx, Action<ZipArchive, XDocument, XDocument> change)
    {
        var buffer = new MemoryStream();
        buffer.Write(docx);
        try
        {
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
            {
                var doc = Load(zip, DocumentPart);
                var rels = Load(zip, RelsPart);
                var types = Load(zip, TypesPart);
                change(zip, doc, rels);
                if (!types.Root!.Elements(CT + "Default").Any(d => string.Equals((string?)d.Attribute("Extension"), "png", StringComparison.OrdinalIgnoreCase)))
                    types.Root.AddFirst(new XElement(CT + "Default", new XAttribute("Extension", "png"), new XAttribute("ContentType", "image/png")));
                Save(zip, DocumentPart, doc);
                Save(zip, RelsPart, rels);
                Save(zip, TypesPart, types);
            }
        }
        catch (InvalidDataException) { throw new WorkIqException(400, "This isn't a Word document WorkIQ can change."); }
        catch (System.Xml.XmlException) { throw new WorkIqException(400, "This isn't a Word document WorkIQ can change."); }
        return buffer.ToArray();
    }
}

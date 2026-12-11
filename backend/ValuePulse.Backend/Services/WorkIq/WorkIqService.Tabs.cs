using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkIq;

public sealed class WorkIqTabDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool First { get; set; }
    public int Version { get; set; }
    public List<WorkIqTabHeading> Headings { get; set; } = new();
}

public sealed class WorkIqTabHeading
{
    public string Text { get; set; } = "";
    public int Level { get; set; }
}

/// <summary>
/// Document tabs, as in Google Docs: the document is its first tab; every other tab is its own .docx (a file row whose
/// parent and TabOfId are the document), so each tab opens on its own with its own versions and comments. Tabs take
/// the document's access (access walks up the parent chain), are never listed on their own, and go to the trash and
/// out of it with the document. A download of the whole document joins the tabs, each on a new page.
/// </summary>
public sealed partial class WorkIqService
{
    private const string TabPrefix = "_wqtab_";
    private const string LegacyTabsProp = "workiq.tabs";
    private static readonly ConcurrentDictionary<(Guid, int), List<WorkIqTabHeading>> HeadingCache = new();

    /// <summary>The document a file or tab id belongs to, and the caller's rank on it.</summary>
    private async Task<(WorkIqFileDb Doc, int Rank)> DocAsync(long companyId, long userId, Guid id, int need, CancellationToken ct)
    {
        var (f, rank) = await AccessAsync(companyId, userId, id, need, ct);
        if (f.TabOfId != null) (f, rank) = await AccessAsync(companyId, userId, f.TabOfId.Value, need, ct);
        if (f.Kind != "document" || !f.Name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
            throw new WorkIqException(400, "Tabs are for documents.");
        return (f, rank);
    }

    private Task<List<WorkIqFileDb>> TabRowsAsync(Guid docId, CancellationToken ct) =>
        _db.WorkIqFiles.Where(x => x.TabOfId == docId && x.TrashedAt == null).OrderBy(x => x.TabOrder).ThenBy(x => x.CreatedDate).ToListAsync(ct);

    public async Task<List<WorkIqTabDto>> TabsAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (doc, rank) = await DocAsync(companyId, userId, id, Viewer, ct);
        // a document from the first tabs build (tabs as page sections of one file): split it into tab files once
        if (rank >= Editor) await SplitLegacyTabsAsync(doc, userId, ct);
        var rows = new List<WorkIqFileDb> { doc };
        rows.AddRange(await TabRowsAsync(doc.Id, ct));
        var list = new List<WorkIqTabDto>();
        foreach (var r in rows)
            list.Add(new WorkIqTabDto
            {
                Id = r.Id, First = r.Id == doc.Id, Version = r.Version,
                Name = r.TabName ?? (r.Id == doc.Id ? "Tab 1" : Path.GetFileNameWithoutExtension(r.Name)),
                Headings = await HeadingsAsync(r, ct),
            });
        return list;
    }

    private async Task<List<WorkIqTabHeading>> HeadingsAsync(WorkIqFileDb f, CancellationToken ct)
    {
        if (f.StorageKey == null) return new();
        if (HeadingCache.TryGetValue((f.Id, f.Version), out var hit)) return hit;
        var list = new List<WorkIqTabHeading>();
        try
        {
            var (s, _, _) = await OpenAsync(f, ct);
            var ms = new MemoryStream();
            await using (s) await s.CopyToAsync(ms, ct);
            ms.Position = 0;
            using var d = WordprocessingDocument.Open(ms, false);
            foreach (var p in d.MainDocumentPart?.Document?.Body?.Elements<Paragraph>() ?? Enumerable.Empty<Paragraph>())
            {
                var style = p.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";
                var m = Regex.Match(style, @"^Heading([1-3])$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                var text = string.Concat(p.Descendants<Text>().Select(t => t.Text)).Trim();
                if (text.Length > 0) list.Add(new WorkIqTabHeading { Text = text.Length > 120 ? text[..120] : text, Level = int.Parse(m.Groups[1].Value) });
                if (list.Count >= 60) break;
            }
        }
        catch { /* not readable as Word: no headings */ }
        if (HeadingCache.Count > 2000) HeadingCache.Clear();
        HeadingCache[(f.Id, f.Version)] = list;
        return list;
    }

    private static string TabName(string? name, string fallback)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) n = fallback;
        return n.Length > 80 ? n[..80] : n;
    }

    private async Task<WorkIqFileDb> NewTabRowAsync(WorkIqFileDb doc, string name, Stream content, long userId, CancellationToken ct)
    {
        var order = await _db.WorkIqFiles.Where(x => x.TabOfId == doc.Id).Select(x => (int?)x.TabOrder).MaxAsync(ct) ?? 0;
        var row = new WorkIqFileDb
        {
            Id = Guid.NewGuid(), CompanyId = doc.CompanyId, OwnerUserId = doc.OwnerUserId, ParentId = doc.Id, TabOfId = doc.Id,
            Name = CleanName($"{name}.docx"), Kind = "document", ContentType = ContentTypeOf(".docx"), UpdatedBy = userId,
            TabName = name, TabOrder = order + 1,
        };
        _db.WorkIqFiles.Add(row);
        await WriteAsync(row, content, ct, userId);
        return row;
    }

    public async Task<WorkIqTabDto> AddTabAsync(long companyId, long userId, Guid id, string? name, CancellationToken ct)
    {
        var (doc, _) = await DocAsync(companyId, userId, id, Editor, ct);
        var count = 1 + await _db.WorkIqFiles.CountAsync(x => x.TabOfId == doc.Id && x.TrashedAt == null, ct);
        if (count >= 100) throw new WorkIqException(400, "A document can have up to 100 tabs.");
        var tabName = TabName(name, $"Tab {count + 1}");
        await using var blank = WorkIqTemplates.Open(".docx");
        var row = await NewTabRowAsync(doc, tabName, blank, userId, ct);
        doc.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new WorkIqTabDto { Id = row.Id, Name = tabName, Version = row.Version };
    }

    public async Task RenameTabAsync(long companyId, long userId, Guid id, Guid tabId, string? name, CancellationToken ct)
    {
        var (doc, _) = await DocAsync(companyId, userId, id, Editor, ct);
        var row = tabId == doc.Id ? doc : await _db.WorkIqFiles.FirstOrDefaultAsync(x => x.Id == tabId && x.TabOfId == doc.Id, ct)
                  ?? throw new WorkIqException(404, "Tab not found.");
        row.TabName = TabName(name, row.TabName ?? "Tab");
        if (row.Id != doc.Id) row.Name = CleanName($"{row.TabName}.docx");
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The tab goes to the trash with nothing else: it's gone from the document (deleting the document forever
    /// later removes it and its versions).</summary>
    public async Task DeleteTabAsync(long companyId, long userId, Guid id, Guid tabId, CancellationToken ct)
    {
        var (doc, _) = await DocAsync(companyId, userId, id, Editor, ct);
        if (tabId == doc.Id) throw new WorkIqException(400, "The first tab can't be deleted.");
        var row = await _db.WorkIqFiles.FirstOrDefaultAsync(x => x.Id == tabId && x.TabOfId == doc.Id && x.TrashedAt == null, ct)
                  ?? throw new WorkIqException(404, "Tab not found.");
        row.TrashedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Moves a tab (not the first) one place up or down among the others.</summary>
    public async Task MoveTabAsync(long companyId, long userId, Guid id, Guid tabId, int by, CancellationToken ct)
    {
        var (doc, _) = await DocAsync(companyId, userId, id, Editor, ct);
        var rows = await TabRowsAsync(doc.Id, ct);
        var i = rows.FindIndex(x => x.Id == tabId);
        if (i < 0) throw new WorkIqException(404, "Tab not found.");
        var j = i + Math.Sign(by);
        if (j < 0 || j >= rows.Count) return;
        (rows[i], rows[j]) = (rows[j], rows[i]);
        for (var k = 0; k < rows.Count; k++) rows[k].TabOrder = k + 1;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Make a copy: the copy gets copies of the tabs.</summary>
    private async Task CopyTabsAsync(WorkIqFileDb doc, Guid copyId, long userId, CancellationToken ct)
    {
        var rows = await _db.WorkIqFiles.AsNoTracking().Where(x => x.TabOfId == doc.Id && x.TrashedAt == null).OrderBy(x => x.TabOrder).ToListAsync(ct);
        if (rows.Count == 0) return;
        var copy = await _db.WorkIqFiles.FirstAsync(x => x.Id == copyId, ct);
        copy.TabName = doc.TabName;
        foreach (var r in rows)
        {
            var (s, _, _) = await OpenAsync(r, ct);
            await using (s) await NewTabRowAsync(copy, r.TabName ?? Path.GetFileNameWithoutExtension(r.Name), s, userId, ct);
        }
        await _db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ the whole document as one .docx

    /// <summary>All tabs joined into one Word file, each tab starting on a new page with its own page setup.</summary>
    public async Task<(byte[] Bytes, string Name)> CombinedAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (doc, rank) = await DocAsync(companyId, userId, id, Viewer, ct);
        if (rank < Commenter) throw new WorkIqException(403, "Viewers can't download this file.");
        var parts = new List<byte[]> { await BytesAsync(doc, ct) };
        foreach (var r in await TabRowsAsync(doc.Id, ct)) parts.Add(await BytesAsync(r, ct));
        return (parts.Count == 1 ? parts[0] : JoinDocx(parts), doc.Name);
    }

    private async Task<byte[]> BytesAsync(WorkIqFileDb f, CancellationToken ct)
    {
        var (s, _, _) = await OpenAsync(f, ct);
        var ms = new MemoryStream();
        await using (s) await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    internal static byte[] JoinDocx(List<byte[]> docs)
    {
        var outMs = new MemoryStream();
        outMs.Write(docs[0]);
        outMs.Position = 0;
        using (var target = WordprocessingDocument.Open(outMs, true))
        {
            var main = target.MainDocumentPart!;
            var body = main.Document.Body!;
            foreach (var bytes in docs.Skip(1))
            {
                using var srcMs = new MemoryStream(bytes);
                using var src = WordprocessingDocument.Open(srcMs, false);
                var sMain = src.MainDocumentPart!;
                var sBody = sMain.Document.Body!;
                // close the section so far (its page setup) and start the tab on a new page with its own
                var current = body.Elements<SectionProperties>().LastOrDefault();
                var closing = new Paragraph(new ParagraphProperties((current?.CloneNode(true) as SectionProperties) ?? new SectionProperties()));
                if (current != null) body.InsertBefore(closing, current); else body.Append(closing);
                var numMap = ImportNumbering(main, sMain);
                ImportStyles(main, sMain);
                foreach (var el in sBody.ChildElements.Where(e => e is not SectionProperties).ToList())
                {
                    var clone = el.CloneNode(true);
                    Clean(clone, sMain, main, numMap);
                    if (current != null) body.InsertBefore(clone, current); else body.Append(clone);
                }
                var sSect = sBody.Elements<SectionProperties>().LastOrDefault();
                if (sSect != null && current != null)
                {
                    var next = (SectionProperties)sSect.CloneNode(true);
                    next.RemoveAllChildren<HeaderReference>();
                    next.RemoveAllChildren<FooterReference>();
                    // keep the document's headers and footers for the tab's pages
                    foreach (var h in current.Elements<HeaderReference>()) next.PrependChild(h.CloneNode(true));
                    foreach (var f in current.Elements<FooterReference>()) next.PrependChild(f.CloneNode(true));
                    current.Remove();
                    body.Append(next);
                }
            }
            main.Document.Save();
        }
        return outMs.ToArray();
    }

    /// <summary>Re-points what a copied element refers to in its own file: pictures and links move along; comments,
    /// footnotes and other parts that don't come along are dropped; list numbering is renumbered.</summary>
    private static void Clean(OpenXmlElement el, MainDocumentPart from, MainDocumentPart to, Dictionary<int, int> numMap)
    {
        foreach (var x in el.Descendants().Where(d => d is CommentRangeStart or CommentRangeEnd or CommentReference or FootnoteReference or EndnoteReference).ToList())
            (x.Parent is Run r && r.ChildElements.Count == 1 + r.Elements<RunProperties>().Count() ? r : x).Remove();
        foreach (var b in el.Descendants<BookmarkStart>().Where(b => b.Name?.Value?.StartsWith(TabPrefix) == true).ToList()) b.Remove();
        foreach (var n in el.Descendants<NumberingId>())
            if (n.Val?.Value is int v && numMap.TryGetValue(v, out var nv)) n.Val = nv;
        var rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        foreach (var node in new[] { el }.Concat(el.Descendants()))
            foreach (var a in node.GetAttributes().Where(a => a.NamespaceUri == rel).ToList())
            {
                string? newId = null;
                try
                {
                    var part = from.GetPartById(a.Value!);
                    if (part is ImagePart img)
                    {
                        var np = to.AddImagePart(img.ContentType);
                        using var s = img.GetStream();
                        np.FeedData(s);
                        newId = to.GetIdOfPart(np);
                    }
                }
                catch (Exception)
                {
                    var link = from.HyperlinkRelationships.FirstOrDefault(h => h.Id == a.Value);
                    if (link != null) newId = to.AddHyperlinkRelationship(link.Uri, link.IsExternal).Id;
                }
                if (newId != null) node.SetAttribute(new OpenXmlAttribute(a.Prefix, a.LocalName, a.NamespaceUri, newId));
                else node.RemoveAttribute(a.LocalName, a.NamespaceUri);
            }
    }

    private static Dictionary<int, int> ImportNumbering(MainDocumentPart to, MainDocumentPart from)
    {
        var map = new Dictionary<int, int>();
        var sNum = from.NumberingDefinitionsPart?.Numbering;
        if (sNum == null) return map;
        var tPart = to.NumberingDefinitionsPart ?? to.AddNewPart<NumberingDefinitionsPart>();
        tPart.Numbering ??= new Numbering();
        var tNum = tPart.Numbering;
        var nextAbs = (tNum.Elements<AbstractNum>().Select(a => a.AbstractNumberId?.Value ?? 0).DefaultIfEmpty(-1).Max()) + 1;
        var nextNum = (tNum.Elements<NumberingInstance>().Select(n => n.NumberID?.Value ?? 0).DefaultIfEmpty(0).Max()) + 1;
        var absMap = new Dictionary<int, int>();
        foreach (var a in sNum.Elements<AbstractNum>())
        {
            var c = (AbstractNum)a.CloneNode(true);
            absMap[a.AbstractNumberId?.Value ?? 0] = nextAbs;
            c.AbstractNumberId = nextAbs++;
            // abstractNum elements must come before num elements
            var firstNum = tNum.Elements<NumberingInstance>().FirstOrDefault();
            if (firstNum != null) tNum.InsertBefore(c, firstNum); else tNum.Append(c);
        }
        foreach (var n in sNum.Elements<NumberingInstance>())
        {
            var c = (NumberingInstance)n.CloneNode(true);
            map[n.NumberID?.Value ?? 0] = nextNum;
            c.NumberID = nextNum++;
            if (c.AbstractNumId?.Val?.Value is int av && absMap.TryGetValue(av, out var nav)) c.AbstractNumId.Val = nav;
            tNum.Append(c);
        }
        tNum.Save();
        return map;
    }

    private static void ImportStyles(MainDocumentPart to, MainDocumentPart from)
    {
        var sStyles = from.StyleDefinitionsPart?.Styles;
        var tStyles = to.StyleDefinitionsPart?.Styles;
        if (sStyles == null || tStyles == null) return;
        var have = tStyles.Elements<Style>().Select(s => s.StyleId?.Value).Where(x => x != null).ToHashSet();
        foreach (var s in sStyles.Elements<Style>())
            if (s.StyleId?.Value is string id && !have.Contains(id)) tStyles.Append(s.CloneNode(true));
        tStyles.Save();
    }

    // ------------------------------------------------------------------ documents from the first tabs build

    /// <summary>
    /// The first tabs build kept tabs as page sections of one file (bookmark _wqtab_&lt;id&gt; on each later tab's
    /// heading, names in the custom property workiq.tabs). Splits such a file: each later tab becomes its own tab file
    /// (without the heading that only carried its name), and the document keeps the first tab.
    /// </summary>
    private async Task SplitLegacyTabsAsync(WorkIqFileDb doc, long userId, CancellationToken ct)
    {
        if (doc.StorageKey == null) return;
        var bytes = await BytesAsync(doc, ct);
        List<(string Id, string Name)> defs;
        using (var probe = WordprocessingDocument.Open(new MemoryStream(bytes), false))
        {
            var prop = probe.CustomFilePropertiesPart?.Properties?.Elements<DocumentFormat.OpenXml.CustomProperties.CustomDocumentProperty>()
                .FirstOrDefault(p => p.Name?.Value == LegacyTabsProp);
            if (prop == null) return;
            try
            {
                defs = JsonSerializer.Deserialize<List<JsonElement>>(prop.InnerText)!
                    .Select(e => (e.GetProperty("id").GetString() ?? "", e.GetProperty("name").GetString() ?? "")).ToList();
            }
            catch { defs = new(); }
        }
        // where each later tab starts: the top-level body element holding its bookmark
        int StartOf(Body b, string id) =>
            b.ChildElements.ToList().FindIndex(e => e.Descendants<BookmarkStart>().Any(x => x.Name?.Value == TabPrefix + id) ||
                                                     (e is BookmarkStart bs && bs.Name?.Value == TabPrefix + id));
        List<(string Id, string Name, int Start)> tabs;
        using (var probe = WordprocessingDocument.Open(new MemoryStream(bytes), false))
        {
            var b = probe.MainDocumentPart!.Document.Body!;
            tabs = defs.Skip(1).Select(d => (d.Id, d.Name, StartOf(b, d.Id))).Where(t => t.Item3 > 0).OrderBy(t => t.Item3).ToList();
        }

        byte[] Slice(int from, int to, string? dropHeading)
        {
            var ms = new MemoryStream();
            ms.Write(bytes);
            ms.Position = 0;
            using (var d = WordprocessingDocument.Open(ms, true))
            {
                var b = d.MainDocumentPart!.Document.Body!;
                var kids = b.ChildElements.Where(e => e is not SectionProperties).ToList();
                for (var i = 0; i < kids.Count; i++)
                    if (i < from || i >= to) kids[i].Remove();
                var kept = b.ChildElements.Where(e => e is not SectionProperties).ToList();
                // the page break that closed this tab's section belongs to the old layout
                if (kept.LastOrDefault() is Paragraph last) last.ParagraphProperties?.RemoveAllChildren<SectionProperties>();
                if (dropHeading != null && kept.FirstOrDefault() is Paragraph first &&
                    string.Concat(first.Descendants<Text>().Select(t => t.Text)).Trim() == dropHeading.Trim())
                    first.Remove();
                foreach (var bm in b.Descendants<BookmarkStart>().Where(x => x.Name?.Value?.StartsWith(TabPrefix) == true).ToList())
                {
                    var bid = bm.Id?.Value;
                    foreach (var end in b.Descendants<BookmarkEnd>().Where(e => e.Id?.Value == bid).ToList()) end.Remove();
                    bm.Remove();
                }
                if (b.ChildElements.All(e => e is SectionProperties)) b.InsertAt(new Paragraph(), 0);
                var props = d.CustomFilePropertiesPart?.Properties;
                props?.Elements<DocumentFormat.OpenXml.CustomProperties.CustomDocumentProperty>().Where(p => p.Name?.Value == LegacyTabsProp).ToList().ForEach(p => p.Remove());
                props?.Save();
                d.MainDocumentPart.Document.Save();
            }
            return ms.ToArray();
        }

        int total;
        using (var probe = WordprocessingDocument.Open(new MemoryStream(bytes), false))
            total = probe.MainDocumentPart!.Document.Body!.ChildElements.Count(e => e is not SectionProperties);
        for (var i = 0; i < tabs.Count; i++)
        {
            var end = i + 1 < tabs.Count ? tabs[i + 1].Start : total;
            using var part = new MemoryStream(Slice(tabs[i].Start, end, tabs[i].Name));
            await NewTabRowAsync(doc, TabName(tabs[i].Name, $"Tab {i + 2}"), part, userId, ct);
        }
        if (defs.Count > 0 && defs[0].Name is { Length: > 0 } firstName && firstName != "Tab 1") doc.TabName = TabName(firstName, "Tab 1");
        using (var first = new MemoryStream(Slice(0, tabs.Count > 0 ? tabs[0].Start : total, null)))
            await WriteAsync(doc, first, ct, userId, note: "split into tabs");
        await _db.SaveChangesAsync(ct);
    }
}

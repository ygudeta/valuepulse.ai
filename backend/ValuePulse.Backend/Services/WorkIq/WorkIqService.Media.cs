using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>One video or audio file a document points to, as the person asking may see it. Without access only the id and kind are given (no name).</summary>
public sealed class WorkIqDocMedia
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = "video";
    public bool Access { get; set; }
    public string? Name { get; set; }
    /// <summary>The caption saved in the document with the embed (the text after the dash in its link), if any.</summary>
    public string? Caption { get; set; }
}

/// <summary>
/// Media in a document. The document holds a hyperlink to the WorkIQ file (never its bytes), so the embed is stored in the
/// document itself: it survives saving, reloading and a Word round trip, and nothing new needs a database table. Who can
/// play it is decided here, per person, by the same access check as any file.
/// </summary>
public partial class WorkIqService
{
    private static readonly Regex FileLink = new(@"/workiq/file/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})(?![0-9a-fA-F-])", RegexOptions.Compiled);
    private const int MaxDocMedia = 25;

    /// <summary>The WorkIQ files a .docx links to, in the order the links appear in its relationships (no duplicates).</summary>
    public static List<Guid> LinkedFiles(byte[] docx)
    {
        var ids = new List<Guid>();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
            var rels = zip.GetEntry("word/_rels/document.xml.rels");
            if (rels == null) return ids;
            using var s = rels.Open();
            foreach (var r in XDocument.Load(s).Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                if (!((string?)r.Attribute("Type") ?? "").EndsWith("/hyperlink", StringComparison.OrdinalIgnoreCase)) continue;
                var m = FileLink.Match((string?)r.Attribute("Target") ?? "");
                if (m.Success && Guid.TryParse(m.Groups[1].Value, out var g) && !ids.Contains(g)) ids.Add(g);
            }
        }
        catch (Exception) { /* not a readable Word file: it holds no media */ }
        return ids;
    }

    /// <summary>The caption of each linked file: Insert &gt; Video or audio writes the link text as "Watch: name — caption".</summary>
    public static Dictionary<Guid, string> LinkCaptions(byte[] docx, IReadOnlyDictionary<Guid, string>? names = null)
    {
        var caps = new Dictionary<Guid, string>();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
            var rels = zip.GetEntry("word/_rels/document.xml.rels");
            var body = zip.GetEntry("word/document.xml");
            if (rels == null || body == null) return caps;
            var byRid = new Dictionary<string, Guid>();
            using (var rs = rels.Open())
                foreach (var r in XDocument.Load(rs).Descendants().Where(e => e.Name.LocalName == "Relationship"))
                {
                    var m = FileLink.Match((string?)r.Attribute("Target") ?? "");
                    if (m.Success && Guid.TryParse(m.Groups[1].Value, out var g) && (string?)r.Attribute("Id") is { } rid) byRid[rid] = g;
                }
            using var bs = body.Open();
            foreach (var h in XDocument.Load(bs).Descendants().Where(e => e.Name.LocalName == "hyperlink"))
            {
                var rid = h.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
                if (rid == null || !byRid.TryGetValue(rid, out var id) || caps.ContainsKey(id)) continue;
                var text = string.Concat(h.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
                // a file name may itself hold a dash: the caption starts after the name
                var at = names != null && names.TryGetValue(id, out var n) ? text.IndexOf(n, StringComparison.Ordinal) : -1;
                var dash = text.IndexOf(" — ", at < 0 ? 0 : at + names![id].Length, StringComparison.Ordinal);
                if (dash >= 0 && text[(dash + 3)..].Trim() is { Length: > 0 } c) caps[id] = c.Length > 300 ? c[..300] : c;
            }
        }
        catch (Exception) { /* no captions */ }
        return caps;
    }

    /// <summary>"video", "audio" or null by file name (pictures are not players).</summary>
    public static string? PlayerKind(string name)
    {
        var t = ContentTypeOf(name);
        return t.StartsWith("video/") ? "video" : t.StartsWith("audio/") ? "audio" : null;
    }

    /// <summary>
    /// The videos and audio files the document links to. A person without access to one gets only a placeholder entry
    /// (id and kind, no name), and the bytes stay behind the file's own access check.
    /// </summary>
    public async Task<List<WorkIqDocMedia>> MediaInDocumentAsync(long companyId, long userId, Guid docId, CancellationToken ct)
    {
        var (s, name, _) = await ReadAsync(companyId, userId, docId, ct, markOpened: false); // the document's own access check
        var list = new List<WorkIqDocMedia>();
        if (!name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)) { s.Dispose(); return list; }
        using var ms = new MemoryStream();
        await using (s) await s.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        var ids = LinkedFiles(bytes);
        var files = await _db.WorkIqFiles.AsNoTracking().Where(x => ids.Contains(x.Id) && x.CompanyId == companyId && x.Kind != "folder").ToDictionaryAsync(x => x.Id, ct);
        var captions = LinkCaptions(bytes, files.ToDictionary(x => x.Key, x => x.Value.Name));
        // a link to a document, a picture or a missing file is not an embed, and does not count towards the limit
        foreach (var id in ids.Where(i => files.TryGetValue(i, out var x) && PlayerKind(x.Name) != null).Take(MaxDocMedia))
        {
            var f = files[id];
            var kind = PlayerKind(f.Name)!;
            var ok = await RankOnAsync(companyId, userId, f, ct) > 0 && (f.OwnerUserId == userId || !await InTrashAsync(f, ct)); // the same rule as AccessAsync
            list.Add(new WorkIqDocMedia { Id = id, Kind = kind, Access = ok, Name = ok ? f.Name : null, Caption = ok && captions.TryGetValue(id, out var cap) ? cap : null });
        }
        return list;
    }
}

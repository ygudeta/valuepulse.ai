using System.Text.RegularExpressions;
using ValuePulse.Backend.Connectors.VectorDB;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>
/// Which documents a Deep research step quotes. The app's own saved research reports are never a source (they would quote
/// earlier answers back as evidence and crowd out the person's documents); a document the step names comes first; the
/// rest is the best passages of several different files, not many passages of one. Every passage keeps where it came from
/// (file or wiki page), so the per-passage access check can decide on it.
/// </summary>
public static class DeepResearchDocuments
{
    /// <summary>The Word "Category" property a saved Deep research report carries, and the index payload it becomes.</summary>
    public const string ReportCategory = "PulseIQ deep research report";
    public const string GeneratedPayloadKey = "workiq_generated";
    public const string GeneratedReport = "deep-research-report";
    /// <summary>Where the app saves research reports in the person's My files: PulseIQ / Research.</summary>
    public static readonly string[] ReportFolder = { "PulseIQ", "Research" };

    public const int MaxFiles = 5;
    public const int PassagesPerFile = 3;

    /// <summary>Marks a saved report's .docx (Category property) so the indexer can tell it apart from the person's own files.</summary>
    public static byte[] MarkAsReport(byte[] docx)
    {
        using var ms = new MemoryStream();
        ms.Write(docx, 0, docx.Length);
        ms.Position = 0;
        using (var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(ms, true))
            doc.PackageProperties.Category = ReportCategory;
        return ms.ToArray();
    }

    /// <summary>Is this .docx a saved Deep research report? (Any other file, or one that can't be read: no.)</summary>
    public static bool IsReportFile(string name, Stream content)
    {
        if (!name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(content, false);
            return doc.PackageProperties.Category == ReportCategory;
        }
        catch { return false; }
    }

    /// <summary>The index marks a saved report with <see cref="GeneratedPayloadKey"/> (see WorkIqIndexer).</summary>
    public static bool IsMarkedReport(UniversalSearchDocument d) =>
        d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue(GeneratedPayloadKey, out var v) && v?.ToString() == GeneratedReport;

    private static readonly Regex FileRoute = new(@"^/workiq/file/([0-9a-fA-F-]{32,36})(?:[/?#]|$)", RegexOptions.Compiled);
    private static readonly Regex FileDocId = new(@"^WorkIqFile/([0-9a-fA-F]{32})/", RegexOptions.Compiled);
    private static readonly Regex WikiRoute = new(@"^/workiq/wiki/page/(\d+)(?:[/?#]|$)", RegexOptions.Compiled);

    /// <summary>The WorkIQ file a search hit came from: its payload, else its route or index id (both written by the indexer).</summary>
    public static Guid? FileIdOf(UniversalSearchDocument d)
    {
        if (d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("workiq_file_id", out var f) && Guid.TryParse(f?.ToString(), out var g)) return g;
        var m = FileRoute.Match(d.Route ?? "");
        if (m.Success && Guid.TryParse(m.Groups[1].Value, out g)) return g;
        m = FileDocId.Match(d.Id ?? "");
        if (m.Success && Guid.TryParse(m.Groups[1].Value, out g)) return g;
        return null;
    }

    public static long? WikiPageIdOf(UniversalSearchDocument d)
    {
        if (d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("wiki_page_id", out var w) && long.TryParse(w?.ToString(), out var id)) return id;
        var m = WikiRoute.Match(d.Route ?? "");
        return m.Success && long.TryParse(m.Groups[1].Value, out id) ? id : null;
    }

    /// <summary>"file:{guid}" or "wiki:{id}" (what the access check reads), or null when the hit's origin is unknown.</summary>
    public static string? Origin(UniversalSearchDocument d) =>
        FileIdOf(d) is Guid f ? $"file:{f}" : WikiPageIdOf(d) is long w ? $"wiki:{w}" : null;

    /// <summary>
    /// Does the text name this file? Its full name, or its name without the extension (at least 4 characters), as words.
    /// </summary>
    public static bool Names(string? text, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(fileName)) return false;
        static string Norm(string s) => Regex.Replace(s.ToLowerInvariant().Replace('_', ' ').Replace('-', ' '), @"\s+", " ").Trim();
        var t = " " + Norm(Regex.Replace(text, @"[""'“”‘’`]", " ")) + " ";
        var full = Norm(fileName);
        var stem = Norm(Path.GetFileNameWithoutExtension(fileName));
        bool Has(string n) => n.Length >= 4 && Regex.IsMatch(t, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(n)}(?![\p{{L}}\p{{N}}])");
        return Has(full) || Has(stem);
    }

    /// <summary>
    /// The passages a documents step quotes, from search hits in relevance order. Hits of saved reports (marked in the index,
    /// or one of <paramref name="reportFiles"/>) and hits whose file or page is unknown are left out. One passage per file
    /// or page (its best <see cref="PassagesPerFile"/> chunks joined), named files first, then the most relevant, at most
    /// <paramref name="maxFiles"/> different files. The passage carries the document's name and its origin.
    /// </summary>
    public static List<ResearchPassage> Pick(IEnumerable<UniversalSearchDocument> hits, string question, ISet<Guid> reportFiles, int maxFiles = MaxFiles)
    {
        var groups = new List<(string Origin, List<UniversalSearchDocument> Docs)>();
        foreach (var d in hits)
        {
            if (IsMarkedReport(d)) continue;
            if (FileIdOf(d) is Guid f && reportFiles.Contains(f)) continue;
            var origin = Origin(d);
            if (origin == null) continue; // nothing to check access against: it can never be quoted
            var g = groups.FindIndex(x => x.Origin == origin);
            if (g < 0) groups.Add((origin, new List<UniversalSearchDocument> { d }));
            else if (groups[g].Docs.Count < PassagesPerFile) groups[g].Docs.Add(d);
        }
        static string TextOf(UniversalSearchDocument d) =>
            d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("text", out var t) && !string.IsNullOrWhiteSpace(t?.ToString()) ? t!.ToString()! : d.Description ?? "";
        return groups
            .Select((g, i) => (g, i, named: Names(question, g.Docs[0].Name)))
            .OrderByDescending(x => x.named).ThenBy(x => x.i)
            .Select(x => new ResearchPassage
            {
                Kind = "document",
                Name = string.IsNullOrWhiteSpace(x.g.Docs[0].Name) ? "Document" : x.g.Docs[0].Name,
                Text = DeepResearchSources.Clip(string.Join(" … ", x.g.Docs.Select(TextOf).Where(s => !string.IsNullOrWhiteSpace(s)))),
                Link = x.g.Docs[0].Route,
                SourceId = x.g.Origin,
            })
            .Where(p => p.Text.Length > 0)
            .Take(maxFiles)
            .ToList();
    }
}

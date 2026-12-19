using ValuePulse.Backend.Models.API.Search;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>A passage a step found, quoted as data: a document, a meeting or a web page.</summary>
public sealed class ResearchPassage
{
    public string Id { get; set; } = "";
    /// <summary>document | meeting | web</summary>
    public string Kind { get; set; } = "document";
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public string? Link { get; set; }
}

/// <summary>
/// The non-data steps of a research run. What they find is quoted material: it is returned as passages for the report
/// and never changes the plan. A web step sends only the step's own wording (see DeepResearchRules.WebQuery).
/// </summary>
public static class DeepResearchSources
{
    public const int MaxPassageChars = 700;

    public static string Clip(string? text, int max = MaxPassageChars)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(text ?? "", @"\s+", " ").Trim();
        return t.Length <= max ? t : t[..max].TrimEnd() + "…";
    }

    /// <summary>A step over the person's documents and meetings. The searches are access-filtered by the callers.</summary>
    public static async Task<List<ResearchPassage>> FilesAsync(ResearchStep step, int number,
        Func<string, Task<List<ResearchPassage>>> documents, Func<IReadOnlyList<string>, Task<List<ResearchPassage>>> meetings)
    {
        var query = step.Question;
        var words = System.Text.RegularExpressions.Regex.Matches(query, @"[\p{L}\p{N}]{5,}")
            .Select(m => m.Value.ToLowerInvariant()).Distinct().Take(4).ToList();
        var found = new List<ResearchPassage>();
        found.AddRange(await documents(query));
        if (words.Count > 0) found.AddRange(await meetings(words));
        var k = 0;
        foreach (var p in found) p.Id = $"S{number}.{++k}";
        return found.Take(8).ToList();
    }

    /// <summary>A web step: the query is recorded in the plan's outbound list, then sent as it is.</summary>
    public static async Task<List<ResearchPassage>> WebAsync(ResearchPlanState state, ResearchStep step, int number,
        Func<string, Task<List<SourceReference>>> search)
    {
        var query = DeepResearchRules.WebQuery(step);
        step.Query = query;
        lock (state.Gate) state.OutboundQueries.Add(query);
        var hits = await search(query);
        var k = 0;
        return hits.Where(h => !string.IsNullOrWhiteSpace(h.Snippet) || !string.IsNullOrWhiteSpace(h.Title)).Take(6).Select(h => new ResearchPassage
        {
            Id = $"S{number}.{++k}",
            Kind = "web",
            Name = string.IsNullOrWhiteSpace(h.Title) ? h.Url : h.Title,
            Text = Clip(h.Snippet),
            Link = h.Url,
        }).ToList();
    }
}

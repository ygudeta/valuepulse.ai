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
    /// <summary>What the passage came from, for the access check: "file:{guid}", "wiki:{id}" or "meeting:{guid}" (never shown).</summary>
    public string? SourceId { get; set; }
}

/// <summary>
/// Every document and meeting passage a step found is checked again, one by one, with the same rule the app applies when
/// this person opens that file, wiki page or recording. A passage whose origin is unknown is dropped (fail closed).
/// </summary>
public static class DeepResearchPassageAccess
{
    /// <summary>
    /// May this person see this passage? Documents: WorkIQ access for the role, then the file (or wiki page) must be one they
    /// can open. Meetings: CollabIQ access for the role, then the recording must be one they can open (their own, the
    /// company's, or of a meeting they organised or were invited to). Web passages are public pages.
    /// </summary>
    public static async Task<bool> CanSeeAsync(ResearchPassage p, System.Security.Claims.ClaimsPrincipal? user,
        Func<Guid, Task<bool>> file, Func<long, Task<bool>> wikiPage, Func<Guid, Task<bool>> recording)
    {
        if (p.Kind == "web") return true;
        var (kind, id) = Split(p.SourceId);
        // the same role gates as the WorkIQ and CollabIQ pages (a person without the module sees none of its content)
        if (p.Kind == "document")
        {
            if (user != null && !ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(user, "workiq", "workiqAccess")) return false;
            if (kind == "file" && Guid.TryParse(id, out var f)) return await file(f);
            if (kind == "wiki" && long.TryParse(id, out var w)) return await wikiPage(w);
            return false;
        }
        if (p.Kind == "meeting")
        {
            if (user != null && !ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(user, "collabiq", "collabAccess")) return false;
            return kind == "meeting" && Guid.TryParse(id, out var r) && await recording(r);
        }
        return false;
    }

    private static (string Kind, string Id) Split(string? sourceId)
    {
        var i = (sourceId ?? "").IndexOf(':');
        return i <= 0 ? ("", "") : (sourceId![..i], sourceId[(i + 1)..]);
    }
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

    /// <summary>
    /// A step over the person's documents and meetings. The searches are access-filtered by the callers, and every passage is
    /// then checked once more on its own by <paramref name="canSee"/> (the rule the app uses to open it): only passages that
    /// pass reach the step's results, the report and its citations.
    /// </summary>
    public static async Task<List<ResearchPassage>> FilesAsync(ResearchStep step, int number,
        Func<string, Task<List<ResearchPassage>>> documents, Func<IReadOnlyList<string>, Task<List<ResearchPassage>>> meetings,
        Func<ResearchPassage, Task<bool>> canSee, CancellationToken ct = default)
    {
        var query = step.Question;
        var words = System.Text.RegularExpressions.Regex.Matches(query, @"[\p{L}\p{N}]{5,}")
            .Select(m => m.Value.ToLowerInvariant()).Distinct().Take(4).ToList();
        var found = new List<ResearchPassage>();
        found.AddRange(await documents(query));
        ct.ThrowIfCancellationRequested();
        if (words.Count > 0) found.AddRange(await meetings(words));
        var allowed = new List<ResearchPassage>();
        foreach (var p in found)
        {
            ct.ThrowIfCancellationRequested();
            if (await canSee(p)) allowed.Add(p);
        }
        var k = 0;
        foreach (var p in allowed) p.Id = $"S{number}.{++k}";
        return allowed.Take(8).ToList();
    }

    /// <summary>A web step: the query is recorded in the plan's outbound list, then sent as it is.</summary>
    public static async Task<List<ResearchPassage>> WebAsync(ResearchPlanState state, ResearchStep step, int number,
        Func<string, Task<List<SourceReference>>> search, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var query = DeepResearchRules.WebQuery(step);
        step.Query = query;
        lock (state.Gate) state.OutboundQueries.Add(query);
        var hits = await search(query);
        ct.ThrowIfCancellationRequested();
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

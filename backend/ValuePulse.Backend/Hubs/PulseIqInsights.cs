using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>One saved answer of a data product, with the question before it (read from the saved threads).</summary>
public sealed class InsightRow
{
    [JsonPropertyName("thread")] public string Thread { get; set; } = "";
    /// <summary>The person reading the insights may open this thread (they own it, it was shared with them, or an active link).</summary>
    [JsonPropertyName("canOpen")] public bool CanOpen { get; set; }
    [JsonPropertyName("question")] public string? Question { get; set; }
    [JsonPropertyName("at")] public DateTime At { get; set; }
    [JsonPropertyName("answerId")] public string? AnswerId { get; set; }
    [JsonPropertyName("quality")] public string? Quality { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
}

public sealed record InsightLink(string ThreadId, string? AnswerId);

public sealed record TopQuestion(string Question, int Count, int Previous, string Trend, InsightLink? Link);
public sealed record AttentionItem(string Question, string Reason, int Count, InsightLink? Link);
public sealed record FeedbackItem(string Key, string Question, string? Comment, string Status, DateTime CreatedAt, InsightLink? Link);
public sealed record GlossaryGap(string Term, int Count, string Example);
public sealed record TrendPoint(string Date, int Questions, int Problems);
public sealed record InsightTotals(int Questions, int NoData, int LowConfidence, int ThumbsDown);

public sealed record AnswerInsights(
    int Days, DateTime From, DateTime To, InsightTotals Totals,
    List<TopQuestion> TopQuestions, List<AttentionItem> NeedsAttention, List<FeedbackItem> Feedback,
    List<GlossaryGap> GlossaryGaps, List<TrendPoint> Trend);

/// <summary>How a saved answer is classed for the owners' Insights view.</summary>
public static class AnswerQuality
{
    public const string Ok = "ok", NoData = "no_data", LowConfidence = "low_confidence";
    public const string EmptyResult = "empty_result", LowConfidenceReason = "low_confidence";

    /// <summary>The answer's own figures say no rows came back, or the router was unsure what was asked.</summary>
    public static (string Quality, string? Reason) Classify(AnswerBasis? basis, double intentConfidence, IEnumerable<FormatCompoundBaseDto>? chunks = null)
    {
        if (basis != null && (basis.Figures?.Rows == 0 || basis.Shown == 0)) return (NoData, EmptyResult);
        if (OnlyEmptyTables(chunks)) return (NoData, EmptyResult);
        if (intentConfidence > 0 && intentConfidence < 0.5) return (LowConfidence, LowConfidenceReason);
        return (Ok, null);
    }

    /// <summary>The answer shows a result table and every table in it is empty (looking inside tabs and evidence too).</summary>
    public static bool OnlyEmptyTables(IEnumerable<FormatCompoundBaseDto>? chunks)
    {
        int empty = 0, filled = 0;
        void Walk(IEnumerable<FormatCompoundBaseDto>? list)
        {
            foreach (var c in list ?? Enumerable.Empty<FormatCompoundBaseDto>())
            {
                if (c is FormatTableDto t) { if ((t.Data?.Rows?.Count ?? 0) == 0) empty++; else filled++; }
                else if (c is FormatTabsDto tabs) Walk(tabs.Data);
                else if (c is FormatEvidenceDto ev) Walk(ev.Data);
            }
        }
        Walk(chunks);
        return empty > 0 && filled == 0;
    }
}

/// <summary>Turns saved answers, feedback and the glossary into the Insights numbers. Pure: no database, so it is tested directly.</summary>
public static class AnswerInsightsBuilder
{
    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "a","an","the","of","in","on","at","by","for","to","from","with","and","or","is","are","was","were","be","been","do","does","did",
        "what","which","who","whom","whose","how","when","where","why","show","list","give","find","tell","me","my","our","us","we","you",
        "please","can","could","would","should","will","there","that","this","these","those","than","then","all","any","each","per","into",
        "many","much","most","least","more","less","top","bottom","best","worst","highest","lowest","total","average","count","number",
        "above","below","greater","fewer","larger","smaller","higher","lower","after","before","during","since","until","whose",
        "have","has","had","with","without","about","over","under","between","across","last","next","year","month","week","day","days",
        "data","rows","between","compare","versus","vs","also","just","only","some","other","their","them","they","its","it","not","no",
    };

    private static readonly Regex Mention = new(@"^@.+?\s(?=(What|Which|Who|Whom|Whose|How|List|Show|Give|Find|Count|Name|When|Where|Why|Is|Are|Was|Were|Do|Does|Did|Can|Calculate|Provide|State|Identify|Please|Among|In|For|Of|On|Tell|Explain)\b)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Word = new(@"[\p{L}][\p{L}\p{N}'-]*", RegexOptions.Compiled);

    /// <summary>The question as a person typed it, without markup or a leading product mention.</summary>
    public static string CleanQuestion(string? raw)
    {
        var s = Regex.Replace(Tags.Replace(raw ?? "", " "), @"\s+", " ").Trim();
        var m = Mention.Match(s);
        if (m.Success && s.Length > m.Length) s = s[m.Length..];
        return s.Length > 300 ? s[..300] : s;
    }

    /// <summary>Near-identical wording counts as one question: the same words, in any order, ignoring filler words and case.</summary>
    public static string GroupKey(string question) =>
        string.Join(' ', Word.Matches(question.ToLowerInvariant()).Select(x => Singular(x.Value)).Where(w => !Stop.Contains(w)).Distinct().OrderBy(w => w, StringComparer.Ordinal));

    /// <summary>A stem for matching only (never shown): "movie" and "movies" both give "movy".</summary>
    private static string Singular(string w) =>
        w.Length > 4 && w.EndsWith("ies") ? w[..^3] + "y" :
        w.Length > 3 && w.EndsWith("ie") ? w[..^2] + "y" :
        w.Length > 4 && w.EndsWith("es") && (w.EndsWith("ses") || w.EndsWith("xes") || w.EndsWith("oes") || w.EndsWith("ches") || w.EndsWith("shes")) ? w[..^2] :
        w.Length > 3 && w.EndsWith("s") && !w.EndsWith("ss") ? w[..^1] : w;

    public static string Trend(int current, int previous) =>
        previous == 0 ? "new" : current > previous ? "up" : current < previous ? "down" : "steady";

    public static AnswerInsights Build(
        IReadOnlyList<InsightRow> rows, IReadOnlyList<AnswerFeedbackDoc> feedback, IReadOnlySet<string> openableThreads,
        string? glossary, string? productName, int days, DateTime now)
    {
        var from = now.AddDays(-days);
        var priorFrom = from.AddDays(-days);
        var cur = rows.Where(r => r.At >= from && r.At <= now && !string.IsNullOrWhiteSpace(CleanQuestion(r.Question))).ToList();
        var prior = rows.Where(r => r.At >= priorFrom && r.At < from && !string.IsNullOrWhiteSpace(CleanQuestion(r.Question))).ToList();
        var priorCounts = prior.GroupBy(r => GroupKey(CleanQuestion(r.Question))).ToDictionary(g => g.Key, g => g.Count());

        // a link only for a thread the reader may open: nothing else about it (owner, thread id) leaves the server
        static InsightLink? LinkOf(IEnumerable<InsightRow> g)
        {
            var open = g.Where(r => r.CanOpen).OrderByDescending(r => r.At).FirstOrDefault();
            return open == null ? null : new InsightLink(open.Thread, open.AnswerId);
        }

        var top = cur.GroupBy(r => GroupKey(CleanQuestion(r.Question)))
            .Where(g => g.Key.Length > 0)
            .Select(g =>
            {
                var shown = g.GroupBy(r => CleanQuestion(r.Question)).OrderByDescending(x => x.Count()).ThenByDescending(x => x.Max(r => r.At)).First().Key;
                var prev = priorCounts.GetValueOrDefault(g.Key);
                return new TopQuestion(shown, g.Count(), prev, Trend(g.Count(), prev), LinkOf(g));
            })
            .OrderByDescending(t => t.Count).ThenBy(t => t.Question, StringComparer.OrdinalIgnoreCase).Take(20).ToList();

        var attention = cur.Where(r => r.Quality is AnswerQuality.NoData or AnswerQuality.LowConfidence)
            .GroupBy(r => (Key: GroupKey(CleanQuestion(r.Question)), Reason: r.Reason ?? r.Quality!))
            .Select(g => new AttentionItem(
                g.GroupBy(r => CleanQuestion(r.Question)).OrderByDescending(x => x.Count()).First().Key, g.Key.Reason, g.Count(), LinkOf(g)))
            .OrderByDescending(a => a.Count).ThenBy(a => a.Question, StringComparer.OrdinalIgnoreCase).Take(30).ToList();

        var down = feedback.Where(f => f.Rating == "down" && f.CreatedAt >= from && f.CreatedAt <= now)
            .OrderByDescending(f => f.CreatedAt)
            .Select(f => new FeedbackItem(f.Key ?? "", f.Question, f.Comment, f.Status, f.CreatedAt,
                !string.IsNullOrEmpty(f.ThreadId) && openableThreads.Contains(f.ThreadId) ? new InsightLink(f.ThreadId, f.AnswerId) : null))
            .Take(50).ToList();

        return new AnswerInsights(
            days, from, now,
            new InsightTotals(cur.Count, cur.Count(r => r.Quality == AnswerQuality.NoData), cur.Count(r => r.Quality == AnswerQuality.LowConfidence), down.Count),
            top, attention, down, GlossaryGaps(cur, glossary, productName), TrendPoints(cur, from, now, days));
    }

    /// <summary>Words people use in questions that the glossary never mentions (it is a markdown text, matched on whole words, case-insensitive).</summary>
    public static List<GlossaryGap> GlossaryGaps(IReadOnlyList<InsightRow> cur, string? glossary, string? productName)
    {
        var known = new HashSet<string>(Word.Matches((glossary ?? "").ToLowerInvariant()).Select(m => Singular(m.Value)));
        foreach (Match m in Word.Matches((productName ?? "").ToLowerInvariant())) known.Add(Singular(m.Value));
        // keyed by the matching stem; the words as typed are kept, because that is what people see and add
        var terms = new Dictionary<string, (int Count, string Example, List<string> Typed)>();
        foreach (var r in cur)
        {
            var q = CleanQuestion(r.Question);
            var words = Word.Matches(q.ToLowerInvariant()).Select(m => (Typed: m.Value, Stem: Singular(m.Value)))
                .Where(w => w.Stem.Length >= 4 && !Stop.Contains(w.Stem) && !Stop.Contains(w.Typed) && !known.Contains(w.Stem));
            foreach (var g in words.GroupBy(w => w.Stem))
            {
                if (!terms.TryGetValue(g.Key, out var e)) e = (0, q, new List<string>());
                e.Typed.AddRange(g.Select(w => w.Typed));
                terms[g.Key] = (e.Count + 1, e.Example, e.Typed);
            }
        }
        return terms.OrderByDescending(t => t.Value.Count).ThenBy(t => t.Key, StringComparer.Ordinal).Take(20)
            .Select(t => new GlossaryGap(
                t.Value.Typed.GroupBy(w => w).OrderByDescending(g => g.Count()).First().Key, t.Value.Count, t.Value.Example))
            .ToList();
    }

    private static List<TrendPoint> TrendPoints(IReadOnlyList<InsightRow> cur, DateTime from, DateTime to, int days)
    {
        var step = days > 30 ? 7 : 1;
        var points = new List<TrendPoint>();
        for (var start = from.Date; start <= to.Date; start = start.AddDays(step))
        {
            var end = start.AddDays(step);
            var inside = cur.Where(r => r.At >= start && r.At < end).ToList();
            points.Add(new TrendPoint(start.ToString("yyyy-MM-dd"), inside.Count, inside.Count(r => r.Quality is AnswerQuality.NoData or AnswerQuality.LowConfidence)));
        }
        return points;
    }
}

/// <summary>Reads what the Insights view needs from Arango (saved threads, feedback) and builds it for one product.</summary>
public class PulseIqInsightsService
{
    private readonly ArangoGraphService _graph;
    private readonly PulseIqFeedbackService _feedback;

    public PulseIqInsightsService(ArangoGraphService graph, PulseIqFeedbackService feedback)
    {
        _graph = graph;
        _feedback = feedback;
    }

    public static int ClampDays(int days) => days <= 7 ? 7 : days <= 30 ? 30 : 90;

    /// <summary>The thread filter the reader may open (they own it, it was shared with them, or an active link); one definition for both queries.</summary>
    public const string CanOpenAql = "(t.ownerId == @me OR @me IN (t.sharedWith || []) OR (t.linkShared == true AND (t.linkExpires == null OR DATE_TIMESTAMP(t.linkExpires) > DATE_NOW())))";

    /// <summary>Of these thread keys, the ones in this company that the reader may open.</summary>
    public async Task<HashSet<string>> OpenableAsync(IReadOnlyList<string> keys, long companyId, long viewerId)
    {
        if (keys.Count == 0) return new HashSet<string>();
        var open = await _graph.QueryAsync<string>(
            "FOR t IN Threads FILTER t._key IN @keys AND t.companyId == @company AND " + CanOpenAql + " RETURN t._key",
            new Dictionary<string, object> { { "keys", keys.ToList() }, { "company", companyId }, { "me", viewerId } });
        return open.ToHashSet();
    }

    public virtual async Task<AnswerInsights> GetAsync(long companyId, long productId, long viewerId, int days, string? glossary, string? productName)
    {
        days = ClampDays(days);
        var now = DateTime.UtcNow;
        // twice the period: the earlier half gives each question's trend
        var rows = await RowsAsync(companyId, productId, viewerId, now.AddDays(-2 * days));
        var feedback = await _feedback.ListFeedbackAsync(companyId, productId, "down", 200);
        var openable = await OpenableAsync(feedback.Where(f => !string.IsNullOrEmpty(f.ThreadId)).Select(f => f.ThreadId!).Distinct().ToList(), companyId, viewerId);
        return AnswerInsightsBuilder.Build(rows, feedback, openable, glossary, productName, days, now);
    }

    public async Task<List<InsightRow>> RowsAsync(long companyId, long productId, long viewerId, DateTime since) =>
        await _graph.QueryAsync<InsightRow>(
            @"FOR t IN Threads
                FILTER t.companyId == @company AND t.conversations != null AND LENGTH(t.conversations) > 1
                LET convs = t.conversations
                FOR i IN 1..LENGTH(convs)-1
                    LET r = convs[i]
                    FILTER r.type == 'response' AND r.productId == @product
                    LET p = convs[i-1]
                    FILTER p.type == 'prompt'
                    LET at = r.created != null ? r.created : (t.updated != null ? t.updated : t.created)
                    FILTER DATE_TIMESTAMP(at) >= DATE_TIMESTAMP(@since)
                    LET canOpen = " + CanOpenAql + @"
                    RETURN { thread: t._key, canOpen: canOpen, question: (p.html != null ? p.html : p.chunks[0].data), at: at, answerId: r.id, quality: r.quality, reason: r.qualityReason }",
            new Dictionary<string, object> { { "company", companyId }, { "product", productId }, { "me", viewerId }, { "since", since.ToString("o") } });
}

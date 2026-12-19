using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Hubs;

public enum VerifiedMatchKind { None, Verified, Near }

public sealed record VerifiedMatch(VerifiedMatchKind Kind, int Index);

/// <summary>
/// Pure, conservative matching of an asked question against verified questions. A question is Verified only when it is
/// the verified question or one of its listed phrasings after normalising case, punctuation and filler words, so any
/// extra filter, period, grouping, metric or entity (extra words) means no badge. A question that means the same once
/// synonyms are spelled out (and adds no filter, period or grouping) is only a Near match: offered, never treated as verified.
/// </summary>
public static class VerifiedAnswerMatcher
{
    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "the", "a", "an", "of", "is", "are", "was", "were", "have", "has", "do", "does", "did", "which", "what", "who", "whom",
        "show", "me", "give", "list", "tell", "please", "can", "you", "i", "we", "data", "dataset", "there", "all", "our",
    };

    /// <summary>Words that add a filter, period or grouping: a question carrying one the entry lacks is never offered as near.</summary>
    private static readonly HashSet<string> Qualifier = new(StringComparer.Ordinal)
    {
        "from", "with", "without", "by", "per", "last", "this", "next", "since", "during", "between", "before", "after", "where",
        "only", "excluding", "except", "each", "group", "grouped", "breakdown", "year", "years", "month", "months", "week", "weeks",
        "quarter", "day", "days", "today", "yesterday", "ytd", "january", "february", "march", "april", "may", "june", "july",
        "august", "september", "october", "november", "december", "not", "no", "who", "whose", "named", "than", "over", "under",
    };

    private static readonly Dictionary<string, string[]> Synonyms = new(StringComparer.Ordinal)
    {
        { "strongest", new[] { "highest", "strength" } }, { "weakest", new[] { "lowest", "strength" } },
        { "fastest", new[] { "highest", "speed" } }, { "slowest", new[] { "lowest", "speed" } },
        { "biggest", new[] { "highest" } }, { "largest", new[] { "highest" } }, { "greatest", new[] { "highest" } },
        { "smallest", new[] { "lowest" } }, { "top", new[] { "highest" } }, { "best", new[] { "highest" } },
        { "bottom", new[] { "lowest" } }, { "worst", new[] { "lowest" } },
    };

    private static readonly Regex NotWord = new(@"[^\p{L}\p{N}\s]", RegexOptions.Compiled);

    /// <summary>Lower case, no punctuation, filler words removed, a trailing plural "s" only on the last letters kept as written.</summary>
    public static List<string> Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<string>();
        var t = NotWord.Replace(text.ToLowerInvariant(), " ");
        return t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => !Stop.Contains(w)).ToList();
    }

    private static List<string> Canonical(List<string> tokens)
    {
        var o = new List<string>();
        foreach (var w in tokens)
        {
            if (w == "by" || w == "in") continue; // "top x by y" and "x in the data" say nothing about filters
            if (Synonyms.TryGetValue(w, out var s)) o.AddRange(s); else o.Add(w);
        }
        return o;
    }

    /// <param name="candidates">Per verified entry: its question followed by its phrasings.</param>
    public static VerifiedMatch Match(string? asked, IReadOnlyList<IReadOnlyList<string>> candidates)
    {
        var a = Normalize(asked);
        if (a.Count == 0) return new VerifiedMatch(VerifiedMatchKind.None, -1);
        for (var i = 0; i < candidates.Count; i++)
            foreach (var c in candidates[i])
                if (a.SequenceEqual(Normalize(c))) return new VerifiedMatch(VerifiedMatchKind.Verified, i);

        var ca = Canonical(a).ToHashSet();
        var best = (Index: -1, Score: 0.0);
        for (var i = 0; i < candidates.Count; i++)
            foreach (var c in candidates[i])
            {
                var cc = Canonical(Normalize(c)).ToHashSet();
                if (cc.Count == 0) continue;
                // an extra filter, period or grouping word the entry does not have: not a near match
                if (ca.Any(w => !cc.Contains(w) && (Qualifier.Contains(w) || w.All(char.IsDigit)))) continue;
                var score = (double)ca.Intersect(cc).Count() / ca.Union(cc).Count();
                if (score > best.Score) best = (i, score);
            }
        return best.Score >= 0.99 ? new VerifiedMatch(VerifiedMatchKind.Near, best.Index) : new VerifiedMatch(VerifiedMatchKind.None, -1);
    }

    /// <summary>The words that make up the structure of a question, kept on the entry for the product page.</summary>
    public static string Fingerprint(string? question) => string.Join(" ", Canonical(Normalize(question)).Distinct().OrderBy(x => x, StringComparer.Ordinal));
}

using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Follow-up handling for the SQL engine: "and by month" after "How many flights were cancelled?" must keep the
    /// cancelled filter. Pure text helpers (no model calls) so they can be tested on their own.
    /// </summary>
    public static class FollowUpContext
    {
        // a short question that starts like a follow-up
        private static readonly Regex Lead = new(@"^\s*(and|also|then|now|but|what about|how about|same|by)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // words that name a new measure: the user is asking for something else, not narrowing the last question
        private static readonly Regex NewMeasure = new(
            @"\b(total|all|count|counts|number|how many|sum|average|avg|mean|median|max|maximum|min|minimum|rate|rates|share|percent\w*|ratio|revenue|amount|cost|overall|regardless|without|ignoring|every)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>A short, elliptical follow-up ("and by month", "what about by carrier"): it narrows or regroups the
        /// previous question and names no measure of its own.</summary>
        public static bool IsElliptical(string question)
        {
            if (string.IsNullOrWhiteSpace(question)) return false;
            var q = question.Trim();
            if (!Lead.IsMatch(q)) return false;
            if (q.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length > 8) return false;
            return !NewMeasure.IsMatch(q);
        }

        private static readonly Regex WhereClause = new(
            @"\bWHERE\b(?<w>.*?)(?=\bGROUP\s+BY\b|\bORDER\s+BY\b|\bHAVING\b|\bLIMIT\b|\bQUALIFY\b|\bUNION\b|$)",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        /// <summary>The WHERE predicates of a query (split on AND), normalised: lower case, no spaces, quotes or table
        /// qualifiers, so "f.cancelled = 1" and "cancelled=1" compare equal.</summary>
        public static List<string> WherePredicates(string sql)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(sql)) return result;
            foreach (Match m in WhereClause.Matches(sql))
                foreach (var part in Regex.Split(m.Groups["w"].Value, @"\bAND\b", RegexOptions.IgnoreCase))
                {
                    var p = Normalise(part);
                    if (p.Length > 0 && !result.Contains(p)) result.Add(p);
                }
            return result;
        }

        private static string Normalise(string predicate)
        {
            var p = Regex.Replace(predicate ?? "", @"[\w""`]+\.(?=[\w""`])", ""); // table qualifiers
            p = Regex.Replace(p, @"[\s""`\[\]()]+", "");
            return p.ToLowerInvariant();
        }

        /// <summary>The previous query's predicates that the new query no longer has.</summary>
        public static List<string> DroppedPredicates(string previousSql, string newSql)
        {
            var previous = WherePredicates(previousSql);
            if (previous.Count == 0) return new();
            var now = Normalise(newSql ?? "");
            return previous.Where(p => !now.Contains(p)).ToList();
        }

        /// <summary>The problem to give the SQL writer when an elliptical follow-up lost the previous filters; null when
        /// the guard does not apply or the filters were kept.</summary>
        public static string KeepFiltersProblem(string question, string previousSql, string newSql)
        {
            if (!IsElliptical(question) || string.IsNullOrWhiteSpace(previousSql)) return null;
            var dropped = DroppedPredicates(previousSql, newSql);
            if (dropped.Count == 0) return null;
            return "This is a short follow-up to the previous question, so it keeps that question's filters. The previous query was:\n"
                   + previousSql.Trim() + "\nYour query dropped its WHERE condition(s): " + string.Join("; ", dropped)
                   + ". Keep them and change only what this question asks for (for example the grouping).";
        }

        /// <summary>The follow-up line of a prompt: the previous question and, when known, the query that answered it.</summary>
        public static string PreviousLine(string question, string previous, string previousSql, string lead, string tail)
        {
            if (!string.IsNullOrWhiteSpace(previous))
            {
                var sql = string.IsNullOrWhiteSpace(previousSql) ? "" :
                    $"\nPrevious SQL (keep its WHERE filters unless this question replaces them): {previousSql.Trim()}";
                return $"\n({lead} Previous question: \"{previous}\".{tail}){sql}";
            }
            if (IsElliptical(question))
                return "\n(This looks like a follow-up but the earlier question is not available. If you cannot tell which measure is meant, " +
                       "say in the reading that no earlier question was available and what you counted.)";
            return "";
        }

        /// <summary>When an elliptical follow-up has no earlier turn, the reading says what was assumed.</summary>
        public const string NoEarlierQuestion = "No earlier question was available, so this reads the question on its own. ";
    }
}

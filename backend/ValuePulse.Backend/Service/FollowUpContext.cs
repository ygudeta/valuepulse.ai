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
            var lead = Lead.Match(q);
            if (!lead.Success) return false;
            if (q.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length > 8) return false;
            if (NewMeasure.IsMatch(q)) return false;
            // What follows the lead must only regroup or narrow ("by month", "only for Delta", "for 2023"). A noun before
            // "by" ("delays by carrier") names a new subject, so the previous filters are not carried.
            var rest = q.Substring(lead.Length).Trim().TrimEnd('?', '.', '!').Trim();
            if (rest.Length == 0) return false;
            if (lead.Groups[1].Value.Equals("by", StringComparison.OrdinalIgnoreCase)) return true;
            if (Narrowing.IsMatch(rest)) return true;
            // a bare value ("what about Delta"): at most two words and no grouping, so it can only replace a filter value
            return rest.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length <= 2
                   && !Regex.IsMatch(rest, @"\bby\b", RegexOptions.IgnoreCase);
        }

        private static readonly Regex Narrowing = new(
            @"^(by|per|for|in|on|only|just|from|during|since|until|within|over|across|broken|split|grouped|each|monthly|weekly|daily|yearly|quarterly)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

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

        private static readonly Regex Operator = new(@"\s*(=|<>|!=|<=|>=|<|>)|\s+(NOT\s+)?(IN|LIKE|BETWEEN)\b|\s+IS\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>The column a raw predicate tests (text before its operator), normalised.</summary>
        private static string ColumnOf(string rawPredicate)
        {
            var m = Operator.Match(rawPredicate ?? "");
            return Normalise(m.Success ? rawPredicate.Substring(0, m.Index) : rawPredicate);
        }

        private static List<(string Predicate, string Column)> Parts(string sql)
        {
            var result = new List<(string, string)>();
            if (string.IsNullOrWhiteSpace(sql)) return result;
            foreach (Match m in WhereClause.Matches(sql))
                foreach (var part in Regex.Split(m.Groups["w"].Value, @"\bAND\b", RegexOptions.IgnoreCase))
                {
                    var p = Normalise(part);
                    if (p.Length > 0) result.Add((p, ColumnOf(part)));
                }
            return result;
        }

        /// <summary>The previous query's predicates that the new query no longer has. A predicate on a column the new
        /// query filters differently ("and for 2023" after "in 2022") was replaced, not dropped.</summary>
        public static List<string> DroppedPredicates(string previousSql, string newSql)
        {
            var previous = Parts(previousSql);
            if (previous.Count == 0) return new();
            var now = Normalise(newSql ?? "");
            var newColumns = Parts(newSql).Select(p => p.Column).Where(c => c.Length > 0).ToHashSet();
            return previous.Where(p => !now.Contains(p.Predicate) && !(p.Column.Length > 0 && newColumns.Contains(p.Column)))
                .Select(p => p.Predicate).Distinct().ToList();
        }

        /// <summary>An elliptical follow-up to a filtered query: only an answer that went through the filter guard may be
        /// given for it.</summary>
        public static bool CarriesFilters(string question, string previousSql) =>
            IsElliptical(question) && WherePredicates(previousSql).Count > 0;

        /// <summary>What the user is told when a follow-up could not be answered with the previous filters.</summary>
        public const string FiltersNotKept =
            "This follow-up should keep the filters of the previous question, but no query that keeps them could be run. " +
            "Please ask the full question, naming what to count and any filters.";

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

        /// <summary>After a page reload the product analyst starts with no earlier question. The chat's last turn supplies
        /// it, only when that turn was about the same product: its saved route names the product, or (a chat pinned with
        /// "@Product", which saves no route) the question mentions it. Otherwise null.</summary>
        public static string RestoredQuestion(string lastQuestion, string lastRoute, long productId, string productName)
        {
            if (string.IsNullOrWhiteSpace(lastQuestion)) return null;
            if (lastRoute?.Contains($"(productId {productId},") == true) return lastQuestion;
            var mentioned = lastRoute == UnroutedTurn && !string.IsNullOrWhiteSpace(productName)
                && Regex.IsMatch(lastQuestion, "@" + Regex.Escape(productName) + @"(?!\s*\d)(?!\w)", RegexOptions.IgnoreCase);
            return mentioned ? lastQuestion : null;
        }

        /// <summary>The route a reopened chat gives a saved turn that has none.</summary>
        public const string UnroutedTurn = "earlier answer";

        /// <summary>When an elliptical follow-up has no earlier turn, the reading says what was assumed.</summary>
        public const string NoEarlierQuestion = "No earlier question was available, so this reads the question on its own. ";
    }
}

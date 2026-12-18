using System.Text;
using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>One JOIN of a query: the table, its alias and the two sides of its first equality in ON.</summary>
    public sealed record SqlJoin(string Table, string Alias, string? LeftAlias, string? LeftColumn, string? RightAlias, string? RightColumn);

    /// <summary>
    /// The top-level clauses of a simple SELECT, read from its text (no model, no query). A query that is not a plain
    /// single SELECT (WITH, UNION, subquery in FROM) is not understood: <see cref="Parse"/> returns null, and every check
    /// built on the shape then says nothing instead of guessing.
    /// </summary>
    public sealed class SqlShape
    {
        public string Select { get; init; } = "";
        public string From { get; init; } = "";
        public string? Where { get; init; }
        public string? GroupBy { get; init; }
        public string? Having { get; init; }
        public string? OrderBy { get; init; }
        public string? Limit { get; init; }

        public string BaseTable { get; init; } = "";
        public string BaseAlias { get; init; } = "";
        public List<SqlJoin> Joins { get; init; } = new();

        /// <summary>The select list split at top-level commas.</summary>
        public List<string> SelectItems { get; init; } = new();

        /// <summary>FROM, the joins and WHERE: the rows every aggregate of the query is computed over.</summary>
        public string FromWhere => "FROM " + From + (string.IsNullOrWhiteSpace(Where) ? "" : " WHERE " + Where);

        // text with quoted strings and everything in parentheses blanked out: keywords and commas found here are top-level
        public static string Mask(string sql)
        {
            var sb = new StringBuilder(sql.Length);
            int depth = 0;
            char quote = '\0';
            foreach (var c in sql)
            {
                if (quote != '\0')
                {
                    sb.Append(' ');
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (c == '\'' || c == '"' || c == '`') { quote = c; sb.Append(' '); continue; }
                if (c == '(') { depth++; sb.Append(depth == 1 ? '(' : ' '); continue; }
                if (c == ')') { depth = Math.Max(0, depth - 1); sb.Append(depth == 0 ? ')' : ' '); continue; }
                sb.Append(depth > 0 ? ' ' : c);
            }
            return sb.ToString();
        }

        public static List<string> SplitTopLevel(string text, string separatorPattern)
        {
            var masked = Mask(text);
            var parts = new List<string>();
            var last = 0;
            foreach (Match m in Regex.Matches(masked, separatorPattern, RegexOptions.IgnoreCase))
            {
                parts.Add(text[last..m.Index].Trim());
                last = m.Index + m.Length;
            }
            parts.Add(text[last..].Trim());
            return parts.Where(p => p.Length > 0).ToList();
        }

        public static SqlShape? Parse(string? sql)
        {
            if (string.IsNullOrWhiteSpace(sql)) return null;
            var text = sql.Trim().TrimEnd(';').Trim();
            var masked = Mask(text);
            if (!Regex.IsMatch(masked, @"^\s*SELECT\b", RegexOptions.IgnoreCase)) return null;
            if (Regex.IsMatch(masked, @"\b(UNION|INTERSECT|EXCEPT|WITH)\b", RegexOptions.IgnoreCase)) return null;
            if (Regex.Matches(masked, @"\bSELECT\b", RegexOptions.IgnoreCase).Count != 1) return null;
            // a subquery as the table (FROM (SELECT ...)) hides the real tables
            if (Regex.IsMatch(masked, @"\b(FROM|JOIN)\s*\(", RegexOptions.IgnoreCase)) return null;

            var marks = new (string Key, string Pattern)[]
            {
                ("select", @"\bSELECT\b"), ("from", @"\bFROM\b"), ("where", @"\bWHERE\b"), ("group", @"\bGROUP\s+BY\b"),
                ("having", @"\bHAVING\b"), ("order", @"\bORDER\s+BY\b"), ("limit", @"\bLIMIT\b"),
            };
            var found = new List<(string Key, int Start, int End)>();
            foreach (var (key, pattern) in marks)
            {
                var m = Regex.Match(masked, pattern, RegexOptions.IgnoreCase);
                if (m.Success) found.Add((key, m.Index, m.Index + m.Length));
            }
            found = found.OrderBy(f => f.Start).ToList();
            string? Clause(string key)
            {
                var i = found.FindIndex(f => f.Key == key);
                if (i < 0) return null;
                var end = i + 1 < found.Count ? found[i + 1].Start : text.Length;
                return text[found[i].End..end].Trim();
            }
            var select = Clause("select");
            var from = Clause("from");
            if (string.IsNullOrWhiteSpace(select) || string.IsNullOrWhiteSpace(from)) return null;
            // the clauses must come in SQL's order, or the text was not read right
            var order = new[] { "select", "from", "where", "group", "having", "order", "limit" };
            if (!found.Select(f => Array.IndexOf(order, f.Key)).SequenceEqual(found.Select(f => Array.IndexOf(order, f.Key)).OrderBy(x => x))) return null;

            var shape = ParseFrom(from!);
            if (shape == null) return null;
            return new SqlShape
            {
                Select = select!, From = from!, Where = Clause("where"), GroupBy = Clause("group"), Having = Clause("having"),
                OrderBy = Clause("order"), Limit = Clause("limit"),
                BaseTable = shape.Value.BaseTable, BaseAlias = shape.Value.BaseAlias, Joins = shape.Value.Joins,
                SelectItems = SplitTopLevel(select!, ","),
            };
        }

        private static (string BaseTable, string BaseAlias, List<SqlJoin> Joins)? ParseFrom(string from)
        {
            var segments = SplitTopLevel(from, @"\bJOIN\b");
            if (segments.Count == 0) return null;
            string Strip(string s) => Regex.Replace(s.Trim(), @"\s+(INNER|LEFT|RIGHT|FULL|OUTER|CROSS|NATURAL)\s*$", "", RegexOptions.IgnoreCase).Trim();
            (string Table, string Alias)? TableAlias(string s)
            {
                var m = Regex.Match(s.Trim(), @"^(?<t>[\w.""`\[\]]+)(?:\s+(?:AS\s+)?(?<a>[\w""`]+))?\s*$", RegexOptions.IgnoreCase);
                if (!m.Success) return null;
                var t = m.Groups["t"].Value;
                var a = m.Groups["a"].Success ? m.Groups["a"].Value : t.Split('.').Last();
                return (t, a.Trim('"', '`'));
            }
            var baseTa = TableAlias(Strip(segments[0]));
            if (baseTa == null) return null;
            var joins = new List<SqlJoin>();
            foreach (var seg in segments.Skip(1))
            {
                var onAt = Regex.Match(Mask(seg), @"\bON\b", RegexOptions.IgnoreCase);
                if (!onAt.Success) return null;
                var ta = TableAlias(Strip(seg[..onAt.Index]));
                if (ta == null) return null;
                var on = Strip(seg[(onAt.Index + onAt.Length)..]);
                var eq = Regex.Match(on, @"([\w""`]+)\.([\w""`]+)\s*=\s*([\w""`]+)\.([\w""`]+)");
                joins.Add(eq.Success
                    ? new SqlJoin(ta.Value.Table, ta.Value.Alias, eq.Groups[1].Value.Trim('"', '`'), eq.Groups[2].Value, eq.Groups[3].Value.Trim('"', '`'), eq.Groups[4].Value)
                    : new SqlJoin(ta.Value.Table, ta.Value.Alias, null, null, null, null));
            }
            return (baseTa.Value.Table, baseTa.Value.Alias, joins);
        }
    }
}

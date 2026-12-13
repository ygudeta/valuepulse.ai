using System.Text;
using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>
    /// "Certified sources only": whether everything a query computes is a certified metric. An allow-list, so anything it
    /// does not recognise is refused: every SELECT, ORDER BY and HAVING expression (CTEs and subqueries included) must be a
    /// certified formula written exactly, a column, a literal, or a formatting or date-bucketing function over those.
    /// Arithmetic, windows, CASE and every other function are calculations composed for this answer.
    /// </summary>
    public static class CertifiedSqlCheck
    {
        // Text is normalised: words and quoted names lower-cased, string literals kept as written
        private sealed record Token(string Text, bool IsName, bool IsLiteral);

        private static readonly HashSet<string> Functions = new()
        {
            "round", "cast", "safe_cast", "try_cast", "coalesce", "ifnull", "nvl", "extract", "date_part",
            "date_trunc", "timestamp_trunc", "datetime_trunc", "trunc", "date", "datetime", "timestamp",
            "year", "quarter", "month", "week", "day", "format_date", "format_timestamp", "date_format", "to_char",
            "upper", "lower", "trim", "initcap", "substr", "substring", "left", "concat",
        };

        private static readonly HashSet<string> EndsClause = new()
        {
            "from", "where", "group", "having", "order", "limit", "offset", "union", "intersect", "except", "window", "qualify",
        };

        private static readonly Regex Lexer = new(
            @"(?<skip>\s+|--[^\n]*|/\*.*?\*/)"
            + @"|(?<str>'(?:\\.|''|[^'\\])*')"
            + @"|(?<quoted>""[^""]*""|`[^`]*`)"
            + @"|(?<num>\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)"
            + @"|(?<word>[\p{L}_@][\p{L}\p{Nd}_$]*)"
            + @"|(?<symbol>::|<=|>=|<>|!=|\|\||\|>|.)",
            RegexOptions.Singleline | RegexOptions.Compiled);

        public static bool ComputesOnlyCertified(string? sql, IEnumerable<string?> certifiedFormulas)
        {
            var tokens = Tokens(sql);
            // no query, an unclosed quote, or a syntax whose calculations sit outside SELECT: it cannot be checked
            if (tokens == null || tokens.All(t => t.Text != "select")) return false;
            if (tokens.Any(t => t.Text is "|>" or "pivot" or "unpivot")) return false;

            var certified = certifiedFormulas.Select(Tokens).Where(f => f is { Count: > 0 }).Select(f => Key(f!)).ToHashSet();
            for (var i = 0; i < tokens.Count; i++)
            {
                var ok = tokens[i].Text switch
                {
                    "select" => SelectList(tokens, i + 1).All(e => Allowed(WithoutAlias(e), certified)),
                    "order" when Is(tokens, i + 1, "by") => Split(Clause(tokens, i + 2), ",").All(e => Allowed(WithoutDirection(e), certified)),
                    "having" => Split(Clause(tokens, i + 1), "and", "or", "not", "=", "<", ">", "<=", ">=", "<>", "!=", "between")
                        .All(e => e.Count == 0 || Allowed(e, certified)),
                    _ => true,
                };
                if (!ok) return false;
            }
            return true;
        }

        private static List<Token>? Tokens(string? sql)
        {
            if (string.IsNullOrWhiteSpace(sql)) return null;
            var all = new List<Token>();
            foreach (Match m in Lexer.Matches(sql))
            {
                if (m.Groups["skip"].Success) continue;
                if (m.Groups["str"].Success) all.Add(new Token(m.Value, false, true));
                else if (m.Groups["num"].Success) all.Add(new Token(m.Value, false, true));
                else if (m.Groups["word"].Success) all.Add(new Token(m.Value.ToLowerInvariant(), true, false));
                else if (m.Groups["quoted"].Success) all.Add(new Token(m.Value[1..^1].Split('.').Last().ToLowerInvariant(), true, false));
                else if (m.Value is "'" or "\"" or "`") return null;
                else all.Add(new Token(m.Value, false, false));
            }
            // table and schema qualifiers don't change what is computed: f.revenue is revenue
            var plain = new List<Token>();
            for (var i = 0; i < all.Count; i++)
            {
                if (all[i].IsName && Is(all, i + 1, ".") && i + 2 < all.Count && (all[i + 2].IsName || all[i + 2].Text == "*")) { i++; continue; }
                plain.Add(all[i]);
            }
            return plain;
        }

        private static bool Is(List<Token> t, int i, string text) => i >= 0 && i < t.Count && t[i].Text == text;

        private static string Key(List<Token> t) => string.Join(" ", t.Select(x => x.Text));

        /// <summary>The tokens from <paramref name="start"/> up to the next clause at the same nesting level.</summary>
        private static List<Token> Clause(List<Token> t, int start)
        {
            var clause = new List<Token>();
            var depth = 0;
            for (var i = start; i < t.Count; i++)
            {
                var x = t[i].Text;
                if (x == "(") depth++;
                else if (x == ")" && --depth < 0) break;
                if (depth == 0 && x == ";") break;
                // SELECT * EXCEPT (column) only leaves columns out
                if (depth == 0 && x == "except" && Is(t, i - 1, "*") && Is(t, i + 1, "("))
                {
                    while (i < t.Count && t[i].Text != ")") i++;
                    continue;
                }
                if (depth == 0 && EndsClause.Contains(x)) break;
                clause.Add(t[i]);
            }
            return clause;
        }

        private static List<List<Token>> SelectList(List<Token> t, int start)
        {
            var list = Clause(t, start);
            var skip = 0;
            while (Is(list, skip, "distinct") || Is(list, skip, "all")) skip++;
            if (Is(list, skip, "as") && (Is(list, skip + 1, "struct") || Is(list, skip + 1, "value"))) skip += 2;
            if (Is(list, skip, "top")) skip += 2;
            return Split(list.Skip(skip).ToList(), ",");
        }

        private static List<List<Token>> Split(List<Token> t, params string[] separators)
        {
            var parts = new List<List<Token>> { new() };
            var depth = 0;
            foreach (var x in t)
            {
                if (x.Text == "(") depth++;
                else if (x.Text == ")") depth--;
                if (depth == 0 && separators.Contains(x.Text)) parts.Add(new());
                else parts[^1].Add(x);
            }
            return parts;
        }

        private static List<Token> WithoutAlias(List<Token> e)
        {
            if (e.Count > 2 && e[^2].Text == "as") return e.GetRange(0, e.Count - 2);
            if (e.Count > 1 && e[^1].IsName && e[^1].Text is not ("end" or "null" or "true" or "false")
                && (e[^2].Text == ")" || e[^2].IsName || e[^2].IsLiteral))
                return e.GetRange(0, e.Count - 1);
            return e;
        }

        private static List<Token> WithoutDirection(List<Token> e)
        {
            var end = e.Count;
            while (end > 0 && e[end - 1].Text is "asc" or "desc" or "nulls" or "first" or "last") end--;
            return e.GetRange(0, end);
        }

        /// <summary>The closing parenthesis of the one opened at <paramref name="open"/> is the expression's last token.</summary>
        private static bool ClosesAtEnd(List<Token> e, int open)
        {
            var depth = 0;
            for (var i = open; i < e.Count; i++)
            {
                if (e[i].Text == "(") depth++;
                else if (e[i].Text == ")" && --depth == 0) return i == e.Count - 1;
            }
            return false;
        }

        private static bool IsAtom(List<Token> e) => e.Count == 1 && (e[0].IsLiteral || (e[0].IsName && e[0].Text != "case") || e[0].Text == "*");

        private static bool Allowed(List<Token> e, HashSet<string> certified)
        {
            if (e.Count == 0) return false;
            if (certified.Contains(Key(e)) || IsAtom(e)) return true;
            if (e.Count == 2 && e[0].Text == "-" && e[1].IsLiteral) return true;

            // value::type
            var cast = e.FindLastIndex(x => x.Text == "::");
            if (cast > 0 && e.Skip(cast + 1).All(x => x.IsName || x.IsLiteral || x.Text is "(" or ")" or ","))
                return Allowed(e.GetRange(0, cast), certified);

            if (e[0].Text == "(" && ClosesAtEnd(e, 0))
            {
                var inner = e.GetRange(1, e.Count - 2);
                // a subquery's own SELECT is checked where it appears
                return inner.Count > 0 && (inner[0].Text is "select" or "with" || Allowed(inner, certified));
            }

            if (e.Count < 3 || !Functions.Contains(e[0].Text) || e[1].Text != "(" || !ClosesAtEnd(e, 1)) return false;
            var body = e.GetRange(2, e.Count - 3);
            if (e[0].Text is "cast" or "safe_cast" or "try_cast")
                return Allowed(Split(body, "as")[0], certified);
            var arguments = e[0].Text == "extract" ? Split(body, "from").Skip(1).ToList() : Split(body, ",");
            // at most one argument is more than a column or a literal, so two metrics can't be combined
            return arguments.Count(a => !IsAtom(a)) <= 1 && arguments.All(a => Allowed(a, certified));
        }
    }
}

using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>
    /// "Certified sources only": whether everything a query computes is a certified metric. An allow-list over a small parser
    /// that fails closed: every part of the query must be understood, or the query is refused. Every expression anywhere
    /// (SELECT, WHERE, JOIN ... ON, GROUP BY, HAVING, QUALIFY, ORDER BY; CTEs and subqueries at any depth, which are checked
    /// as queries of their own) must be a certified formula written exactly, a column, a literal, or a formatting or
    /// date-bucketing function over those. A filter may compare such values; arithmetic, windows, CASE and every other
    /// function are calculations composed for this answer. Quoted names and text values are never read as SQL words.
    /// </summary>
    public static class CertifiedSqlCheck
    {
        private enum Kind { Word, Quoted, Literal, Symbol }

        // Words and quoted names are lower-cased (quoted names without their quotes); literals are kept as written
        private sealed record Token(string Text, Kind Kind)
        {
            public bool IsName => Kind is Kind.Word or Kind.Quoted;
            public bool IsLiteral => Kind == Kind.Literal;
        }

        private static readonly HashSet<string> Functions = new()
        {
            "round", "cast", "safe_cast", "try_cast", "coalesce", "ifnull", "nvl", "extract", "date_part",
            "date_trunc", "timestamp_trunc", "datetime_trunc", "trunc", "date", "datetime", "timestamp",
            "year", "quarter", "month", "week", "day", "format_date", "format_timestamp", "date_format", "to_char",
            "upper", "lower", "trim", "initcap", "substr", "substring", "left", "concat",
        };

        /// <summary>Unquoted words that are SQL, never a column or an alias.</summary>
        private static readonly HashSet<string> Reserved = new()
        {
            "select", "from", "where", "group", "having", "order", "limit", "offset", "union", "intersect", "except", "minus",
            "window", "qualify", "fetch", "into", "with", "join", "inner", "left", "right", "full", "outer", "cross", "natural",
            "on", "using", "lateral", "as", "by", "and", "or", "not", "in", "is", "between", "like", "ilike", "rlike", "regexp",
            "similar", "escape", "exists", "case", "when", "then", "else", "end", "over", "partition", "distinct", "all", "top",
            "pivot", "unpivot", "tablesample", "recursive", "values", "interval", "semi", "anti", "asc", "desc", "nulls",
            "collate", "returning", "connect", "match_recognize",
        };

        /// <summary>Where a SELECT's clauses start (at its own nesting level).</summary>
        private static readonly HashSet<string> Clauses = new()
        {
            "from", "where", "group", "having", "qualify", "window", "order", "limit", "offset", "fetch", "into",
        };

        private static readonly HashSet<string> SetOperators = new() { "union", "intersect", "except", "minus" };

        private static readonly HashSet<string> JoinWords = new() { "join", "inner", "left", "right", "full", "outer", "cross", "natural", "semi", "anti" };

        private static readonly Regex Lexer = new(
            @"(?<ws>\s+)"
            + @"|(?<line>--[^\n]*)"
            + @"|(?<block>/\*.*?\*/)"
            + @"|(?<str>'(?:''|[^'])*')"
            + @"|(?<quoted>""(?:""""|[^""])*""|`(?:``|[^`])*`)"
            + @"|(?<num>(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?)"
            + @"|(?<word>[\p{L}_@][\p{L}\p{Nd}_$]*)"
            + @"|(?<symbol>::|<=|>=|<>|!=|\|\||\|>|=>|.)",
            RegexOptions.Singleline | RegexOptions.Compiled);

        private const int MaxNesting = 48;

        public static bool ComputesOnlyCertified(string? sql, IEnumerable<string?> certifiedFormulas)
        {
            var tokens = Tokens(sql);
            // no query, or text whose words can't be told apart: it cannot be checked
            if (tokens == null || tokens.Count == 0) return false;
            var certified = certifiedFormulas.Select(Tokens).Where(f => f is { Count: > 0 }).Select(f => Key(f!)).ToHashSet();
            try { return Query(tokens, certified); }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The query's tokens, or null when where a value, a name or a comment ends can't be told for every dialect: a
        /// backslash, an unclosed quote or comment, a nested or executable comment, "--" not followed by a space, "$" or "#"
        /// quoting, brackets, more than one statement, or unbalanced parentheses.
        /// </summary>
        private static List<Token>? Tokens(string? sql)
        {
            if (string.IsNullOrWhiteSpace(sql) || sql.Contains('\\')) return null;
            var all = new List<Token>();
            foreach (Match m in Lexer.Matches(sql))
            {
                if (m.Groups["ws"].Success) continue;
                if (m.Groups["line"].Success)
                {
                    if (m.Length > 2 && !char.IsWhiteSpace(m.Value[2])) return null;
                    continue;
                }
                if (m.Groups["block"].Success)
                {
                    if (m.Value.IndexOf("/*", 2, StringComparison.Ordinal) >= 0 || m.Value.StartsWith("/*!")) return null;
                    continue;
                }
                if (m.Groups["str"].Success || m.Groups["num"].Success) all.Add(new Token(m.Value, Kind.Literal));
                else if (m.Groups["word"].Success) all.Add(new Token(m.Value.ToLowerInvariant(), Kind.Word));
                else if (m.Groups["quoted"].Success)
                {
                    var q = m.Value[0].ToString();
                    var name = m.Value[1..^1].Replace(q + q, q);
                    if (name.Length == 0) return null;
                    all.Add(new Token(name.ToLowerInvariant(), Kind.Quoted));
                }
                else
                {
                    var s = m.Value;
                    if (s is "'" or "\"" or "`" or "$" or "#" or "[" or "]" or "{" or "}" or "?") return null;
                    if (s == "/" && m.Index + 1 < sql.Length && sql[m.Index + 1] == '*') return null; // a comment that never closes
                    all.Add(new Token(s, Kind.Symbol));
                }
            }
            while (all.Count > 0 && Sym(all, all.Count - 1, ";")) all.RemoveAt(all.Count - 1);
            if (all.Any(t => t.Kind == Kind.Symbol && t.Text == ";")) return null;

            // table and schema qualifiers don't change what is computed: f.revenue is revenue. What follows a qualifier is
            // a name, even when it spells a SQL word (t.order).
            var plain = new List<Token>();
            for (var i = 0; i < all.Count; i++)
            {
                if (all[i].IsName && Sym(all, i + 1, ".") && i + 2 < all.Count && (all[i + 2].IsName || Sym(all, i + 2, "*")))
                {
                    i++;
                    if (all[i + 1].Kind == Kind.Word) all[i + 1] = all[i + 1] with { Kind = Kind.Quoted };
                    continue;
                }
                plain.Add(all[i]);
            }
            var depth = 0;
            foreach (var t in plain)
            {
                if (t.Kind != Kind.Symbol) continue;
                if (t.Text == "(" && ++depth > MaxNesting) return null;
                if (t.Text == ")" && --depth < 0) return null;
            }
            return depth == 0 ? plain : null;
        }

        private static bool Kw(List<Token> t, int i, string word) => i >= 0 && i < t.Count && t[i].Kind == Kind.Word && t[i].Text == word;

        private static bool Sym(List<Token> t, int i, string symbol) => i >= 0 && i < t.Count && t[i].Kind == Kind.Symbol && t[i].Text == symbol;

        private static string Key(List<Token> t) => string.Join(" ", t.Select(x => x.Text));

        private static List<Token> Range(List<Token> t, int from, int to) => t.GetRange(from, Math.Max(0, to - from));

        /// <summary>The closing parenthesis of the one opened at <paramref name="open"/>, or -1.</summary>
        private static int Close(List<Token> t, int open)
        {
            var depth = 0;
            for (var i = open; i < t.Count; i++)
            {
                if (Sym(t, i, "(")) depth++;
                else if (Sym(t, i, ")") && --depth == 0) return i;
            }
            return -1;
        }

        private static bool Wrapped(List<Token> t) => t.Count >= 2 && Sym(t, 0, "(") && Close(t, 0) == t.Count - 1;

        /// <summary>Splits at the given unquoted words or symbols at the top nesting level.</summary>
        private static List<List<Token>> Split(List<Token> t, params string[] separators)
        {
            var parts = new List<List<Token>> { new() };
            var depth = 0;
            foreach (var x in t)
            {
                if (x.Kind == Kind.Symbol && x.Text == "(") depth++;
                else if (x.Kind == Kind.Symbol && x.Text == ")") depth--;
                if (depth == 0 && x.Kind is Kind.Word or Kind.Symbol && separators.Contains(x.Text)) parts.Add(new());
                else parts[^1].Add(x);
            }
            return parts;
        }

        private static bool IsAliasName(List<Token> t, int i) =>
            i >= 0 && i < t.Count && (t[i].Kind == Kind.Quoted || (t[i].Kind == Kind.Word && !Reserved.Contains(t[i].Text)));

        private static bool NameList(List<Token> t) => Split(t, ",").All(p => p.Count == 1 && p[0].IsName && IsAliasName(p, 0));

        /// <summary>A whole query: an optional WITH list, then SELECTs joined by set operators.</summary>
        private static bool Query(List<Token> q, HashSet<string> certified)
        {
            var i = 0;
            if (Kw(q, 0, "with"))
            {
                i = 1;
                if (Kw(q, i, "recursive")) return false;
                while (true)
                {
                    if (!IsAliasName(q, i)) return false;
                    i++;
                    if (Sym(q, i, "("))
                    {
                        var columns = Close(q, i);
                        if (columns < 0 || !NameList(Range(q, i + 1, columns))) return false;
                        i = columns + 1;
                    }
                    if (!Kw(q, i++, "as")) return false;
                    if (Kw(q, i, "not")) i++;
                    if (Kw(q, i, "materialized")) i++;
                    if (!Sym(q, i, "(")) return false;
                    var close = Close(q, i);
                    if (close < 0 || !Query(Range(q, i + 1, close), certified)) return false;
                    i = close + 1;
                    if (!Sym(q, i, ",")) break;
                    i++;
                }
            }
            var body = Range(q, i, q.Count);
            if (body.Count == 0) return false;

            // set operators: each side is a SELECT of its own (SELECT * EXCEPT (columns) only leaves columns out)
            var parts = new List<List<Token>> { new() };
            var depth = 0;
            for (var j = 0; j < body.Count; j++)
            {
                if (Sym(body, j, "(")) depth++;
                else if (Sym(body, j, ")")) depth--;
                if (depth == 0 && body[j].Kind == Kind.Word && SetOperators.Contains(body[j].Text)
                    && !(body[j].Text == "except" && Sym(body, j - 1, "*") && Sym(body, j + 1, "(")))
                {
                    parts.Add(new());
                    while (Kw(body, j + 1, "all") || Kw(body, j + 1, "distinct")) j++;
                    continue;
                }
                parts[^1].Add(body[j]);
            }
            return parts.All(p => Select(p, certified));
        }

        /// <summary>One SELECT: each of its clauses is checked, and a clause that isn't understood refuses the query.</summary>
        private static bool Select(List<Token> s, HashSet<string> certified)
        {
            if (s.Count == 0) return false;
            if (Wrapped(s)) return Query(Range(s, 1, s.Count - 1), certified);
            if (!Kw(s, 0, "select")) return false;

            var clauses = new List<(string Word, List<Token> Body)> { ("select", new()) };
            var depth = 0;
            for (var i = 1; i < s.Count; i++)
            {
                if (Sym(s, i, "(")) depth++;
                else if (Sym(s, i, ")")) depth--;
                if (depth == 0 && s[i].Kind == Kind.Word && Clauses.Contains(s[i].Text))
                {
                    clauses.Add((s[i].Text, new()));
                    continue;
                }
                clauses[^1].Body.Add(s[i]);
            }
            if (clauses.GroupBy(c => c.Word).Any(g => g.Count() > 1)) return false;

            foreach (var (word, body) in clauses)
            {
                var ok = word switch
                {
                    "select" => SelectList(body, certified),
                    "from" => From(body, certified),
                    "where" or "having" or "qualify" => Predicate(body, certified),
                    "group" => Kw(body, 0, "by") && Split(Range(body, 1, body.Count), ",").All(e => Allowed(e, certified)),
                    "order" => Kw(body, 0, "by") && Split(Range(body, 1, body.Count), ",").All(e => Allowed(WithoutDirection(e), certified)),
                    "limit" or "offset" => body.Count > 0 && body.All(t => t.IsLiteral
                        || (t.Kind == Kind.Symbol && t.Text == ",") || (t.Kind == Kind.Word && t.Text is "rows" or "row")),
                    _ => false, // WINDOW, FETCH, INTO: not understood here
                };
                if (!ok) return false;
            }
            return true;
        }

        private static bool SelectList(List<Token> list, HashSet<string> certified)
        {
            var skip = 0;
            while (Kw(list, skip, "distinct") || Kw(list, skip, "all")) skip++;
            if (Kw(list, skip, "on")) return false; // DISTINCT ON (...)
            if (Kw(list, skip, "as") && (Kw(list, skip + 1, "struct") || Kw(list, skip + 1, "value"))) skip += 2;
            if (Kw(list, skip, "top"))
            {
                if (skip + 1 >= list.Count || !list[skip + 1].IsLiteral) return false;
                skip += 2;
            }
            var items = Split(Range(list, skip, list.Count), ",");
            foreach (var item in items)
            {
                if (item.Count == 0) return false;
                // * and * EXCEPT (columns)
                if (Sym(item, 0, "*"))
                {
                    if (item.Count == 1) continue;
                    if (Kw(item, 1, "except") && Sym(item, 2, "(") && Close(item, 2) == item.Count - 1 && NameList(Range(item, 3, item.Count - 1))) continue;
                    return false;
                }
                var expression = WithoutAlias(item);
                if (expression == null || !Allowed(expression, certified)) return false;
            }
            return true;
        }

        /// <summary>The expression without its alias; null when the item ends in an AS with no name after it.</summary>
        private static List<Token>? WithoutAlias(List<Token> e)
        {
            if (e.Count == 0 || Kw(e, e.Count - 1, "as")) return null;
            if (e.Count > 2 && Kw(e, e.Count - 2, "as"))
                return IsAliasName(e, e.Count - 1) ? Range(e, 0, e.Count - 2) : null;
            if (e.Count > 1 && IsAliasName(e, e.Count - 1) && e[^1].Text is not ("null" or "true" or "false")
                && (Sym(e, e.Count - 2, ")") || IsAliasName(e, e.Count - 2) || e[^2].IsLiteral))
                return Range(e, 0, e.Count - 1);
            return e;
        }

        private static List<Token> WithoutDirection(List<Token> e)
        {
            var end = e.Count;
            while (end > 0 && e[end - 1].Kind == Kind.Word && e[end - 1].Text is "asc" or "desc" or "nulls" or "first" or "last") end--;
            return Range(e, 0, end);
        }

        /// <summary>
        /// FROM: tables (with an optional alias), parenthesised subqueries (checked as queries) and joins, whose ON conditions
        /// are checked as filters. Table functions, LATERAL, sampling, time travel and anything else are refused.
        /// </summary>
        private static bool From(List<Token> t, HashSet<string> certified)
        {
            if (t.Count == 0) return false;
            var i = 0;
            var expectTable = true;
            while (i < t.Count)
            {
                if (expectTable)
                {
                    if (Sym(t, i, "("))
                    {
                        var close = Close(t, i);
                        if (close < 0) return false;
                        var inner = Range(t, i + 1, close);
                        var ok = Kw(inner, 0, "select") || Kw(inner, 0, "with") || Wrapped(inner) ? Query(inner, certified) : From(inner, certified);
                        if (!ok) return false;
                        i = close + 1;
                    }
                    else if (IsAliasName(t, i) && !Sym(t, i + 1, "(")) i++;
                    else return false;

                    if (Kw(t, i, "as"))
                    {
                        if (!IsAliasName(t, i + 1)) return false;
                        i += 2;
                    }
                    else if (IsAliasName(t, i)) i++;
                    if (Sym(t, i, "("))
                    {
                        // column names of a derived table: f(a, b)
                        var close = Close(t, i);
                        if (close < 0 || !NameList(Range(t, i + 1, close))) return false;
                        i = close + 1;
                    }
                    expectTable = false;
                    continue;
                }
                if (Sym(t, i, ","))
                {
                    i++;
                    expectTable = true;
                    continue;
                }
                if (t[i].Kind == Kind.Word && JoinWords.Contains(t[i].Text))
                {
                    while (t[i].Kind == Kind.Word && JoinWords.Contains(t[i].Text) && t[i].Text != "join") { i++; if (i >= t.Count) return false; }
                    if (!Kw(t, i, "join")) return false;
                    i++;
                    expectTable = true;
                    continue;
                }
                if (Kw(t, i, "on"))
                {
                    var end = i + 1;
                    var depth = 0;
                    for (; end < t.Count; end++)
                    {
                        if (Sym(t, end, "(")) depth++;
                        else if (Sym(t, end, ")")) depth--;
                        else if (depth == 0 && (Sym(t, end, ",") || (t[end].Kind == Kind.Word && JoinWords.Contains(t[end].Text)))) break;
                    }
                    if (!Predicate(Range(t, i + 1, end), certified)) return false;
                    i = end;
                    continue;
                }
                if (Kw(t, i, "using") && Sym(t, i + 1, "("))
                {
                    var close = Close(t, i + 1);
                    if (close < 0 || !NameList(Range(t, i + 2, close))) return false;
                    i = close + 1;
                    continue;
                }
                return false;
            }
            return !expectTable;
        }

        /// <summary>
        /// A filter (WHERE, ON, HAVING, QUALIFY): comparisons joined by AND / OR / NOT. Each side of a comparison must be an
        /// allowed value: a column, a literal, a certified metric, an allowed function, a list of those, or a subquery that
        /// passes on its own. "revenue / seats &gt; 1" is a calculation and is refused.
        /// </summary>
        private static bool Predicate(List<Token> t, HashSet<string> certified)
        {
            if (t.Count == 0) return false;
            var operands = Split(t, "and", "or", "not", "between", "like", "ilike", "in", "is", "exists", "=", "<", ">", "<=", ">=", "<>", "!=");
            return operands.All(o => o.Count == 0 || Allowed(o, certified) || List(o, certified));
        }

        private static bool List(List<Token> e, HashSet<string> certified) =>
            Wrapped(e) && Split(Range(e, 1, e.Count - 1), ",") is { Count: > 1 } items && items.All(x => Allowed(x, certified));

        private static bool IsAtom(List<Token> e) =>
            e.Count == 1 && (e[0].IsLiteral || e[0].Kind == Kind.Quoted || (e[0].Kind == Kind.Word && !Reserved.Contains(e[0].Text)) || Sym(e, 0, "*"));

        private static bool Allowed(List<Token> e, HashSet<string> certified)
        {
            if (e.Count == 0) return false;
            if (certified.Contains(Key(e)) || IsAtom(e)) return true;
            if (e.Count == 2 && Sym(e, 0, "-") && e[1].IsLiteral) return true;

            // value::type
            var cast = e.FindLastIndex(x => x.Kind == Kind.Symbol && x.Text == "::");
            if (cast > 0 && e.Skip(cast + 1).All(x => x.IsName || x.IsLiteral || (x.Kind == Kind.Symbol && x.Text is "(" or ")" or ",")))
                return Allowed(Range(e, 0, cast), certified);

            if (Wrapped(e))
            {
                var inner = Range(e, 1, e.Count - 1);
                // a subquery is a query of its own, and is checked as one
                if (Kw(inner, 0, "select") || Kw(inner, 0, "with")) return Query(inner, certified);
                return Allowed(inner, certified);
            }

            if (e.Count < 3 || !e[0].IsName || !Functions.Contains(e[0].Text) || !Sym(e, 1, "(") || Close(e, 1) != e.Count - 1) return false;
            var body = Range(e, 2, e.Count - 1);
            if (e[0].Text is "cast" or "safe_cast" or "try_cast")
            {
                var parts = Split(body, "as");
                return parts.Count == 2 && parts[1].All(x => x.IsName || x.IsLiteral || (x.Kind == Kind.Symbol && x.Text is "(" or ")" or ","))
                    && Allowed(parts[0], certified);
            }
            var arguments = e[0].Text == "extract" ? Split(body, "from").Skip(1).ToList() : Split(body, ",");
            if (arguments.Count == 0) return false;
            // at most one argument is more than a column or a literal, so two metrics can't be combined
            return arguments.Count(a => !IsAtom(a)) <= 1 && arguments.All(a => Allowed(a, certified));
        }
    }
}

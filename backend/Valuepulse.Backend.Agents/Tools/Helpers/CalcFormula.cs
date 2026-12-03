using System.Text;
using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// A calculated field written on a dashboard (Tableau's "Create Calculated Field"): a SQL expression over the
    /// dataset's columns, with the Tableau spellings people already know translated to SQL:
    /// <c>[Field Name]</c>, <c>IF … THEN … ELSEIF … ELSE … END</c>, <c>IIF(c, a, b)</c>, <c>COUNTD(x)</c>, <c>ZN(x)</c>,
    /// <c>==</c>, <c>&amp;&amp;</c>, <c>||</c>. Only an expression is accepted: no statements, comments or subqueries.
    /// The result is written into the widget's SQL verbatim, so it runs on every engine the dialect allows.
    /// </summary>
    public static class CalcFormula
    {
        public const string Prefix = "calc:";

        private static readonly HashSet<string> Forbidden = new(StringComparer.OrdinalIgnoreCase)
        {
            "SELECT", "INSERT", "UPDATE", "DELETE", "DROP", "ALTER", "CREATE", "TRUNCATE", "MERGE", "GRANT", "REVOKE",
            "EXEC", "EXECUTE", "CALL", "UNION", "INTO", "FROM", "WITH", "COPY", "ATTACH", "PRAGMA", "SET", "USE",
        };

        private static readonly Regex Aggregate = new(
            @"\b(SUM|AVG|COUNT|COUNTD|MIN|MAX|MEDIAN|STDDEV|STDDEV_SAMP|STDDEV_POP|VARIANCE|VAR_SAMP|VAR_POP|PERCENTILE_CONT|PERCENTILE_DISC|APPROX_COUNT_DISTINCT|ANY_VALUE|BOOL_AND|BOOL_OR|STRING_AGG|LISTAGG|ARRAY_AGG)\s*\(",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public sealed class Result
        {
            public string Sql { get; init; } = "";
            /// <summary>measure (it aggregates) or dimension (a value per row)</summary>
            public string Kind { get; init; } = "measure";
            public List<string> Fields { get; init; } = new();
            /// <summary>It holds a level-of-detail value ({FIXED …}), so widgets need the LOD query shape</summary>
            public bool Lod { get; init; }
        }

        private static readonly Regex LodBlock = new(@"^\s*(FIXED|INCLUDE|EXCLUDE)\b\s*(.*?)\s*:\s*(.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline);

        /// <summary>
        /// {FIXED [a], [b] : SUM([x])} → (SUM(x) OVER (PARTITION BY a, b)): the aggregate per combination of a and b, on
        /// every row (Tableau's FIXED level of detail). {FIXED : SUM([x])} is the whole table's value.
        /// </summary>
        private static string LevelsOfDetail(string formula, Func<string, string?> field, Func<string, string>? quote, List<string> fields, List<string> parts)
        {
            var sb = new StringBuilder();
            var i = 0;
            while (i < formula.Length)
            {
                var c = formula[i];
                if (c is '\'' or '"')
                {
                    var j = formula.IndexOf(c, i + 1);
                    if (j < 0) j = formula.Length - 1;
                    sb.Append(formula, i, j - i + 1); i = j + 1; continue;
                }
                if (c == '}') throw new FormulaException("A '}' has no matching '{'.");
                if (c != '{') { sb.Append(c); i++; continue; }
                var end = formula.IndexOf('}', i + 1);
                if (end < 0) throw new FormulaException("A level of detail { … } isn't closed with '}'.");
                var inner = formula[(i + 1)..end];
                if (inner.Contains('{')) throw new FormulaException("Levels of detail can't be nested.");
                var m = LodBlock.Match(inner);
                if (!m.Success) throw new FormulaException("Write a level of detail as {FIXED [Field] : SUM([Value])}.");
                if (!m.Groups[1].Value.Equals("FIXED", StringComparison.OrdinalIgnoreCase))
                    throw new FormulaException($"{m.Groups[1].Value.ToUpperInvariant()} isn't supported yet: use FIXED with the fields to compute at.");
                var agg = Translate(m.Groups[3].Value, field, quote);
                if (agg.Kind != "measure") throw new FormulaException("The value of a FIXED level of detail must be an aggregate, like SUM([Sales]).");
                if (agg.Lod) throw new FormulaException("Levels of detail can't be nested.");
                fields.AddRange(agg.Fields);
                var dims = new List<string>();
                foreach (var raw in m.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var name = raw.Trim().TrimStart('[').TrimEnd(']').Trim();
                    var col = field(name) ?? throw new FormulaException($"[{name}] isn't a field of this dataset.");
                    fields.Add(name);
                    dims.Add(NeedsQuote(col) && quote != null ? quote(col) : col);
                }
                // every aggregate in the value gets the window: SUM(a) / COUNT(*) per route is
                // SUM(a) OVER (PARTITION BY route) / COUNT(*) OVER (PARTITION BY route)
                parts.Add($"({Windowed(agg.Sql, $"OVER ({(dims.Count > 0 ? "PARTITION BY " + string.Join(", ", dims) : "")})")})");
                sb.Append($" __lod{parts.Count - 1}__ ");
                i = end + 1;
            }
            return sb.ToString();
        }

        public sealed class FormulaException(string message) : Exception(message);

        private enum T { Word, Number, Str, Field, Sym, Space }
        private readonly record struct Tok(T Kind, string Text);

        /// <param name="field">resolves a field name (from <c>[Name]</c> or a bare word) to its column as written in SQL; null when unknown</param>
        /// <param name="quote">quotes a column name for the dialect (names with spaces)</param>
        public static Result Translate(string formula, Func<string, string?> field, Func<string, string>? quote = null)
        {
            if (string.IsNullOrWhiteSpace(formula)) throw new FormulaException("Write a formula.");
            if (formula.Length > 4000) throw new FormulaException("The formula is too long.");
            if (formula.Contains("--") || formula.Contains("/*") || formula.Contains(';'))
                throw new FormulaException("A formula can't contain comments or ';'.");
            var fields = new List<string>();
            var lods = new List<string>();
            if (formula.Contains('{')) formula = LevelsOfDetail(formula, field, quote, fields, lods);
            var toks = Tokenize(formula);
            var outp = new List<Tok>();
            foreach (var t in toks)
            {
                if (t.Kind == T.Word && Forbidden.Contains(t.Text))
                    throw new FormulaException($"\"{t.Text}\" isn't allowed in a calculated field: write an expression (like SUM([Revenue]) / COUNT([Bookings])).");
                if (t.Kind == T.Field)
                {
                    var name = t.Text;
                    var col = field(name) ?? throw new FormulaException($"[{name}] isn't a field of this dataset.");
                    fields.Add(name);
                    outp.Add(new Tok(T.Word, NeedsQuote(col) && quote != null ? quote(col) : col));
                    continue;
                }
                if (t.Kind == T.Str)
                {
                    // Tableau allows "text"; SQL strings are 'text'
                    var inner = t.Text[1..^1].Replace("''", "'").Replace("\"\"", "\"");
                    outp.Add(new Tok(T.Str, "'" + inner.Replace("'", "''") + "'"));
                    continue;
                }
                if (t.Kind == T.Sym)
                {
                    outp.Add(new Tok(T.Sym, t.Text switch { "==" => "=", "&&" => "AND", "||" => "OR", _ => t.Text }));
                    continue;
                }
                if (t.Kind == T.Word)
                {
                    var up = t.Text.ToUpperInvariant();
                    var mapped = up switch { "IF" => "CASE WHEN", "ELSEIF" => "WHEN", _ => t.Text };
                    outp.Add(new Tok(T.Word, mapped));
                    continue;
                }
                outp.Add(t);
            }
            var sql = Functions(Join(outp));
            // the level-of-detail parts are only now put back: an aggregate inside one doesn't make the field a measure
            var kind = Aggregate.IsMatch(sql) ? "measure" : "dimension";
            for (var k = 0; k < lods.Count; k++) sql = sql.Replace($"__lod{k}__", lods[k]);
            Balanced(sql);
            return new Result { Sql = Regex.Replace(sql.Trim(), @"\s{2,}", " "), Kind = kind, Fields = fields.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), Lod = lods.Count > 0 };
        }

        /// <summary>An expression already translated (sent back with a widget): checked again before it goes into SQL.</summary>
        public static string Recheck(string sql)
        {
            if (string.IsNullOrWhiteSpace(sql)) throw new FormulaException("The calculated field is empty.");
            if (sql.Contains("--") || sql.Contains("/*") || sql.Contains(';')) throw new FormulaException("A formula can't contain comments or ';'.");
            foreach (var t in Tokenize(sql))
                if (t.Kind == T.Word && Forbidden.Contains(t.Text)) throw new FormulaException($"\"{t.Text}\" isn't allowed in a calculated field.");
            Balanced(sql);
            return sql.Trim();
        }

        // ---------------------------------------------------------------- level-of-detail queries

        /// <summary>Each outermost aggregate call of <paramref name="sql"/> followed by <paramref name="over"/>.</summary>
        private static string Windowed(string sql, string over)
        {
            var sb = new StringBuilder();
            var at = 0;
            foreach (Match m in Aggregate.Matches(sql))
            {
                if (m.Index < at) continue; // inside an aggregate already windowed (COUNT(DISTINCT …) of SUM…)
                var open = m.Index + m.Length - 1;
                var close = Close(sql, open);
                if (close < 0) throw new FormulaException("A '(' isn't closed.");
                sb.Append(sql, at, close + 1 - at).Append(' ').Append(over);
                at = close + 1;
            }
            sb.Append(sql[at..]);
            return sb.ToString();
        }

        /// <summary>Does this expression hold a level-of-detail (window) value?</summary>
        public static bool HasLod(string? sql) => !string.IsNullOrEmpty(sql) && Regex.IsMatch(sql, @"\)\s+OVER\s*\(", RegexOptions.IgnoreCase);

        /// <summary>
        /// The window parts of an expression ("SUM(x) OVER (PARTITION BY a)"), found by walking from each OVER back to the
        /// aggregate it applies to.
        /// </summary>
        public static List<string> Windows(string sql)
        {
            var found = new List<string>();
            foreach (Match m in Regex.Matches(sql, @"\)\s+OVER\s*\(", RegexOptions.IgnoreCase))
            {
                var callEnd = m.Index; // the ')' closing the aggregate
                var overOpen = m.Index + m.Length - 1;
                var overClose = Close(sql, overOpen);
                if (overClose < 0) continue;
                var depth = 0; var open = -1;
                for (var i = callEnd; i >= 0; i--)
                {
                    if (sql[i] == ')') depth++;
                    else if (sql[i] == '(' && --depth == 0) { open = i; break; }
                }
                if (open < 0) continue;
                var start = open;
                while (start > 0 && (char.IsLetterOrDigit(sql[start - 1]) || sql[start - 1] == '_')) start--;
                found.Add(sql[start..(overClose + 1)]);
            }
            return found.Distinct().ToList();
        }

        public sealed record LodField(string Alias, string Expression, bool Measure, bool Time);

        /// <summary>
        /// The widget query when a field holds a level of detail: the FIXED values computed on every row of the table
        /// first (over all its rows, as Tableau does, so board filters don't change them), then the board filters, then
        /// the widget's grouping. Board filters are written as the usual tokens ({{id_ACTIVE}} / {{id_VALUES}}), so the
        /// widget follows the board like the others.
        /// </summary>
        public static string LodQuery(string from, List<LodField> fields, List<string> filterClauses, string dialect, int limit = 500)
        {
            var windows = fields.SelectMany(f => Windows(f.Expression)).Distinct().ToList();
            string Swap(string e)
            {
                for (var k = 0; k < windows.Count; k++) e = e.Replace(windows[k], $"lod_{k + 1}");
                return e;
            }
            var dims = fields.Where(f => !f.Measure).Select(f => (f, expr: Swap(f.Expression))).ToList();
            // a measure must aggregate: a level of detail on its own (one value per group) is read once per group
            var measures = fields.Where(f => f.Measure).Select(f => (f, expr: Aggregate.IsMatch(Swap(f.Expression)) ? Swap(f.Expression) : $"MAX({Swap(f.Expression)})")).ToList();
            var tsql = dialect.Contains("tsql", StringComparison.OrdinalIgnoreCase);
            var oracle = dialect.Contains("oracle", StringComparison.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            sb.Append("WITH lod_base AS (SELECT lod_t.*");
            for (var k = 0; k < windows.Count; k++) sb.Append($", {windows[k]} AS lod_{k + 1}");
            sb.Append($" FROM {from} lod_t) SELECT ");
            if (tsql && dims.Count > 0) sb.Append($"TOP {limit} ");
            sb.Append(string.Join(", ", dims.Select(d => $"{d.expr} AS {d.f.Alias}").Concat(measures.Select(x => $"{x.expr} AS {x.f.Alias}"))));
            sb.Append(" FROM lod_base");
            if (filterClauses.Count > 0) sb.Append(" WHERE ").Append(string.Join(" AND ", filterClauses));
            if (dims.Count > 0)
            {
                sb.Append(" GROUP BY ").Append(string.Join(", ", dims.Select(d => d.expr)));
                var time = dims.FirstOrDefault(d => d.f.Time);
                // by the output name: re-writing the aggregate breaks on Spark when the alias equals the column
                // (SUM(delay_minutes) AS delay_minutes … ORDER BY SUM(delay_minutes) → MISSING_ATTRIBUTES)
                sb.Append(" ORDER BY ").Append(time.f != null ? time.f.Alias : measures.Count > 0 ? $"{measures[0].f.Alias} DESC" : dims[0].f.Alias);
                if (oracle) sb.Append($" FETCH FIRST {limit} ROWS ONLY");
                else if (!tsql) sb.Append($" LIMIT {limit}");
            }
            return sb.ToString();
        }

        private static bool NeedsQuote(string col) => !Regex.IsMatch(col, @"^[A-Za-z_][A-Za-z0-9_.]*$") && !col.StartsWith('"') && !col.StartsWith('`') && !col.StartsWith('[') && !col.StartsWith('(');

        private static string Join(List<Tok> toks)
        {
            var sb = new StringBuilder();
            foreach (var t in toks) sb.Append(t.Text);
            return sb.ToString();
        }

        private static void Balanced(string sql)
        {
            var depth = 0;
            var inStr = false;
            for (var i = 0; i < sql.Length; i++)
            {
                var c = sql[i];
                if (c == '\'') { if (inStr && i + 1 < sql.Length && sql[i + 1] == '\'') { i++; continue; } inStr = !inStr; continue; }
                if (inStr) continue;
                if (c == '(') depth++;
                if (c == ')' && --depth < 0) throw new FormulaException("A ')' has no matching '('.");
            }
            if (inStr) throw new FormulaException("A text value isn't closed with a quote.");
            if (depth != 0) throw new FormulaException("A '(' isn't closed.");
            var words = Regex.Matches(Regex.Replace(sql, "'(?:[^']|'')*'", "''"), @"\b(CASE|END)\b", RegexOptions.IgnoreCase);
            var open = 0;
            foreach (Match w in words)
            {
                open += w.Value.Equals("CASE", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
                if (open < 0) throw new FormulaException("An END has no matching IF or CASE.");
            }
            if (open != 0) throw new FormulaException("An IF or CASE isn't closed with END.");
        }

        /// <summary>COUNTD(x) → COUNT(DISTINCT x), ZN(x) → COALESCE(x, 0), IIF(c, a, b) → CASE WHEN c THEN a ELSE b END.</summary>
        private static string Functions(string sql)
        {
            sql = Regex.Replace(sql, @"\bCOUNTD\s*\(", "COUNT(DISTINCT ", RegexOptions.IgnoreCase);
            foreach (var fn in new[] { "ZN", "IIF" })
            {
                for (var guard = 0; guard < 50; guard++)
                {
                    var m = Regex.Match(sql, $@"\b{fn}\s*\(", RegexOptions.IgnoreCase);
                    if (!m.Success) break;
                    var open = m.Index + m.Length - 1;
                    var close = Close(sql, open);
                    if (close < 0) throw new FormulaException($"{fn}( isn't closed.");
                    var args = Split(sql[(open + 1)..close]);
                    string repl;
                    if (fn == "ZN")
                    {
                        if (args.Count != 1) throw new FormulaException("ZN takes one value: ZN([Field]).");
                        repl = $"COALESCE({args[0].Trim()}, 0)";
                    }
                    else
                    {
                        if (args.Count is < 2 or > 3) throw new FormulaException("IIF takes a test and one or two values: IIF(test, then, else).");
                        repl = $"CASE WHEN {args[0].Trim()} THEN {args[1].Trim()}" + (args.Count == 3 ? $" ELSE {args[2].Trim()}" : "") + " END";
                    }
                    sql = sql[..m.Index] + repl + sql[(close + 1)..];
                }
            }
            return sql;
        }

        private static int Close(string s, int open)
        {
            var depth = 0;
            var inStr = false;
            for (var i = open; i < s.Length; i++)
            {
                var c = s[i];
                if (c == '\'') { inStr = !inStr; continue; }
                if (inStr) continue;
                if (c == '(') depth++;
                else if (c == ')' && --depth == 0) return i;
            }
            return -1;
        }

        private static List<string> Split(string s)
        {
            var parts = new List<string>();
            var depth = 0;
            var inStr = false;
            var start = 0;
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (c == '\'') { inStr = !inStr; continue; }
                if (inStr) continue;
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (c == ',' && depth == 0) { parts.Add(s[start..i]); start = i + 1; }
            }
            parts.Add(s[start..]);
            return parts;
        }

        private static List<Tok> Tokenize(string s)
        {
            var toks = new List<Tok>();
            var i = 0;
            while (i < s.Length)
            {
                var c = s[i];
                if (char.IsWhiteSpace(c))
                {
                    var j = i; while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
                    toks.Add(new Tok(T.Space, " ")); i = j; continue;
                }
                if (c is '\'' or '"')
                {
                    var j = i + 1;
                    while (j < s.Length)
                    {
                        if (s[j] == c) { if (j + 1 < s.Length && s[j + 1] == c) { j += 2; continue; } break; }
                        j++;
                    }
                    if (j >= s.Length) throw new FormulaException("A text value isn't closed with a quote.");
                    toks.Add(new Tok(T.Str, s[i..(j + 1)])); i = j + 1; continue;
                }
                if (c == '[')
                {
                    var j = s.IndexOf(']', i + 1);
                    if (j < 0) throw new FormulaException("A [field] isn't closed with ']'.");
                    toks.Add(new Tok(T.Field, s[(i + 1)..j].Trim())); i = j + 1; continue;
                }
                if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
                {
                    var j = i; while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '.' || s[j] is 'e' or 'E')) j++;
                    toks.Add(new Tok(T.Number, s[i..j])); i = j; continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    var j = i; while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] is '_' or '.')) j++;
                    toks.Add(new Tok(T.Word, s[i..j])); i = j; continue;
                }
                var two = i + 1 < s.Length ? s.Substring(i, 2) : "";
                if (two is "==" or "!=" or "<>" or ">=" or "<=" or "&&" or "||") { toks.Add(new Tok(T.Sym, two)); i += 2; continue; }
                if ("+-*/%(),<>=".Contains(c)) { toks.Add(new Tok(T.Sym, c.ToString())); i++; continue; }
                throw new FormulaException($"\"{c}\" isn't allowed in a formula.");
            }
            return toks;
        }
    }
}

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
            var toks = Tokenize(formula);
            var fields = new List<string>();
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
            Balanced(sql);
            return new Result { Sql = sql.Trim(), Kind = Aggregate.IsMatch(sql) ? "measure" : "dimension", Fields = fields.Distinct(StringComparer.OrdinalIgnoreCase).ToList() };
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

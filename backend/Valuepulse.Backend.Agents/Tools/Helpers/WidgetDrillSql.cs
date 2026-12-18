using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>One column of a widget's SELECT list: its expression, the name it is shown as, and whether it aggregates.</summary>
    public sealed record DrillSelectItem(string Expr, string Alias, bool Aggregate);

    /// <summary>One step of a drill path: a level (a widget dimension's name or a column of the widget's sources) and the value clicked.</summary>
    public sealed record DrillStep(string Column, string? Value);

    /// <summary>A built query: the WITH prefix and the SELECT after it (kept apart so it can be wrapped for paging on every dialect).</summary>
    public sealed record DrillQuery(string With, string Select)
    {
        public string Sql => With + Select;
    }

    /// <summary>
    /// A widget's own SQL taken apart so the server can rebuild it for a drill level or for the rows behind a number.
    /// Two shapes are read: a flat grouped SELECT, and the board builder's pipeline
    /// (WITH cte_cleaning AS (rows...), cte_aggregation AS (SELECT dims, aggregates FROM cte_cleaning GROUP BY dims) SELECT ... FROM cte_aggregation),
    /// where the aggregation stage is the widget's query and the cleaning stage holds the rows behind its numbers.
    /// The client never sends SQL: everything built here comes from the saved widget plus validated column names and quoted values.
    /// </summary>
    public sealed class WidgetDrillSql
    {
        /// <summary>"WITH a AS (...)" in front of the SELECT, or empty.</summary>
        public string With { get; private set; } = "";
        public List<DrillSelectItem> Items { get; private set; } = new();
        /// <summary>"FROM ... JOIN ..." as written (no WHERE).</summary>
        public string From { get; private set; } = "";
        /// <summary>The WHERE condition without the keyword, or empty.</summary>
        public string Where { get; private set; } = "";
        /// <summary>The CTE the FROM reads, when the query is a pipeline.</summary>
        public string? SourceCte { get; private set; }
        /// <summary>The FROM that holds the real tables (the cleaning stage's for a pipeline).</summary>
        public string SourceFrom { get; private set; } = "";
        /// <summary>The columns of the rows behind the numbers (a pipeline's cleaning stage); null = every column.</summary>
        public List<string>? RecordColumns { get; private set; }
        private Dictionary<string, string> LevelExprs { get; set; } = new();

        public IEnumerable<DrillSelectItem> Dimensions => Items.Where(i => !i.Aggregate);
        public IEnumerable<DrillSelectItem> Measures => Items.Where(i => i.Aggregate);

        private static readonly Regex AggregateCall = new(@"\b(SUM|COUNT|AVG|MIN|MAX|MEDIAN|STDDEV\w*|VAR_?\w*|VARIANCE|PERCENTILE\w*|ARRAY_AGG|STRING_AGG|GROUP_CONCAT|LISTAGG|APPROX_\w+)\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Window = new(@"\bOVER\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Unsupported = new(@"^(UNION|INTERSECT|EXCEPT|MINUS|QUALIFY|HAVING|WINDOW|PIVOT|UNPIVOT|INTO)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Keyword = new(@"^(LEFT|RIGHT|INNER|OUTER|FULL|CROSS|JOIN|ON|WHERE|USING|NATURAL|GROUP|ORDER|LIMIT|OFFSET|FETCH)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>The name a column is addressed by (quotes off, lower case).</summary>
        public static string Key(string? name) => (name ?? "").Trim().Trim('"', '`', '[', ']').ToLowerInvariant();

        private WidgetDrillSql Copy() => new()
        {
            With = With, Items = Items, From = From, Where = Where, SourceCte = SourceCte, SourceFrom = SourceFrom,
            RecordColumns = RecordColumns?.ToList(), LevelExprs = new Dictionary<string, string>(LevelExprs),
        };

        /// <summary>
        /// The one judgement drill levels, a drill, the records, a records export and a widget export all make before any row is read:
        /// the widget's saved query (and its filter template) may be shown to the person, as in the number popover, and, when given,
        /// the SQL that will actually run and be written out passes the same check. Fails closed: an unreadable table, a protected
        /// column or a wildcard over a table with protected columns says no.
        /// </summary>
        public static bool MayReadWidgetData(string? savedQuery, string? template, IReadOnlyDictionary<string, IReadOnlyCollection<string>> readableTables, string? runSql = null) =>
            global::Valuepulse.Backend.Agents.Pipeline.AnswerProvenanceBuilder.MayShowWidgetQuery(savedQuery, template, readableTables)
            && (runSql == null || global::Valuepulse.Backend.Agents.Pipeline.AnswerProvenanceBuilder.MayShowQuery(runSql, readableTables));

        /// <summary>Takes a widget's SQL apart. Null when it is not a plain grouped SELECT (set operations, HAVING, windows, DISTINCT, no FROM).</summary>
        public static WidgetDrillSql? Parse(string? sql)
        {
            var top = ParseFlat(sql);
            // a pipeline: the final SELECT reads one CTE, the CTE before it is the widget's own query
            for (var guard = 0; top != null && guard < 6 && !top.Measures.Any(); guard++)
            {
                var cte = top.SingleCte();
                var inner = cte == null ? null : top.InnerOf(cte);
                if (inner == null) break;
                top = inner;
            }
            return top?.WithSources();
        }

        private WidgetDrillSql WithSources()
        {
            var c = Copy();
            c.SourceFrom = From;
            c.SourceCte = SingleCte();
            if (c.SourceCte != null)
            {
                var ctes = SplitCtes(With);
                var source = ctes.FirstOrDefault(x => x.Name.Equals(c.SourceCte, StringComparison.OrdinalIgnoreCase));
                var b = source == null ? null : ParseFlat(source.Body);
                if (b == null || b.Items.Any(i => i.Aggregate) || b.Items.Any(i => i.Alias.Length == 0)) { c.SourceCte = null; return c; }
                c.SourceFrom = b.From;
                c.RecordColumns = b.Items.Select(i => i.Alias).ToList();
            }
            return c;
        }

        private static WidgetDrillSql? ParseFlat(string? sql)
        {
            if (string.IsNullOrWhiteSpace(sql)) return null;
            var text = StripComments(sql).Trim().TrimEnd(';').Trim();
            var words = TopLevelWords(text);
            if (words.Count == 0) return null;
            // the main SELECT: the first one outside parentheses (a WITH prefix has its bodies inside them)
            var selectAt = words.FirstOrDefault(w => w.Word.Equals("SELECT", StringComparison.OrdinalIgnoreCase));
            if (selectAt.Word == null) return null;
            if (selectAt.Start > 0 && !words[0].Word.Equals("WITH", StringComparison.OrdinalIgnoreCase)) return null;
            var after = words.Where(w => w.Start > selectAt.Start).ToList();
            if (after.Any(w => Unsupported.IsMatch(w.Word))) return null;
            var from = after.FirstOrDefault(w => w.Word.Equals("FROM", StringComparison.OrdinalIgnoreCase));
            if (from.Word == null) return null;
            var where = after.FirstOrDefault(w => w.Start > from.Start && w.Word.Equals("WHERE", StringComparison.OrdinalIgnoreCase));
            var end = after.FirstOrDefault(w => w.Start > from.Start && Regex.IsMatch(w.Word, "^(GROUP|ORDER|LIMIT|OFFSET|FETCH)$", RegexOptions.IgnoreCase));
            var fromEnd = where.Word != null ? where.Start : end.Word != null ? end.Start : text.Length;
            var whereEnd = end.Word != null ? end.Start : text.Length;

            var list = text[(selectAt.Start + 6)..from.Start].Trim();
            if (Regex.IsMatch(list, @"^(DISTINCT|TOP\s+\d+)\b", RegexOptions.IgnoreCase)) return null;
            var items = SplitTopLevel(list).Select(Item).ToList();
            if (items.Count == 0 || items.Any(i => Window.IsMatch(i.Expr) || i.Expr == "*" || i.Expr.EndsWith(".*"))) return null;
            return new WidgetDrillSql
            {
                With = selectAt.Start > 0 ? text[..selectAt.Start].Trim() + " " : "",
                Items = items,
                From = text[from.Start..fromEnd].Trim(),
                Where = where.Word != null ? text[(where.Start + 5)..whereEnd].Trim() : "",
            };
        }

        // ---- pipelines (CTEs) ----

        private sealed record Cte(string Name, string Head, string Body, string Raw);

        private static List<Cte> SplitCtes(string with)
        {
            var list = new List<Cte>();
            var s = with.Trim();
            if (!Regex.IsMatch(s, @"^WITH\s", RegexOptions.IgnoreCase) || Regex.IsMatch(s, @"^WITH\s+RECURSIVE\b", RegexOptions.IgnoreCase)) return list;
            var i = 4;
            while (i < s.Length)
            {
                while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++;
                if (i >= s.Length) break;
                var m = Regex.Match(s[i..], @"^(""[^""]+""|`[^`]+`|\w+)\s*(\([^)]*\))?\s+AS\s+(?:NOT\s+MATERIALIZED\s+|MATERIALIZED\s+)?\(", RegexOptions.IgnoreCase);
                if (!m.Success) return new();
                var open = i + m.Length - 1;
                var close = MatchParen(s, open);
                if (close < 0) return new();
                list.Add(new Cte(m.Groups[1].Value.Trim('"', '`'), s[i..open], s[(open + 1)..close], s[i..(close + 1)]));
                i = close + 1;
            }
            return list;
        }

        private static int MatchParen(string s, int open)
        {
            var depth = 0;
            for (var i = open; i < s.Length; i++)
            {
                var c = s[i];
                if (c is '\'' or '"' or '`') { i = FindClose(s, i, c); continue; }
                if (c == '(') depth++;
                else if (c == ')' && --depth == 0) return i;
            }
            return -1;
        }

        /// <summary>The one CTE the FROM reads ("FROM cte_aggregation AS a"), or null.</summary>
        private string? SingleCte()
        {
            var m = Regex.Match(From, @"^FROM\s+(""[^""]+""|`[^`]+`|[A-Za-z_]\w*)(?:\s+(?:AS\s+)?([A-Za-z_]\w*))?$", RegexOptions.IgnoreCase);
            if (!m.Success || (m.Groups[2].Success && Keyword.IsMatch(m.Groups[2].Value))) return null;
            var name = m.Groups[1].Value.Trim('"', '`');
            return SplitCtes(With).Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ? name : null;
        }

        private WidgetDrillSql? InnerOf(string cte)
        {
            var ctes = SplitCtes(With);
            var idx = ctes.FindIndex(c => c.Name.Equals(cte, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return null;
            var inner = ParseFlat(ctes[idx].Body);
            if (inner == null) return null;
            inner.With = idx > 0 ? "WITH " + string.Join(", ", ctes.Take(idx).Select(c => c.Raw)) + " " : "";
            return inner;
        }

        // ---- levels beyond the widget's own ----

        /// <summary>How a table is written in the source FROM (its alias, or the full name as written), for qualifying a column; null when it is not read there.</summary>
        public string? TableRef(string table)
        {
            var m = Regex.Match(SourceFrom, @"(?<![\w$])((?:""?[\w$]+""?\.){0,2}""?" + Regex.Escape(table) + @"""?)(?![\w$])(?:\s+(?:AS\s+)?(?<a>[A-Za-z_]\w*))?", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            var alias = m.Groups["a"].Value;
            return alias.Length > 0 && !Keyword.IsMatch(alias) ? alias : m.Groups[1].Value;
        }

        /// <summary>The query with level columns the widget does not show added (to a pipeline's cleaning stage, so they can be grouped by).
        /// Each level is its column name and the column qualified with its table. Null when the query can't take them.</summary>
        public WidgetDrillSql? Extend(IReadOnlyList<(string Column, string Qualified)> levels, string dialect)
        {
            var c = Copy();
            if (levels.Count == 0) return c;
            if (SourceCte == null)
            {
                foreach (var (column, qualified) in levels) c.LevelExprs[Key(column)] = qualified;
                return c;
            }
            var ctes = SplitCtes(With);
            var idx = ctes.FindIndex(x => x.Name.Equals(SourceCte, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return null;
            var body = ctes[idx].Body;
            var words = TopLevelWords(body);
            var sel = words.FirstOrDefault(w => w.Word.Equals("SELECT", StringComparison.OrdinalIgnoreCase));
            var from = words.FirstOrDefault(w => sel.Word != null && w.Start > sel.Start && w.Word.Equals("FROM", StringComparison.OrdinalIgnoreCase));
            if (sel.Word == null || from.Word == null) return null;
            var fresh = levels.Where(l => !(RecordColumns ?? new()).Contains(l.Column, StringComparer.OrdinalIgnoreCase)).ToList();
            if (fresh.Count > 0)
            {
                var extra = string.Join(", ", fresh.Select(l => $"{l.Qualified} AS {Quote(l.Column, dialect)}"));
                var newBody = body[..from.Start].TrimEnd() + ", " + extra + " " + body[from.Start..];
                c.With = "WITH " + string.Join(", ", ctes.Select((x, i) => i == idx ? x.Head + "(" + newBody + ")" : x.Raw)) + " ";
                c.RecordColumns = (c.RecordColumns ?? new()).Concat(fresh.Select(l => l.Column)).ToList();
            }
            foreach (var (column, _) in levels) c.LevelExprs[Key(column)] = Quote(column, dialect);
            return c;
        }

        /// <summary>The SQL for a level or a widget dimension: the widget's own expression, or the column added by <see cref="Extend"/>. Null when unknown.</summary>
        public string? ExprOf(string column)
        {
            var dim = Dimensions.FirstOrDefault(d => d.Alias.Length > 0 && Key(d.Alias) == Key(column));
            if (dim != null) return dim.Expr;
            return LevelExprs.TryGetValue(Key(column), out var e) ? e : null;
        }

        // ---- builders ----

        /// <summary>The rows behind a filter: the columns of the widget's own rows (every column when it reads tables directly), the drill path as the filter.</summary>
        public DrillQuery Records(IReadOnlyList<DrillStep> path, Func<string, string?> expressionOf, string dialect)
        {
            var cols = RecordColumns is { Count: > 0 } ? string.Join(", ", RecordColumns.Select(c => Quote(c, dialect))) : "*";
            return new DrillQuery(With, $"SELECT {cols} {From}{WhereWith(path, expressionOf, dialect)}");
        }

        /// <summary>The next level: its values with the widget's own measures, for the rows the path selects.</summary>
        public string Level(string levelColumn, string levelExpr, IReadOnlyList<DrillStep> path, Func<string, string?> expressionOf, string dialect, int max)
        {
            var measures = Measures.Select(m => m.Alias.Length > 0 ? $"{m.Expr} AS {Quote(m.Alias, dialect)}" : m.Expr).ToList();
            if (measures.Count == 0) measures.Add("COUNT(*) AS " + Quote("records", dialect));
            var select = $"{levelExpr} AS {Quote(levelColumn, dialect)}, {string.Join(", ", measures)}";
            var tail = $"{From}{WhereWith(path, expressionOf, dialect)} GROUP BY {levelExpr} ORDER BY 2 DESC";
            return Limited(With, select, tail, max, dialect);
        }

        /// <summary>The first measure computed over the rows behind the path (flat): what the records add up to.</summary>
        public string RecordsMeasure(IReadOnlyList<DrillStep> path, Func<string, string?> expressionOf, string dialect) =>
            $"{With}SELECT {FirstMeasureExpr()} AS v {From}{WhereWith(path, expressionOf, dialect)}";

        /// <summary>The same measure the way the chart draws it: grouped by the last level of the path, for that value.</summary>
        public string TileMeasure(IReadOnlyList<DrillStep> path, Func<string, string?> expressionOf, string dialect)
        {
            var last = path[^1];
            var expr = expressionOf(last.Column) ?? throw new ArgumentException("Unknown level " + last.Column);
            var prior = path.Take(path.Count - 1).ToList();
            return $"{With}SELECT {FirstMeasureExpr()} AS v {From}{WhereWith(prior, expressionOf, dialect)} GROUP BY {expr} HAVING {Matches(expr, last.Value, dialect)}";
        }

        public string FirstMeasureExpr() => Measures.FirstOrDefault()?.Expr ?? "COUNT(*)";

        public string WhereWith(IReadOnlyList<DrillStep> path, Func<string, string?> expressionOf, string dialect)
        {
            var parts = new List<string>();
            if (Where.Length > 0) parts.Add("(" + Where + ")");
            foreach (var step in path)
            {
                var expr = expressionOf(step.Column) ?? throw new ArgumentException("Unknown level " + step.Column);
                parts.Add(Matches(expr, step.Value, dialect));
            }
            return parts.Count == 0 ? "" : " WHERE " + string.Join(" AND ", parts);
        }

        /// <summary>A comparison on the text of the value (a number, a date and a word are all compared as text), the value quoted.</summary>
        public static string Matches(string expr, string? value, string dialect)
        {
            if (value == null) return $"{expr} IS NULL";
            return $"CAST({expr} AS {TextType(dialect)}) = {Literal(value)}";
        }

        public static string TextType(string dialect) => dialect.ToLowerInvariant() switch
        {
            var d when d.Contains("mysql") => "CHAR",
            var d when d.Contains("bigquery") => "STRING",
            var d when d.Contains("oracle") => "VARCHAR2(4000)",
            var d when d.Contains("tsql") || d.Contains("sqlserver") => "NVARCHAR(4000)",
            var d when d.Contains("databricks") || d.Contains("spark") => "STRING",
            _ => "VARCHAR",
        };

        /// <summary>A text literal: quotes doubled. A backslash or NUL is refused (dialects disagree on what they mean inside text).</summary>
        public static string Literal(string value)
        {
            if (value.Contains('\\') || value.Contains('\0') || value.Length > 500) throw new ArgumentException("That value can't be used to drill.");
            return "'" + value.Replace("'", "''") + "'";
        }

        public static bool IsPlainName(string? name) => !string.IsNullOrWhiteSpace(name) && Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_ ]{0,127}$");

        /// <summary>A name quoted for the dialect (backticks for MySQL-like, brackets for SQL Server, double quotes otherwise).</summary>
        public static string Quote(string name, string dialect)
        {
            var d = dialect.ToLowerInvariant();
            if (d.Contains("mysql") || d.Contains("bigquery") || d.Contains("databricks") || d.Contains("spark")) return "`" + name.Replace("`", "``") + "`";
            if (d.Contains("tsql") || d.Contains("sqlserver")) return "[" + name.Replace("]", "]]") + "]";
            return "\"" + name.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>SELECT with a row limit in the dialect's own form.</summary>
        public static string Limited(string with, string select, string tail, int max, string dialect)
        {
            var d = dialect.ToLowerInvariant();
            if (d.Contains("tsql") || d.Contains("sqlserver")) return $"{with}SELECT TOP {max} {select} {tail}";
            if (d.Contains("oracle")) return $"{with}SELECT {select} {tail} FETCH FIRST {max} ROWS ONLY";
            return $"{with}SELECT {select} {tail} LIMIT {max}";
        }

        /// <summary>One page of a query's rows (the query as a subquery, its WITH in front), ordered by the sort or by every column, so pages never overlap.</summary>
        public static string Page(DrillQuery inner, IReadOnlyList<string> columns, string? sortColumn, bool descending, int offset, int count, string dialect)
        {
            var order = !string.IsNullOrEmpty(sortColumn)
                ? Quote(sortColumn!, dialect) + (descending ? " DESC" : " ASC") + string.Concat(Enumerable.Range(1, Math.Min(columns.Count, 6)).Select(i => ", " + i))
                : string.Join(", ", Enumerable.Range(1, Math.Min(Math.Max(columns.Count, 1), 8)));
            var d = dialect.ToLowerInvariant();
            if (d.Contains("tsql") || d.Contains("sqlserver") || d.Contains("oracle"))
                return $"{inner.With}SELECT * FROM ({inner.Select}) r ORDER BY {order} OFFSET {offset} ROWS FETCH NEXT {count} ROWS ONLY";
            return $"{inner.With}SELECT * FROM ({inner.Select}) r ORDER BY {order} LIMIT {count} OFFSET {offset}";
        }

        /// <summary>The query's columns and no rows.</summary>
        public static string Probe(DrillQuery inner, string dialect)
        {
            var d = dialect.ToLowerInvariant();
            if (d.Contains("tsql") || d.Contains("sqlserver")) return $"{inner.With}SELECT TOP 0 * FROM ({inner.Select}) r";
            if (d.Contains("oracle")) return $"{inner.With}SELECT * FROM ({inner.Select}) r FETCH FIRST 0 ROWS ONLY";
            return $"{inner.With}SELECT * FROM ({inner.Select}) r LIMIT 0";
        }

        public static string Count(DrillQuery inner) => $"{inner.With}SELECT COUNT(*) AS n FROM ({inner.Select}) r";

        // ---- parsing helpers ----

        private static DrillSelectItem Item(string text)
        {
            var t = text.Trim();
            var m = Regex.Match(t, @"^(.*?)\s+AS\s+(""[^""]+""|`[^`]+`|\[[^\]]+\]|[A-Za-z_][\w$]*)\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            string expr, alias;
            if (m.Success) (expr, alias) = (m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim('"', '`', '[', ']'));
            else
            {
                expr = t;
                var plain = Regex.Match(t, @"^(?:[`""\[]?[\w$]+[`""\]]?\.)*[`""\[]?([\w$]+)[`""\]]?$");
                alias = plain.Success ? plain.Groups[1].Value : "";
            }
            return new DrillSelectItem(expr, alias, AggregateCall.IsMatch(expr));
        }

        /// <summary>The text with comments removed (quoted text kept as it is).</summary>
        private static string StripComments(string sql)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < sql.Length; i++)
            {
                var c = sql[i];
                if (c is '\'' or '"' or '`')
                {
                    var end = FindClose(sql, i, c);
                    sb.Append(sql, i, end - i + 1);
                    i = end;
                }
                else if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
                {
                    var end = sql.IndexOf('\n', i);
                    if (end < 0) break;
                    i = end - 1;
                }
                else if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                {
                    var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0) break;
                    sb.Append(' ');
                    i = end + 1;
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static int FindClose(string s, int open, char quote)
        {
            for (var i = open + 1; i < s.Length; i++)
            {
                if (s[i] == quote)
                {
                    if (i + 1 < s.Length && s[i + 1] == quote) { i++; continue; }
                    return i;
                }
            }
            return s.Length - 1;
        }

        /// <summary>The words outside parentheses and quotes, with where each starts.</summary>
        private static List<(string Word, int Start)> TopLevelWords(string s)
        {
            var result = new List<(string Word, int Start)>();
            var depth = 0;
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (c is '\'' or '"' or '`') { i = FindClose(s, i, c); continue; }
                if (c == '[') { var e = s.IndexOf(']', i + 1); if (e > 0) { i = e; continue; } }
                if (c == '(') { depth++; continue; }
                if (c == ')') { depth = Math.Max(0, depth - 1); continue; }
                if (depth == 0 && (char.IsLetter(c) || c == '_') && (i == 0 || !(char.IsLetterOrDigit(s[i - 1]) || s[i - 1] is '_' or '.' or '$')))
                {
                    var j = i;
                    while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] is '_' or '$')) j++;
                    result.Add((s[i..j], i));
                    i = j - 1;
                }
            }
            return result;
        }

        private static List<string> SplitTopLevel(string list)
        {
            var parts = new List<string>();
            var depth = 0;
            var start = 0;
            for (var i = 0; i < list.Length; i++)
            {
                var c = list[i];
                if (c is '\'' or '"' or '`') { i = FindClose(list, i, c); continue; }
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (c == ',' && depth == 0) { parts.Add(list[start..i]); start = i + 1; }
            }
            parts.Add(list[start..]);
            return parts.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        }

        /// <summary>True when the two numbers agree to what a database rounds (1e-6 relative).</summary>
        public static bool Same(double a, double b) => Math.Abs(a - b) <= 1e-6 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));

        public static double? ToNumber(object? value) => value switch
        {
            null => null,
            double d => d,
            decimal m => (double)m,
            long l => l,
            int i => i,
            float f => f,
            System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Number } j => j.GetDouble(),
            string s when double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var n) => n,
            _ => null,
        };
    }
}

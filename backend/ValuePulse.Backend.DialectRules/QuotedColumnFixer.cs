using System.Text.RegularExpressions;

namespace ValuePulse.Backend.DialectRules;

/// <summary>
/// Repairs a common AI mistake in generated SQL: a column name written as a single-quoted string
/// (<c>SUM('Enrollment (K-12)')</c>, <c>COUNT('id')</c>). In SQL that is a text literal, so the expression either
/// fails or silently returns the wrong value. The literal becomes a dialect-quoted identifier only when it is clearly
/// a column: it matches a column of the table and either (a) the name has spaces or symbols (no real value is spelled
/// like <c>'Charter School (Y/N)'</c>), or (b) it is the whole argument of an aggregate or the first argument of a
/// text/date function. Real values such as <c>DATE_DIFF('year', ...)</c> or <c>IN ('approved')</c> are left alone.
/// </summary>
public static class QuotedColumnFixer
{
    private static readonly Regex Literal = new(@"'((?:[^']|'')*)'", RegexOptions.Compiled);

    // aggregate whose only argument is the literal: COUNT('id'), SUM( DISTINCT 'x' )
    private static readonly Regex AggregateBefore = new(@"\b(COUNT|SUM|AVG|MIN|MAX|STDDEV|STDEV|VARIANCE|MEDIAN)\s*\(\s*(DISTINCT\s+)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CloseAfter = new(@"^\s*\)", RegexOptions.Compiled);

    // first argument of a text/date function: SUBSTRING('Examination Date', 1, 4), YEAR('dob')
    private static readonly Regex FunctionBefore = new(
        @"\b(SUBSTRING|SUBSTR|LEFT|RIGHT|LENGTH|LEN|TRIM|LTRIM|RTRIM|UPPER|LOWER|YEAR|MONTH|DAY|DATE|CAST|TRY_CAST|CONVERT|COALESCE|NULLIF|ROUND|ABS)\s*\(\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // spans already quoted as text or identifiers: '...', "...", `...`, [...]
    private static readonly Regex QuotedSpan = new(@"'(?:[^']|'')*'|""(?:[^""]|"""")*""|`(?:[^`]|``)*`|\[[^\]]*\]", RegexOptions.Compiled);

    /// <summary>Returns the expression with misquoted (single-quoted) and unquoted multi-word column names turned into
    /// dialect-quoted identifiers.</summary>
    public static string Fix(string? expression, IEnumerable<string>? columns, string? dialect)
    {
        var cols = columns?.ToList();
        return FixBare(FixSingleQuoted(expression, cols, dialect), cols, dialect);
    }

    /// <summary>Quotes column names with spaces or symbols that appear unquoted (<c>SUM(Enrollment (K-12))</c>).
    /// Only text outside existing quotes is touched; longer names go first so a name inside another stays intact.</summary>
    public static string FixBare(string? expression, IEnumerable<string>? columns, string? dialect)
    {
        if (string.IsNullOrEmpty(expression) || columns == null) return expression ?? "";
        foreach (var name in columns.Where(c => !string.IsNullOrWhiteSpace(c) && Regex.IsMatch(c, @"[^A-Za-z0-9_]"))
                                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(c => c.Length))
        {
            if (expression.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
            var bare = new Regex(@"(?<![\w])" + Regex.Escape(name) + @"(?![\w])", RegexOptions.IgnoreCase);
            var sb = new System.Text.StringBuilder();
            var last = 0;
            foreach (Match q in QuotedSpan.Matches(expression))
            {
                sb.Append(bare.Replace(expression[last..q.Index], _ => QuoteIdentifier(name, dialect)));
                sb.Append(q.Value);
                last = q.Index + q.Length;
            }
            sb.Append(bare.Replace(expression[last..], _ => QuoteIdentifier(name, dialect)));
            expression = sb.ToString();
        }
        return expression;
    }

    private static string FixSingleQuoted(string? expression, List<string>? columns, string? dialect)
    {
        if (string.IsNullOrEmpty(expression) || columns == null || expression.IndexOf('\'') < 0) return expression ?? "";
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in columns)
            if (!string.IsNullOrWhiteSpace(c)) byName.TryAdd(c, c);
        if (byName.Count == 0) return expression;

        return Literal.Replace(expression, m =>
        {
            var text = m.Groups[1].Value.Replace("''", "'");
            if (!byName.TryGetValue(text, out var column)) return m.Value;
            var before = expression[..m.Index];
            var after = expression[(m.Index + m.Length)..];
            var special = Regex.IsMatch(column, @"[^A-Za-z0-9_]");
            var aggregate = AggregateBefore.IsMatch(before) && CloseAfter.IsMatch(after);
            var function = FunctionBefore.IsMatch(before);
            return special || aggregate || function ? QuoteIdentifier(column, dialect) : m.Value;
        });
    }

    /// <summary>Dialect-correct identifier quoting (sqlite and unknown dialects use standard double quotes).</summary>
    public static string QuoteIdentifier(string name, string? dialect) => (string.IsNullOrWhiteSpace(dialect) ? "" : DialectNormalizer.NormalizeForRules(dialect)) switch
    {
        "tsql" => $"[{name.Replace("]", "]]")}]",
        "mysql" or "clickhouse" or "databricks" or "bigquery" => $"`{name.Replace("`", "``")}`",
        _ => $"\"{name.Replace("\"", "\"\"")}\""
    };
}

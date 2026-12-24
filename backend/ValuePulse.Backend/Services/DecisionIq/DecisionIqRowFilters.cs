using System.Globalization;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.API.Services.DecisionIq;

/// <summary>
/// A scenario's scope on one dataset: "flight_date = 2026-09-25", "reporting_airline = B6". Structured (column, operator,
/// values) and validated against the table's real columns, never free SQL; rendered with typed literals for the source
/// (pushdown) and for each engine, so a day of a 2.7M-row table is read instead of the whole table.
/// </summary>
public sealed class RowFilter
{
    [JsonPropertyName("column")] public string Column { get; set; } = "";
    /// <summary>= != in not_in &gt; &gt;= &lt; &lt;= between</summary>
    [JsonPropertyName("op")] public string Op { get; set; } = "=";
    [JsonPropertyName("values")] public List<string> Values { get; set; } = new();
}

public static class RowFilters
{
    private static readonly HashSet<string> Ops = new(StringComparer.OrdinalIgnoreCase) { "=", "!=", "in", "not_in", ">", ">=", "<", "<=", "between" };

    /// <summary>Checks the filters against the table's columns; returns them with physical column names, or throws a readable error.</summary>
    public static List<(RowFilter F, ColumnVertex Col)> Validate(IEnumerable<RowFilter>? filters, IReadOnlyList<ColumnVertex> cols, string datasetLabel)
    {
        var list = new List<(RowFilter, ColumnVertex)>();
        foreach (var f in filters ?? Enumerable.Empty<RowFilter>())
        {
            var col = cols.FirstOrDefault(c => string.Equals(c.Name, f.Column?.Trim(), StringComparison.OrdinalIgnoreCase))
                      ?? throw new DecisionIqException(400, $"The {datasetLabel} filter names column \"{f.Column}\", which isn't in the table.");
            var op = (f.Op ?? "").Trim().ToLowerInvariant();
            if (!Ops.Contains(op)) throw new DecisionIqException(400, $"Filter operator \"{f.Op}\" isn't supported.");
            var n = f.Values?.Count ?? 0;
            if (op == "between" ? n != 2 : op is "in" or "not_in" ? n == 0 : n != 1)
                throw new DecisionIqException(400, $"The {datasetLabel} filter on {col.Name} needs {(op == "between" ? "two values" : op is "in" or "not_in" ? "at least one value" : "one value")}.");
            if (Kind(col.DataType) == "num" && f.Values!.Any(v => !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                throw new DecisionIqException(400, $"{col.Name} is a number; the filter value isn't.");
            if (Kind(col.DataType) is "date" or "datetime" or "timestamp" && f.Values!.Any(v => !DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
                throw new DecisionIqException(400, $"{col.Name} is a date/time; the filter value isn't a date.");
            list.Add((new RowFilter { Column = col.Name, Op = op, Values = f.Values!.ToList() }, col));
        }
        return list;
    }

    /// <summary>WHERE clause (without the keyword) for a target: a source dialect, or "trino" / "duckdb" / "spark".</summary>
    public static string? Where(List<(RowFilter F, ColumnVertex Col)> filters, string target)
    {
        if (filters.Count == 0) return null;
        return string.Join(" AND ", filters.Select(x => Condition(x.F, x.Col, target)));
    }

    /// <summary>"flight_date = 2026-09-25 · reporting_airline = B6" for the run steps.</summary>
    public static string Describe(List<(RowFilter F, ColumnVertex Col)> filters) =>
        string.Join(" · ", filters.Select(x => x.F.Op switch
        {
            "between" => $"{x.F.Column} between {x.F.Values[0]} and {x.F.Values[1]}",
            "in" => $"{x.F.Column} in ({string.Join(", ", x.F.Values)})",
            "not_in" => $"{x.F.Column} not in ({string.Join(", ", x.F.Values)})",
            _ => $"{x.F.Column} {x.F.Op} {x.F.Values[0]}",
        }));

    private static string Condition(RowFilter f, ColumnVertex col, string target)
    {
        var q = Quote(col.Name, target);
        var kind = Kind(col.DataType);
        string L(string v) => Literal(v, kind, target);
        // a date-only bound on a date-and-time column means the whole day
        bool DayOnly(string v) => kind is "datetime" or "timestamp" && v.Trim().Length == 10;
        string Next(string v) => L(DateTime.Parse(v, CultureInfo.InvariantCulture).AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        // inside the day / outside the day, for one plain-day value
        string In(string v) => $"{q} >= {L(v)} AND {q} < {Next(v)}";
        string Out(string v) => $"{q} < {L(v)} OR {q} >= {Next(v)}";
        // in / not_in: each value on its own (a plain day is a range, a value with a time is exact); OR / AND groups are parenthesised
        // because Where() joins the filters with AND
        string Each(IEnumerable<string> parts, string joiner) => parts.Count() == 1 ? parts.First() : "(" + string.Join(joiner, parts) + ")";
        return f.Op switch
        {
            "between" when DayOnly(f.Values[1]) => $"{q} >= {L(f.Values[0])} AND {q} < {Next(f.Values[1])}",
            "between" => $"{q} BETWEEN {L(f.Values[0])} AND {L(f.Values[1])}",
            "=" when DayOnly(f.Values[0]) => In(f.Values[0]),
            "<=" when DayOnly(f.Values[0]) => $"{q} < {Next(f.Values[0])}",
            "!=" when DayOnly(f.Values[0]) => $"({Out(f.Values[0])})",
            ">" when DayOnly(f.Values[0]) => $"{q} >= {Next(f.Values[0])}",
            "in" when f.Values.Any(DayOnly) => Each(f.Values.Select(v => DayOnly(v) ? $"({In(v)})" : $"{q} = {L(v)}"), " OR "),
            "not_in" when f.Values.Any(DayOnly) => Each(f.Values.Select(v => DayOnly(v) ? $"({Out(v)})" : $"{q} <> {L(v)}"), " AND "),
            "in" => $"{q} IN ({string.Join(", ", f.Values.Select(L))})",
            "not_in" => $"{q} NOT IN ({string.Join(", ", f.Values.Select(L))})",
            "!=" => $"{q} <> {L(f.Values[0])}",
            _ => $"{q} {f.Op} {L(f.Values[0])}",
        };
    }

    private static string Kind(string? type)
    {
        var t = (type ?? "").ToLowerInvariant();
        if (t.Contains("datetime") || t.Contains("timestamp_ntz") || t.Contains("without time zone")) return "datetime";
        if (t.Contains("timestamp")) return "timestamp";
        if (t.Contains("date") && !t.Contains("update")) return "date";
        if (t.Contains("int") || t.Contains("dec") || t.Contains("num") || t.Contains("double") || t.Contains("float") || t.Contains("real") || t.Contains("fixed") || t.Contains("money")) return "num";
        return "text";
    }

    private static string Literal(string v, string kind, string target)
    {
        switch (kind)
        {
            case "num": return double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            case "date":
            {
                var d = DateTime.Parse(v, CultureInfo.InvariantCulture).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return target is "sqlserver" or "mssql" ? $"CAST('{d}' AS DATE)" : $"DATE '{d}'";
            }
            case "datetime":
            case "timestamp":
            {
                var d = DateTime.Parse(v, CultureInfo.InvariantCulture).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                if (target is "sqlserver" or "mssql") return $"CAST('{d}' AS DATETIME2)";
                return kind == "datetime" && target == "bigquery" ? $"DATETIME '{d}'" : $"TIMESTAMP '{d}'";
            }
            default:
                // where a backslash escapes the next character inside a string (the backtick targets of Quote(), plus
                // snowflake and clickhouse), \' would otherwise end the string early: double the backslash first, then the quote
                if (target is "mysql" or "databricks" or "spark" or "bigquery" or "snowflake" or "clickhouse") v = v.Replace("\\", "\\\\");
                return "'" + v.Replace("'", "''") + "'";
        }
    }

    private static string Quote(string name, string target) => target switch
    {
        "bigquery" or "mysql" or "databricks" or "spark" => $"`{name.Replace("`", "``")}`",
        "sqlserver" or "mssql" => $"[{name.Replace("]", "]]")}]",
        _ => $"\"{name.Replace("\"", "\"\"")}\"",
    };
}

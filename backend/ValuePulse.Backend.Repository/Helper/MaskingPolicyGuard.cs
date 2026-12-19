using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.Repository.Helper;

/// <summary>A column the catalog marks restricted (a masking policy applies to it).</summary>
public sealed class RestrictedColumn
{
    [JsonPropertyName("table")] public string Table { get; set; } = "";
    [JsonPropertyName("schema")] public string? Schema { get; set; }
    [JsonPropertyName("column")] public string Column { get; set; } = "";
    [JsonPropertyName("label")] public string? Label { get; set; }
}

/// <summary>
/// Where a masking policy can't be enforced, the query is refused instead of run. ValuePulse masks restricted columns by
/// hiding them in what it builds itself (ontology rows, drill-downs); it does not rewrite the SQL a person or PulseIQ sends.
/// Engines that mask in the database (Snowflake, Databricks, BigQuery, SQL Server, Oracle, Postgres policies) do it for them.
/// MariaDB and ClickHouse have no column masking, so a query that reads a restricted column of such a source would return
/// the real values: it is refused, with the policy, the column and the reason named. Pure matching, tested without a database.
/// </summary>
public static class MaskingPolicyGuard
{
    /// <summary>Why the engine can't enforce a column mask; null when this guard doesn't apply to the platform.</summary>
    public static string? CannotEnforceBecause(string? platform) => platform?.Trim().ToLowerInvariant() switch
    {
        "mariadb" => "MariaDB has no column masking, so a restricted column can't be hidden from one person while others read it",
        "clickhouse" => "ClickHouse has row policies but no column masking, so a restricted column can't be hidden from one person while others read it",
        _ => null,
    };

    private static readonly Regex Literal = new(@"'(?:[^'\\]|\\.|'')*'", RegexOptions.Compiled);
    // Only comments every engine agrees on are dropped: /* */ (not MariaDB's executable /*! */) and "-- " with whitespace after
    // the dashes (MariaDB needs the space; ClickHouse accepts it). '#' and "--x" are NOT dropped: text that might be code is
    // kept, so an odd comment can only cause an extra refusal, never hide a column.
    private static readonly Regex Comment = new(@"/\*(?!\!).*?\*/|--(?=\s|$)[^\n]*", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex CountStar = new(@"\bcount\s*\(\s*\*\s*\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    /// <summary>Any * that is not count(*) (and not a /* */ marker): SELECT *, t.*, tuple(*), f(*), * EXCEPT(..).</summary>
    private static readonly Regex AnyStar = new(@"(?<!/)\*(?!/)", RegexOptions.Compiled);
    /// <summary>ClickHouse column matchers (COLUMNS('re'), COLUMNS(a, b)) read columns without naming them.</summary>
    private static readonly Regex Matcher = new(@"\bcolumns\s*\(", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly HashSet<string> NotAlias = new(StringComparer.OrdinalIgnoreCase)
    {
        "where","group","order","limit","join","on","inner","left","right","full","cross","union","using","final","sample",
        "format","settings","prewhere","having","natural","except","intersect","window","array","global","any","all","semi",
        "anti","asof","outer","for","lock","offset","fetch","into","partition","with","as","select","from"
    };

    private static string Clean(string sql) => Comment.Replace(Literal.Replace(sql, " "), " ");

    private static List<string> Tokens(string s)
    {
        var l = new List<string>();
        foreach (Match m in Regex.Matches(s, @"[\p{L}\p{N}_$]+|`[^`]+`|""[^""]+""|\[[^\]]+\]|\S"))
            l.Add(m.Value.Length > 1 ? m.Value.Trim('`', '"', '[', ']') : m.Value);
        return l;
    }

    /// <summary>True when the table (or its alias) is used as a value, which returns the whole row (ClickHouse: SELECT t FROM t).</summary>
    private static bool RowAsValue(List<string> t, string table)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { table };
        for (var i = 0; i < t.Count; i++)
        {
            if (!t[i].Equals(table, StringComparison.OrdinalIgnoreCase)) continue;
            var j = i + 1;
            if (j < t.Count && t[j].Equals("as", StringComparison.OrdinalIgnoreCase)) j++;
            if (j < t.Count && !NotAlias.Contains(t[j]) && Regex.IsMatch(t[j], @"^[\p{L}_][\p{L}\p{N}_$]*$")) names.Add(t[j]);
        }
        for (var i = 0; i < t.Count; i++)
        {
            if (!names.Contains(t[i])) continue;
            var prev = i > 0 ? t[i - 1] : "";
            var next = i + 1 < t.Count ? t[i + 1] : "";
            if (next == "." || prev == ".") continue; // qualifier or schema part: the column word is checked separately
            if (prev.Equals("from", StringComparison.OrdinalIgnoreCase) || prev.Equals("join", StringComparison.OrdinalIgnoreCase) ||
                prev.Equals("into", StringComparison.OrdinalIgnoreCase) || prev.Equals("table", StringComparison.OrdinalIgnoreCase) ||
                prev.Equals("update", StringComparison.OrdinalIgnoreCase) || prev.Equals("as", StringComparison.OrdinalIgnoreCase)) continue;
            if (i > 0 && t[i - 1].Equals(table, StringComparison.OrdinalIgnoreCase)) continue; // "people p": the alias being defined
            return true;
        }
        return false;
    }

    /// <summary>
    /// The refusal for this SQL, or null when it touches no restricted column. A restricted column counts as read when its name
    /// appears in the SQL together with its table, or when the table is read with * (which includes every column).
    /// </summary>
    public static string? Check(string? platform, string? sql, IReadOnlyCollection<RestrictedColumn> restricted)
    {
        var why = CannotEnforceBecause(platform);
        if (why == null || string.IsNullOrWhiteSpace(sql) || restricted.Count == 0) return null;
        var clean = Clean(sql);
        var tokens = Tokens(clean);
        var words = new HashSet<string>(tokens, StringComparer.OrdinalIgnoreCase);
        var allColumns = AnyStar.IsMatch(CountStar.Replace(clean, " ")) || Matcher.IsMatch(clean);
        foreach (var c in restricted)
        {
            if (!words.Contains(c.Table)) continue;
            if (!words.Contains(c.Column) && !allColumns && !RowAsValue(tokens, c.Table)) continue;
            var policy = string.IsNullOrWhiteSpace(c.Label) ? "Restricted data" : $"Restricted data ({c.Label})";
            return $"Refused: {c.Table}.{c.Column} is covered by the masking policy \"{policy}\", and {why}. " +
                   "The query wasn't run, so no unmasked value was returned. Leave that column out (list the other columns instead of *), " +
                   "or ask the data owner to move the data to a source that can mask it.";
        }
        return null;
    }

    /// <summary>The restricted columns of one connection, read from the catalog.</summary>
    public static async Task<List<RestrictedColumn>> RestrictedColumnsAsync(ArangoGraphService graph, long connectionId)
    {
        return await graph.QueryAsync<RestrictedColumn>(
            "FOR d IN Database FILTER TO_STRING(d.connectionId) == @c " +
            "FOR s IN 1..1 OUTBOUND d HasSchema FOR t IN 1..1 OUTBOUND s HasTable FOR col IN 1..1 OUTBOUND t HasColumn " +
            "FILTER LOWER(col.classification.sensitivity) == 'restricted' OR LOWER(col.sensitivity) == 'restricted' " +
            "LIMIT 2000 RETURN { table: t.name, schema: s.name, column: col.name, label: col.classification.attributeLabel }",
            new Dictionary<string, object> { { "c", connectionId.ToString() } });
    }

    /// <summary>
    /// The refusal for a person's query on this connection, or null to run it. Platform runs (profiling) are not checked. Fails
    /// closed: if the catalog can't be read on an engine that can't mask, the query is refused rather than run unchecked.
    /// </summary>
    public static async Task<string?> CheckAsync(ArangoGraphService? graph, ConnectionDB connection, string? sql, bool systemRun)
    {
        if (systemRun || CannotEnforceBecause(connection.PlatformName) == null) return null;
        if (graph == null) return null;
        try
        {
            return Check(connection.PlatformName, sql, await RestrictedColumnsAsync(graph, connection.Id));
        }
        catch (Exception)
        {
            return "Refused: the masking policies for this source couldn't be read just now, and " +
                   $"{CannotEnforceBecause(connection.PlatformName)}, so the query wasn't run. Try again shortly.";
        }
    }
}

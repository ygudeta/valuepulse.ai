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
    private static readonly Regex Comment = new(@"/\*.*?\*/|--[^\n]*|#[^\n]*", RegexOptions.Compiled | RegexOptions.Singleline);
    /// <summary>SELECT *, SELECT DISTINCT *, a, * and t.*: every column of the table is read (count(*) and 2 * 3 are not).</summary>
    private static readonly Regex Star = new(@"\bselect\s+(?:distinct\s+)?\*|,\s*\*\s*(?:from\b|,)|[\w`""\]]\s*\.\s*\*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The words of the SQL, lower-cased, with quotes removed and string literals and comments left out.</summary>
    private static HashSet<string> Words(string sql)
    {
        var s = Comment.Replace(Literal.Replace(sql, " "), " ");
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(s, @"[\p{L}\p{N}_$]+|`[^`]+`|""[^""]+""|\[[^\]]+\]"))
            set.Add(m.Value.Trim('`', '"', '[', ']'));
        return set;
    }

    /// <summary>
    /// The refusal for this SQL, or null when it touches no restricted column. A restricted column counts as read when its name
    /// appears in the SQL together with its table, or when the table is read with * (which includes every column).
    /// </summary>
    public static string? Check(string? platform, string? sql, IReadOnlyCollection<RestrictedColumn> restricted)
    {
        var why = CannotEnforceBecause(platform);
        if (why == null || string.IsNullOrWhiteSpace(sql) || restricted.Count == 0) return null;
        var words = Words(sql);
        var starred = Star.IsMatch(Comment.Replace(Literal.Replace(sql, " "), " "));
        foreach (var c in restricted)
        {
            if (!words.Contains(c.Table)) continue;
            if (!words.Contains(c.Column) && !starred) continue;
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

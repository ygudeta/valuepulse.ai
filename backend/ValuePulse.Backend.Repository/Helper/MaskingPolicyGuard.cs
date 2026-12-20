using System.Text.Json.Serialization;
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

    // ---- tokenizer ----
    // One left-to-right pass that knows comments, string literals and quoted identifiers, so a quote inside a comment or an
    // identifier can't hide SQL, and a comment marker inside a string can't either. The two engines (and their server modes)
    // read some text differently, so the SQL is read once per reading below and refused if ANY reading shows a restricted
    // column: what one engine treats as a comment another may run. A reading that can't finish the SQL (an unterminated
    // string, comment or identifier) refuses it too.

    private enum Kind { Word, Quoted, Punct }

    private readonly record struct Tok(Kind Kind, string Text);

    private enum Hash { Off, Always, SpaceOrBang }

    /// <summary>How one engine (in one server mode) reads comments and quotes.</summary>
    private sealed record Reading(
        bool DashNeedsSpace, Hash Hash, bool NestedComments, bool SingleBackslash, bool DoubleBackslash, bool BacktickBackslash, bool Heredoc);

    private static readonly Reading[] Readings =
    {
        // MariaDB: "-- " needs a space or control char after it, '#' comments, no nested /* */. Backslash escapes in '...'
        // unless NO_BACKSLASH_ESCAPES; "..." is a string (escapes) or, with ANSI_QUOTES, an identifier (no escapes).
        new(true, Hash.Always, false, true, true, false, false),
        new(true, Hash.Always, false, true, false, false, false),
        new(true, Hash.Always, false, false, false, false, false),
        // ClickHouse: "--" always starts a comment, '#' only before a space or '!' (and it varies by version), /* */ nest,
        // backslash escapes in every quote, $tag$...$tag$ strings.
        new(false, Hash.SpaceOrBang, true, true, true, true, true),
        new(false, Hash.Always, true, true, true, true, true),
        new(false, Hash.Off, true, true, true, true, true),
        new(false, Hash.SpaceOrBang, false, true, true, true, true),
        new(false, Hash.Always, false, true, true, true, true),
        new(false, Hash.Off, false, true, true, true, true),
    };

    private static bool IdentPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '$';

    /// <summary>
    /// The tokens of <paramref name="s"/> under one reading: words and quoted identifiers (contents kept, unquoted), single
    /// punctuation characters; comments and string literals dropped. The error says why the SQL couldn't be read.
    /// </summary>
    private static (List<Tok> Tokens, string? Error) Lex(string s, Reading r)
    {
        var tokens = new List<Tok>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            var next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (char.IsWhiteSpace(c)) { i++; continue; }

            if (c == '-' && next == '-' &&
                (!r.DashNeedsSpace || i + 2 >= s.Length || char.IsWhiteSpace(s[i + 2]) || char.IsControl(s[i + 2])))
            {
                while (i < s.Length && s[i] != '\n') i++;
                continue;
            }
            if (c == '#' && (r.Hash == Hash.Always ||
                             (r.Hash == Hash.SpaceOrBang && (i + 1 >= s.Length || char.IsWhiteSpace(next) || next == '!'))))
            {
                while (i < s.Length && s[i] != '\n') i++;
                continue;
            }
            if (c == '/' && next == '*')
            {
                // MariaDB runs the text of /*! ... */ and /*M! ... */ as SQL; such SQL is not checked, it is refused.
                if (i + 2 < s.Length && (s[i + 2] == '!' || (s[i + 2] is 'M' or 'm' && i + 3 < s.Length && s[i + 3] == '!')))
                    return (tokens, "executable /*! */ comments can't be checked");
                var depth = 1;
                i += 2;
                while (i < s.Length && depth > 0)
                {
                    if (s[i] == '*' && i + 1 < s.Length && s[i + 1] == '/') { depth--; i += 2; }
                    else if (r.NestedComments && s[i] == '/' && i + 1 < s.Length && s[i + 1] == '*') { depth++; i += 2; }
                    else i++;
                }
                if (depth > 0) return (tokens, "a /* comment isn't closed");
                continue;
            }
            if (c == '\'' || c == '"' || c == '`')
            {
                var backslash = c switch { '\'' => r.SingleBackslash, '"' => r.DoubleBackslash, _ => r.BacktickBackslash };
                var sb = new System.Text.StringBuilder();
                var j = i + 1;
                var closed = false;
                while (j < s.Length)
                {
                    if (backslash && s[j] == '\\' && j + 1 < s.Length) { sb.Append(s[j + 1]); j += 2; continue; }
                    if (s[j] == c)
                    {
                        if (j + 1 < s.Length && s[j + 1] == c) { sb.Append(c); j += 2; continue; }
                        closed = true;
                        j++;
                        break;
                    }
                    sb.Append(s[j]);
                    j++;
                }
                if (!closed) return (tokens, c == '\'' ? "a string isn't closed" : "a quoted name isn't closed");
                // a string literal's text is data and dropped; a quoted identifier is kept as a name. MariaDB reads "..." as
                // a string by default, but as a name with ANSI_QUOTES, so it is kept (at worst an extra refusal).
                if (c != '\'') tokens.Add(new Tok(Kind.Quoted, sb.ToString()));
                i = j;
                continue;
            }
            if (r.Heredoc && c == '$')
            {
                var j = i + 1;
                while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                if (j < s.Length && s[j] == '$')
                {
                    var tag = s.Substring(i, j - i + 1);
                    var close = s.IndexOf(tag, j + 1, StringComparison.Ordinal);
                    if (close < 0) return (tokens, "a $$ string isn't closed");
                    i = close + tag.Length;
                    continue;
                }
            }
            if (IdentPart(c))
            {
                var j = i;
                while (j < s.Length && IdentPart(s[j])) j++;
                tokens.Add(new Tok(Kind.Word, s.Substring(i, j - i)));
                i = j;
                continue;
            }
            tokens.Add(new Tok(Kind.Punct, c.ToString()));
            i++;
        }
        return (tokens, null);
    }

    // ---- what a query reads ----

    private static readonly HashSet<string> NotAlias = new(StringComparer.OrdinalIgnoreCase)
    {
        "where","group","order","limit","join","on","inner","left","right","full","cross","union","using","final","sample",
        "format","settings","prewhere","having","natural","except","intersect","window","array","global","any","all","semi",
        "anti","asof","outer","for","lock","offset","fetch","into","partition","with","as","select","from"
    };

    /// <summary>
    /// ClickHouse functions that read a table, dictionary or other source named in their arguments (often inside a string,
    /// e.g. merge('default', '^people$')), so the table never appears as a name in the SQL. Refused whenever the connection
    /// has a restricted column. Names are lower case; dictGet*, dictHas, dictIsIn ... are matched by the "dict" prefix.
    /// </summary>
    private static readonly HashSet<string> SourceFunctions = new(StringComparer.Ordinal)
    {
        "merge", "remote", "remotesecure", "cluster", "clusterallreplicas", "view", "viewifpermitted", "viewexplain", "input",
        "dictionary", "loop", "joinget", "joingetornull", "mergetreeindex", "mergetreeprojection", "mergetreeanalyzeindexes",
        "url", "urlcluster", "file", "filecluster", "s3", "s3cluster", "hdfs", "hdfscluster", "mysql", "postgresql", "mongodb",
        "redis", "jdbc", "odbc", "executable", "azureblobstorage", "azureblobstoragecluster", "gcs", "deltalake", "deltalakecluster",
        "iceberg", "icebergs3", "icebergazure", "iceberghdfs", "iceberglocal", "icebergcluster", "hudi", "hudicluster", "sqlite",
        "arrowflight", "paimon", "ytsaurus", "timeseriesdata", "timeseriestags", "timeseriesmetrics", "prometheusquery",
    };

    private static readonly string[] SourceFunctionPrefixes = { "dict" };

    /// <summary>Table functions in FROM/JOIN that generate rows and read no table; any other one there is refused.</summary>
    private static readonly HashSet<string> SafeTableFunctions = new(StringComparer.Ordinal)
    {
        "numbers", "numbers_mt", "zeros", "zeros_mt", "generaterandom", "generate_series", "generateseries", "values", "null",
    };

    /// <summary>Keywords that end a FROM clause at their nesting level.</summary>
    private static readonly HashSet<string> EndsFrom = new(StringComparer.OrdinalIgnoreCase)
    {
        "where", "prewhere", "group", "order", "having", "limit", "select", "union", "except", "intersect", "settings", "format",
        "window", "qualify", "on", "using", "offset", "into",
    };

    /// <summary>The ClickHouse function (lower case) that reads a source this guard can't see through; null when there is none.</summary>
    private static string? SourceFunction(List<Tok> t)
    {
        var inFrom = new List<bool> { false };
        for (var i = 0; i < t.Count; i++)
        {
            var tok = t[i];
            if (tok is { Kind: Kind.Punct, Text: "(" }) { inFrom.Add(false); continue; }
            if (tok is { Kind: Kind.Punct, Text: ")" }) { if (inFrom.Count > 1) inFrom.RemoveAt(inFrom.Count - 1); continue; }
            if (tok.Kind == Kind.Word)
            {
                var w = tok.Text.ToLowerInvariant();
                // ARRAY JOIN takes expressions, not tables
                if (w is "from" || (w is "join" && !(i > 0 && t[i - 1].Text.Equals("array", StringComparison.OrdinalIgnoreCase))))
                    inFrom[^1] = true;
                else if (w is "join") inFrom[^1] = false;
                else if (EndsFrom.Contains(w)) inFrom[^1] = false;
            }
            if (tok.Kind == Kind.Punct || i + 1 >= t.Count || t[i + 1] is not { Kind: Kind.Punct, Text: "(" }) continue;
            var name = tok.Text.ToLowerInvariant();
            if (SourceFunctions.Contains(name) || SourceFunctionPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
                return name;
            var prev = i > 0 ? t[i - 1] : default;
            var tablePosition = inFrom[^1] && (prev.Kind == Kind.Punct ? prev.Text == "," :
                prev.Text.Equals("from", StringComparison.OrdinalIgnoreCase) || prev.Text.Equals("join", StringComparison.OrdinalIgnoreCase));
            if (tablePosition && !SafeTableFunctions.Contains(name)) return name;
        }
        return null;
    }

    /// <summary>True when every column may be read: any * except count(*) (SELECT *, t.*, tuple(*), f(*), * EXCEPT ..), or
    /// a ClickHouse COLUMNS(..) matcher.</summary>
    private static bool AllColumns(List<Tok> t)
    {
        for (var i = 0; i < t.Count; i++)
        {
            if (t[i] is { Kind: Kind.Punct, Text: "*" })
            {
                var countStar = i >= 2 && i + 1 < t.Count && t[i - 1] is { Kind: Kind.Punct, Text: "(" } &&
                                t[i - 2].Kind == Kind.Word && t[i - 2].Text.Equals("count", StringComparison.OrdinalIgnoreCase) &&
                                t[i + 1] is { Kind: Kind.Punct, Text: ")" };
                if (!countStar) return true;
            }
            if (t[i].Kind != Kind.Punct && t[i].Text.Equals("columns", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < t.Count && t[i + 1] is { Kind: Kind.Punct, Text: "(" })
                return true;
        }
        return false;
    }

    private static bool Is(Tok t, string word) => t.Kind != Kind.Punct && t.Text.Equals(word, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the table (or its alias) is used as a value, which returns the whole row (ClickHouse: SELECT t FROM t).</summary>
    private static bool RowAsValue(List<Tok> t, string table)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { table };
        for (var i = 0; i < t.Count; i++)
        {
            if (!Is(t[i], table)) continue;
            var j = i + 1;
            if (j < t.Count && Is(t[j], "as")) j++;
            if (j < t.Count && t[j].Kind != Kind.Punct && !(t[j].Kind == Kind.Word && NotAlias.Contains(t[j].Text))) names.Add(t[j].Text);
        }
        for (var i = 0; i < t.Count; i++)
        {
            if (t[i].Kind == Kind.Punct || !names.Contains(t[i].Text)) continue;
            var prev = i > 0 ? t[i - 1] : new Tok(Kind.Punct, "");
            var next = i + 1 < t.Count ? t[i + 1] : new Tok(Kind.Punct, "");
            if (next is { Kind: Kind.Punct, Text: "." } || prev is { Kind: Kind.Punct, Text: "." }) continue; // qualifier or schema part
            if (Is(prev, "from") || Is(prev, "join") || Is(prev, "into") || Is(prev, "table") || Is(prev, "update") || Is(prev, "as")) continue;
            if (Is(prev, table)) continue; // "people p": the alias being defined
            return true;
        }
        return false;
    }

    /// <summary>How every refusal of this guard starts (the column one, the unchecked one and the catalog-unreadable one).</summary>
    public const string RefusalPrefix = "Refused: ";

    /// <summary>
    /// True when a query's error text is this guard's refusal. Callers that would otherwise rewrite and retry a failed query
    /// (PulseIQ's repair loop) stop and show this text as it is, so the person reads the same policy, column and reason as in
    /// Explorer, and no rewritten query is tried around the policy.
    /// </summary>
    public static bool IsRefusal(string? error) =>
        error != null && error.StartsWith(RefusalPrefix, StringComparison.Ordinal) &&
        error.Contains("masking polic", StringComparison.OrdinalIgnoreCase);

    private static string Policy(RestrictedColumn c) =>
        string.IsNullOrWhiteSpace(c.Label) ? "Restricted data" : $"Restricted data ({c.Label})";

    private static string Refusal(RestrictedColumn c, string why) =>
        $"{RefusalPrefix}{c.Table}.{c.Column} is covered by the masking policy \"{Policy(c)}\", and {why}. " +
        "The query wasn't run, so no unmasked value was returned. Leave that column out (list the other columns instead of *), " +
        "or ask the data owner to move the data to a source that can mask it.";

    /// <summary>The refusal when the SQL can't be shown to stay clear of the restricted columns.</summary>
    private static string Unchecked(RestrictedColumn c, string why, string what, string fix) =>
        $"{RefusalPrefix}this source has columns covered by a masking policy (such as {c.Table}.{c.Column}, \"{Policy(c)}\"), and {why}. " +
        $"{what}, so it can't be shown that the query leaves them out. The query wasn't run, so no unmasked value was returned. {fix}";

    /// <summary>
    /// The refusal for this SQL, or null when it touches no restricted column. A restricted column counts as read when its name
    /// appears in the SQL together with its table, or when the table is read with * (which includes every column), or as a
    /// row value. Fails closed: SQL that can't be read unambiguously, and (ClickHouse) functions that read a table named in
    /// their arguments, are refused whenever the connection has a restricted column.
    /// </summary>
    public static string? Check(string? platform, string? sql, IReadOnlyCollection<RestrictedColumn> restricted)
    {
        var why = CannotEnforceBecause(platform);
        if (why == null || string.IsNullOrWhiteSpace(sql) || restricted.Count == 0) return null;
        var clickhouse = string.Equals(platform?.Trim(), "clickhouse", StringComparison.OrdinalIgnoreCase);
        var first = restricted.First();
        foreach (var reading in Readings)
        {
            var (tokens, error) = Lex(sql, reading);
            if (error != null)
                return Unchecked(first, why, $"The SQL couldn't be read unambiguously ({error})",
                    "Close every string, quoted name and comment, and leave out executable /*! */ comments.");
            if (clickhouse && SourceFunction(tokens) is { } fn)
                return Unchecked(first, why, $"{fn}(...) reads tables or other sources that aren't named in the SQL",
                    "Query the tables by name instead.");
            var words = new HashSet<string>(tokens.Where(t => t.Kind != Kind.Punct).Select(t => t.Text), StringComparer.OrdinalIgnoreCase);
            var allColumns = AllColumns(tokens);
            foreach (var c in restricted)
            {
                if (!words.Contains(c.Table)) continue;
                if (!words.Contains(c.Column) && !allColumns && !RowAsValue(tokens, c.Table)) continue;
                return Refusal(c, why);
            }
        }
        return null;
    }

    /// <summary>The restricted columns of one connection, read from the catalog. Deliberately unbounded: a cap would let a
    /// restricted column beyond it be read unmasked.</summary>
    public static async Task<List<RestrictedColumn>> RestrictedColumnsAsync(ArangoGraphService graph, long connectionId)
    {
        // QueryAllAsync follows the cursor: a plain QueryAsync stops at the first batch (1000 rows) and would fail open
        return await graph.QueryAllAsync<RestrictedColumn>(
            "FOR d IN Database FILTER TO_STRING(d.connectionId) == @c " +
            "FOR s IN 1..1 OUTBOUND d HasSchema FOR t IN 1..1 OUTBOUND s HasTable FOR col IN 1..1 OUTBOUND t HasColumn " +
            "FILTER LOWER(col.classification.sensitivity) == 'restricted' OR LOWER(col.sensitivity) == 'restricted' " +
            "RETURN { table: t.name, schema: s.name, column: col.name, label: col.classification.attributeLabel }",
            new Dictionary<string, object> { { "c", connectionId.ToString() } });
    }

    /// <summary>
    /// The refusal for a person's query on this connection, or null to run it. Platform runs (profiling) are not checked. Fails
    /// closed: if the catalog can't be read on an engine that can't mask, the query is refused rather than run unchecked.
    /// </summary>
    public static async Task<string?> CheckAsync(ArangoGraphService? graph, ConnectionDB connection, string? sql, bool systemRun)
    {
        if (systemRun || CannotEnforceBecause(connection.PlatformName) == null) return null;
        var unreadable = RefusalPrefix + "the masking policies for this source couldn't be read just now, and " +
                         $"{CannotEnforceBecause(connection.PlatformName)}, so the query wasn't run. Try again shortly.";
        if (graph == null) return unreadable; // no catalog to read the policies from: fail closed
        try
        {
            return Check(connection.PlatformName, sql, await RestrictedColumnsAsync(graph, connection.Id));
        }
        catch (Exception)
        {
            return unreadable;
        }
    }
}

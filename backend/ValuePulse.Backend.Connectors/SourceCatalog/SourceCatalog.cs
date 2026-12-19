using System.Text.RegularExpressions;

namespace ValuePulse.Backend.Connectors.SourceCatalog;

public enum SourceKind { Description, Tag, Owner, Grant }

/// <summary>One thing a warehouse catalog knows about a table (Column null) or one of its columns.</summary>
public sealed record SourceItem(string Schema, string Table, string? Column, SourceKind Kind, string Name, string? Value);

/// <summary>Something that could not be read: where, why (the missing privilege or edition) and how to fix it.</summary>
public sealed record SourceSkip(string Area, string Reason, string Fix);

public sealed class SourceReadResult
{
    public List<SourceItem> Items { get; } = new();
    public List<SourceSkip> Skips { get; } = new();
}

/// <summary>The only way a reader talks to a SQL source: one read statement, rows as name → text (names lower case).</summary>
public interface ISourceSql
{
    Task<List<Dictionary<string, string?>>> QueryAsync(string sql, CancellationToken ct);
}

public interface ISourceCatalogReader
{
    string Platform { get; }
    Task<SourceReadResult> ReadAsync(CancellationToken ct);
}

/// <summary>A statement that would write, change structure, grant or tag at the source.</summary>
public sealed class SourceWriteRefusedException : InvalidOperationException
{
    public SourceWriteRefusedException(string message) : base(message) { }
}

/// <summary>
/// Wraps a source connection so only single read statements (SELECT, or WITH ... SELECT) get through, and keeps the list of
/// what was sent (the tests and the audit read it). Nothing a sync does can write, run DDL, grant or set a tag.
/// <para>
/// The statements are the catalog queries the readers build themselves: fixed text plus the connection's configured catalog
/// or database name, quoted as an identifier or a literal. No user text goes in. The check is still deny-by-default: one
/// statement only (no ';' at all), no comments, no write or session keyword outside string literals and quoted names (so a writable
/// CTE such as WITH x AS (DELETE ... RETURNING *) is refused), and no function calls at all (the catalog queries call none,
/// so no side-effect function can slip through). When the API wires in the shared read-only SQL guard as
/// <c>extraCheck</c>, every statement must pass that too.
/// </para>
/// </summary>
public sealed class ReadOnlySql : ISourceSql
{
    private static readonly Regex Forbidden = new(
        @"\b(INSERT|UPDATE|DELETE|MERGE|UPSERT|INTO|DROP|ALTER|CREATE|TRUNCATE|GRANT|REVOKE|SET|UNSET|CALL|EXEC|EXECUTE|COPY|PUT|GET|REMOVE|REPLACE|OPTIMIZE|VACUUM|BEGIN|COMMIT|ROLLBACK|LOCK|USE|DECLARE|PREPARE|REFRESH|UNDROP|RETURNING)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // a name (bare or quoted, masked to qn) followed by "(": a function call. IN (...) and AS (...) are the only parentheses
    // after a word that the catalog queries use (a list, a CTE body).
    private static readonly Regex Call = new(@"([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Compiled);

    private readonly ISourceSql _inner;
    private readonly Func<string, string?>? _extraCheck;
    public List<string> Sent { get; } = new();

    /// <param name="extraCheck">Optional second check (the shared read-only SQL guard); returns why the SQL is refused, or null.</param>
    public ReadOnlySql(ISourceSql inner, Func<string, string?>? extraCheck = null) { _inner = inner; _extraCheck = extraCheck; }

    private static SourceWriteRefusedException Refuse(string why) => new($"Only read statements are sent to the source ({why}).");

    /// <summary>Throws <see cref="SourceWriteRefusedException"/> unless <paramref name="sql"/> is one plain read statement.</summary>
    public static void Check(string sql)
    {
        var s = (sql ?? "").Trim();
        if (s.Length == 0) throw Refuse("empty statement");
        var first = Regex.Match(s, @"^[A-Za-z]+").Value.ToUpperInvariant();
        if (first is not ("SELECT" or "WITH")) throw Refuse("it must start with SELECT or WITH");
        // string literals are read both ways engines read them: with backslash escapes ('a\'b') and without ('a\' is a
        // whole literal), so a quote can't hide part of the statement from one of the readings
        CheckReading(Mask(s, backslash: true));
        CheckReading(Mask(s, backslash: false));
    }

    /// <summary>
    /// The statement with every string literal replaced by '' and every quoted name ("..." or `...`) by qn, read left to
    /// right the way the engine does; a quote that is never closed is refused.
    /// </summary>
    private static string Mask(string s, bool backslash)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c is '\'' or '"' or '`')
            {
                var j = i + 1;
                var closed = false;
                while (j < s.Length)
                {
                    if (backslash && s[j] == '\\' && c != '`') { j += 2; continue; }
                    if (s[j] == c)
                    {
                        if (j + 1 < s.Length && s[j + 1] == c) { j += 2; continue; }
                        closed = true;
                        break;
                    }
                    j++;
                }
                if (!closed) throw Refuse(c == '\'' ? "a quote is never closed" : "a quoted name is never closed");
                sb.Append(c == '\'' ? " '' " : " qn ");
                i = j + 1;
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static void CheckReading(string bare)
    {
        if (bare.Contains(';')) throw Refuse("one statement only");
        if (bare.Contains("--") || bare.Contains("/*") || bare.Contains('#')) throw Refuse("no comments");
        if (bare.Contains('$')) throw Refuse("no dollar-quoted text");
        if (Forbidden.Match(bare) is { Success: true } m) throw Refuse($"'{m.Value}' isn't allowed");
        foreach (Match c in Call.Matches(bare))
        {
            var word = c.Groups[1].Value.ToUpperInvariant();
            if (word is "IN" or "AS") continue;
            throw Refuse($"function calls aren't allowed ('{c.Groups[1].Value}(')");
        }
    }

    public Task<List<Dictionary<string, string?>>> QueryAsync(string sql, CancellationToken ct)
    {
        Check(sql);
        if (_extraCheck?.Invoke(sql) is { } why) throw new SourceWriteRefusedException(why);
        Sent.Add(sql);
        return _inner.QueryAsync(sql, ct);
    }
}

internal static class SourceSql
{
    public static string Lit(string v) => "'" + (v ?? "").Replace("\\", "\\\\").Replace("'", "''") + "'";
    public static string? Get(Dictionary<string, string?> r, string k) => r.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

    /// <summary>Turns a failure into a skip that names the missing privilege or edition and the fix. No raw error text is kept.</summary>
    public static SourceSkip Classify(string area, Exception ex, string privilege, string fix, string? editionHint = null)
    {
        var msg = ex.Message ?? "";
        if (editionHint != null && Regex.IsMatch(msg, @"edition|enterprise|not supported|unknown (function|table)|does not exist", RegexOptions.IgnoreCase))
            return new SourceSkip(area, $"Not available on this account: {editionHint}", "Upgrade the edition, or ignore: the other details still sync.");
        if (Regex.IsMatch(msg, @"403|permission|privilege|insufficient|denied|not authorized|unauthori[sz]ed|forbidden|access", RegexOptions.IgnoreCase))
            return new SourceSkip(area, $"Missing privilege: {privilege}", fix);
        return new SourceSkip(area, "Could not be read (the source returned an error)", "Check the connection with Test connection, then sync again.");
    }
}

/// <summary>Unity Catalog: comments, owners, tags and privileges from the catalog's information_schema (reads only).</summary>
public sealed class DatabricksCatalogReader : ISourceCatalogReader
{
    private readonly ISourceSql _sql;
    private readonly string _catalog;
    public DatabricksCatalogReader(ISourceSql sql, string catalog) { _sql = sql; _catalog = catalog; }
    public string Platform => "Databricks";

    private string Q(string view) => $"`{_catalog.Replace("`", "``")}`.information_schema.{view}";

    public async Task<SourceReadResult> ReadAsync(CancellationToken ct)
    {
        var res = new SourceReadResult();
        async Task Section(string area, string privilege, string fix, Func<Task> body)
        {
            try { await body(); }
            catch (SourceWriteRefusedException) { throw; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { res.Skips.Add(SourceSql.Classify(area, ex, privilege, fix)); }
        }
        var fixUse = $"Grant USE CATALOG on {_catalog} and SELECT on its information_schema (or BROWSE) to the connection's user.";

        await Section("Descriptions and owners", $"USE CATALOG / BROWSE on {_catalog}", fixUse, async () =>
        {
            var rows = await _sql.QueryAsync($"SELECT table_schema, table_name, comment, table_owner FROM {Q("tables")} WHERE table_schema <> 'information_schema'", ct);
            foreach (var r in rows)
            {
                var (s, t) = (SourceSql.Get(r, "table_schema"), SourceSql.Get(r, "table_name"));
                if (s == null || t == null) continue;
                if (SourceSql.Get(r, "comment") is { } c) res.Items.Add(new(s, t, null, SourceKind.Description, "description", c));
                if (SourceSql.Get(r, "table_owner") is { } o) res.Items.Add(new(s, t, null, SourceKind.Owner, "owner", o));
            }
        });

        await Section("Column descriptions", $"USE CATALOG / BROWSE on {_catalog}", fixUse, async () =>
        {
            var rows = await _sql.QueryAsync($"SELECT table_schema, table_name, column_name, comment FROM {Q("columns")} WHERE table_schema <> 'information_schema' AND comment IS NOT NULL", ct);
            foreach (var r in rows)
                if (SourceSql.Get(r, "table_schema") is { } s && SourceSql.Get(r, "table_name") is { } t && SourceSql.Get(r, "column_name") is { } col && SourceSql.Get(r, "comment") is { } c)
                    res.Items.Add(new(s, t, col, SourceKind.Description, "description", c));
        });

        await Section("Tags", $"SELECT on {_catalog}.information_schema.table_tags", fixUse, async () =>
        {
            var rows = await _sql.QueryAsync($"SELECT schema_name, table_name, tag_name, tag_value FROM {Q("table_tags")}", ct);
            foreach (var r in rows)
                if (SourceSql.Get(r, "schema_name") is { } s && SourceSql.Get(r, "table_name") is { } t && SourceSql.Get(r, "tag_name") is { } n)
                    res.Items.Add(new(s, t, null, SourceKind.Tag, n, r.GetValueOrDefault("tag_value") ?? ""));
        });

        await Section("Column tags", $"SELECT on {_catalog}.information_schema.column_tags", fixUse, async () =>
        {
            var rows = await _sql.QueryAsync($"SELECT schema_name, table_name, column_name, tag_name, tag_value FROM {Q("column_tags")}", ct);
            foreach (var r in rows)
                if (SourceSql.Get(r, "schema_name") is { } s && SourceSql.Get(r, "table_name") is { } t && SourceSql.Get(r, "column_name") is { } col && SourceSql.Get(r, "tag_name") is { } n)
                    res.Items.Add(new(s, t, col, SourceKind.Tag, n, r.GetValueOrDefault("tag_value") ?? ""));
        });

        await Section("Source access", $"SELECT on {_catalog}.information_schema.table_privileges", fixUse, async () =>
        {
            var rows = await _sql.QueryAsync($"SELECT grantee, table_schema, table_name, privilege_type FROM {Q("table_privileges")} WHERE table_schema <> 'information_schema'", ct);
            foreach (var r in rows)
                if (SourceSql.Get(r, "table_schema") is { } s && SourceSql.Get(r, "table_name") is { } t && SourceSql.Get(r, "grantee") is { } g && SourceSql.Get(r, "privilege_type") is { } p)
                    res.Items.Add(new(s, t, null, SourceKind.Grant, g, p));
        });
        return res;
    }
}

/// <summary>Snowflake: comments, owners, tag references and grants. Accounts without tags (Standard edition) skip only the tags.</summary>
public sealed class SnowflakeCatalogReader : ISourceCatalogReader
{
    private readonly ISourceSql _sql;
    private readonly string _database;
    public SnowflakeCatalogReader(ISourceSql sql, string database) { _sql = sql; _database = database; }
    public string Platform => "Snowflake";

    private string Q(string view) => $"\"{_database.Replace("\"", "\"\"")}\".INFORMATION_SCHEMA.{view}";

    public async Task<SourceReadResult> ReadAsync(CancellationToken ct)
    {
        var res = new SourceReadResult();
        async Task Section(string area, string privilege, string fix, string? edition, Func<Task> body)
        {
            try { await body(); }
            catch (SourceWriteRefusedException) { throw; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { res.Skips.Add(SourceSql.Classify(area, ex, privilege, fix, edition)); }
        }
        var fixUsage = $"Grant USAGE on database {_database} and REFERENCES or SELECT on its tables to the connection's role.";

        await Section("Descriptions and owners", $"USAGE on database {_database}", fixUsage, null, async () =>
        {
            var rows = await _sql.QueryAsync($"SELECT table_schema, table_name, comment, table_owner FROM {Q("TABLES")} WHERE table_schema <> 'INFORMATION_SCHEMA'", ct);
            foreach (var r in rows)
            {
                var (s, t) = (SourceSql.Get(r, "table_schema"), SourceSql.Get(r, "table_name"));
                if (s == null || t == null) continue;
                if (SourceSql.Get(r, "comment") is { } c) res.Items.Add(new(s, t, null, SourceKind.Description, "description", c));
                if (SourceSql.Get(r, "table_owner") is { } o) res.Items.Add(new(s, t, null, SourceKind.Owner, "owner", o));
            }
        });

        await Section("Column descriptions", $"USAGE on database {_database}", fixUsage, null, async () =>
        {
            var rows = await _sql.QueryAsync($"SELECT table_schema, table_name, column_name, comment FROM {Q("COLUMNS")} WHERE table_schema <> 'INFORMATION_SCHEMA' AND comment IS NOT NULL", ct);
            foreach (var r in rows)
                if (SourceSql.Get(r, "table_schema") is { } s && SourceSql.Get(r, "table_name") is { } t && SourceSql.Get(r, "column_name") is { } col && SourceSql.Get(r, "comment") is { } c)
                    res.Items.Add(new(s, t, col, SourceKind.Description, "description", c));
        });

        await Section("Tags", "IMPORTED PRIVILEGES on database SNOWFLAKE (account_usage.tag_references)",
            "Grant IMPORTED PRIVILEGES on database SNOWFLAKE to the connection's role.", "tags need Snowflake Enterprise edition or higher", async () =>
        {
            var rows = await _sql.QueryAsync(
                "SELECT object_schema, object_name, column_name, tag_name, tag_value FROM snowflake.account_usage.tag_references " +
                $"WHERE object_database = {SourceSql.Lit(_database)} AND object_deleted IS NULL AND domain IN ('TABLE', 'COLUMN')", ct);
            foreach (var r in rows)
                if (SourceSql.Get(r, "object_schema") is { } s && SourceSql.Get(r, "object_name") is { } t && SourceSql.Get(r, "tag_name") is { } n)
                    res.Items.Add(new(s, t, SourceSql.Get(r, "column_name"), SourceKind.Tag, n, r.GetValueOrDefault("tag_value") ?? ""));
        });

        await Section("Source access", $"USAGE on database {_database}", fixUsage, null, async () =>
        {
            var rows = await _sql.QueryAsync($"SELECT grantee, table_schema, table_name, privilege_type FROM {Q("TABLE_PRIVILEGES")} WHERE table_schema <> 'INFORMATION_SCHEMA'", ct);
            foreach (var r in rows)
                if (SourceSql.Get(r, "table_schema") is { } s && SourceSql.Get(r, "table_name") is { } t && SourceSql.Get(r, "grantee") is { } g && SourceSql.Get(r, "privilege_type") is { } p)
                    res.Items.Add(new(s, t, null, SourceKind.Grant, g, p));
        });
        return res;
    }
}

public sealed record BigQueryTableInfo(string Dataset, string Table, string? Description, IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> ColumnDescriptions);
public sealed record BigQueryAspect(string Dataset, string Table, string? Column, string Name, string? Value);
public sealed record BigQueryGrant(string Dataset, string Principal, string Role);

/// <summary>Thrown by the Dataplex lookup when Dataplex is not enabled on the project.</summary>
public sealed class DataplexNotEnabledException : Exception
{
    public DataplexNotEnabledException(string message) : base(message) { }
}

/// <summary>Thrown after the Dataplex lookup when it read some tables but others were refused or failed: carries what was read.</summary>
public sealed class DataplexPartialException : Exception
{
    public List<BigQueryAspect> Aspects { get; }
    public int Denied { get; }
    public int Failed { get; }
    public DataplexPartialException(List<BigQueryAspect> aspects, int denied, int failed) : base("Dataplex could not be read for some tables")
    { Aspects = aspects; Denied = denied; Failed = failed; }
}

/// <summary>
/// What the BigQuery reader needs from the API, one item per call (the live one reads; the tests use a fake), so the reader
/// can isolate failures: a dataset or table that is refused becomes a named skip and the rest still syncs.
/// </summary>
public interface IBigQueryCatalogApi
{
    /// <summary>The datasets to read (the connection's dataset only, when it names one).</summary>
    Task<List<string>> ListDatasetsAsync(CancellationToken ct);
    /// <summary>Table names in one dataset.</summary>
    Task<List<string>> ListTablesAsync(string dataset, CancellationToken ct);
    /// <summary>One table's description, labels and column descriptions.</summary>
    Task<BigQueryTableInfo> GetTableAsync(string dataset, string table, CancellationToken ct);
    /// <summary>One dataset's access list.</summary>
    Task<List<BigQueryGrant>> GetDatasetAccessAsync(string dataset, CancellationToken ct);
    /// <summary>Dataplex aspects; throws <see cref="DataplexNotEnabledException"/> when Dataplex is off.</summary>
    Task<List<BigQueryAspect>> ListAspectsAsync(IReadOnlyList<BigQueryTableInfo> tables, CancellationToken ct);
}

/// <summary>BigQuery: table and column descriptions, labels, dataset access and (where enabled) Dataplex aspects.</summary>
public sealed class BigQueryCatalogReader : ISourceCatalogReader
{
    private const string MetadataFix = "Grant the BigQuery Metadata Viewer role (roles/bigquery.metadataViewer) to the service account.";
    private readonly IBigQueryCatalogApi _api;
    public BigQueryCatalogReader(IBigQueryCatalogApi api) { _api = api; }
    public string Platform => "BigQuery";

    /// <summary>
    /// Runs one read; a failure becomes a skip (classified, no raw error text) and the caller carries on. Cancellation of the
    /// run still stops it; a timeout of one call (cancelled without the run's token) is just that item's skip.
    /// </summary>
    private static async Task<(bool Ok, T? Value)> Try<T>(SourceReadResult res, string area, string privilege, Func<Task<T>> read, CancellationToken ct)
    {
        try { return (true, await read()); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            res.Skips.Add(SourceSql.Classify(area, ex, privilege, MetadataFix));
            return (false, default);
        }
    }

    public async Task<SourceReadResult> ReadAsync(CancellationToken ct)
    {
        var res = new SourceReadResult();
        var tables = new List<BigQueryTableInfo>();

        var (listed, datasets) = await Try(res, "Datasets", "bigquery.datasets.get (dataset list)", () => _api.ListDatasetsAsync(ct), ct);
        foreach (var ds in listed ? datasets! : new List<string>())
        {
            ct.ThrowIfCancellationRequested();
            var (ok, names) = await Try(res, $"Descriptions and labels: dataset {ds}", "bigquery.tables.list", () => _api.ListTablesAsync(ds, ct), ct);
            if (ok)
                foreach (var name in names!)
                {
                    ct.ThrowIfCancellationRequested();
                    var (got, t) = await Try(res, $"Descriptions and labels: table {ds}.{name}", "bigquery.tables.get", () => _api.GetTableAsync(ds, name, ct), ct);
                    if (got && t != null) tables.Add(t);
                }

            var (accessOk, grants) = await Try(res, $"Source access: dataset {ds}", "bigquery.datasets.get", () => _api.GetDatasetAccessAsync(ds, ct), ct);
            if (accessOk)
                foreach (var g in grants!)
                    foreach (var t in tables.Where(t => t.Dataset == g.Dataset))
                        res.Items.Add(new(t.Dataset, t.Table, null, SourceKind.Grant, g.Principal, g.Role));
        }

        foreach (var t in tables)
        {
            if (!string.IsNullOrWhiteSpace(t.Description)) res.Items.Add(new(t.Dataset, t.Table, null, SourceKind.Description, "description", t.Description));
            foreach (var (k, v) in t.Labels)
            {
                res.Items.Add(new(t.Dataset, t.Table, null, SourceKind.Tag, k, v));
                if (k is "owner" or "data_owner" && !string.IsNullOrWhiteSpace(v)) res.Items.Add(new(t.Dataset, t.Table, null, SourceKind.Owner, "owner", v));
            }
            foreach (var (col, d) in t.ColumnDescriptions)
                if (!string.IsNullOrWhiteSpace(d)) res.Items.Add(new(t.Dataset, t.Table, col, SourceKind.Description, "description", d));
        }

        try
        {
            foreach (var a in await _api.ListAspectsAsync(tables, ct))
                res.Items.Add(new(a.Dataset, a.Table, a.Column, SourceKind.Tag, "aspect:" + a.Name, a.Value ?? ""));
        }
        catch (DataplexNotEnabledException)
        {
            res.Skips.Add(new SourceSkip("Dataplex aspects", "Dataplex is not enabled on this project", "Enable the Dataplex API and grant roles/dataplex.catalogViewer to read aspects; labels and descriptions still sync."));
        }
        catch (DataplexPartialException p)
        {
            foreach (var a in p.Aspects) res.Items.Add(new(a.Dataset, a.Table, a.Column, SourceKind.Tag, "aspect:" + a.Name, a.Value ?? ""));
            if (p.Denied > 0) res.Skips.Add(new SourceSkip("Dataplex aspects", $"Permission denied on Dataplex for {p.Denied} table(s) (missing dataplex.entries.get)", "Grant roles/dataplex.catalogViewer on those tables' project or entry group."));
            if (p.Failed > 0) res.Skips.Add(new SourceSkip("Dataplex aspects", $"Dataplex did not answer for {p.Failed} table(s)", "Check that Dataplex is available, then sync again."));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            res.Skips.Add(SourceSql.Classify("Dataplex aspects", ex, "dataplex.entries.get", "Grant roles/dataplex.catalogViewer to the service account."));
        }
        return res;
    }
}

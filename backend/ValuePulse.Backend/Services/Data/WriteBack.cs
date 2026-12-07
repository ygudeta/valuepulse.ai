using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.Data;

/// <summary>
/// The grid's work (calculated columns, filters, search, column choice) arrives as one DuckDB SELECT over the
/// placeholder table <c>__vp_source__</c>; with the user's query in place of the placeholder.</summary>
public sealed record WriteBackRequest(string SourceSql, string Transform, string Target, string Kind);
public sealed record WriteBackResult(long Id, string Kind, string Target, string Statement);

/// <summary>
/// Sigma-style write-back: saves what was shaped in Explorer's grid back to the source system as a view (stores the
/// logic) or a table (stores the rows, CREATE TABLE AS). The DuckDB SQL is transpiled to the source dialect by SQLGlot,
/// must be read-only (checked fail-closed), and the target is a plain identifier that must not exist yet — nothing is
/// ever replaced or dropped. Each save is recorded (audit trail and lineage edge source table → saved object).
/// </summary>
public sealed class WriteBackService
{
    public const string Placeholder = "__vp_source__";
    /// <summary>Oracle words that stay quoted (unquoted they are keywords).</summary>
    private static readonly HashSet<string> OracleReserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "access", "add", "all", "alter", "and", "any", "as", "asc", "audit", "between", "by", "char", "check", "cluster", "column", "comment",
        "compress", "connect", "create", "current", "date", "decimal", "default", "delete", "desc", "distinct", "drop", "else", "exclusive",
        "exists", "file", "float", "for", "from", "grant", "group", "having", "identified", "immediate", "in", "increment", "index", "initial",
        "insert", "integer", "intersect", "into", "is", "level", "like", "lock", "long", "maxextents", "minus", "mlslabel", "mode", "modify",
        "noaudit", "nocompress", "not", "nowait", "null", "number", "of", "offline", "on", "online", "option", "or", "order", "pctfree",
        "prior", "public", "raw", "rename", "resource", "revoke", "row", "rowid", "rownum", "rows", "select", "session", "set", "share", "size",
        "smallint", "start", "successful", "synonym", "sysdate", "table", "then", "to", "trigger", "uid", "union", "unique", "update", "user",
        "validate", "values", "varchar", "varchar2", "view", "whenever", "where", "with",
    };

    /// <summary>Where the first SELECT outside any parentheses, string or comment starts (-1: none).</summary>
    internal static int TopLevelSelect(string sql)
    {
        var depth = 0;
        for (var i = 0; i < sql.Length; i++)
        {
            var c = sql[i];
            if (c is '\'' or '"' or '[')
            {
                var close = c == '[' ? ']' : c;
                i = sql.IndexOf(close, i + 1);
                if (i < 0) return -1;
            }
            else if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-') { i = sql.IndexOf('\n', i); if (i < 0) return -1; }
            else if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*') { i = sql.IndexOf("*/", i, StringComparison.Ordinal); if (i < 0) return -1; i++; }
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (depth == 0 && i + 6 <= sql.Length && string.Compare(sql, i, "SELECT", 0, 6, StringComparison.OrdinalIgnoreCase) == 0
                     && (i == 0 || !char.IsLetterOrDigit(sql[i - 1]) && sql[i - 1] != '_')
                     && (i + 6 == sql.Length || !char.IsLetterOrDigit(sql[i + 6]) && sql[i + 6] != '_'))
                return i;
        }
        return -1;
    }
    private static readonly Regex Part = new("^[A-Za-z_][A-Za-z0-9_]{0,127}$", RegexOptions.Compiled);

    private readonly AppDbContext _db;
    private readonly ArangoGraphService _arango;
    private readonly SqlGlotClient _glot;
    private readonly PostgresRepository _pg;
    private readonly MySQLRepository _mysql;
    private readonly SQLServerRepository _mssql;
    private readonly OracleRepository _oracle;
    private readonly DatabricksRepository _databricks;
    private readonly BigQueryRepository _bigquery;
    private readonly SnowflakeRepository _snowflake;
    private readonly ILogger<WriteBackService> _log;
    private readonly PublishedLineageService _lineage;

    public WriteBackService(AppDbContext db, ArangoGraphService arango, SqlGlotClient glot, PostgresRepository pg, MySQLRepository mysql,
        SQLServerRepository mssql, OracleRepository oracle, DatabricksRepository databricks, BigQueryRepository bigquery, SnowflakeRepository snowflake, ILogger<WriteBackService> log,
        PublishedLineageService lineage, ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog? audit = null)
    { _db = db; _arango = arango; _glot = glot; _pg = pg; _mysql = mysql; _mssql = mssql; _oracle = oracle; _databricks = databricks; _bigquery = bigquery; _snowflake = snowflake; _log = log; _lineage = lineage; _audit = audit; }

    private readonly ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog? _audit;

    private static string? DialectOf(string? platform) => platform?.ToLowerInvariant() switch
    {
        "postgresql" => SqlDialectMapper.ToSqlGlotString(SqlDialect.Postgres),
        "mysql" => SqlDialectMapper.ToSqlGlotString(SqlDialect.MySQL),
        "mssql" => SqlDialectMapper.ToSqlGlotString(SqlDialect.TSQL),
        "oracledb" => SqlDialectMapper.ToSqlGlotString(SqlDialect.Oracle),
        "databricks" => SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks),
        "bigquery" => SqlDialectMapper.ToSqlGlotString(SqlDialect.BigQuery),
        "snowflake" => SqlDialectMapper.ToSqlGlotString(SqlDialect.Snowflake),
        _ => null,
    };

    /// <summary>Builds the statement without running it (shown to the user before saving).</summary>
    public async Task<(string Statement, string Target, ConnectionDB Connection)> PrepareAsync(string repositoryId, WriteBackRequest req, CancellationToken ct)
    {
        var kind = req.Kind?.ToLowerInvariant();
        if (kind is not ("view" or "table")) throw new InvalidOperationException("Save as a view or a table.");
        var vertex = await _arango.GetDatabaseByTableIdAsync("Table/" + repositoryId);
        if (vertex?.ConnectionId == null) throw new KeyNotFoundException("The table's source connection was not found.");
        var connection = await _db.Connections.FindAsync(new object[] { long.Parse(vertex.ConnectionId) }, ct)
            ?? throw new KeyNotFoundException("The table's source connection was not found.");
        var platform = connection.PlatformName?.ToLowerInvariant();
        var dialect = DialectOf(platform) ?? throw new InvalidOperationException($"Saving back is not available for {connection.PlatformName} yet.");

        // target: 1–3 plain identifiers; SQL Server and PostgreSQL create in the connected database (schema.name)
        var parts = (req.Target ?? "").Trim().Split('.');
        if (parts.Length is < 1 or > 3 || parts.Any(p => !Part.IsMatch(p)))
            throw new InvalidOperationException("Use letters, digits and underscores for the name, e.g. schema.revenue_by_route.");
        // SQL Server and PostgreSQL create in the connected database; BigQuery in the connection's project (dataset.name)
        if (platform is "mssql" or "postgresql" or "bigquery" && parts.Length == 3) parts = parts[1..];
        if (platform == "bigquery" && parts.Length != 2) throw new InvalidOperationException("Use dataset.name for BigQuery, e.g. vp_gold.revenue_by_month.");
        var target = string.Join(".", parts);

        var body = await BuildSelectAsync(connection, dialect, req.SourceSql, req.Transform, ct);

        var statement = kind == "view"
            ? $"CREATE VIEW {target} AS\n{body}"
            : platform == "mssql"
                ? $"SELECT * INTO {target} FROM (\n{body}\n) AS vp_saved"
                : $"CREATE TABLE {target} AS\n{body}";
        return (statement, target, connection);
    }

    /// <summary>
    /// The grid's steps (DuckDB SQL over __vp_source__) as one read-only SELECT in the source's dialect, with the user's
    /// query in place of the placeholder. Used to save (view / table) and to run the grid in the warehouse.
    /// </summary>
    private async Task<string> BuildSelectAsync(ConnectionDB connection, string dialect, string? sourceSql, string? transformSql, CancellationToken ct)
    {
        var source = (sourceSql ?? "").Trim().TrimEnd(';').Trim();
        var transform = (transformSql ?? "").Trim();
        // one statement: a semicolon inside a comment or a string ("…in order; it stops…", 'a;b') doesn't make two
        var code = Regex.Replace(source, @"--[^\n]*|/\*[\s\S]*?\*/|'(?:[^']|'')*'|""(?:[^""]|"""")*""|`[^`]*`", " ");
        if (source.Length == 0 || code.Contains(';')) throw new InvalidOperationException("The query must be a single SELECT.");
        if (Regex.Matches(transform, Placeholder).Count < 1) throw new InvalidOperationException("The grid steps are not valid.");

        // the grid's DuckDB SQL in the source's dialect, then the user's query in place of the placeholder
        string body;
        try { body = (await _glot.TranspileAsync(new TranspileRequest { Sql = transform, SourceDialect = "duckdb", TargetDialect = dialect }, ct)).TranspiledSql; }
        catch (Exception ex) { throw new InvalidOperationException("The grid steps could not be translated to " + connection.PlatformName + ": " + ex.Message); }
        // Oracle and Snowflake store unquoted names in capitals: the grid's quoted lowercase names ("player_api_id",
        // "orders") would miss the query's columns (PLAYER_API_ID, ORDERS), so simple lowercase names go unquoted;
        // names that need quotes keep them
        if (dialect is "oracle" or "snowflake")
            body = Regex.Replace(body, "\"([a-z][a-z0-9_$#]{0,127})\"", m => OracleReserved.Contains(m.Groups[1].Value) ? m.Value : m.Groups[1].Value);
        // SQL Server can't nest a WITH query in a derived table: its WITH steps go first and its final SELECT becomes the
        // __vp_source__ step (CTE bodies sit in parentheses, so the first SELECT outside them is the final one)
        var at = dialect is "tsql" && Regex.IsMatch(source, @"^\s*WITH\b", RegexOptions.IgnoreCase) ? TopLevelSelect(source) : -1;
        if (at > 0)
        {
            var final = source[at..].TrimEnd().TrimEnd(';');
            if (!Regex.IsMatch(final, @"\bTOP\s*\(?\d|\bOFFSET\s+\d+\s+ROWS", RegexOptions.IgnoreCase))
                final = Regex.Replace(final, @"\bORDER\s+BY\s+[^()]*$", "", RegexOptions.IgnoreCase);
            body = Regex.Replace(body, $@"[`""\[]?{Placeholder}[`""\]]?", Placeholder);
            body = source[..at].TrimEnd() + ",\n" + Placeholder + " AS (\n" + final + "\n)\n" + body;
        }
        else
        {
            // a derived table needs an alias in MySQL and SQL Server (Oracle takes one without AS); one the steps already
            // give it (FROM __vp_source__ t, or quoted as Snowflake writes it: "__vp_source__" AS "s") is kept
            var alias = dialect == "oracle" ? " vp_source" : " AS vp_source";
            const string next = @"(?!\s+(?:AS\s+)?(?!(?:WHERE|GROUP|ORDER|LIMIT|JOIN|LEFT|RIGHT|INNER|FULL|CROSS|ON|UNION|HAVING|WINDOW|QUALIFY|OFFSET|FETCH|EXCEPT|INTERSECT|MINUS|PIVOT|UNPIVOT|SAMPLE|TABLESAMPLE)\b)[A-Za-z_""`\[])";
            // the placeholder as the dialect wrote it ("__vp_source__" in Snowflake) → bare, so its alias is seen
            body = Regex.Replace(body, $@"[`""\[]{Placeholder}[`""\]]", Placeholder);
            body = Regex.Replace(body, $@"[`""\[]?{Placeholder}[`""\]]?{next}", "(\n" + source + "\n)" + alias, RegexOptions.IgnoreCase);
            body = Regex.Replace(body, $@"[`""\[]?{Placeholder}[`""\]]?", "(\n" + source + "\n)");
        }

        bool safe;
        try { safe = await _glot.QuerySafeAsync(body, dialect, ct); }
        catch (Exception ex) { _log.LogWarning(ex, "Write-back safety check unavailable"); safe = false; }
        if (!safe) throw new InvalidOperationException("Only read-only queries can be saved or run from the grid.");
        return body;

    }

    /// <summary>Warehouse mode: the grid's view of a table as a read-only SELECT on its own connection.</summary>
    public async Task<string> PrepareReadAsync(string repositoryId, string sourceSql, string transform, CancellationToken ct)
    {
        var vertex = await _arango.GetDatabaseByTableIdAsync("Table/" + repositoryId);
        if (vertex?.ConnectionId == null) throw new KeyNotFoundException("The table's source connection was not found.");
        var connection = await _db.Connections.FindAsync(new object[] { long.Parse(vertex.ConnectionId) }, ct)
            ?? throw new KeyNotFoundException("The table's source connection was not found.");
        var dialect = DialectOf(connection.PlatformName?.ToLowerInvariant())
            ?? throw new InvalidOperationException($"Running the grid in {connection.PlatformName} is not available yet.");
        return await BuildSelectAsync(connection, dialect, sourceSql, transform, ct);
    }

    /// <summary>Runs one statement on a connection with its own driver (DDL or DML; callers build and check it).</summary>
    public async Task ExecuteAsync(ConnectionDB connection, string statement, CancellationToken ct)
    {
        switch (connection.PlatformName?.ToLowerInvariant())
        {
            case "postgresql": await _pg.ExecuteStatementAsync(connection, statement, ct); break;
            case "mysql": await _mysql.ExecuteStatementAsync(connection, statement, ct); break;
            case "mssql": await _mssql.ExecuteStatementAsync(connection, statement, ct); break;
            case "oracledb": await _oracle.ExecuteStatementAsync(connection, statement, ct); break;
            case "databricks": await _databricks.ExecuteStatementAsync(connection, statement, ct); break;
            case "bigquery": await _bigquery.ExecuteStatementAsync(connection, statement, ct); break;
            case "snowflake": await _snowflake.ExecuteStatementAsync(connection, statement, ct); break;
            default: throw new InvalidOperationException($"Writing to {connection.PlatformName} is not available yet.");
        }
    }

    /// <summary>Schemas of the table's database (from the catalog), for choosing where to save.</summary>
    public async Task<List<string>> SchemasAsync(string tableKey)
    {
        var list = await _arango.GetSiblingTablesAsync(tableKey.Split('/').Last());
        return list.Select(t => t.Schema).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
    }

    /// <summary>Whether a table or view with this full name is already in the catalog next to the table.</summary>
    public async Task<bool> ExistsAsync(string tableKey, string target)
    {
        var list = await _arango.GetSiblingTablesAsync(tableKey.Split('/').Last());
        return list.Any(t => t.FullName != null && (t.FullName.Equals(target, StringComparison.OrdinalIgnoreCase)
            || t.FullName.EndsWith("." + target, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Lineage of a saved view/table: the tables its statement reads (the Explorer table and any joined ones), and the
    /// column flows SQLGlot finds in the statement, recorded under the name the catalog will give the new object.
    /// </summary>
    private async Task RecordLineageAsync(string repositoryId, ConnectionDB connection, string target, string kind, string statement, long writeBackId,
        long companyId, long userId, CancellationToken ct, WriteBackRequest? req = null)
    {
        try
        {
            var table = await _arango.GetVertexByKeyAsync<ValuePulse.Backend.Models.Graph.TableVertex>("Table", repositoryId.Split('/').Last());
            var srcFull = table?.FullName ?? table?.Name ?? "";
            var src = srcFull.Split('.');
            var t = target.Split('.');
            var platform = connection.PlatformName?.ToLowerInvariant();
            var full = platform == "bigquery" ? (src.Length >= 3 ? src[0] + "." : "") + target
                : string.Join(".", (src.Length > t.Length ? src[..(src.Length - t.Length)] : Array.Empty<string>()).Concat(t));
            if (platform is "snowflake" or "oracledb") full = full.ToUpperInvariant();
            var f = full.Split('.');
            var dialect = DialectOf(platform) ?? "";
            var entries = await ValuePulse.Backend.Repository.Helper.SqlColumnLineage.ForTableAsync(_glot, new[] { statement }, dialect,
                f.Length >= 3 ? string.Join(".", f[..^2]) : "", f.Length >= 2 ? f[^2] : "", f[^1], null, ct);
            string Name(ValuePulse.Backend.Models.Graph.DTO.ColumnInfo? c)
            {
                var parts = new[] { c?.TableInfo?.CatalogName, c?.TableInfo?.SchemaName, c?.TableInfo?.Name }.Where(x => !string.IsNullOrEmpty(x)).ToArray();
                var n = string.Join(".", parts);
                // the Explorer table under its catalog name when the statement names it shorter
                return srcFull.Length > 0 && (srcFull.Equals(n, StringComparison.OrdinalIgnoreCase) || srcFull.EndsWith("." + n, StringComparison.OrdinalIgnoreCase)) ? srcFull : n;
            }
            var columns = entries.Where(e => e.SourceColumn?.Name != null && e.TargetColumn?.Name != null)
                .Select(e => new PublishedColumnFlow { SourceTable = Name(e.SourceColumn), SourceColumn = e.SourceColumn.Name, TargetColumn = e.TargetColumn.Name })
                .Where(c => c.SourceTable.Length > 0).ToList();
            // The combined statement hides the query behind SELECT * (columns trace to "*"): trace the grid's steps over
            // __vp_source__ and the query separately, then join them (step column ← query column ← table column)
            if (req != null && (columns.Count == 0 || columns.Any(c => c.SourceColumn == "*")))
            {
                var steps = await ValuePulse.Backend.Repository.Helper.SqlColumnLineage.ForTableAsync(_glot,
                    new[] { $"CREATE VIEW vp_target AS {req.Transform}" }, "duckdb", "", "", "vp_target", null, ct);
                var query = await ValuePulse.Backend.Repository.Helper.SqlColumnLineage.ForTableAsync(_glot,
                    new[] { $"CREATE VIEW vp_source AS {req.SourceSql.Trim().TrimEnd(';')}" }, dialect, "", "", "vp_source", null, ct);
                var composed = new List<PublishedColumnFlow>();
                foreach (var e in steps.Where(e => e.SourceColumn?.Name != null && e.TargetColumn?.Name != null))
                {
                    var via = e.SourceColumn.Name;
                    // the query's column of that name, or a SELECT * passing the table's column through
                    var origins = query.Where(q => string.Equals(q.TargetColumn?.Name, via, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (origins.Count == 0) origins = query.Where(q => q.TargetColumn?.Name == "*" || q.SourceColumn?.Name == "*")
                        .Select(q => new ValuePulse.Backend.Models.Graph.DTO.ColumnLineageEntry { SourceColumn = new ValuePulse.Backend.Models.Graph.DTO.ColumnInfo { TableInfo = q.SourceColumn?.TableInfo, Name = via } }).ToList();
                    if (origins.Count == 0 && query.Count == 0)
                        origins = new() { new ValuePulse.Backend.Models.Graph.DTO.ColumnLineageEntry { SourceColumn = new ValuePulse.Backend.Models.Graph.DTO.ColumnInfo { Name = via } } };
                    foreach (var o in origins)
                    {
                        var tableName = o.SourceColumn?.TableInfo == null ? srcFull : Name(o.SourceColumn);
                        composed.Add(new PublishedColumnFlow
                        {
                            SourceTable = string.IsNullOrEmpty(tableName) ? srcFull : tableName, SourceColumn = o.SourceColumn?.Name ?? via,
                            TargetColumn = e.TargetColumn.Name,
                            Derived = !string.Equals(e.TargetColumn.Name, via, StringComparison.OrdinalIgnoreCase),
                        });
                    }
                }
                if (composed.Count > 0) columns = composed.GroupBy(c => (c.SourceTable.ToLowerInvariant(), c.SourceColumn.ToLowerInvariant(), c.TargetColumn.ToLowerInvariant())).Select(g => g.First()).ToList();
            }
            var by = await _db.Users.Where(u => u.Id == userId).Select(u => u.Name).FirstOrDefaultAsync(ct);
            await _lineage.RecordAsync(new PublishedLineageDoc
            {
                CompanyId = companyId, TargetKind = kind, Target = full, ConnectionId = connection.Id,
                ProducerKind = "explorer", ProducerId = $"writeback-{writeBackId}", ProducerName = $"Explorer · saved {kind}",
                Detail = $"{(kind == "view" ? "CREATE VIEW" : "CREATE TABLE AS")} on {connection.Name}",
                Sources = new[] { srcFull }.Concat(columns.Select(c => c.SourceTable)).ToList(), Columns = columns, By = by,
            });
            await _lineage.RefreshCatalogAsync(connection.Id, companyId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Lineage for saved {Target} not recorded", LogSafe.Clean(target));
        }
    }

    public async Task<WriteBackResult> SaveAsync(string repositoryId, WriteBackRequest req, long companyId, long userId, CancellationToken ct)
    {
        var (statement, target, connection) = await PrepareAsync(repositoryId, req, ct);
        try { await ExecuteAsync(connection, statement, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Write-back to {Target} on connection {Connection} failed: {Error}", LogSafe.Clean(target), connection.Id, ex.Message);
            throw new InvalidOperationException(connection.PlatformName + ": " + ex.Message);
        }
        var row = new WriteBackDb
        {
            CompanyId = companyId, ConnectionId = connection.Id, SourceRepositoryId = repositoryId,
            Kind = req.Kind.ToLowerInvariant(), Target = target, Statement = statement, CreatedBy = userId,
        };
        _db.WriteBacks.Add(row);
        await _db.SaveChangesAsync(ct);
        await RecordLineageAsync(repositoryId, connection, target, req.Kind.ToLowerInvariant(), statement, row.Id, companyId, userId, ct, req);
        _log.LogInformation("Write-back: user {User} created {Kind} {Target} on connection {Connection}", userId, LogSafe.Clean(row.Kind), LogSafe.Clean(target), connection.Id);
        try
        {
            if (_audit != null)
                await _audit.WriteAsync(companyId, "Connection", connection.Id.ToString(), userId, "writeback." + row.Kind, true, "writeback",
                    detail: $"{target}: {(statement.Length > 380 ? statement[..380] + "…" : statement)}", collapse: false, ct: ct);
        }
        catch (Exception ex) { _log.LogWarning(ex, "Write-back audit event failed"); }
        return new WriteBackResult(row.Id, row.Kind, target, statement);
    }
}

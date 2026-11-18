using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;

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

    public WriteBackService(AppDbContext db, ArangoGraphService arango, SqlGlotClient glot, PostgresRepository pg, MySQLRepository mysql,
        SQLServerRepository mssql, OracleRepository oracle, DatabricksRepository databricks, BigQueryRepository bigquery, SnowflakeRepository snowflake, ILogger<WriteBackService> log)
    { _db = db; _arango = arango; _glot = glot; _pg = pg; _mysql = mysql; _mssql = mssql; _oracle = oracle; _databricks = databricks; _bigquery = bigquery; _snowflake = snowflake; _log = log; }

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
        if (source.Length == 0 || source.Contains(';')) throw new InvalidOperationException("The query must be a single SELECT.");
        if (Regex.Matches(transform, Placeholder).Count < 1) throw new InvalidOperationException("The grid steps are not valid.");

        // the grid's DuckDB SQL in the source's dialect, then the user's query in place of the placeholder
        string body;
        try { body = (await _glot.TranspileAsync(new TranspileRequest { Sql = transform, SourceDialect = "duckdb", TargetDialect = dialect }, ct)).TranspiledSql; }
        catch (Exception ex) { throw new InvalidOperationException("The grid steps could not be translated to " + connection.PlatformName + ": " + ex.Message); }
        // Oracle stores unquoted names in capitals: the grid's quoted lowercase names ("player_api_id") would miss the
        // query's columns (PLAYER_API_ID), so simple lowercase names go unquoted; names that need quotes keep them
        if (dialect == "oracle")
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
        else body = Regex.Replace(body, $@"[`""\[]?{Placeholder}[`""\]]?", "(\n" + source + "\n)");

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

    public async Task<WriteBackResult> SaveAsync(string repositoryId, WriteBackRequest req, long companyId, long userId, CancellationToken ct)
    {
        var (statement, target, connection) = await PrepareAsync(repositoryId, req, ct);
        try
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
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Write-back to {Target} on connection {Connection} failed: {Error}", target, connection.Id, ex.Message);
            throw new InvalidOperationException(connection.PlatformName + ": " + ex.Message);
        }
        var row = new WriteBackDb
        {
            CompanyId = companyId, ConnectionId = connection.Id, SourceRepositoryId = repositoryId,
            Kind = req.Kind.ToLowerInvariant(), Target = target, Statement = statement, CreatedBy = userId,
        };
        _db.WriteBacks.Add(row);
        await _db.SaveChangesAsync(ct);
        _log.LogInformation("Write-back: user {User} created {Kind} {Target} on connection {Connection}", userId, row.Kind, target, connection.Id);
        return new WriteBackResult(row.Id, row.Kind, target, statement);
    }
}

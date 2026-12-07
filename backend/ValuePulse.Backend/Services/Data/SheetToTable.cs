using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.Data;

public sealed record SheetToTableRequest(long ConnectionId, string Target, string? Sheet);
public sealed record SheetToTableResult(long Id, string Target, string Sheet, int Rows, List<string> Columns, bool Replaced, string Statement);
public sealed record SheetTargetSuggestion(long? ConnectionId, string Target, List<SheetTargetConnection> Connections);
public sealed record SheetTargetConnection(long Id, string Name, string Platform);

/// <summary>
/// Sigma-style input table: a WorkIQ spreadsheet sheet (with the columns and formulas people added) saved to a source
/// system as a table. The sheet is read from the stored file (formula results as the editor saved them), column types
/// are inferred, the table is created in the chosen connection and the rows are bulk-loaded with each platform's fast
/// path. Saving the same sheet again replaces only the table it created before; any other existing object is refused.
/// Recorded in WriteBacks (audit, lineage file → table).
/// </summary>
public sealed class SheetToTableService
{
    public static readonly string[] Platforms = { "postgresql", "mysql", "mssql", "oracledb", "snowflake", "bigquery", "databricks" };
    private static readonly Regex Part = new("^[A-Za-z_][A-Za-z0-9_]{0,127}$", RegexOptions.Compiled);
    private static readonly CultureInfo CI = CultureInfo.InvariantCulture;

    private readonly AppDbContext _db;
    private readonly WorkIqService _files;
    private readonly ArangoGraphService _arango;
    private readonly RepositoryService _repos;
    private readonly PostgresRepository _pg;
    private readonly MySQLRepository _mysql;
    private readonly SQLServerRepository _mssql;
    private readonly OracleRepository _oracle;
    private readonly SnowflakeRepository _snowflake;
    private readonly BigQueryRepository _bigquery;
    private readonly DatabricksRepository _databricks;
    private readonly ILogger<SheetToTableService> _log;

    public SheetToTableService(AppDbContext db, WorkIqService files, ArangoGraphService arango, RepositoryService repos, PostgresRepository pg, MySQLRepository mysql,
        SQLServerRepository mssql, OracleRepository oracle, SnowflakeRepository snowflake, BigQueryRepository bigquery, DatabricksRepository databricks, ILogger<SheetToTableService> log)
    {
        _db = db; _files = files; _arango = arango; _repos = repos; _pg = pg; _mysql = mysql; _mssql = mssql; _oracle = oracle;
        _snowflake = snowflake; _bigquery = bigquery; _databricks = databricks; _log = log;
    }

    public static string SourceKey(Guid fileId) => "workiq_file:" + fileId;

    /// <summary>Where to save by default: the connection (and schema) of what the workbook was built from.</summary>
    public async Task<SheetTargetSuggestion> SuggestAsync(long companyId, long userId, Guid fileId, CancellationToken ct)
    {
        var f = await _files.GetAsync(companyId, userId, fileId, ct);
        var conns = await _db.Connections.AsNoTracking().Where(c => c.CompanyId == companyId && Platforms.Contains(c.PlatformName!.ToLower()))
            .OrderBy(c => c.Name).Select(c => new SheetTargetConnection(c.Id, c.Name!, c.PlatformName!.ToLower())).ToListAsync(ct);
        var name = Regex.Replace(Path.GetFileNameWithoutExtension(f.Name).ToLowerInvariant(), "[^a-z0-9_]+", "_").Trim('_');
        if (name.Length == 0 || char.IsDigit(name[0])) name = "sheet_" + name;
        name = name.Length > 60 ? name[..60] : name;

        // a previous save of this file: same place again
        var last = await _db.WriteBacks.AsNoTracking().Where(w => w.CompanyId == companyId && w.SourceRepositoryId == SourceKey(fileId)).OrderByDescending(w => w.CreatedDate).FirstOrDefaultAsync(ct);
        if (last != null) return new SheetTargetSuggestion(last.ConnectionId, last.Target, conns);

        string? tableId = null; long? connectionId = null;
        var links = await _db.AssetLinks.AsNoTracking().Where(l => l.CompanyId == companyId && l.TargetKind == "workiq_file" && l.TargetId == fileId.ToString()).ToListAsync(ct);
        tableId = links.FirstOrDefault(l => l.SourceKind == "table")?.SourceId;
        if (tableId == null && links.FirstOrDefault(l => l.SourceKind == "product") is { } pl && long.TryParse(pl.SourceId, out var pid))
        {
            var p = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid, ct);
            var asset = p == null ? null : p.Kit == "360" && p.Assets?.Count > 0
                ? await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.Assets.First(), ct) : p;
            tableId = asset?.RepositoryId; connectionId = asset?.ConnectionId;
        }
        var prefix = "";
        if (tableId != null)
        {
            var repo = await _repos.GetRepositoryLightAsync("Table/" + tableId);
            var parts = (repo?.Path ?? "").Split('.');
            if (parts.Length > 1) prefix = string.Join(".", parts[..^1]) + ".";
            if (connectionId == null && (await _arango.GetDatabaseByTableIdAsync("Table/" + tableId))?.ConnectionId is { } cid && long.TryParse(cid, out var c2)) connectionId = c2;
        }
        if (connectionId != null && conns.All(c => c.Id != connectionId)) connectionId = null;
        return new SheetTargetSuggestion(connectionId, prefix + name, conns);
    }

    public async Task<SheetToTableResult> SaveAsync(long companyId, long userId, ClaimsPrincipal user, Guid fileId, SheetToTableRequest req, CancellationToken ct)
    {
        if (!JwtScopeClaims.HasScope(user, "repositories", "repositoryWriteBack"))
            throw new WorkIqException(403, "Saving to a database needs the Repository Write Back permission.");
        var f = await _files.GetAsync(companyId, userId, fileId, ct);
        if (WorkIqService.Rank(f.Role) < WorkIqService.Editor) throw new WorkIqException(403, "You need edit access to this file.");
        var connection = await _db.Connections.FirstOrDefaultAsync(c => c.Id == req.ConnectionId && c.CompanyId == companyId, ct)
            ?? throw new WorkIqException(404, "Connection not found.");
        var platform = connection.PlatformName?.ToLowerInvariant() ?? "";
        if (!Platforms.Contains(platform)) throw new WorkIqException(400, $"Saving to {connection.PlatformName} is not available.");

        var parts = (req.Target ?? "").Trim().Split('.');
        if (parts.Length is < 1 or > 3 || parts.Any(p => !Part.IsMatch(p)))
            throw new WorkIqException(400, "Use letters, digits and underscores for the name, e.g. schema.my_table.");
        if (platform is "mssql" or "postgresql" or "bigquery" && parts.Length == 3) parts = parts[1..];
        if (platform == "bigquery" && parts.Length != 2) throw new WorkIqException(400, "Use dataset.name for BigQuery.");
        var target = string.Join(".", parts);

        SheetTable sheet;
        var (stream, _, _) = await _files.ReadAsync(companyId, userId, fileId, ct);
        await using (stream)
        {
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);
            ms.Position = 0;
            sheet = SheetReader.Read(ms, req.Sheet);
        }
        if (sheet.Rows.Count == 0) throw new WorkIqException(400, "The sheet has a header but no rows.");

        var cols = ColumnNames(sheet.Columns, platform);
        var ddl = $"CREATE TABLE {target} (\n  " + string.Join(",\n  ", cols.Select((c, i) => $"{Q(platform, c)} {TypeOf(platform, sheet.Types[i])}")) + "\n)";

        // replace only what this file created before
        var previous = await _db.WriteBacks.FirstOrDefaultAsync(w => w.CompanyId == companyId && w.ConnectionId == connection.Id && w.Kind == "table"
            && w.Target == target && w.SourceRepositoryId == SourceKey(fileId), ct);
        try
        {
            if (previous != null) await ExecAsync(connection, platform, $"DROP TABLE {target}", ct);
            await ExecAsync(connection, platform, ddl, ct);
            await LoadAsync(connection, platform, target, parts, cols, sheet, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not WorkIqException)
        {
            _log.LogWarning("Sheet to table {Target} on connection {Connection} failed: {Error}", LogSafe.Clean(target), connection.Id, ex.Message);
            throw new WorkIqException(400, connection.PlatformName + ": " + ex.Message);
        }

        var row = previous ?? new WriteBackDb { CompanyId = companyId, ConnectionId = connection.Id, SourceRepositoryId = SourceKey(fileId), Kind = "table", Target = target };
        row.Statement = ddl + $"\n-- {sheet.Rows.Count} rows from sheet \"{sheet.Sheet}\" of {f.Name}";
        row.CreatedBy = userId; row.CreatedDate = DateTime.UtcNow;
        if (previous == null) _db.WriteBacks.Add(row);
        await _db.SaveChangesAsync(ct);
        _log.LogInformation("Sheet to table: user {User} saved {Rows} rows of {File} to {Target} on connection {Connection}", userId, sheet.Rows.Count, fileId, LogSafe.Clean(target), connection.Id);
        return new SheetToTableResult(row.Id, target, sheet.Sheet, sheet.Rows.Count, cols, previous != null, row.Statement);
    }

    // ---------------------------------------------------------------- dialects

    private static List<string> ColumnNames(List<string> names, string platform)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return names.Select(n =>
        {
            var s = Regex.Replace(n, "[^A-Za-z0-9_]+", "_").Trim('_');
            if (s.Length == 0 || char.IsDigit(s[0])) s = "c_" + s;
            if (s.Length > 60) s = s[..60];
            s = platform is "oracledb" or "snowflake" ? s.ToUpperInvariant() : s.ToLowerInvariant();
            var u = s;
            for (var k = 2; !seen.Add(u); k++) u = $"{s}_{k}";
            return u;
        }).ToList();
    }

    private static string Q(string platform, string id) => platform switch
    {
        "mysql" or "bigquery" or "databricks" => $"`{id}`",
        "mssql" => $"[{id}]",
        _ => $"\"{id}\"",
    };

    private static string TypeOf(string p, SheetType t) => t switch
    {
        SheetType.Integer => p switch { "oracledb" => "NUMBER(19)", "bigquery" => "INT64", _ => "BIGINT" },
        SheetType.Number => p switch { "postgresql" => "DOUBLE PRECISION", "mssql" => "FLOAT", "oracledb" => "BINARY_DOUBLE", "snowflake" => "FLOAT", "bigquery" => "FLOAT64", _ => "DOUBLE" },
        SheetType.Timestamp => p switch { "mysql" => "DATETIME", "mssql" => "DATETIME2", "snowflake" => "TIMESTAMP_NTZ", "bigquery" => "DATETIME", _ => "TIMESTAMP" },
        SheetType.Boolean => p switch { "mssql" => "BIT", "oracledb" => "NUMBER(1)", "bigquery" => "BOOL", _ => "BOOLEAN" },
        _ => p switch { "mssql" => "NVARCHAR(MAX)", "oracledb" => "VARCHAR2(4000 CHAR)", "snowflake" => "VARCHAR", "bigquery" or "databricks" => "STRING", _ => "TEXT" },
    };

    private Task ExecAsync(ConnectionDB c, string platform, string sql, CancellationToken ct) => platform switch
    {
        "postgresql" => _pg.ExecuteStatementAsync(c, sql, ct),
        "mysql" => _mysql.ExecuteStatementAsync(c, sql, ct),
        "mssql" => _mssql.ExecuteStatementAsync(c, sql, ct),
        "oracledb" => _oracle.ExecuteStatementAsync(c, sql, ct),
        "snowflake" => _snowflake.ExecuteStatementAsync(c, sql, ct),
        "bigquery" => _bigquery.ExecuteStatementAsync(c, sql, ct),
        _ => _databricks.ExecuteStatementAsync(c, sql, ct),
    };

    // ---------------------------------------------------------------- loading

    private async Task LoadAsync(ConnectionDB c, string platform, string target, string[] parts, List<string> cols, SheetTable sheet, CancellationToken ct)
    {
        var colList = string.Join(", ", cols.Select(x => Q(platform, x)));
        switch (platform)
        {
            case "postgresql":
            {
                // binary COPY: the fastest way into PostgreSQL
                await using var conn = (NpgsqlConnection)_pg.CreateConnection(c);
                await conn.OpenAsync(ct);
                await using var w = await conn.BeginBinaryImportAsync($"COPY {target} ({colList}) FROM STDIN (FORMAT BINARY)", ct);
                var types = sheet.Types.Select(t => t switch
                {
                    SheetType.Integer => NpgsqlDbType.Bigint, SheetType.Number => NpgsqlDbType.Double, SheetType.Timestamp => NpgsqlDbType.Timestamp,
                    SheetType.Boolean => NpgsqlDbType.Boolean, _ => NpgsqlDbType.Text,
                }).ToArray();
                foreach (var r in sheet.Rows)
                {
                    await w.StartRowAsync(ct);
                    for (var i = 0; i < r.Length; i++)
                        if (r[i] == null) await w.WriteNullAsync(ct); else await w.WriteAsync(r[i], types[i], ct);
                }
                await w.CompleteAsync(ct);
                return;
            }
            case "mssql":
            {
                await using var conn = (Microsoft.Data.SqlClient.SqlConnection)_mssql.CreateConnection(c);
                await conn.OpenAsync(ct);
                var dt = new System.Data.DataTable();
                for (var i = 0; i < cols.Count; i++)
                    dt.Columns.Add(cols[i], sheet.Types[i] switch
                    {
                        SheetType.Integer => typeof(long), SheetType.Number => typeof(double), SheetType.Timestamp => typeof(DateTime),
                        SheetType.Boolean => typeof(bool), _ => typeof(string),
                    });
                foreach (var r in sheet.Rows) dt.Rows.Add(r.Select(v => v ?? DBNull.Value).ToArray());
                using var bulk = new Microsoft.Data.SqlClient.SqlBulkCopy(conn) { DestinationTableName = target, BatchSize = 10_000, BulkCopyTimeout = 600 };
                for (var i = 0; i < cols.Count; i++) bulk.ColumnMappings.Add(i, cols[i]);
                await bulk.WriteToServerAsync(dt, ct);
                return;
            }
            case "oracledb":
            {
                // array binding: one round trip per 5,000 rows
                await using var conn = (Oracle.ManagedDataAccess.Client.OracleConnection)_oracle.CreateConnection(c);
                await conn.OpenAsync(ct);
                foreach (var chunk in sheet.Rows.Chunk(5_000))
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.BindByName = false;
                    cmd.CommandText = $"INSERT INTO {target} ({colList}) VALUES ({string.Join(", ", cols.Select((_, i) => ":p" + i))})";
                    cmd.ArrayBindCount = chunk.Length;
                    for (var i = 0; i < cols.Count; i++)
                    {
                        var (type, values) = sheet.Types[i] switch
                        {
                            SheetType.Integer => (Oracle.ManagedDataAccess.Client.OracleDbType.Int64, chunk.Select(r => r[i] ?? (object)DBNull.Value).ToArray()),
                            SheetType.Number => (Oracle.ManagedDataAccess.Client.OracleDbType.BinaryDouble, chunk.Select(r => r[i] ?? (object)DBNull.Value).ToArray()),
                            SheetType.Timestamp => (Oracle.ManagedDataAccess.Client.OracleDbType.TimeStamp, chunk.Select(r => r[i] ?? (object)DBNull.Value).ToArray()),
                            SheetType.Boolean => (Oracle.ManagedDataAccess.Client.OracleDbType.Int16, chunk.Select(r => r[i] is bool b ? (object)(short)(b ? 1 : 0) : DBNull.Value).ToArray()),
                            _ => (Oracle.ManagedDataAccess.Client.OracleDbType.Varchar2, chunk.Select(r => r[i] is string s ? (object)(s.Length > 4000 ? s[..4000] : s) : DBNull.Value).ToArray()),
                        };
                        cmd.Parameters.Add(new Oracle.ManagedDataAccess.Client.OracleParameter(":p" + i, type) { Value = values });
                    }
                    await cmd.ExecuteNonQueryAsync(ct);
                }
                return;
            }
            case "mysql":
            {
                // multi-row INSERT with parameters
                await using var conn = _mysql.CreateConnection(c);
                await conn.OpenAsync(ct);
                var per = Math.Max(1, Math.Min(1_000, 60_000 / Math.Max(1, cols.Count)));
                foreach (var chunk in sheet.Rows.Chunk(per))
                {
                    await using var cmd = conn.CreateCommand();
                    var sb = new StringBuilder($"INSERT INTO {target} ({colList}) VALUES ");
                    for (var r = 0; r < chunk.Length; r++)
                    {
                        sb.Append(r == 0 ? "(" : ",(");
                        for (var i = 0; i < cols.Count; i++)
                        {
                            var name = $"@p{r}_{i}";
                            sb.Append(i == 0 ? name : "," + name);
                            var p = cmd.CreateParameter(); p.ParameterName = name; p.Value = chunk[r][i] ?? DBNull.Value; cmd.Parameters.Add(p);
                        }
                        sb.Append(')');
                    }
                    cmd.CommandText = sb.ToString();
                    cmd.CommandTimeout = 600;
                    await cmd.ExecuteNonQueryAsync(ct);
                }
                return;
            }
            case "bigquery":
            {
                // a CSV load job (free, also in the sandbox)
                var ms = new MemoryStream();
                await using (var sw = new StreamWriter(ms, new UTF8Encoding(false), 1 << 16, leaveOpen: true))
                {
                    await sw.WriteLineAsync(string.Join(",", cols));
                    foreach (var r in sheet.Rows) await sw.WriteLineAsync(string.Join(",", r.Select(Csv)));
                }
                ms.Position = 0;
                await _bigquery.UploadCsvAsync(c, parts[0], parts[1], ms, ct);
                return;
            }
            case "snowflake":
            {
                // Snowflake's bulk path: a CSV to the table's stage (PUT) and COPY INTO — compiles in moments, unlike a
                // large INSERT (array binding spent ~98 s of 100 compiling on an XSMALL warehouse)
                var csv = Path.Combine(Path.GetTempPath(), "vp-sheet-" + Guid.NewGuid().ToString("N") + ".csv");
                try
                {
                    await using (var sw = new StreamWriter(csv, false, new UTF8Encoding(false), 1 << 16))
                        foreach (var r in sheet.Rows) await sw.WriteLineAsync(string.Join(",", r.Select(Csv)));
                    var stage = parts.Length switch { 3 => $"@{parts[0]}.{parts[1]}.%{parts[2]}", 2 => $"@{parts[0]}.%{parts[1]}", _ => $"@%{parts[0]}" };
                    await using var conn = _snowflake.CreateConnection(c);
                    await conn.OpenAsync(ct);
                    foreach (var sql in new[]
                    {
                        $"PUT 'file://{csv}' {stage} AUTO_COMPRESS=TRUE OVERWRITE=TRUE",
                        $"COPY INTO {target} ({colList}) FROM {stage} FILE_FORMAT = (TYPE = CSV FIELD_OPTIONALLY_ENCLOSED_BY = '\"' EMPTY_FIELD_AS_NULL = TRUE) PURGE = TRUE",
                    })
                    {
                        await using var cmd = conn.CreateCommand();
                        cmd.CommandText = sql; cmd.CommandTimeout = 600;
                        // the driver runs PUT (file transfer) only synchronously
                        await Task.Run(() => cmd.ExecuteNonQuery(), ct);
                    }
                }
                finally { try { File.Delete(csv); } catch { } }
                return;
            }
            default:
            {
                // Snowflake and Databricks: multi-row INSERT … VALUES in large batches (Snowflake allows 16,384 rows per
                // VALUES list); one Snowflake session for all of them
                await using var sf = platform == "snowflake" ? _snowflake.CreateConnection(c) : null;
                if (sf != null) await sf.OpenAsync(ct);
                foreach (var chunk in sheet.Rows.Chunk(platform == "snowflake" ? 15_000 : 5_000))
                {
                    var sql = $"INSERT INTO {target} ({colList}) VALUES\n" + string.Join(",\n", chunk.Select(r => "(" + string.Join(", ", r.Select(v => Lit(platform, v))) + ")"));
                    if (sf != null)
                    {
                        await using var cmd = sf.CreateCommand();
                        cmd.CommandText = sql; cmd.CommandTimeout = 600;
                        await cmd.ExecuteNonQueryAsync(ct);
                    }
                    else await _databricks.ExecuteStatementAsync(c, sql, ct);
                }
                return;
            }
        }
    }

    private static string Csv(object? v) => v switch
    {
        null => "",
        bool b => b ? "true" : "false",
        long l => l.ToString(CI),
        double d => double.IsFinite(d) ? d.ToString("R", CI) : "",
        DateTime t => t.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CI),
        _ => "\"" + v.ToString()!.Replace("\"", "\"\"") + "\"",
    };

    private static string Lit(string platform, object? v) => v switch
    {
        null => "NULL",
        bool b => b ? "TRUE" : "FALSE",
        long l => l.ToString(CI),
        double d => double.IsFinite(d) ? d.ToString("R", CI) : "NULL",
        DateTime t => (platform == "databricks" ? "TIMESTAMP " : "") + "'" + t.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CI) + "'",
        _ => "'" + v.ToString()!.Replace("\\", "\\\\").Replace("'", "\\'") + "'",
    };
}

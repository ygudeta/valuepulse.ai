using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;

namespace ValuePulse.Backend.API.Services.Data;

/// <summary>A table a statement reads, with its size from the catalog.</summary>
public sealed record EstimatedTable(string Name, string? FullName, long? Rows);

/// <summary>
/// What a statement will cost before it runs: the tables it reads and their row counts (catalog), the bytes BigQuery
/// would scan and their price (a dry run), and warnings about shapes that read far more than needed.
/// </summary>
public sealed record QueryEstimate(
    string Platform,
    List<EstimatedTable> Tables,
    long? Rows,
    long? Bytes,
    decimal? CostUsd,
    List<string> Warnings,
    bool Exact);

/// <summary>
/// Cost before you run (Explorer): the same answer for every warehouse — tables and rows from the catalog — and the exact
/// bytes and price where the warehouse can say without running (BigQuery's dry run). Nothing here runs the query.
/// </summary>
public sealed class QueryEstimateService
{
    private readonly AppDbContext _db;
    private readonly ArangoGraphService _graph;
    private readonly SqlGlotClient _glot;
    private readonly BigQueryRepository _bigQuery;
    private readonly IConfiguration _config;
    private readonly ILogger<QueryEstimateService> _log;

    public QueryEstimateService(AppDbContext db, ArangoGraphService graph, SqlGlotClient glot, BigQueryRepository bigQuery,
        IConfiguration config, ILogger<QueryEstimateService> log)
    { _db = db; _graph = graph; _glot = glot; _bigQuery = bigQuery; _config = config; _log = log; }

    private static string Dialect(string? platform) => platform switch
    {
        "mssql" => "tsql",
        "oracledb" => "oracle",
        "postgresql" => "postgres",
        "mariadb" => "mysql", // sqlglot has no MariaDB dialect (it answered 400 to "mariadb")
        _ => platform ?? "postgres",
    };

    public async Task<QueryEstimate> EstimateAsync(string tableKey, string sql, CancellationToken ct)
    {
        sql = (sql ?? "").Trim().TrimEnd(';');
        var database = await _graph.GetDatabaseByTableIdAsync("Table/" + tableKey)
            ?? throw new KeyNotFoundException("The table's database was not found.");
        var connection = long.TryParse(database.ConnectionId, out var cid)
            ? await _db.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid, ct)
            : null;
        var platform = connection?.PlatformName?.ToLowerInvariant() ?? "";

        // the tables the statement reads (sqlglot), matched to the catalog by name within this database
        var names = new List<string>();
        try
        {
            var meta = await _glot.ExtractMetadataAsync(new SQLRequest { Sql = sql, Dialect = Dialect(platform) }, ct);
            names = (meta?.Tables ?? new()).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim('`', '"', '[', ']')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) { _log.LogDebug(ex, "Estimate: tables could not be read from the statement"); }
        var tables = new List<EstimatedTable>();
        if (names.Count > 0)
        {
            var found = await _graph.TablesNamedInDatabaseAsync(database.Id ?? ("Database/" + database.Key), names);
            var lower = sql.ToLowerInvariant();
            foreach (var name in names)
            {
                var candidates = found.Where(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
                // several schemas can hold the same name: the one the statement qualifies (schema.table) wins
                var pick = candidates.FirstOrDefault(t => t.FullName != null &&
                               lower.Contains(string.Join('.', t.FullName.Split('.').TakeLast(2)).ToLowerInvariant()))
                           ?? candidates.FirstOrDefault();
                tables.Add(new EstimatedTable(name, pick?.FullName, pick?.RowCount));
            }
        }
        long? rows = tables.Any(t => t.Rows != null) ? tables.Max(t => t.Rows ?? 0) : null;

        // BigQuery says exactly what it would scan, without running
        long? bytes = null;
        decimal? cost = null;
        var exact = false;
        if (platform == "bigquery" && connection != null)
        {
            try
            {
                bytes = await _bigQuery.DryRunBytesAsync(connection, sql, ct);
                var perTiB = _config.GetValue<decimal?>("Query:BigQueryUsdPerTiB") ?? 6.25m;
                cost = bytes == null ? null : Math.Round(bytes.Value / 1_099_511_627_776m * perTiB, 6);
                exact = bytes != null;
            }
            catch (Exception ex) { _log.LogDebug(ex, "BigQuery dry run failed"); }
        }

        return new QueryEstimate(platform, tables, rows, bytes, cost, Warnings(sql, rows), exact);
    }

    /// <summary>Shapes that read far more than they need, in words.</summary>
    internal static List<string> Warnings(string sql, long? rows)
    {
        var w = new List<string>();
        var s = Regex.Replace(sql, @"--[^\n]*|/\*[\s\S]*?\*/", " ");
        var limited = Regex.IsMatch(s, @"\bLIMIT\s+\d|\bTOP\s*\(?\d|\bFETCH\s+(FIRST|NEXT)\s+\d|\bSAMPLE\b|\bTABLESAMPLE\b", RegexOptions.IgnoreCase);
        var filtered = Regex.IsMatch(s, @"\bWHERE\b", RegexOptions.IgnoreCase);
        var star = Regex.IsMatch(s, @"\bSELECT\s+(DISTINCT\s+)?\*", RegexOptions.IgnoreCase);
        var big = rows is > 1_000_000;
        if (star && !limited && big)
            w.Add($"SELECT * reads every column of {rows:N0} rows: pick the columns you need or add a LIMIT.");
        else if (!limited && !filtered && rows is > 10_000_000)
            w.Add($"No WHERE or LIMIT: this reads all {rows:N0} rows.");
        if (Regex.IsMatch(s, @"\bCROSS\s+JOIN\b", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(s, @"\bFROM\s+[\w.`""\[\]-]+(\s+(AS\s+)?\w+)?\s*,\s*[\w.`""\[\]-]+", RegexOptions.IgnoreCase))
            w.Add("A cross join (tables listed with commas, or CROSS JOIN) multiplies rows: join them ON a key.");
        if (Regex.IsMatch(s, @"\bORDER\s+BY\b", RegexOptions.IgnoreCase) && !limited && big)
            w.Add("Sorting every row without a LIMIT is slow on a table this size.");
        return w;
    }
}

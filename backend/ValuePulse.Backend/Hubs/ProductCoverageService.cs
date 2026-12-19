using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>
/// How far a data product's data reaches in time: the latest value of its main date column (the biggest table's best
/// date column, e.g. flight_date). Taken from the latest column profile when there is one, else one read-only
/// <c>SELECT MAX(col)</c> with a short timeout. Cached per product (6 hours; 30 minutes when unknown). Only asked for
/// questions about now, so ordinary questions never pay for it.
/// </summary>
public sealed class ProductCoverageService
{
    private static readonly ConcurrentDictionary<long, (DateTime At, PulseFanOut.Coverage Coverage)> Cache = new();

    private readonly AppDbContext _db;
    private readonly ArangoGraphService _graph;
    private readonly IServiceProvider _sp;
    private readonly ILogger<ProductCoverageService> _log;

    public ProductCoverageService(AppDbContext db, ArangoGraphService graph, IServiceProvider sp, ILogger<ProductCoverageService> log)
    {
        _db = db; _graph = graph; _sp = sp; _log = log;
    }

    private sealed class DateColumn
    {
        public string? Table { get; set; }
        public string? FullName { get; set; }
        public long RowCount { get; set; }
        public string? Name { get; set; }
        public string? DataType { get; set; }
        public string? Kind { get; set; }
        public string? ProfileMax { get; set; }
        public string? ProfileMin { get; set; }
    }

    /// <summary>Never throws: unknown reach is a valid answer (the router then treats the data as not covering now).</summary>
    public async Task<PulseFanOut.Coverage> GetAsync(long productId, CancellationToken ct)
    {
        if (Cache.TryGetValue(productId, out var hit) && hit.At > DateTime.UtcNow.AddHours(hit.Coverage.Until == null ? -0.5 : -6))
            return hit.Coverage;
        var coverage = new PulseFanOut.Coverage();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            coverage = await ComputeAsync(productId, cts.Token) ?? coverage;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.LogInformation("Data coverage of product {Product} unknown: {Error}", productId, ex.Message);
        }
        Cache[productId] = (DateTime.UtcNow, coverage);
        return coverage;
    }

    private async Task<PulseFanOut.Coverage?> ComputeAsync(long productId, CancellationToken ct)
    {
        var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId, ct);
        if (product == null) return null;
        var ids = product.Kit == "360" && product.Assets?.Count > 0 ? product.Assets : new List<long> { product.Id };
        var assets = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id) && p.RepositoryId != null)
            .Select(p => new { p.RepositoryId, p.ConnectionId }).ToListAsync(ct);
        if (assets.Count == 0) return null;

        const string aql = @"FOR id IN @ids LET t = DOCUMENT(CONCAT('Table/', id)) FILTER t != null
            FOR c IN 1..1 OUTBOUND t._id HasColumn
              LET dt = LOWER(c.dataType || '') LET kind = c.classification.attributeKey
              FILTER CONTAINS(dt, 'date') OR CONTAINS(dt, 'time') OR kind IN ['class.date', 'class.timestamp']
              LET lp = FIRST(FOR ps IN 1..1 INBOUND c._id PROFILE_OF SORT ps.profiledAt DESC LIMIT 1 RETURN { mx: ps.maxValue, mn: ps.minValue })
              RETURN { Table: id, FullName: t.fullName, RowCount: t.rowCount || 0, Name: c.name, DataType: c.dataType, Kind: kind, ProfileMax: lp.mx, ProfileMin: lp.mn }";
        var cols = await _graph.QueryAsync<DateColumn>(aql, new Dictionary<string, object> { ["ids"] = assets.Select(a => a.RepositoryId!).ToList() });
        var best = cols.Where(c => !string.IsNullOrWhiteSpace(c.Name) && Score(c) > 0)
            .OrderByDescending(c => c.RowCount).ThenByDescending(Score).FirstOrDefault();
        if (best == null) return null;
        var coverage = new PulseFanOut.Coverage { Column = best.Name, Table = best.FullName };

        if (ParseDate(best.ProfileMax) is DateTime fromProfile)
        {
            coverage.Until = fromProfile;
            // the first recorded day too (the analyst is told the whole range to answer for)
            coverage.From = ParseDate(best.ProfileMin);
            return coverage;
        }

        // one read-only MAX on the product's own connection
        var connectionId = assets.FirstOrDefault(a => a.RepositoryId == best.Table)?.ConnectionId;
        if (connectionId == null || string.IsNullOrWhiteSpace(best.FullName)) return coverage;
        var conn = await _db.Connections.FindAsync(new object[] { connectionId.Value }, ct);
        if (conn == null) return coverage;
        var platform = (conn.PlatformName ?? "").ToLowerInvariant();
        var dialect = platform == "oracledb" ? "oracle" : platform == "mssql" ? "tsql" : platform;
        var col = QuotedColumnFixer.QuoteIdentifier(best.Name!, dialect);
        var sql = $"SELECT MAX({col}) AS vp_max, MIN({col}) AS vp_min FROM {TableNameQuoter.Quote(best.FullName!, dialect)}";
        var request = new QueryRequestModel { Input = sql, UserId = "PulseIQ coverage", SessionId = $"coverage-{Guid.NewGuid():N}", DatabaseId = conn.Id.ToString(), Dialect = dialect, Limit = 1 };
        var result = platform switch
        {
            "postgresql" => await _sp.GetRequiredService<PostgresRepository>().ExecutePostgresQueryAsync(conn, request, ct),
            "mysql" or "mariadb" => await _sp.GetRequiredService<MySQLRepository>().ExecuteMySqlQueryAsync(conn, request, ct),
            "clickhouse" => await _sp.GetRequiredService<ClickHouseRepository>().ExecuteClickHouseQueryAsync(conn, request, ct),
            "oracledb" => await _sp.GetRequiredService<OracleRepository>().ExecuteOracleQueryAsync(conn, request, ct),
            "mssql" => await _sp.GetRequiredService<SQLServerRepository>().ExecuteSqlServerQueryAsync(conn, request, ct),
            "databricks" => await _sp.GetRequiredService<DatabricksRepository>().ExecuteQuery(conn, request, ct),
            "snowflake" => await _sp.GetRequiredService<SnowflakeRepository>().ExecuteQuery(conn, request, ct),
            "bigquery" => await _sp.GetRequiredService<BigQueryRepository>().ExecuteQuery(conn, request, ct),
            _ => null,
        };
        var row = result?.Output?.Rows?.Data?.FirstOrDefault();
        coverage.Until = ParseDate(row?.FirstOrDefault()?.ToString());
        coverage.From = ParseDate(row?.Skip(1).FirstOrDefault()?.ToString());
        _log.LogInformation("Data coverage of product {Product}: {Column} up to {Until}", productId, best.Name, coverage.Until);
        return coverage;
    }

    /// <summary>The main date column: an event or record date, not a birthday, expiry or planned (future) time.</summary>
    private static int Score(DateColumn c)
    {
        var n = (c.Name ?? "").ToLowerInvariant();
        if (c.Kind is "class.date_of_birth" || Regex.IsMatch(n, @"birth|dob|expir|valid_to|due|deadline|end|until|planned|eta|etd")) return 0;
        var s = c.Kind == "class.date" ? 3 : c.Kind == "class.timestamp" ? 2 : 1;
        if (Regex.IsMatch(n, @"(^|_|\s)(date|day)(_|\s|$)")) s += 2;
        if (Regex.IsMatch(n, @"crs_|sched|scheduled")) s -= 1;
        return Math.Max(s, 1);
    }

    public static DateTime? ParseDate(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        if (DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)) return d;
        // epoch seconds or milliseconds
        if (long.TryParse(t, out var n) && n > 100_000_000)
            return n > 10_000_000_000 ? DateTimeOffset.FromUnixTimeMilliseconds(n).UtcDateTime : DateTimeOffset.FromUnixTimeSeconds(n).UtcDateTime;
        return null;
    }
}

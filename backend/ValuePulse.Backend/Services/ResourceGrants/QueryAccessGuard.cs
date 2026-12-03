using Microsoft.EntityFrameworkCore;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// A query is opened on one table but its SQL can reach any table on that connection (joins, sub-queries, other
/// statements). Every table the script touches is found with SQLGlot (CTEs left out, read vs written), matched to the
/// catalog of the same connection, and checked like the table itself: <c>repositoryQuery</c> to read,
/// <c>repositoryWriteBack</c> to write. Fails closed: SQL that can't be parsed, a table that isn't in the catalog,
/// and statements such as GRANT are refused.
/// </summary>
public interface IQueryAccessGuard
{
    /// <returns>null when allowed; otherwise why not, in plain words.</returns>
    Task<string?> DenyReasonAsync(string tableKey, string? sql, string? engine, ClaimsPrincipal user, CancellationToken ct = default);
}

public sealed class QueryAccessGuard : IQueryAccessGuard
{
    /// <summary>catalog views anyone may read: they describe objects, they hold no business data</summary>
    private static readonly HashSet<string> SystemSchemas = new(StringComparer.OrdinalIgnoreCase)
    {
        "information_schema", "pg_catalog", "sys", "performance_schema", "mysql", "all_tables", "account_usage",
    };
    /// <summary>statements never run from a query editor</summary>
    private static readonly HashSet<string> Refused = new(StringComparer.OrdinalIgnoreCase) { "grant", "revoke", "command" };

    private readonly ITableAccessGuard _tables;
    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _config;
    private readonly ILogger<QueryAccessGuard> _log;

    public QueryAccessGuard(ITableAccessGuard tables, ArangoGraphService arango, AppDbContext db, IHttpClientFactory http, IConfiguration config, ILogger<QueryAccessGuard> log)
    { _tables = tables; _arango = arango; _db = db; _http = http; _config = config; _log = log; }

    private sealed class Parsed
    {
        [JsonPropertyName("tables")] public List<Ref> Tables { get; set; } = new();
        [JsonPropertyName("statements")] public List<string> Statements { get; set; } = new();
    }

    private sealed class Ref
    {
        [JsonPropertyName("catalog")] public string? Catalog { get; set; }
        [JsonPropertyName("db")] public string? Db { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("full")] public string Full { get; set; } = "";
        [JsonPropertyName("read")] public bool Read { get; set; }
        [JsonPropertyName("write")] public bool Write { get; set; }
    }

    private sealed class CatalogTable
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("full")] public string? Full { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("schema")] public string? Schema { get; set; }
        [JsonPropertyName("db")] public string? Db { get; set; }
        [JsonPropertyName("connectionId")] public string? ConnectionId { get; set; }
    }

    private static string Dialect(string? platform, string? engine)
    {
        if (!string.IsNullOrWhiteSpace(engine))
        {
            var e = engine.ToLowerInvariant();
            return e.Contains("trino") ? "trino" : e.Contains("spark") ? "spark" : e.Contains("duckdb") ? "duckdb" : "";
        }
        return (platform ?? "").ToLowerInvariant() switch
        {
            "databricks" => "databricks", "postgresql" => "postgres", "mysql" => "mysql", "oracledb" => "oracle",
            "mssql" => "tsql", "snowflake" => "snowflake", "bigquery" or "google bigquery" => "bigquery", _ => "",
        };
    }

    private static string Clean(string? s) => (s ?? "").Trim().Trim('"', '`', '[', ']').ToLowerInvariant();

    private static string[] Parts(CatalogTable t)
    {
        var full = string.IsNullOrWhiteSpace(t.Full) ? string.Join(".", new[] { t.Db, t.Schema, t.Name }.Where(x => !string.IsNullOrEmpty(x))) : t.Full!;
        return full.Split('.').Select(Clean).Where(x => x.Length > 0).ToArray();
    }

    public async Task<string?> DenyReasonAsync(string tableKey, string? sql, string? engine, ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sql)) return null;
        tableKey = tableKey.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? tableKey[6..] : tableKey;

        // the opened table, its connection, and every table of that connection
        var here = (await _arango.QueryAsync<CatalogTable>(
            "FOR t IN Table FILTER t._key == @k FOR s IN 1..1 INBOUND t HasTable FOR d IN 1..1 INBOUND s HasSchema LIMIT 1 " +
            "RETURN { key: t._key, full: t.fullName, name: t.name, schema: s.name, db: d.name, connectionId: TO_STRING(d.connectionId) }",
            new Dictionary<string, object> { { "k", tableKey } })).FirstOrDefault();
        if (here?.ConnectionId == null) return "Table not found.";
        var companyText = user.FindFirst("company_id")?.Value;
        var connectionId = long.Parse(here.ConnectionId);
        var connection = long.TryParse(companyText, out var companyId)
            ? await _db.Connections.FirstOrDefaultAsync(c => c.Id == connectionId && c.CompanyId == companyId, ct)
            : null;
        if (connection == null) return "Table not found.";

        Parsed parsed;
        try
        {
            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            var baseUrl = (_config["SqlGlot:BaseUrl"] ?? "").TrimEnd('/');
            var resp = await client.PostAsJsonAsync($"{baseUrl}/tables", new { sql, dialect = Dialect(connection.PlatformName, engine) }, ct);
            if (!resp.IsSuccessStatusCode)
                return "This query couldn't be checked (the SQL didn't parse), so it wasn't run. Check the syntax and try again.";
            parsed = await resp.Content.ReadFromJsonAsync<Parsed>(cancellationToken: ct) ?? new Parsed();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "SQL table check unavailable");
            return "The access check for queries is unavailable right now, so the query wasn't run. Try again shortly.";
        }

        var refused = parsed.Statements.FirstOrDefault(Refused.Contains);
        if (refused != null)
            return refused == "command"
                ? "This statement isn't allowed from ValuePulse (only queries and data changes the catalog can check)."
                : $"{refused.ToUpperInvariant()} isn't allowed from ValuePulse; manage source permissions in the source system.";
        if (parsed.Tables.Count == 0) return null;

        var catalog = await _arango.QueryAsync<CatalogTable>(
            "FOR d IN Database FILTER TO_STRING(d.connectionId) == @c FOR s IN 1..1 OUTBOUND d HasSchema FOR t IN 1..1 OUTBOUND s HasTable " +
            "RETURN { key: t._key, full: t.fullName, name: t.name, schema: s.name, db: d.name }",
            new Dictionary<string, object> { { "c", here.ConnectionId } });
        var hereParts = Parts(here);
        var hereDb = hereParts.Length >= 3 ? hereParts[^3] : null;
        var hereSchema = hereParts.Length >= 2 ? hereParts[^2] : null;

        foreach (var r in parsed.Tables)
        {
            var schema = Clean(r.Db);
            if (schema.Length > 0 && SystemSchemas.Contains(schema)) continue;
            var want = new[] { Clean(r.Catalog), schema, Clean(r.Name) }.Where(x => x.Length > 0).ToArray();
            bool Suffix(string[] parts, string[] w) => parts.Length >= w.Length && parts[^w.Length..].SequenceEqual(w);

            List<CatalogTable> matches;
            if (want.Length == 1)
            {
                // unqualified: the opened table's schema first, then its database
                matches = catalog.Where(t => { var p = Parts(t); return Suffix(p, new[] { hereSchema ?? "", want[0] }); }).ToList();
                if (matches.Count == 0) matches = catalog.Where(t => { var p = Parts(t); return p.Length > 0 && p[^1] == want[0] && (hereDb == null || p.Length < 3 || p[^3] == hereDb); }).ToList();
            }
            else
            {
                matches = catalog.Where(t => Suffix(Parts(t), want)).ToList();
                // an engine names the catalog its own way: fall back to schema.table
                if (matches.Count == 0 && want.Length == 3) matches = catalog.Where(t => Suffix(Parts(t), want[1..])).ToList();
            }
            if (matches.Count == 0)
                return $"{r.Full} isn't in the ValuePulse catalog for this connection, so access to it can't be checked. Ask a data engineer to refresh the connection's metadata.";

            foreach (var m in matches.DistinctBy(x => x.Key))
            {
                if (r.Read)
                {
                    var why = await _tables.DenyReasonAsync(m.Key, "repositoryQuery", user, ct);
                    if (why != null) return $"{r.Full}: {why}";
                }
                if (r.Write)
                {
                    var why = await _tables.DenyReasonAsync(m.Key, "repositoryWriteBack", user, ct);
                    if (why != null) return $"{r.Full}: you can't change this table. {why}";
                }
            }
        }
        return null;
    }
}

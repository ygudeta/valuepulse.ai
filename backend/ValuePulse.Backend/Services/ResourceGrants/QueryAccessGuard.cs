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
            "databricks" => "databricks", "postgresql" => "postgres", "mysql" or "mariadb" => "mysql", "clickhouse" => "clickhouse", "oracledb" => "oracle",
            "mssql" => "tsql", "snowflake" => "snowflake", "bigquery" or "google bigquery" => "bigquery", _ => "",
        };
    }

    private static string Clean(string? s) => (s ?? "").Trim().Trim('"', '`', '[', ']').ToLowerInvariant();

    private static string[] Parts(CatalogTable t)
    {
        var full = string.IsNullOrWhiteSpace(t.Full) ? string.Join(".", new[] { t.Db, t.Schema, t.Name }.Where(x => !string.IsNullOrEmpty(x))) : t.Full!;
        return full.Split('.').Select(Clean).Where(x => x.Length > 0).ToArray();
    }

    private static string EngineDialect(string? type) => type switch { "trino" => "trino", "spark" => "spark", _ => "duckdb" };

    /// <summary>The tables and statements of the script, parsed by SQLGlot in the first dialect that reads it.</summary>
    private async Task<(Parsed? Parsed, string? Error)> ParseAsync(string sql, IEnumerable<string> dialects, CancellationToken ct)
    {
        try
        {
            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            var baseUrl = (_config["SqlGlot:BaseUrl"] ?? "").TrimEnd('/');
            foreach (var dialect in dialects.Distinct())
            {
                var resp = await client.PostAsJsonAsync($"{baseUrl}/tables", new { sql, dialect }, ct);
                if (resp.IsSuccessStatusCode) return (await resp.Content.ReadFromJsonAsync<Parsed>(cancellationToken: ct) ?? new Parsed(), null);
            }
            return (null, "This query couldn't be checked (the SQL didn't parse), so it wasn't run. Check the syntax and try again.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "SQL table check unavailable");
            return (null, "The access check for queries is unavailable right now, so the query wasn't run. Try again shortly.");
        }
    }

    /// <summary>The composable engine the query runs on, only when it belongs to the caller's company.</summary>
    private async Task<ValuePulse.Backend.API.Services.Engines.ComposableEngineDoc?> EngineAsync(string key, long companyId)
    {
        try
        {
            return (await _arango.QueryAsync<ValuePulse.Backend.API.Services.Engines.ComposableEngineDoc>(
                "FOR e IN @@c FILTER e._key == @k AND e.companyId == @co RETURN e",
                new Dictionary<string, object> { { "@c", ValuePulse.Backend.API.Services.Engines.ComposableEngineService.Collection }, { "k", key }, { "co", companyId } })).FirstOrDefault();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Engine lookup failed");
            return null;
        }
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
        if (!long.TryParse(companyText, out var companyId)) return "Table not found.";
        var connectionId = long.Parse(here.ConnectionId);
        var connection = await _db.Connections.FirstOrDefaultAsync(c => c.Id == connectionId && c.CompanyId == companyId, ct);
        if (connection == null) return "Table not found.";

        // on a composable engine: its catalogs (this company's engine only) may name tables of other platforms
        ValuePulse.Backend.API.Services.Engines.ComposableEngineDoc? eng = null;
        var referenced = new List<ValuePulse.Backend.API.Services.Engines.EngineCatalog>();
        if (!string.IsNullOrWhiteSpace(engine))
        {
            eng = await EngineAsync(engine, companyId);
            if (eng == null) return "Engine not found.";
            referenced = ValuePulse.Backend.API.Services.Engines.EngineCatalogRefs.Referenced(sql, eng.Catalogs);
        }
        // a statement naming engine catalogs is in the engine's dialect; otherwise in the source's
        var dialects = eng == null ? new[] { Dialect(connection.PlatformName, null) }
            : referenced.Count > 0 ? new[] { EngineDialect(eng.Type), Dialect(connection.PlatformName, null) }
            : new[] { Dialect(connection.PlatformName, null), EngineDialect(eng.Type) };
        var (parsed, parseError) = await ParseAsync(sql, dialects, ct);
        if (parsed == null) return parseError;

        var refused = parsed.Statements.FirstOrDefault(Refused.Contains);
        if (refused != null)
            return refused == "command"
                ? "This statement isn't allowed from ValuePulse (only queries and data changes the catalog can check)."
                : $"{refused.ToUpperInvariant()} isn't allowed from ValuePulse; manage source permissions in the source system.";
        if (parsed.Tables.Count == 0) return null;

        List<CatalogTable>? catalog = null;
        var hereParts = Parts(here);
        var hereDb = hereParts.Length >= 3 ? hereParts[^3] : null;
        var hereSchema = hereParts.Length >= 2 ? hereParts[^2] : null;

        foreach (var r in parsed.Tables)
        {
            var schema = Clean(r.Db);
            if (schema.Length > 0 && SystemSchemas.Contains(schema)) continue;

            // catalog.namespace.table on the engine: the table ValuePulse registered for that catalog's source
            var engineCatalog = eng?.Catalogs.FirstOrDefault(c => string.Equals(c.Name, Clean(r.Catalog), StringComparison.OrdinalIgnoreCase));
            if (engineCatalog != null)
            {
                var why = await EngineTableDenyAsync(engineCatalog, r, companyId, user, ct);
                if (why != null) return why;
                continue;
            }

            catalog ??= await _arango.QueryAsync<CatalogTable>(
                "FOR d IN Database FILTER TO_STRING(d.connectionId) == @c FOR s IN 1..1 OUTBOUND d HasSchema FOR t IN 1..1 OUTBOUND s HasTable " +
                "RETURN { key: t._key, full: t.fullName, name: t.name, schema: s.name, db: d.name }",
                new Dictionary<string, object> { { "c", here.ConnectionId } });
            // split on dots like Parts(): a BigLake dataset ("lake.namespace") is two parts of the catalog's full name
            var want = new[] { Clean(r.Catalog), schema, Clean(r.Name) }.SelectMany(x => x.Split('.')).Select(Clean).Where(x => x.Length > 0).ToArray();
            bool Suffix(string[] parts, string[] w) => parts.Length >= w.Length && parts[^w.Length..].SequenceEqual(w);

            List<CatalogTable> matches;
            if (want.Length == 1)
            {
                // unqualified: the opened table's schema first, then its database
                matches = catalog.Where(t => { var p = Parts(t); return Suffix(p, new[] { hereSchema ?? "", want[0] }); }).ToList();
                if (matches.Count == 0) matches = catalog.Where(t => { var p = Parts(t); return p.Length > 0 && p[^1] == want[0] && (hereDb == null || p.Length < 3 || p[^3] == hereDb); }).ToList();
            }
            else
                // a three-part name must name this connection's database: another catalog's schema.table is a different
                // table (engine catalogs are matched above, by their own names)
                matches = catalog.Where(t => Suffix(Parts(t), want)).ToList();
            if (matches.Count == 0)
                return eng != null && want.Length == 3
                    ? $"{r.Full} isn't a table of {eng.Name}'s catalogs ({string.Join(", ", eng.Catalogs.Select(c => c.Name))}) or of this connection, so access to it can't be checked. Name tables as catalog.namespace.table."
                    : $"{r.Full} isn't in the ValuePulse catalog for this connection, so access to it can't be checked. Ask a data engineer to refresh the connection's metadata.";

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

    private sealed class RegisteredTable
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("full")] public string? Full { get; set; }
        [JsonPropertyName("connectionId")] public string? ConnectionId { get; set; }
    }

    /// <summary>
    /// An engine table (catalog.namespace.table) checked like the ValuePulse table it is: the catalog's connection (this
    /// company's), the table registered under the catalog's warehouse + namespace + name on that connection (or another
    /// connection to the same workspace / account / project), and repositoryQuery on it. Engine runs are read-only.
    /// </summary>
    private async Task<string?> EngineTableDenyAsync(ValuePulse.Backend.API.Services.Engines.EngineCatalog cat, Ref r, long companyId, ClaimsPrincipal user, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Db))
            return $"{r.Full}: name engine tables as {cat.Name}.namespace.table.";
        if (r.Write) return $"{r.Full}: composable engines only read; this statement would change it.";
        var all = await _db.Connections.AsNoTracking().Where(c => c.CompanyId == companyId).ToListAsync(ct);
        var conn = all.FirstOrDefault(c => c.Id == cat.ConnectionId);
        if (conn == null) return $"{r.Full}: catalog {cat.Name} isn't connected to a source of your company.";
        var key = ValuePulse.Backend.API.Services.Engines.EngineCatalogRefs.SourceKey(conn);
        var ids = all.Where(c => c.Id == conn.Id || ValuePulse.Backend.API.Services.Engines.EngineCatalogRefs.SourceKey(c) == key).Select(c => c.Id.ToString()).ToList();
        var name = Clean(r.Name);
        var candidates = await _arango.QueryAsync<RegisteredTable>(
            "FOR d IN Database FILTER TO_STRING(d.connectionId) IN @ids FOR s IN 1..1 OUTBOUND d HasSchema FOR t IN 1..1 OUTBOUND s HasTable " +
            "FILTER LOWER(t.name) == @n RETURN { key: t._key, full: t.fullName ? t.fullName : CONCAT_SEPARATOR('.', d.name, s.name, t.name), connectionId: TO_STRING(d.connectionId) }",
            new Dictionary<string, object> { { "ids", ids }, { "n", name } });
        var matches = candidates.Where(t => ValuePulse.Backend.API.Services.Engines.EngineCatalogRefs.IsRegisteredAs(t.Full, cat, Clean(r.Db), name)).ToList();
        // the catalog's own connection is the asset it serves; other connections to the same source only when it has none
        var own = matches.Where(t => t.ConnectionId == conn.Id.ToString()).ToList();
        if (own.Count > 0) matches = own;
        if (matches.Count == 0)
        {
            var expected = string.Join(".", ValuePulse.Backend.API.Services.Engines.EngineCatalogRefs.RegisteredParts(cat, Clean(r.Db), name));
            return $"{r.Full} isn't registered in ValuePulse (expected {expected} on {conn.Name} or another connection to that {ValuePulse.Backend.API.Services.Engines.EngineCatalogRefs.PlatformLabel(cat.Kind ?? "")} source), so access to it can't be checked and the query wasn't run.";
        }
        foreach (var m in matches.DistinctBy(x => x.Key))
        {
            var why = await _tables.DenyReasonAsync(m.Key, "repositoryQuery", user, ct);
            if (why != null) return $"{r.Full}: {why}";
        }
        return null;
    }
}

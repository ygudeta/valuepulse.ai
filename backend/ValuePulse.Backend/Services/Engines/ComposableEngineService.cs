using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.Engines;

/// <summary>
/// Composable engines (Trino, Spark, DuckDB) registered by the customer, and the Iceberg REST catalogs each one reads.
/// <para>
/// Before an engine is used ValuePulse (re)registers its catalogs with fresh short-lived tokens (see
/// <see cref="CatalogTokenBroker"/>): Trino through dynamic catalogs (CREATE CATALOG … USING iceberg),
/// Spark through Spark Connect (the DecisionIQ service opens a session per run and registers the catalogs), DuckDB by
/// passing the catalog to the DecisionIQ service, which attaches it per run. The catalogs vend temporary storage credentials to the engine.
/// </para>
/// </summary>
public sealed class ComposableEngineService
{
    public const string Collection = "ComposableEngine";
    public static readonly string[] Types = { "trino", "spark", "duckdb" };
    private static readonly Regex Identifier = new("^[a-z][a-z0-9_]{0,62}$");
    private static readonly Dictionary<string, string> PreparedTokens = new(); // engineKey/catalog → token registered
    private static bool _collectionReady;

    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly CatalogTokenBroker _tokens;
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _config;
    private readonly ILogger<ComposableEngineService> _logger;

    public ComposableEngineService(ArangoGraphService arango, AppDbContext db, ICurrentUserContext user, CatalogTokenBroker tokens,
        IHttpClientFactory http, IConfiguration config, ILogger<ComposableEngineService> logger)
    {
        _arango = arango;
        _db = db;
        _user = user;
        _tokens = tokens;
        _http = http;
        _config = config;
        _logger = logger;
    }

    // ------------------------------------------------------------------ CRUD

    public async Task<List<EngineDto>> ListAsync(CancellationToken ct)
    {
        await EnsureCollectionAsync();
        var docs = await _arango.QueryAsync<ComposableEngineDoc>("FOR e IN @@c FILTER e.companyId == @co SORT e.name RETURN e",
            new Dictionary<string, object> { { "@c", Collection }, { "co", _user.CompanyId } });
        var result = new List<EngineDto>();
        foreach (var d in docs) result.Add(await ToDtoAsync(d, ct));
        return result;
    }

    public async Task<ComposableEngineDoc> LoadAsync(string key, CancellationToken ct = default)
    {
        await EnsureCollectionAsync();
        var list = await _arango.QueryAsync<ComposableEngineDoc>("FOR e IN @@c FILTER e._key == @k AND e.companyId == @co RETURN e",
            new Dictionary<string, object> { { "@c", Collection }, { "k", key }, { "co", _user.CompanyId } });
        return list.FirstOrDefault() ?? throw new EngineException(404, "Engine not found.");
    }

    public async Task<EngineDto> SaveAsync(string? key, EngineSaveRequest req, CancellationToken ct)
    {
        await EnsureCollectionAsync();
        var doc = key == null ? new ComposableEngineDoc { Key = Guid.NewGuid().ToString("N")[..12], CompanyId = _user.CompanyId } : await LoadAsync(key, ct);
        if (req.Name != null) doc.Name = req.Name.Trim();
        if (req.Type != null) doc.Type = req.Type.Trim().ToLowerInvariant();
        if (req.Endpoint != null) doc.Endpoint = req.Endpoint.Trim().TrimEnd('/');
        if (req.Username != null) doc.Username = req.Username.Trim();
        if (req.Password != null) doc.Password = req.Password;
        if (req.Description != null) doc.Description = req.Description.Trim();
        if (req.Catalogs != null) doc.Catalogs = req.Catalogs;
        if (string.IsNullOrWhiteSpace(doc.Name)) throw new EngineException(400, "The engine needs a name.");
        if (!Types.Contains(doc.Type)) throw new EngineException(400, "Engine type must be Trino, Spark or DuckDB.");
        if (!Uri.TryCreate(doc.Endpoint, UriKind.Absolute, out _)) throw new EngineException(400, "The endpoint must be a URL, e.g. http://localhost:8088 (Trino) or sc://host:15002 (Spark Connect).");
        var names = new HashSet<string>();
        foreach (var c in doc.Catalogs)
        {
            c.Name = (c.Name ?? "").Trim().ToLowerInvariant();
            if (!Identifier.IsMatch(c.Name)) throw new EngineException(400, $"Catalog name \"{c.Name}\" must start with a letter and use lowercase letters, digits and _.");
            if (!names.Add(c.Name)) throw new EngineException(400, $"Two catalogs are named {c.Name}.");
            var conn = await _db.Connections.FirstOrDefaultAsync(x => x.Id == c.ConnectionId && x.CompanyId == _user.CompanyId, ct)
                       ?? throw new EngineException(400, $"Catalog {c.Name}: connection {c.ConnectionId} not found.");
            c.Kind = CatalogTokenBroker.KindFor(conn.PlatformName);
            if (string.IsNullOrWhiteSpace(c.Warehouse)) throw new EngineException(400, $"Catalog {c.Name} needs a warehouse (Databricks catalog, Snowflake database or BigLake catalog).");
            c.Warehouse = c.Warehouse.Trim();
            c.Uri = string.IsNullOrWhiteSpace(c.Uri) ? null : c.Uri.Trim();
        }
        doc.UpdatedAt = DateTime.UtcNow;
        doc.CreatedBy ??= await _db.Users.Where(u => u.Id == _user.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct);
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        await _arango.QueryAsync<object>("UPDATE { _key: @k } WITH { catalogs: @c } IN @@col OPTIONS { mergeObjects: false }",
            new Dictionary<string, object> { { "@col", Collection }, { "k", doc.Key }, { "c", doc.Catalogs } });
        lock (PreparedTokens)
            foreach (var k in PreparedTokens.Keys.Where(k => k.StartsWith(doc.Key + "/")).ToList()) PreparedTokens.Remove(k);
        return await ToDtoAsync(doc, ct);
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        var doc = await LoadAsync(key, ct);
        await _arango.DeleteDocumentAsync(Collection, doc.Key);
    }

    private async Task<EngineDto> ToDtoAsync(ComposableEngineDoc d, CancellationToken ct)
    {
        var ids = d.Catalogs.Select(c => c.ConnectionId).Distinct().ToList();
        var conns = await _db.Connections.Where(c => ids.Contains(c.Id) && c.CompanyId == _user.CompanyId).ToListAsync(ct);
        return new EngineDto
        {
            Key = d.Key, Name = d.Name, Type = d.Type, Endpoint = d.Endpoint, Username = d.Username, HasPassword = !string.IsNullOrEmpty(d.Password),
            Description = d.Description, LastTest = d.LastTest, UpdatedAt = d.UpdatedAt,
            Catalogs = d.Catalogs.Select(c =>
            {
                var conn = conns.FirstOrDefault(x => x.Id == c.ConnectionId);
                var kind = c.Kind ?? (conn != null ? CatalogTokenBroker.KindFor(conn.PlatformName) : "");
                return new EngineCatalogDto
                {
                    Name = c.Name, ConnectionId = c.ConnectionId, Connection = conn?.Name, Platform = conn?.PlatformName, Kind = kind,
                    Warehouse = c.Warehouse, Project = c.Project, CustomUri = !string.IsNullOrWhiteSpace(c.Uri),
                    Uri = c.Uri ?? (conn != null ? CatalogTokenBroker.DefaultUri(kind, conn) : ""),
                };
            }).ToList(),
        };
    }

    // ------------------------------------------------------------------ catalogs

    public async Task<ResolvedCatalog> ResolveAsync(EngineCatalog c, CancellationToken ct)
    {
        var conn = await _db.Connections.FirstOrDefaultAsync(x => x.Id == c.ConnectionId && x.CompanyId == _user.CompanyId, ct)
                   ?? throw new EngineException(409, $"Catalog {c.Name}: its connection no longer exists.");
        var kind = c.Kind ?? CatalogTokenBroker.KindFor(conn.PlatformName);
        var token = await _tokens.TokenAsync(kind, conn, ct);
        var headers = new Dictionary<string, string>();
        if (kind == "biglake")
            headers["x-goog-user-project"] = c.Project ?? conn.Resource?.Project ?? "";
        return new ResolvedCatalog(c, kind, c.Uri ?? CatalogTokenBroker.DefaultUri(kind, conn), c.Warehouse, token, headers,
            conn.PlatformName, conn.Name);
    }

    /// <summary>
    /// The engine catalog that serves a table of a connection, with the Iceberg namespace and table name:
    /// Databricks "catalog.schema.table" (catalog = warehouse), Snowflake "DB.SCHEMA.TABLE" (DB = warehouse),
    /// BigQuery "project.dataset.table" (dataset = namespace).
    /// </summary>
    public static (EngineCatalog Catalog, string Namespace, string Table)? Match(ComposableEngineDoc engine, Func<long, bool> sameSource, string tableFullName)
    {
        var parts = tableFullName.Split('.').Select(p => p.Trim('`', '"', '[', ']')).ToArray();
        if (parts.Length < 2) return null;
        foreach (var c in engine.Catalogs.Where(c => sameSource(c.ConnectionId)))
        {
            if (c.Kind is "unity" or "snowflake-horizon")
            {
                if (parts.Length >= 3 && !string.Equals(parts[^3], c.Warehouse, StringComparison.OrdinalIgnoreCase)) continue;
            }
            return (c, parts[^2], parts[^1]);
        }
        return null;
    }

    /// <summary>
    /// Connections that reach the same catalog as <paramref name="table"/>'s connection: the same platform and the same
    /// Databricks workspace host, Snowflake account or Google project (a catalog registered on one connection serves
    /// every connection to that workspace/account/project).
    /// </summary>
    public async Task<Func<long, bool>> SameSourceAsync(ConnectionDB table, CancellationToken ct)
    {
        var want = EngineCatalogRefs.SourceKey(table);
        var all = await _db.Connections.Where(c => c.CompanyId == _user.CompanyId).ToListAsync(ct);
        var ids = all.Where(c => c.Id == table.Id || EngineCatalogRefs.SourceKey(c) == want).Select(c => c.Id).ToHashSet();
        return id => ids.Contains(id);
    }

    // ------------------------------------------------------------------ Explorer: run SQL on an engine

    /// <summary>A catalog of an engine as Explorer shows it: its engine name and the platform it reads.</summary>
    public sealed record AvailableCatalog(string Name, string Kind, string Platform, string? Connection, bool ServesTable);

    public sealed record AvailableEngine(string Key, string Name, string Type, string Catalog, string Warehouse, List<AvailableCatalog> Catalogs);

    /// <summary>Engines with a catalog that serves the connection of <paramref name="tableId"/> (Explorer's engine choice).</summary>
    public async Task<List<AvailableEngine>> AvailableForTableAsync(string tableId, CancellationToken ct)
    {
        var conn = await TableConnectionAsync(tableId, ct);
        if (conn == null || !new[] { "databricks", "snowflake", "bigquery" }.Contains(conn.PlatformName?.ToLowerInvariant())) return new();
        var same = await SameSourceAsync(conn, ct);
        await EnsureCollectionAsync();
        var docs = await _arango.QueryAsync<ComposableEngineDoc>("FOR e IN @@c FILTER e.companyId == @co SORT e.name RETURN e",
            new Dictionary<string, object> { { "@c", Collection }, { "co", _user.CompanyId } });
        var table = await TableFullNameAsync(tableId);
        var ids = docs.SelectMany(e => e.Catalogs.Select(c => c.ConnectionId)).Distinct().ToList();
        var conns = await _db.Connections.Where(c => ids.Contains(c.Id) && c.CompanyId == _user.CompanyId).ToListAsync(ct);
        var list = new List<AvailableEngine>();
        foreach (var e in docs)
        {
            var m = table == null ? null : Match(e, same, table);
            if (m == null) continue;
            var cats = e.Catalogs
                .Where(c => conns.Any(x => x.Id == c.ConnectionId)) // catalogs of this company's connections only
                .Select(c =>
                {
                    var kind = c.Kind ?? CatalogTokenBroker.KindFor(conns.First(x => x.Id == c.ConnectionId).PlatformName);
                    return new AvailableCatalog(c.Name, kind, EngineCatalogRefs.PlatformLabel(kind), conns.First(x => x.Id == c.ConnectionId).Name, same(c.ConnectionId));
                }).ToList();
            list.Add(new AvailableEngine(e.Key, e.Name, e.Type, m.Value.Catalog.Name, m.Value.Catalog.Warehouse, cats));
        }
        return list;
    }

    /// <summary>A table an engine reads, by its engine name (catalog.namespace.table), for Explorer's autocomplete.</summary>
    public sealed record EngineTable(string Catalog, string Kind, string Namespace, string Table, string Path, string TableId, List<EngineColumn> Columns);
    public sealed record EngineColumn(string Name, string? Type);

    private sealed class RegisteredTable
    {
        [System.Text.Json.Serialization.JsonPropertyName("key")] public string Key { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("full")] public string? Full { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("connectionId")] public string? ConnectionId { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("columns")] public List<EngineColumn>? Columns { get; set; }
    }

    /// <summary>
    /// The tables every catalog of the engine serves that ValuePulse has registered (the catalog's source: its connection
    /// and connections to the same workspace / account / project), by engine name. Tables hidden from the caller are left out.
    /// </summary>
    public async Task<List<EngineTable>> EngineTablesAsync(string engineKey, ISet<string> hidden, CancellationToken ct)
    {
        var engine = await LoadAsync(engineKey, ct);
        var all = await _db.Connections.Where(c => c.CompanyId == _user.CompanyId).ToListAsync(ct);
        var result = new List<EngineTable>();
        foreach (var c in engine.Catalogs)
        {
            var conn = all.FirstOrDefault(x => x.Id == c.ConnectionId);
            if (conn == null) continue;
            var key = EngineCatalogRefs.SourceKey(conn);
            var ids = all.Where(x => x.Id == conn.Id || EngineCatalogRefs.SourceKey(x) == key).Select(x => x.Id.ToString()).ToList();
            var tables = await _arango.QueryAsync<RegisteredTable>(
                "FOR d IN Database FILTER TO_STRING(d.connectionId) IN @ids FOR s IN 1..1 OUTBOUND d HasSchema FOR t IN 1..1 OUTBOUND s HasTable " +
                "RETURN { key: t._key, full: t.fullName, connectionId: TO_STRING(d.connectionId), columns: (FOR col IN 1..1 OUTBOUND t HasColumn RETURN { name: col.name, type: col.dataType }) }",
                new Dictionary<string, object> { { "ids", ids } });
            var kind = c.Kind ?? CatalogTokenBroker.KindFor(conn.PlatformName);
            // the catalog's own connection first: its copy of a table wins over another connection's
            foreach (var r in tables.OrderBy(r => r.ConnectionId == conn.Id.ToString() ? 0 : 1))
            {
                if (hidden.Contains(r.Key) || EngineCatalogRefs.EngineName(c, r.Full) is not { } n) continue;
                if (n.Namespace.Equals("information_schema", StringComparison.OrdinalIgnoreCase)) continue;
                var path = $"{c.Name}.{n.Namespace}.{n.Table}";
                if (result.Any(x => x.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
                result.Add(new EngineTable(c.Name, kind, n.Namespace, n.Table, path, r.Key, r.Columns ?? new()));
            }
        }
        return result;
    }

    /// <summary>
    /// Runs an Explorer statement on a composable engine instead of the source.
    /// <para>Single source (the statement names only the catalog serving the opened table, or source names): translated
    /// from the source dialect to the engine's (sqlglot) and table names mapped to the engine's catalogs (warehouse →
    /// catalog; unqualified schema.table → catalog.schema.table).</para>
    /// <para>Cross-platform (it names several catalogs, or another platform's): written in the engine's dialect with
    /// engine catalog names; every catalog it names is attached with its own freshly vended credentials. Access to each
    /// table was checked beforehand (<see cref="ValuePulse.Backend.API.Services.ResourceGrants.QueryAccessGuard"/>).</para>
    /// Then checked read-only, executed, and streamed back as Arrow.
    /// </summary>
    public async Task StreamSqlAsync(string engineKey, string tableId, string sql, int maxRows, Microsoft.AspNetCore.Http.HttpResponse response,
        ValuePulse.Backend.Connectors.SqLGlot.SqlGlotClient sqlglot, CancellationToken ct)
    {
        var engine = await LoadAsync(engineKey, ct);
        var conn = await TableConnectionAsync(tableId, ct) ?? throw new EngineException(404, "The table's connection was not found.");
        var same = await SameSourceAsync(conn, ct);
        var serving = engine.Catalogs.Where(c => same(c.ConnectionId)).ToList();
        var referenced = EngineCatalogRefs.Referenced(sql, engine.Catalogs);
        var cross = EngineCatalogRefs.IsCrossCatalog(referenced, serving);
        if (serving.Count == 0 && !cross) throw new EngineException(400, $"{engine.Name} has no Iceberg catalog for {conn.Name}.");

        var target = engine.Type switch { "trino" => "trino", "spark" => "spark", _ => "duckdb" };
        string rewritten;
        List<EngineCatalog> attach;
        if (cross)
        {
            // the engine's own dialect, as written; only the opened source's warehouse names map to its catalog
            rewritten = serving.Count > 0 ? RewriteCatalogs(sql, serving, Array.Empty<string>(), conn.PlatformName) : sql;
            attach = EngineCatalogRefs.Referenced(rewritten, engine.Catalogs);
        }
        else
        {
            var source = (conn.PlatformName ?? "").ToLowerInvariant() switch { "databricks" => "databricks", "snowflake" => "snowflake", _ => "bigquery" };
            var translated = (await sqlglot.TranspileSafeAsync(new ValuePulse.Backend.Connectors.SqLGlot.TranspileRequest
                { Sql = sql, SourceDialect = source, TargetDialect = target }, ct)).TranspiledSql ?? sql;
            var namespaces = await NamespacesAsync(conn.Id);
            rewritten = RewriteCatalogs(translated, serving, namespaces, conn.PlatformName);
            attach = serving;
        }
        if (engine.Type is "spark" or "duckdb") rewritten = EngineCatalogRefs.SnowflakeNames(rewritten, attach);
        if (!await sqlglot.QuerySafeAsync(rewritten, target, ct))
            throw new EngineException(400, "Only read-only statements (SELECT) can run on a composable engine.");
        var resolved = new List<ResolvedCatalog>();
        foreach (var c in attach) resolved.Add(await ResolveAsync(c, ct)); // each with its own fresh token

        response.Headers["X-VP-Platform"] = target;
        response.Headers["X-VP-Engine"] = Uri.EscapeDataString($"{engine.Name} ({engine.Type})");
        response.Headers["X-VP-Engine-Sql"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(rewritten));
        // which catalogs the run attached (name:platform), and whether the statement was taken as the engine's dialect
        response.Headers["X-VP-Catalogs"] = string.Join(",", resolved.Select(r => $"{r.Catalog.Name}:{EngineCatalogRefs.PlatformLabel(r.Kind)}"));
        response.Headers["X-VP-Dialect"] = cross ? "engine" : "source";
        response.Headers["Cache-Control"] = "no-store";
        switch (engine.Type)
        {
            case "trino":
                foreach (var r in resolved) await TrinoPrepareAsync(engine, r, ct);
                var (cols, rows) = await TrinoQueryAsync(engine, rewritten, ct, maxRows + 1);
                var capped = rows.Count > maxRows;
                if (capped) rows = rows.Take(maxRows).ToList();
                response.ContentType = ValuePulse.Backend.API.Services.Data.ArrowResults.ContentType;
                if (capped) response.Headers["X-VP-Capped"] = "1";
                await ValuePulse.Backend.API.Services.Data.ArrowResults.WriteAsync(cols, rows, response.Body, ct);
                break;
            default:
                using (var client = Client(TimeSpan.FromMinutes(10)))
                {
                    var body = new JsonObject
                    {
                        ["engine"] = engine.Type, ["remote"] = engine.Endpoint, ["sql"] = rewritten, ["limit"] = maxRows,
                        ["catalogs"] = new JsonArray(resolved.Select(c => (JsonNode)CatalogJson(c)).ToArray()),
                    };
                    using var resp = await client.PostAsync($"{DecisionIqUrl}/engine/sql", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
                    if (!resp.IsSuccessStatusCode)
                    {
                        var err = await resp.Content.ReadAsStringAsync(ct);
                        try { err = JsonDocument.Parse(err).RootElement.GetProperty("detail").GetString() ?? err; } catch { }
                        throw new EngineException(502, $"{engine.Name}: {err}");
                    }
                    response.ContentType = ValuePulse.Backend.API.Services.Data.ArrowResults.ContentType;
                    if (resp.Headers.TryGetValues("X-VP-Capped", out var cv) && cv.FirstOrDefault() == "1") response.Headers["X-VP-Capped"] = "1";
                    await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                    await stream.CopyToAsync(response.Body, ct);
                }
                break;
        }
    }

    // ------------------------------------------------------------------ Ontology: read through an engine

    /// <summary>An engine ready to read a connection's tables: catalogs resolved (fresh tokens, Trino catalogs registered).</summary>
    public sealed class EnginePlan
    {
        public ComposableEngineDoc Engine { get; init; } = null!;
        public List<EngineCatalog> Serving { get; init; } = new();
        public List<ResolvedCatalog> Resolved { get; init; } = new();
        public List<string> Namespaces { get; init; } = new();
        public string Source { get; init; } = "";
        public string Target { get; init; } = "";
        public string? Platform { get; init; }
        public string Label => $"{Engine.Name} ({Engine.Type})";
        /// <summary>How many of one request's queries run at once. Trino: two, since a burst of parallel metadata lookups
        /// through the catalog (BigLake via the relay) stalled its analysis for over a minute. Others: six.</summary>
        public SemaphoreSlim Gate { get; init; } = new(6, 6);
    }

    /// <summary>
    /// Prepares <paramref name="engineKey"/> to read <paramref name="conn"/>'s tables. Done once per request: it uses the
    /// database, so the queries that follow (often run in parallel) only transpile and execute.
    /// </summary>
    public async Task<EnginePlan> PlanAsync(string engineKey, ConnectionDB conn, CancellationToken ct)
    {
        var engine = await LoadAsync(engineKey, ct);
        var same = await SameSourceAsync(conn, ct);
        var serving = engine.Catalogs.Where(c => same(c.ConnectionId)).ToList();
        if (serving.Count == 0) throw new EngineException(400, $"{engine.Name} has no Iceberg catalog for {conn.Name}.");
        var resolved = new List<ResolvedCatalog>();
        foreach (var c in serving) resolved.Add(await ResolveAsync(c, ct));
        if (engine.Type == "trino")
            foreach (var r in resolved) await TrinoPrepareAsync(engine, r, ct);
        return new EnginePlan
        {
            Engine = engine, Serving = serving, Resolved = resolved, Namespaces = await NamespacesAsync(conn.Id), Platform = conn.PlatformName,
            Gate = engine.Type == "trino" ? new SemaphoreSlim(2, 2) : new SemaphoreSlim(6, 6),
            Source = (conn.PlatformName ?? "").ToLowerInvariant() switch { "databricks" => "databricks", "snowflake" => "snowflake", _ => "bigquery" },
            Target = engine.Type switch { "trino" => "trino", "spark" => "spark", _ => "duckdb" },
        };
    }

    /// <summary>Runs a read-only source-dialect statement on the planned engine and returns its rows in memory.</summary>
    public async Task<(List<(string Name, string Type)> Cols, List<List<object?>> Rows, string Sql)> QueryAsync(EnginePlan plan, string sql, int maxRows,
        ValuePulse.Backend.Connectors.SqLGlot.SqlGlotClient sqlglot, CancellationToken ct)
    {
        var translated = (await sqlglot.TranspileSafeAsync(new ValuePulse.Backend.Connectors.SqLGlot.TranspileRequest
            { Sql = sql, SourceDialect = plan.Source, TargetDialect = plan.Target }, ct)).TranspiledSql ?? sql;
        var rewritten = RewriteCatalogs(translated, plan.Serving, plan.Namespaces, plan.Platform);
        if (!await sqlglot.QuerySafeAsync(rewritten, plan.Target, ct))
            throw new EngineException(400, "Only read-only statements (SELECT) can run on a composable engine.");
        await plan.Gate.WaitAsync(ct);
        try { return await RunPlannedAsync(plan, rewritten, maxRows, ct); }
        finally { plan.Gate.Release(); }
    }

    private async Task<(List<(string Name, string Type)> Cols, List<List<object?>> Rows, string Sql)> RunPlannedAsync(EnginePlan plan, string rewritten, int maxRows, CancellationToken ct)
    {
        if (plan.Engine.Type == "trino")
        {
            var (cols, rows) = await TrinoQueryAsync(plan.Engine, rewritten, ct, maxRows);
            return (cols, rows.Take(maxRows).Select(r => r.ToList()).ToList(), rewritten);
        }
        using var client = Client(TimeSpan.FromMinutes(10));
        var body = new JsonObject
        {
            ["engine"] = plan.Engine.Type, ["remote"] = plan.Engine.Endpoint, ["sql"] = rewritten, ["limit"] = maxRows,
            ["catalogs"] = new JsonArray(plan.Resolved.Select(c => (JsonNode)CatalogJson(c)).ToArray()),
        };
        using var resp = await client.PostAsync($"{DecisionIqUrl}/engine/sql", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            try { err = JsonDocument.Parse(err).RootElement.GetProperty("detail").GetString() ?? err; } catch { }
            throw new EngineException(502, $"{plan.Engine.Name}: {err}");
        }
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var (acols, arows) = await ArrowRowsAsync(stream, maxRows, ct);
        return (acols, arows, rewritten);
    }

    /// <summary>An Arrow IPC stream as rows of plain .NET values.</summary>
    public static async Task<(List<(string Name, string Type)> Cols, List<List<object?>> Rows)> ArrowRowsAsync(Stream arrow, int maxRows, CancellationToken ct)
    {
        using var reader = new Apache.Arrow.Ipc.ArrowStreamReader(arrow);
        var rows = new List<List<object?>>();
        List<(string, string)>? cols = null;
        for (var batch = await reader.ReadNextRecordBatchAsync(ct); batch != null && rows.Count < maxRows; batch = await reader.ReadNextRecordBatchAsync(ct))
        {
            cols ??= reader.Schema.FieldsList.Select(f => (f.Name, f.DataType.Name)).ToList();
            for (var i = 0; i < batch.Length && rows.Count < maxRows; i++)
                rows.Add(Enumerable.Range(0, batch.ColumnCount).Select(c => ArrowValue(batch.Column(c), i)).ToList());
        }
        cols ??= reader.Schema?.FieldsList.Select(f => (f.Name, f.DataType.Name)).ToList() ?? new();
        return (cols, rows);
    }

    private static object? ArrowValue(Apache.Arrow.IArrowArray a, int i)
    {
        if (a.IsNull(i)) return null;
        return a switch
        {
            Apache.Arrow.Int64Array x => x.GetValue(i),
            Apache.Arrow.Int32Array x => x.GetValue(i),
            Apache.Arrow.Int16Array x => x.GetValue(i),
            Apache.Arrow.Int8Array x => x.GetValue(i),
            Apache.Arrow.UInt64Array x => x.GetValue(i),
            Apache.Arrow.UInt32Array x => x.GetValue(i),
            Apache.Arrow.DoubleArray x => x.GetValue(i),
            Apache.Arrow.FloatArray x => x.GetValue(i),
            Apache.Arrow.Decimal128Array x => (object?)x.GetValue(i) ?? x.GetString(i),
            Apache.Arrow.BooleanArray x => x.GetValue(i),
            Apache.Arrow.StringArray x => x.GetString(i),
            Apache.Arrow.LargeStringArray x => x.GetString(i),
            Apache.Arrow.Date32Array x => x.GetDateTime(i),
            Apache.Arrow.Date64Array x => x.GetDateTime(i),
            Apache.Arrow.TimestampArray x => x.GetTimestamp(i)?.UtcDateTime,
            _ => a.GetType().GetMethod("GetString", new[] { typeof(int) })?.Invoke(a, new object[] { i }) ?? a.ToString(),
        };
    }

    /// <summary>warehouse.ns.table → catalog.ns.table; a bare ns.table of a known namespace → catalog.ns.table.</summary>
    public static string RewriteCatalogs(string sql, List<EngineCatalog> catalogs, IReadOnlyCollection<string> namespaces, string? platform)
    {
        var primary = catalogs[0];
        foreach (var c in catalogs)
        {
            // BigLake: BigQuery names these tables project.catalog.namespace.table (bl://projects/P/catalogs/C)
            var bl = Regex.Match(c.Warehouse, @"^bl://projects/([^/]+)/catalogs/([^/]+)$");
            if (bl.Success)
            {
                string p = Regex.Escape(bl.Groups[1].Value), cat = Regex.Escape(bl.Groups[2].Value);
                // the whole path in one quoted identifier: `P.C.ns.table` → catalog.ns.table
                sql = Regex.Replace(sql, $@"([""`]){p}\.{cat}\.([^""`]+)\1",
                    m => $"{c.Name}." + string.Join(".", m.Groups[2].Value.Split('.').Select(x => $"{m.Groups[1].Value}{x}{m.Groups[1].Value}")), RegexOptions.IgnoreCase);
                // part by part: "P"."C". / P.C. → catalog.
                sql = Regex.Replace(sql, $@"(?<![\w.""`])([""`]?){p}\1\.([""`]?){cat}\2\.", $"{c.Name}.", RegexOptions.IgnoreCase);
                continue;
            }
            var wh = Regex.Escape(c.Warehouse);
            sql = Regex.Replace(sql, $@"(?<![\w.""`])([""`]?){wh}\1\.", $"{c.Name}.", RegexOptions.IgnoreCase);
        }
        foreach (var ns in namespaces.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            var n = Regex.Escape(ns);
            // a namespace not already preceded by "<something>." and followed by ".<table>"
            sql = Regex.Replace(sql, $@"(?<![\w.""`])([""`]?){n}\1\.(?=[""`]?[A-Za-z_])", m => $"{primary.Name}.{m.Value}", RegexOptions.IgnoreCase);
        }
        return sql;
    }

    /// <summary>An engine that can write next to a table: its catalog serving the table's connection and the table's namespace.</summary>
    public sealed record WritableEngine(string Key, string Name, string Type, string Catalog, string Namespace, List<string> Namespaces);

    /// <summary>Engines whose Iceberg catalog serves the table's connection (DecisionIQ publish via an engine).</summary>
    public async Task<List<WritableEngine>> WritableForTableAsync(string tableId, CancellationToken ct)
    {
        var conn = await TableConnectionAsync(tableId, ct);
        if (conn == null || !new[] { "databricks", "snowflake", "bigquery" }.Contains(conn.PlatformName?.ToLowerInvariant())) return new();
        var same = await SameSourceAsync(conn, ct);
        var table = await TableFullNameAsync(tableId);
        if (table == null) return new();
        await EnsureCollectionAsync();
        var docs = await _arango.QueryAsync<ComposableEngineDoc>("FOR e IN @@c FILTER e.companyId == @co SORT e.name RETURN e",
            new Dictionary<string, object> { { "@c", Collection }, { "co", _user.CompanyId } });
        var namespaces = (await NamespacesAsync(conn.Id)).Where(n => !string.IsNullOrWhiteSpace(n) && !n.Contains('.')).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
        var list = new List<WritableEngine>();
        foreach (var e in docs)
            if (Match(e, same, table) is { } m)
                list.Add(new WritableEngine(e.Key, e.Name, e.Type, m.Catalog.Name, m.Namespace, namespaces.Contains(m.Namespace, StringComparer.OrdinalIgnoreCase) ? namespaces : namespaces.Prepend(m.Namespace).ToList()));
        return list;
    }

    /// <summary>
    /// Runs statements the backend built (DecisionIQ publish: create table if missing, delete a run's rows, insert) on an
    /// engine, with the catalogs that serve the table's connection attached under their own names. Writes need a catalog
    /// that vends write credentials.
    /// </summary>
    public async Task ExecuteStatementsAsync(string engineKey, string tableId, IReadOnlyList<string> statements, CancellationToken ct)
    {
        var engine = await LoadAsync(engineKey, ct);
        var conn = await TableConnectionAsync(tableId, ct) ?? throw new EngineException(404, "The table's connection was not found.");
        var same = await SameSourceAsync(conn, ct);
        var serving = engine.Catalogs.Where(c => same(c.ConnectionId)).ToList();
        if (serving.Count == 0) throw new EngineException(400, $"{engine.Name} has no Iceberg catalog for {conn.Name}.");
        var resolved = new List<ResolvedCatalog>();
        foreach (var c in serving) resolved.Add(await ResolveAsync(c, ct));
        if (engine.Type == "trino")
        {
            foreach (var r in resolved) await TrinoPrepareAsync(engine, r, ct);
            foreach (var st in statements) await TrinoQueryAsync(engine, st, ct);
            return;
        }
        using var client = Client(TimeSpan.FromMinutes(10));
        var body = new JsonObject
        {
            ["engine"] = engine.Type, ["remote"] = engine.Endpoint,
            ["catalogs"] = new JsonArray(resolved.Select(c => (JsonNode)CatalogJson(c)).ToArray()),
            ["statements"] = new JsonArray(statements.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
        };
        using var resp = await client.PostAsync($"{DecisionIqUrl}/engine/exec", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            try { err = JsonDocument.Parse(err).RootElement.GetProperty("detail").GetString() ?? err; } catch { }
            throw new EngineException(502, $"{engine.Name}: {err}");
        }
    }

    private async Task<ConnectionDB?> TableConnectionAsync(string tableId, CancellationToken ct)
    {
        var id = tableId.Contains('/') ? tableId : $"Table/{tableId}";
        var dbv = await _arango.GetDatabaseByTableIdAsync(id);
        if (dbv?.ConnectionId == null || !long.TryParse(dbv.ConnectionId, out var cid)) return null;
        return await _db.Connections.FirstOrDefaultAsync(c => c.Id == cid && c.CompanyId == _user.CompanyId, ct);
    }

    private async Task<string?> TableFullNameAsync(string tableId)
    {
        try
        {
            var t = await _arango.GetVertexByKeyAsync<ValuePulse.Backend.Models.Graph.TableVertex>("Table", tableId.Contains('/') ? tableId.Split('/').Last() : tableId);
            return t?.FullName ?? t?.Name;
        }
        catch
        {
            return null;
        }
    }

    private async Task<List<string>> NamespacesAsync(long connectionId) =>
        await _arango.QueryAsync<string>("FOR d IN Database FILTER d.connectionId == @c FOR s IN 1..1 OUTBOUND d HasSchema RETURN DISTINCT s.name",
            new Dictionary<string, object> { { "c", connectionId.ToString() } });

    // ------------------------------------------------------------------ test

    /// <summary>Tests every catalog of the engine, or only <paramref name="catalog"/> (merged into the last full result).</summary>
    public async Task<EngineTestResult> TestAsync(string key, CancellationToken ct, string? catalog = null)
    {
        var engine = await LoadAsync(key, ct);
        var result = new EngineTestResult { At = DateTime.UtcNow };
        var resolved = new List<ResolvedCatalog>();
        var targets = catalog == null ? engine.Catalogs : engine.Catalogs.Where(c => c.Name == catalog).ToList();
        if (catalog != null && targets.Count == 0) throw new EngineException(404, $"Catalog {catalog} is not registered on {engine.Name}.");
        foreach (var c in targets)
        {
            try
            {
                resolved.Add(await ResolveAsync(c, ct));
            }
            catch (Exception ex) when (ex is EngineException or HttpRequestException)
            {
                result.Catalogs.Add(new EngineCatalogTest { Name = c.Name, Stage = "token", Error = ex.Message });
            }
        }
        try
        {
            switch (engine.Type)
            {
                case "trino":
                    result.Engine = await TrinoVersionAsync(engine, ct);
                    foreach (var r in resolved) result.Catalogs.Add(await TrinoTestAsync(engine, r, ct));
                    break;
                case "spark":
                    var (sv, stests) = await SparkTestAsync(engine, resolved, ct);
                    result.Engine = sv;
                    result.Catalogs.AddRange(stests);
                    break;
                case "duckdb":
                    var (version, tests) = await DuckDbTestAsync(engine, resolved, ct);
                    result.Engine = version;
                    result.Catalogs.AddRange(tests);
                    break;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or EngineException)
        {
            result.Catalogs.Add(new EngineCatalogTest { Name = "(engine)", Stage = "engine", Error = $"{engine.Name} is not reachable at {engine.Endpoint}: {ex.Message}" });
        }
        if (catalog != null && engine.LastTest != null)
        {
            // keep the other catalogs' last results; replace this one's
            var merged = engine.LastTest.Catalogs.Where(c => c.Name != catalog && engine.Catalogs.Any(x => x.Name == c.Name)).ToList();
            merged.AddRange(result.Catalogs);
            result.Catalogs = engine.Catalogs.Select(c => merged.FirstOrDefault(m => m.Name == c.Name)).Where(m => m != null).ToList()!;
            result.Engine ??= engine.LastTest.Engine;
        }
        result.Ok = result.Catalogs.Count > 0 && result.Catalogs.All(c => c.Ok && c.Stage == "read");
        await _arango.UpsertVertexAsync(Collection, engine.Key, new { lastTest = result });
        return result;
    }

    // ------------------------------------------------------------------ read (DecisionIQ)

    /// <summary>Reads columns of an Iceberg table through a Trino engine and returns an Arrow IPC stream.</summary>
    public async Task<(byte[] Arrow, long Rows, string Sql, double Ms)> ReadArrowAsync(ComposableEngineDoc engine, ResolvedCatalog cat, string ns,
        string table, IReadOnlyList<string> columns, int limit, CancellationToken ct, string? where = null)
    {
        var sw = Stopwatch.StartNew();
        (List<(string Name, string Type)> cols, List<IList<object?>> rows, string sql) res = engine.Type switch
        {
            "trino" => await TrinoSelectAsync(engine, cat, ns, table, columns, limit, ct, where),

            _ => throw new EngineException(400, $"{engine.Type} engines read inside the DecisionIQ service."),
        };
        using var ms = new MemoryStream();
        await ValuePulse.Backend.API.Services.Data.ArrowResults.WriteAsync(res.cols, res.rows, ms, ct);
        sw.Stop();
        return (ms.ToArray(), res.rows.Count, res.sql, sw.Elapsed.TotalMilliseconds);
    }

    /// <summary>The DecisionIQ dataset payload that makes the service's own DuckDB read the table.</summary>
    public static JsonObject DuckDbDataset(ResolvedCatalog cat, string ns, string table, IReadOnlyList<string> columns, int limit) => new()
    {
        ["catalog"] = CatalogJson(cat),
        ["namespace"] = ns,
        ["table"] = table,
        ["columns"] = new JsonArray(columns.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
        ["limit"] = limit,
    };

    private static JsonObject CatalogJson(ResolvedCatalog c) => new()
    {
        ["name"] = c.Catalog.Name, ["kind"] = c.Kind, ["endpoint"] = c.Uri, ["warehouse"] = c.Warehouse, ["token"] = c.Token,
        ["headers"] = new JsonObject(c.Headers.Select(h => new KeyValuePair<string, JsonNode?>(h.Key, h.Value))),
    };

    // ------------------------------------------------------------------ Trino

    private HttpClient Client(TimeSpan? timeout = null)
    {
        var c = _http.CreateClient("composable-engines");
        c.Timeout = timeout ?? TimeSpan.FromMinutes(5);
        return c;
    }

    private async Task<(List<(string Name, string Type)> Cols, List<IList<object?>> Rows)> TrinoQueryAsync(ComposableEngineDoc e, string sql, CancellationToken ct, int maxRows = int.MaxValue)
    {
        using var client = Client();
        var req = new HttpRequestMessage(HttpMethod.Post, $"{e.Endpoint}/v1/statement") { Content = new StringContent(sql, Encoding.UTF8, "text/plain") };
        req.Headers.Add("X-Trino-User", string.IsNullOrWhiteSpace(e.Username) ? "valuepulse" : e.Username);
        if (!string.IsNullOrEmpty(e.Password))
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{e.Username}:{e.Password}")));
        var cols = new List<(string, string)>();
        var rows = new List<IList<object?>>();
        using var resp = await client.SendAsync(req, ct);
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct)).RootElement.Clone();
        while (true)
        {
            if (doc.TryGetProperty("error", out var err))
                throw new EngineException(502, err.TryGetProperty("message", out var m) ? m.GetString()! : err.ToString());
            if (cols.Count == 0 && doc.TryGetProperty("columns", out var cs))
                foreach (var c in cs.EnumerateArray()) cols.Add((c.GetProperty("name").GetString()!, c.GetProperty("type").GetString()!));
            if (doc.TryGetProperty("data", out var data))
                foreach (var r in data.EnumerateArray())
                    rows.Add(r.EnumerateArray().Select((v, i) => TrinoValue(v, i < cols.Count ? cols[i].Item2 : "")).ToList());
            if (!doc.TryGetProperty("nextUri", out var next)) break;
            if (rows.Count >= maxRows)
            {
                // enough rows: cancel the rest of the query
                try { using var _ = await client.DeleteAsync(next.GetString(), ct); } catch (HttpRequestException) { }
                break;
            }
            var nreq = new HttpRequestMessage(HttpMethod.Get, next.GetString());
            nreq.Headers.Add("X-Trino-User", string.IsNullOrWhiteSpace(e.Username) ? "valuepulse" : e.Username);
            using var nresp = await client.SendAsync(nreq, ct);
            doc = JsonDocument.Parse(await nresp.Content.ReadAsStringAsync(ct)).RootElement.Clone();
        }
        return (cols, rows);
    }

    private static object? TrinoValue(JsonElement v, string type)
    {
        if (v.ValueKind == JsonValueKind.Null) return null;
        var t = type.ToLowerInvariant();
        if (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) return v.GetBoolean();
        if (t is "bigint") return v.GetInt64();
        if (t is "integer" or "smallint" or "tinyint") return v.GetInt32();
        if (t is "double" or "real" || t.StartsWith("decimal"))
            return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.Parse(v.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
    }

    private async Task<string> TrinoVersionAsync(ComposableEngineDoc e, CancellationToken ct)
    {
        using var client = Client(TimeSpan.FromSeconds(10));
        var info = JsonDocument.Parse(await client.GetStringAsync($"{e.Endpoint}/v1/info", ct)).RootElement;
        return $"Trino {info.GetProperty("nodeVersion").GetProperty("version").GetString()}";
    }

    /// <summary>(Re)registers a catalog on Trino when its token changed (dynamic catalog management).</summary>
    private async Task TrinoPrepareAsync(ComposableEngineDoc e, ResolvedCatalog c, CancellationToken ct)
    {
        var key = $"{e.Key}/{c.Catalog.Name}";
        lock (PreparedTokens)
            if (PreparedTokens.TryGetValue(key, out var t) && t == c.Token) return;
        var props = new Dictionary<string, string>
        {
            ["iceberg.catalog.type"] = "rest",
            ["iceberg.rest-catalog.uri"] = c.Uri,
            ["iceberg.rest-catalog.warehouse"] = c.Warehouse,
            ["iceberg.rest-catalog.security"] = "OAUTH2",
            ["iceberg.rest-catalog.oauth2.token"] = c.Token,
            ["iceberg.rest-catalog.vended-credentials-enabled"] = "true",
            // the token is minted by ValuePulse (short-lived, re-registered when it changes): Trino must not try to
            // refresh it with an OAuth token exchange, which Unity Catalog rejects (unsupported_grant_type) on writes
            ["iceberg.rest-catalog.oauth2.token-refresh-enabled"] = "false",
        };
        // the file system the catalog's storage lives on; credentials come from the catalog (vended), not from Trino
        if (c.Kind == "biglake")
        {
            // Trino 484 can't send BigLake's x-goog-user-project header and refuses bl:// warehouses with vended
            // credentials, so its catalog calls go through the DecisionIQ BigLake relay (adds the header, restores bl://)
            var project = c.Headers.TryGetValue("x-goog-user-project", out var gp) && !string.IsNullOrWhiteSpace(gp) ? gp : c.Warehouse.Split('/')[3];
            props["iceberg.rest-catalog.uri"] = $"{BigLakeRelayFromEngines}/iceberg-relay/biglake/{project}";
            props["iceberg.rest-catalog.warehouse"] = c.Warehouse.StartsWith("bl://") ? c.Warehouse[5..] : c.Warehouse;
            props["fs.gcs.enabled"] = "true";
            props["gcs.auth-type"] = "ACCESS_TOKEN"; // the vended per-table token, not a Trino-held key
        }
        else props["fs.native-azure.enabled"] = "true";
        // Snowflake Horizon serves tables only (no Iceberg view endpoints)
        if (c.Kind == "snowflake-horizon")
        {
            props["iceberg.rest-catalog.view-endpoints-enabled"] = "false";
            // Horizon only accepts unquoted (upper-case) names; Trino lower-cases identifiers
            props["iceberg.rest-catalog.case-insensitive-name-matching"] = "true";
        }
        var with = string.Join(", ", props.Select(p => $"\"{p.Key}\" = '{p.Value.Replace("'", "''")}'"));
        await TrinoQueryAsync(e, $"DROP CATALOG IF EXISTS {c.Catalog.Name}", ct);
        await TrinoQueryAsync(e, $"CREATE CATALOG {c.Catalog.Name} USING iceberg WITH ({with})", ct);
        lock (PreparedTokens) PreparedTokens[key] = c.Token;
    }

    private async Task<EngineCatalogTest> TrinoTestAsync(ComposableEngineDoc e, ResolvedCatalog c, CancellationToken ct)
    {
        var t = new EngineCatalogTest { Name = c.Catalog.Name };
        var sw = Stopwatch.StartNew();
        try
        {
            await TrinoPrepareAsync(e, c, ct);
            t.Stage = "catalog";
            var (_, rows) = await TrinoQueryAsync(e, $"SELECT table_schema, table_name FROM {c.Catalog.Name}.information_schema.tables WHERE table_schema NOT IN ('information_schema', 'system') ORDER BY 1, 2", ct);
            t.Tables = rows.Select(r => $"{r[0]}.{r[1]}").ToList();
            if (t.Tables.Count > 0)
            {
                var first = rows[0];
                t.Sample = t.Tables[0];
                var (_, n) = await TrinoQueryAsync(e, $"SELECT count(*) FROM {c.Catalog.Name}.\"{first[0]}\".\"{first[1]}\"", ct);
                t.Rows = Convert.ToInt64(n[0][0]);
                t.Stage = "read";
            }
            t.Ok = true;
        }
        catch (Exception ex) when (ex is EngineException or HttpRequestException or TaskCanceledException)
        {
            t.Error = ex.Message;
        }
        t.Ms = sw.Elapsed.TotalMilliseconds;
        return t;
    }

    private async Task<(List<(string, string)>, List<IList<object?>>, string)> TrinoSelectAsync(ComposableEngineDoc e, ResolvedCatalog c, string ns, string table,
        IReadOnlyList<string> columns, int limit, CancellationToken ct, string? where = null)
    {
        await TrinoPrepareAsync(e, c, ct);
        var cols = columns.Count == 0 ? "*" : string.Join(", ", columns.Select(x => $"\"{x.Replace("\"", "\"\"")}\""));
        var sql = $"SELECT {cols} FROM {c.Catalog.Name}.\"{ns}\".\"{table}\"{(string.IsNullOrEmpty(where) ? "" : $" WHERE {where}")} LIMIT {limit}";
        var (cs, rows) = await TrinoQueryAsync(e, sql, ct);
        return (cs, rows, sql);
    }

    // ------------------------------------------------------------------ Spark (Spark Connect, driven by the DecisionIQ service)

    /// <summary>The DecisionIQ service as Trino reaches it (container network), for the BigLake catalog relay.</summary>
    private string BigLakeRelayFromEngines => (_config["DecisionIq:EngineRelayUrl"] ?? "http://vp-decisioniq:8001").TrimEnd('/');

    private string DecisionIqUrl => (_config["DecisionIq:BaseUrl"] ?? "http://localhost:8001").TrimEnd('/');

    /// <summary>The DecisionIQ dataset payload that makes the service read the table through Spark Connect.</summary>
    public static JsonObject SparkDataset(ComposableEngineDoc engine, ResolvedCatalog cat, string ns, string table, IReadOnlyList<string> columns, int limit) => new()
    {
        ["remote"] = engine.Endpoint,
        ["catalog"] = CatalogJson(cat),
        ["namespace"] = ns,
        ["table"] = table,
        ["columns"] = new JsonArray(columns.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
        ["limit"] = limit,
    };

    private async Task<(string, List<EngineCatalogTest>)> SparkTestAsync(ComposableEngineDoc e, List<ResolvedCatalog> cats, CancellationToken ct)
    {
        using var client = Client(TimeSpan.FromMinutes(5));
        var body = new JsonObject { ["remote"] = e.Endpoint, ["catalogs"] = new JsonArray(cats.Select(c => (JsonNode)CatalogJson(c)).ToArray()) };
        using var resp = await client.PostAsync($"{DecisionIqUrl}/spark/test", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct)).RootElement;
        if (!resp.IsSuccessStatusCode) throw new EngineException(502, doc.ToString());
        return (doc.TryGetProperty("engine", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "Apache Spark", ParseTests(doc));
    }

    private static List<EngineCatalogTest> ParseTests(JsonElement doc) => doc.GetProperty("catalogs").EnumerateArray().Select(x => new EngineCatalogTest
    {
        Name = x.GetProperty("name").GetString()!,
        Ok = x.GetProperty("ok").GetBoolean(),
        Stage = x.GetProperty("stage").GetString()!,
        Tables = x.GetProperty("tables").EnumerateArray().Select(t => t.GetString()!).ToList(),
        Sample = x.TryGetProperty("sample", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null,
        Rows = x.TryGetProperty("rows", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt64() : null,
        Ms = x.TryGetProperty("ms", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetDouble() : 0,
        Error = x.TryGetProperty("error", out var er) && er.ValueKind == JsonValueKind.String ? er.GetString() : null,
    }).ToList();

    // ------------------------------------------------------------------ DuckDB (inside the DecisionIQ service)

    private async Task<(string, List<EngineCatalogTest>)> DuckDbTestAsync(ComposableEngineDoc e, List<ResolvedCatalog> cats, CancellationToken ct)
    {
        using var client = Client(TimeSpan.FromMinutes(3));
        var body = new JsonObject { ["catalogs"] = new JsonArray(cats.Select(c => (JsonNode)CatalogJson(c)).ToArray()), ["sample"] = true };
        using var resp = await client.PostAsync($"{e.Endpoint}/iceberg/test", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct)).RootElement;
        if (!resp.IsSuccessStatusCode) throw new EngineException(502, doc.ToString());
        var list = doc.GetProperty("catalogs").EnumerateArray().Select(x => new EngineCatalogTest
        {
            Name = x.GetProperty("name").GetString()!,
            Ok = x.GetProperty("ok").GetBoolean(),
            Stage = x.GetProperty("stage").GetString()!,
            Tables = x.GetProperty("tables").EnumerateArray().Select(t => t.GetString()!).ToList(),
            Sample = x.TryGetProperty("sample", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null,
            Rows = x.TryGetProperty("rows", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt64() : null,
            Ms = x.TryGetProperty("ms", out var m) ? m.GetDouble() : 0,
            Error = x.TryGetProperty("error", out var er) && er.ValueKind == JsonValueKind.String ? er.GetString() : null,
        }).ToList();
        return (doc.GetProperty("engine").GetString()!, list);
    }

    private async Task EnsureCollectionAsync()
    {
        if (_collectionReady) return;
        try
        {
            await _arango.CreateCollectionAsync(Collection);
        }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207)
        {
        }
        _collectionReady = true;
    }
}

using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.Promotion;

/// <summary>
/// Promotes dashboards, data products and the saved queries they use from one environment (or company) to another.
/// <para>Every id differs between environments: table keys are a hash that includes the connection id, products and
/// saved queries are database ids, people are user ids, and widget SQL holds physical names (VALUEPULSE_DEV.GOLD.X)
/// and saved-query CTEs (cte_source_33). So an export replaces them with logical references — connection by name,
/// table by connection + database + schema + table, product by kind + name, saved query by name, person by email —
/// and the target resolves them, with a mapping for what is named differently there (connection and database
/// names). Plan shows what would be created or updated without changing anything; apply is idempotent: running it
/// again updates the same objects (dashboards keep their key; products and saved queries are matched by name).</para>
/// </summary>
public sealed class PromotionService
{
    public const string Format = "valuepulse.bundle/v1";
    private static readonly Regex CteSource = new(@"cte_source_(\d+)", RegexOptions.Compiled);
    private static readonly Regex Token = new(@"\{\{(table|product|query):([a-z0-9]+)\}\}", RegexOptions.Compiled);
    /// <summary>Board fields that belong to the environment, not to the dashboard's design.</summary>
    private static readonly string[] Volatile =
    {
        "_key", "_id", "_rev", "companyId", "owner", "favoritedBy", "viewedBy", "certified", "certRequest", "certHistory",
        "created", "updated", "refreshed", "thread", "counts", "permissions", "viewed", "favorite", "grants", "images",
        "warnings", "preview", "outline",
    };
    public static readonly string[] NotIncluded =
    {
        "sharing and grants, alerts, subscriptions and ontology automations (people and groups differ per environment)",
        "KPI test results (KPIs are re-validated against the target's data)",
        "certifications (re-certify in the target: a promoted change to a certified dashboard marks it stale)",
    };

    private readonly AppDbContext _db;
    private readonly ArangoGraphService _arango;
    private readonly ICurrentUserContext _me;
    private readonly IResourceAccessEvaluator _access;
    private readonly TenantScope _tenant;
    private readonly IDashboardJobScheduler _schedules;
    private readonly IProductJobScheduler _productJobs;
    private readonly AccessEventLog _audit;
    private readonly ISemanticViewRepository _views;
    private readonly OntologyEditService _ontologies;

    public PromotionService(AppDbContext db, ArangoGraphService arango, ICurrentUserContext me, IResourceAccessEvaluator access,
        TenantScope tenant, IDashboardJobScheduler schedules, IProductJobScheduler productJobs, AccessEventLog audit,
        ISemanticViewRepository views, OntologyEditService ontologies)
    {
        _views = views;
        _ontologies = ontologies;
        _db = db;
        _arango = arango;
        _me = me;
        _access = access;
        _tenant = tenant;
        _schedules = schedules;
        _productJobs = productJobs;
        _audit = audit;
    }

    public sealed class PromotionException : Exception
    {
        public int Status { get; }
        public PromotionException(int status, string message) : base(message) => Status = status;
    }

    private sealed class TableInfo
    {
        public string Key { get; set; } = "";
        public string? Name { get; set; }
        public string? Schema { get; set; }
        public string? Database { get; set; }
        public string? ConnectionId { get; set; }
    }

    // ================================================================== export

    public async Task<JsonObject> ExportAsync(IReadOnlyCollection<string> boardKeys, IReadOnlyCollection<long> productIds, ClaimsPrincipal user, CancellationToken ct)
    {
        var company = _me.CompanyId;
        var boards = new List<JsonObject>();
        var productSet = new HashSet<long>(productIds);
        var querySet = new HashSet<long>();
        var tableSet = new HashSet<string>();

        foreach (var key in boardKeys.Distinct())
        {
            if (!await _access.HasBiBoardPermissionAsync(key, "biBoardDetailsRead", user, ct))
                throw new PromotionException(404, $"Dashboard {key} not found or not readable.");
            var doc = (await _arango.QueryAsync<JsonElement>("LET b = DOCUMENT(CONCAT('Board/', @k)) FILTER b != null AND b.companyId == @co RETURN b",
                new Dictionary<string, object> { { "k", key }, { "co", company } })).FirstOrDefault();
            if (doc.ValueKind != JsonValueKind.Object) throw new PromotionException(404, $"Dashboard {key} not found.");
            var node = JsonNode.Parse(doc.GetRawText())!.AsObject();
            CollectRefs(node, productSet, querySet, tableSet);
            boards.Add(node);
        }

        var queries = await _db.Explorers.AsNoTracking().Where(e => querySet.Contains(e.Id) && e.CompanyId == company).ToListAsync(ct);
        if (queries.Count != querySet.Count) throw new PromotionException(404, "A saved query a dashboard uses wasn't found.");
        foreach (var q in queries) AddSource(q.SourceFrom, q.SourceEntity, productSet, tableSet);

        // products, then the assets of 360 products (and their tables)
        var products = new Dictionary<long, ProductDB>();
        var pending = new Queue<long>(productSet);
        while (pending.Count > 0)
        {
            var id = pending.Dequeue();
            if (products.ContainsKey(id)) continue;
            if (!await _access.HasProductPermissionAsync(id, "productDetailsRead", user, ct))
                throw new PromotionException(404, $"Data product {id} not found or not readable.");
            var p = await _db.Products.AsNoTracking().FirstAsync(x => x.Id == id && x.CompanyId == company, ct);
            products[id] = p;
            if (!string.IsNullOrEmpty(p.RepositoryId)) tableSet.Add(p.RepositoryId);
            foreach (var a in p.Assets ?? new()) pending.Enqueue(a);
        }

        // the products' models: ontologies, and the semantic views and KPIs of their tables (and any table these mention)
        var ontologies = new Dictionary<long, JsonObject>();
        foreach (var p in products.Values)
        {
            var o = await RawAsync($"Ontology/ontology_{p.Id}");
            if (o == null) continue;
            CollectTableFields(o, tableSet);
            ontologies[p.Id] = o;
        }
        var semanticViews = new Dictionary<string, JsonObject>();
        var kpis = new Dictionary<string, List<JsonObject>>();
        foreach (var key in tableSet.ToList())
        {
            if (await RawAsync($"SemanticView/{key}") is { } view) { CollectTableFields(view, tableSet, skipSnapshots: true); semanticViews[key] = view; }
            var list = (await _arango.QueryAsync<JsonElement>("FOR k IN 1..1 OUTBOUND CONCAT('Table/', @t) HasKpi RETURN k",
                new Dictionary<string, object> { { "t", key } })).Select(e => JsonNode.Parse(e.GetRawText())!.AsObject()).ToList();
            if (list.Count > 0) kpis[key] = list;
        }

        // tables: connection, database, schema and name (all of them in this company)
        var tables = new Dictionary<string, TableInfo>();
        foreach (var key in tableSet)
        {
            var t = (await _arango.QueryAsync<TableInfo>(
                @"FOR t IN Table FILTER t._key == @k FOR s IN 1..1 INBOUND t HasTable FOR d IN 1..1 INBOUND s HasSchema LIMIT 1
                  RETURN { Key: t._key, Name: t.name, Schema: s.name, Database: d.name, ConnectionId: TO_STRING(d.connectionId) }",
                new Dictionary<string, object> { { "k", key } })).FirstOrDefault();
            if (t == null || !await _tenant.ConnectionBelongsAsync(company, t.ConnectionId, ct))
                throw new PromotionException(404, $"A table used by the selection ({key}) isn't in the catalog any more.");
            tables[key] = t;
        }
        var connIds = tables.Values.Select(t => long.Parse(t.ConnectionId!)).Distinct().ToList();
        var connections = await _db.Connections.AsNoTracking().Where(c => connIds.Contains(c.Id) && c.CompanyId == company).ToDictionaryAsync(c => c.Id.ToString(), ct);

        // logical references
        var tRef = tables.Keys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => $"t{x.i + 1}");
        var pRef = products.Keys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => $"p{x.i + 1}");
        var qRef = queries.Select((q, i) => (q.Id, i)).ToDictionary(x => x.Id, x => $"q{x.i + 1}");
        var userIds = products.Values.SelectMany(p => new long?[] { p.OwnerId }.Concat((p.Custodians ?? new()).Select(c => long.TryParse(c.Id, out var u) ? u : (long?)null)))
            .Concat(boards.Select(b => long.TryParse(OwnerId(b), out var u) ? u : (long?)null))
            .Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        var emails = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Email, ct);
        string? Email(long? id) => id != null && emails.TryGetValue(id.Value, out var e) ? e : null;
        var departments = (await _db.Companies.AsNoTracking().Where(c => c.Id == company).Select(c => c.Departments).FirstOrDefaultAsync(ct)) ?? new();

        string Tokenize(string s)
        {
            foreach (var (key, r) in tRef) s = s.Replace(key, $"{{{{table:{r}}}}}");
            return CteSource.Replace(s, m => long.TryParse(m.Groups[1].Value, out var id) && qRef.TryGetValue(id, out var r) ? $"cte_source_{{{{query:{r}}}}}" : m.Value);
        }
        JsonNode? Source(string? from, string? entity) => (from?.ToLowerInvariant(), entity) switch
        {
            ("product", var e) when long.TryParse(e, out var id) && pRef.ContainsKey(id) => JsonValue.Create($"{{{{product:{pRef[id]}}}}}"),
            ("query", var e) when long.TryParse(e, out var id) && qRef.ContainsKey(id) => JsonValue.Create($"{{{{query:{qRef[id]}}}}}"),
            ("repository", var e) when e != null && tRef.ContainsKey(e.Replace("Table/", "")) => JsonValue.Create($"{{{{table:{tRef[e.Replace("Table/", "")]}}}}}"),
            _ => entity == null ? null : JsonValue.Create(entity),
        };

        var bundle = new JsonObject
        {
            ["format"] = Format,
            ["exportedAt"] = DateTime.UtcNow.ToString("O"),
            ["source"] = new JsonObject { ["company"] = company, ["by"] = Email(_me.UserId) ?? _me.UserId.ToString() },
            ["connections"] = new JsonArray(connections.Values.Select(c => (JsonNode)new JsonObject
            {
                ["alias"] = c.Name,
                ["platform"] = c.PlatformName,
                ["databases"] = new JsonArray(tables.Values.Where(t => t.ConnectionId == c.Id.ToString()).Select(t => t.Database).Distinct().Select(d => (JsonNode?)JsonValue.Create(d)).ToArray()),
            }).ToArray()),
            ["tables"] = new JsonArray(tables.Select(kv => (JsonNode)new JsonObject
            {
                ["ref"] = tRef[kv.Key],
                ["connection"] = connections[kv.Value.ConnectionId!].Name,
                ["database"] = kv.Value.Database,
                ["schema"] = kv.Value.Schema,
                ["name"] = kv.Value.Name,
            }).ToArray()),
            ["products"] = new JsonArray(products.Values.OrderBy(p => p.Kit == "360").Select(p => (JsonNode)new JsonObject
            {
                ["ref"] = pRef[p.Id],
                ["kit"] = p.Kit,
                ["name"] = p.Name,
                ["status"] = p.Status,
                ["note"] = p.Note,
                ["chatContext"] = p.ChatContext,
                ["audience"] = p.Audience,
                ["sensitivity"] = p.Sensitivity,
                ["generalAccess"] = p.GeneralAccess,
                ["sla"] = p.Sla,
                ["glossary"] = p.Glossary,
                ["department"] = departments.FirstOrDefault(d => d.Id == p.Department)?.Name,
                ["owner"] = Email(p.OwnerId),
                ["custodians"] = new JsonArray((p.Custodians ?? new()).Select(c => (JsonNode?)JsonValue.Create(c.Email ?? Email(long.TryParse(c.Id, out var u) ? u : null))).Where(x => x != null).ToArray()),
                ["table"] = p.RepositoryId != null && tRef.TryGetValue(p.RepositoryId, out var tr) ? tr : null,
                ["assets"] = new JsonArray((p.Assets ?? new()).Where(pRef.ContainsKey).Select(a => (JsonNode?)JsonValue.Create(pRef[a])).ToArray()),
                ["ontology"] = ontologies.TryGetValue(p.Id, out var ont) ? new JsonObject
                {
                    ["domain"] = GetCI(ont, "domain")?.DeepClone(),
                    ["status"] = GetCI(ont, "status")?.DeepClone(),
                    ["typeColors"] = GetCI(ont, "typeColors")?.DeepClone(),
                    ["content"] = JsonNode.Parse(Tokenize(GetCI(ont, "content")?.ToJsonString() ?? "{}")),
                } : null,
            }).ToArray()),
            ["semanticViews"] = new JsonArray(semanticViews.Where(kv => tRef.ContainsKey(kv.Key)).Select(kv => (JsonNode)new JsonObject
            {
                ["table"] = tRef[kv.Key],
                ["view"] = JsonNode.Parse(Tokenize(StripCI(kv.Value, ViewVolatile).ToJsonString())),
            }).ToArray()),
            ["kpis"] = new JsonArray(kpis.Where(kv => tRef.ContainsKey(kv.Key)).Select(kv => (JsonNode)new JsonObject
            {
                ["table"] = tRef[kv.Key],
                ["items"] = new JsonArray(kv.Value.Select(k => JsonNode.Parse(Tokenize(StripCI(k, KpiVolatile).ToJsonString()))).ToArray()),
            }).ToArray()),
            ["queries"] = new JsonArray(queries.Select(q =>
            {
                var o = new JsonObject
                {
                    ["ref"] = qRef[q.Id],
                    ["name"] = q.Name,
                    ["note"] = q.Note,
                    ["input"] = Tokenize(q.Input ?? ""),
                    ["engine"] = q.Engine,
                    ["grid"] = q.Grid,
                    ["sourceFrom"] = q.SourceFrom,
                    ["source"] = Source(q.SourceFrom, q.SourceEntity),
                    ["semantic"] = q.Semantic == null ? null : JsonNode.Parse(Tokenize(JsonSerializer.Serialize(q.Semantic))),
                };
                return (JsonNode)o;
            }).ToArray()),
            ["boards"] = new JsonArray(boards.Select(b =>
            {
                var key = b["_key"]!.GetValue<string>();
                var owner = Email(long.TryParse(OwnerId(b), out var oid) ? oid : null);
                var doc = Strip(b);
                RewriteSources(doc, Source);
                doc = JsonNode.Parse(Tokenize(doc.ToJsonString()))!.AsObject();
                return (JsonNode)new JsonObject { ["key"] = key, ["name"] = b["name"]?.GetValue<string>(), ["owner"] = owner, ["document"] = doc };
            }).ToArray()),
            ["notIncluded"] = new JsonArray(NotIncluded.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
        };
        await _audit.WriteAsync(company, "Promotion", "export", _me.UserId, "promotion.export", true, "promotion",
            detail: $"{boards.Count} dashboards, {products.Count} products ({ontologies.Count} ontologies), {queries.Count} saved queries, {semanticViews.Count} semantic views", collapse: false);
        return bundle;
    }

    private static readonly JsonSerializerOptions CaseInsensitive = new() { PropertyNameCaseInsensitive = true };
    /// <summary>Semantic view fields that belong to the environment (the table and column snapshots are rebuilt from the target catalog).</summary>
    private static readonly string[] ViewVolatile = { "_key", "_id", "_rev", "version", "table", "columns" };
    /// <summary>KPI fields that belong to the environment: test results and certification are redone in the target.</summary>
    private static readonly string[] KpiVolatile =
    {
        "_key", "_id", "_rev", "isTested", "queryTested", "lastTestedAt", "isValid", "certified", "certifiedBy", "certifiedAt",
        "validationErrors", "score", "scoreReasons", "createdAt",
    };
    private static readonly HashSet<string> TableFields = new(StringComparer.OrdinalIgnoreCase)
        { "mappedTableIds", "tableId", "targetTableId", "sourceTableId", "tableKey", "tableIds" };

    private async Task<JsonObject?> RawAsync(string id)
    {
        try
        {
            var el = (await _arango.QueryAsync<JsonElement>("RETURN DOCUMENT(@id)", new Dictionary<string, object> { { "id", id } })).FirstOrDefault();
            return el.ValueKind == JsonValueKind.Object ? JsonNode.Parse(el.GetRawText())!.AsObject() : null;
        }
        catch (ArangoDBNetStandard.ApiErrorException) { return null; } // a collection that doesn't exist yet
    }

    private static JsonNode? GetCI(JsonObject o, string name) => o.FirstOrDefault(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static void SetCI(JsonObject o, string name, JsonNode? value)
    {
        var existing = o.FirstOrDefault(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Key;
        o[existing ?? name] = value;
    }

    private static JsonObject StripCI(JsonObject o, IEnumerable<string> names)
    {
        var copy = JsonNode.Parse(o.ToJsonString())!.AsObject();
        foreach (var n in names)
            foreach (var k in copy.Select(kv => kv.Key).Where(k => string.Equals(k, n, StringComparison.OrdinalIgnoreCase)).ToList()) copy.Remove(k);
        return copy;
    }

    /// <summary>Table keys held in table-ish fields (mappedTableIds, tableId, targetTableId…), with or without "Table/".</summary>
    private static void CollectTableFields(JsonNode? n, HashSet<string> tables, bool skipSnapshots = false)
    {
        switch (n)
        {
            case JsonObject o:
                foreach (var (k, v) in o)
                {
                    if (skipSnapshots && (string.Equals(k, "table", StringComparison.OrdinalIgnoreCase) || string.Equals(k, "columns", StringComparison.OrdinalIgnoreCase))) continue;
                    if (TableFields.Contains(k))
                    {
                        var values = v is JsonArray a ? a.Select(x => x?.ToString()) : new[] { v?.ToString() };
                        foreach (var t in values.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Replace("Table/", "")).Where(x => x.Length >= 20)) tables.Add(t);
                    }
                    else CollectTableFields(v, tables, skipSnapshots);
                }
                break;
            case JsonArray arr:
                foreach (var x in arr) CollectTableFields(x, tables, skipSnapshots);
                break;
        }
    }

    /// <summary>The board owner's user id (stored as owner.Id; older documents may use owner.id).</summary>
    private static string? OwnerId(JsonObject b) =>
        (b["owner"]?["Id"] ?? b["owner"]?["id"]) is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static void AddSource(string? from, string? entity, HashSet<long> products, HashSet<string> tables)
    {
        switch (from?.ToLowerInvariant())
        {
            case "product" when long.TryParse(entity, out var id): products.Add(id); break;
            case "repository" when !string.IsNullOrEmpty(entity): tables.Add(entity.Replace("Table/", "")); break;
        }
    }

    /// <summary>Every {from, entity} pair (board and widget sources) and every Table/… id and cte_source_N in the document.</summary>
    private static void CollectRefs(JsonNode? n, HashSet<long> products, HashSet<long> queries, HashSet<string> tables)
    {
        switch (n)
        {
            case JsonObject o:
                var from = o["from"] is JsonValue fv && fv.TryGetValue<string>(out var f) ? f : null;
                var entity = o["entity"] is JsonValue ev && ev.TryGetValue<string>(out var e) ? e : null;
                if (from != null && entity != null)
                {
                    if (from.Equals("query", StringComparison.OrdinalIgnoreCase) && long.TryParse(entity, out var q)) queries.Add(q);
                    else AddSource(from, entity, products, tables);
                }
                foreach (var kv in o) CollectRefs(kv.Value, products, queries, tables);
                break;
            case JsonArray a:
                foreach (var x in a) CollectRefs(x, products, queries, tables);
                break;
            case JsonValue v when v.TryGetValue<string>(out var s):
                foreach (Match m in Regex.Matches(s, @"Table/([A-Za-z0-9_\-]{20,})")) tables.Add(m.Groups[1].Value);
                foreach (Match m in CteSource.Matches(s)) if (long.TryParse(m.Groups[1].Value, out var id)) queries.Add(id);
                break;
        }
    }

    private static void RewriteSources(JsonNode? n, Func<string?, string?, JsonNode?> map)
    {
        switch (n)
        {
            case JsonObject o:
                if (o["from"] is JsonValue fv && fv.TryGetValue<string>(out var f))
                {
                    if (o["entity"] is JsonValue ev && ev.TryGetValue<string>(out var e)) o["entity"] = map(f, e);
                    // a hydrated copy (widgets keep one): only its reference travels, not the source's names, ids and domains
                    else if (o["entity"] is JsonObject eo && eo["id"] is JsonValue idv) o["entity"] = map(f, idv.ToString());
                }
                foreach (var kv in o.ToList()) RewriteSources(kv.Value, map);
                break;
            case JsonArray a:
                foreach (var x in a) RewriteSources(x, map);
                break;
        }
    }

    private static JsonObject Strip(JsonObject doc)
    {
        var copy = JsonNode.Parse(doc.ToJsonString())!.AsObject();
        foreach (var k in Volatile) copy.Remove(k);
        if (copy["widgets"] is JsonArray widgets)
            foreach (var w in widgets.OfType<JsonObject>()) w.Remove("owner");
        return copy;
    }

    // ================================================================== plan / apply

    public sealed class Mapping
    {
        /// <summary>Bundle connection name → connection name in this environment (default: the same name).</summary>
        public Dictionary<string, string> Connections { get; set; } = new();
        /// <summary>Bundle connection name → (database in the bundle → database here), e.g. VALUEPULSE_DEV → VALUEPULSE_PROD.</summary>
        public Dictionary<string, Dictionary<string, string>> Databases { get; set; } = new();
        /// <summary>
        /// The bundle's KPIs become the promoted tables' only KPIs: any other KPI on those tables (for example the ones
        /// the platform generated when the connection was first synced) is removed. Used when seeding sample content.
        /// </summary>
        public bool ReplaceKpis { get; set; }
    }

    public sealed class Item
    {
        public string Kind { get; set; } = "";
        public string Ref { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>create | update | unchanged | delete (replaceKpis) | error</summary>
        public string Action { get; set; } = "";
        public string? TargetId { get; set; }
        public List<string> Notes { get; set; } = new();
    }

    public sealed class Result
    {
        public bool Applied { get; set; }
        public List<Item> Items { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        public List<string> NotIncluded { get; set; } = PromotionService.NotIncluded.ToList();
        public int Errors => Items.Count(i => i.Action == "error");
    }

    public async Task<Result> RunAsync(JsonObject bundle, Mapping map, bool apply, ClaimsPrincipal user, CancellationToken ct)
    {
        if (bundle["format"]?.GetValue<string>() != Format) throw new PromotionException(400, $"Not a {Format} bundle.");
        if (apply)
        {
            var missing = new[] { ("bi", "biBoardCreate"), ("bi", "biBoardUpdate"), ("products", "productCreate"), ("products", "productUpdate") }
                .Where(x => !JwtScopeClaims.HasScope(user, x.Item1, x.Item2)).Select(x => $"{x.Item1}:{x.Item2}").ToList();
            if (missing.Count > 0) throw new PromotionException(403, $"Applying a promotion needs {string.Join(", ", missing)}.");
        }
        var company = _me.CompanyId;
        var result = new Result { Applied = apply };

        // connections and databases
        var connByAlias = new Dictionary<string, ConnectionDB>(StringComparer.OrdinalIgnoreCase);
        var renames = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in (bundle["connections"] as JsonArray ?? new()).OfType<JsonObject>())
        {
            var alias = c["alias"]!.GetValue<string>();
            var wanted = map.Connections.TryGetValue(alias, out var m) ? m : alias;
            var target = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == company && x.Name.ToLower() == wanted.ToLower(), ct);
            if (target == null)
                result.Items.Add(new Item { Kind = "connection", Ref = alias, Name = wanted, Action = "error", Notes = { $"No connection named \"{wanted}\" here. Create it (and sync its catalog) first, or map \"{alias}\" to an existing one." } });
            else connByAlias[alias] = target;
            renames[alias] = map.Databases.TryGetValue(alias, out var d) ? new Dictionary<string, string>(d, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
        }
        string Db(string alias, string? db) => db != null && renames.TryGetValue(alias, out var r) && r.TryGetValue(db, out var to) ? to : db ?? "";

        // tables
        var tableKey = new Dictionary<string, string>();
        foreach (var t in (bundle["tables"] as JsonArray ?? new()).OfType<JsonObject>())
        {
            var r = t["ref"]!.GetValue<string>();
            var alias = t["connection"]!.GetValue<string>();
            var (db, schema, name) = (Db(alias, t["database"]?.GetValue<string>()), t["schema"]?.GetValue<string>() ?? "", t["name"]!.GetValue<string>());
            var label = $"{db}.{schema}.{name}";
            if (!connByAlias.TryGetValue(alias, out var conn)) { result.Items.Add(new Item { Kind = "table", Ref = r, Name = label, Action = "error", Notes = { $"Its connection \"{alias}\" isn't mapped." } }); continue; }
            var key = (await _arango.QueryAsync<string>(
                @"FOR d IN Database FILTER TO_STRING(d.connectionId) == @c AND LOWER(d.name) == LOWER(@db)
                    FOR s IN 1..1 OUTBOUND d HasSchema FILTER LOWER(s.name) == LOWER(@schema)
                      FOR t IN 1..1 OUTBOUND s HasTable FILTER LOWER(t.name) == LOWER(@name) AND t.removedAt == null
                        LIMIT 1 RETURN t._key",
                new Dictionary<string, object> { { "c", conn.Id.ToString() }, { "db", db }, { "schema", schema }, { "name", name } })).FirstOrDefault();
            if (key == null) result.Items.Add(new Item { Kind = "table", Ref = r, Name = label, Action = "error", Notes = { $"Not in the catalog of \"{conn.Name}\". Sync the connection, or map the database name." } });
            else tableKey[r] = key;
        }

        // people (by email) and departments (by name)
        var people = await _db.Users.AsNoTracking().Where(u => u.CompanyId == company && u.Kind != "service" && u.Status == "active")
            .Select(u => new { u.Id, u.Email, u.Name, u.Status }).ToListAsync(ct);
        var byEmail = people.GroupBy(p => p.Email.ToLower()).ToDictionary(g => g.Key, g => g.First());
        long PersonOr(string? email, List<string> notes, string what)
        {
            if (!string.IsNullOrWhiteSpace(email) && byEmail.TryGetValue(email.ToLower(), out var p)) return p.Id;
            if (!string.IsNullOrWhiteSpace(email)) notes.Add($"{what} {email} has no account here: you are set instead.");
            return _me.UserId;
        }
        var departments = (await _db.Companies.AsNoTracking().Where(c => c.Id == company).Select(c => c.Departments).FirstOrDefaultAsync(ct)) ?? new();

        // products: assets first (360s refer to them)
        var productId = new Dictionary<string, long>();
        var plannedId = -1L;
        foreach (var p in (bundle["products"] as JsonArray ?? new()).OfType<JsonObject>().OrderBy(x => x["kit"]?.GetValue<string>() == "360"))
        {
            var item = new Item { Kind = "product", Ref = p["ref"]!.GetValue<string>(), Name = p["name"]!.GetValue<string>() };
            result.Items.Add(item);
            var kit = p["kit"]?.GetValue<string>() ?? "asset";
            string? table = null;
            if (p["table"]?.GetValue<string>() is { } tr && !tableKey.TryGetValue(tr, out table)) { item.Action = "error"; item.Notes.Add("Its table isn't available here (see the table errors)."); continue; }
            var assets = new List<long>();
            var assetsMissing = false;
            foreach (var a in (p["assets"] as JsonArray ?? new()).Select(x => x!.GetValue<string>()))
                if (productId.TryGetValue(a, out var aid)) assets.Add(aid); else assetsMissing = true;
            if (assetsMissing) { item.Action = "error"; item.Notes.Add("One of its asset products couldn't be promoted."); continue; }

            var deptName = p["department"]?.GetValue<string>();
            var dept = deptName == null ? null : departments.FirstOrDefault(d => string.Equals(d.Name, deptName, StringComparison.OrdinalIgnoreCase))?.Id;
            if (deptName != null && dept == null) item.Notes.Add($"Domain \"{deptName}\" doesn't exist here: left empty.");
            var owner = PersonOr(p["owner"]?.GetValue<string>(), item.Notes, "Owner");
            var custodians = new List<UserLight>();
            foreach (var em in (p["custodians"] as JsonArray ?? new()).Select(x => x?.GetValue<string>()).Where(x => x != null))
                if (byEmail.TryGetValue(em!.ToLower(), out var c)) custodians.Add(new UserLight { Id = c.Id.ToString(), Name = c.Name, Email = c.Email, Status = c.Status });
                else item.Notes.Add($"Custodian {em} has no account here: skipped.");

            var existing = await _db.Products.FirstOrDefaultAsync(x => x.CompanyId == company && x.Kit == kit && x.Name.ToLower() == item.Name.ToLower(), ct);
            var connectionId = table == null ? (long?)null : long.TryParse(await _tenant.ConnectionOfAsync(table), out var cid) ? cid : null;
            if (kit == "360" && assets.Count > 0)
            {
                var first = assets[0];
                connectionId = first > 0 ? await _db.Products.Where(x => x.Id == first).Select(x => x.ConnectionId).FirstOrDefaultAsync(ct) : null;
            }
            void Fill(ProductDB x)
            {
                x.Kit = kit;
                x.Name = item.Name;
                x.Status = p["status"]?.GetValue<string>() ?? x.Status ?? "draft";
                x.Note = p["note"]?.GetValue<string>();
                x.ChatContext = p["chatContext"]?.GetValue<string>();
                x.Audience = p["audience"]?.GetValue<string>();
                x.Sensitivity = p["sensitivity"]?.GetValue<string>();
                // who can open it travels with it (an unset one keeps the target's value: grants aren't promoted)
                x.GeneralAccess = GeneralAccess.Normalize(p["generalAccess"]?.GetValue<string>()) ?? x.GeneralAccess;
                x.Sla = p["sla"]?.GetValue<double>() ?? 0;
                x.Glossary = p["glossary"]?.GetValue<string>();
                x.Department = dept;
                x.Custodians = custodians;
                if (kit == "asset") { x.RepositoryId = table; x.ConnectionId = connectionId; }
                else { x.Assets = assets; x.ConnectionId = connectionId ?? x.ConnectionId; }
            }
            if (existing == null)
            {
                item.Action = "create";
                if (apply)
                {
                    var created = new ProductDB { CompanyId = company, OwnerId = owner, CreatedDate = DateTime.UtcNow };
                    Fill(created);
                    _db.Products.Add(created);
                    await _db.SaveChangesAsync(ct);
                    productId[item.Ref] = created.Id;
                    item.TargetId = created.Id.ToString();
                    // discovery builds an ontology: not when the bundle brings the curated one
                    if (kit == "360" && p["ontology"] is not JsonObject) await _productJobs.EnqueueProduct360Discovery(created.Id);
                }
                else productId[item.Ref] = plannedId--;
            }
            else
            {
                var before = Fingerprint(existing);
                Fill(existing);
                var changed = Fingerprint(existing) != before;
                item.Action = changed ? "update" : "unchanged";
                item.TargetId = existing.Id.ToString();
                productId[item.Ref] = existing.Id;
                if (apply && changed) await _db.SaveChangesAsync(ct);
                else await _db.Entry(existing).ReloadAsync(ct); // a plan (or no change) leaves the row exactly as it was
            }
        }

        // the SQL text: database renames (VALUEPULSE_DEV → VALUEPULSE_PROD), then tokens → ids here
        var dbRenames = renames.SelectMany(kv => kv.Value).Where(kv => !string.Equals(kv.Key, kv.Value, StringComparison.Ordinal)).ToList();
        var queryId = new Dictionary<string, long>();
        string Resolve(string s, List<string> unresolved)
        {
            s = RenameDatabases(s, dbRenames);
            return Token.Replace(s, m =>
            {
                var (kind, r) = (m.Groups[1].Value, m.Groups[2].Value);
                string? v = kind switch
                {
                    "table" => tableKey.TryGetValue(r, out var k) ? k : null,
                    "product" => productId.TryGetValue(r, out var pid) ? pid.ToString() : null,
                    "query" => queryId.TryGetValue(r, out var qid) ? qid.ToString() : null,
                    _ => null,
                };
                if (v == null) { unresolved.Add($"{kind} {r}"); return m.Value; }
                return v;
            });
        }

        var now = DateTime.UtcNow;

        // semantic views of the tables (keyed by the target's table key; table/column snapshots from the target catalog)
        foreach (var sv in (bundle["semanticViews"] as JsonArray ?? new()).OfType<JsonObject>())
        {
            var tref = sv["table"]!.GetValue<string>();
            var item = new Item { Kind = "semantic view", Ref = tref, Name = GetCI(sv["view"]!.AsObject(), "label")?.ToString() ?? tref };
            result.Items.Add(item);
            if (!tableKey.TryGetValue(tref, out var key)) { item.Action = "error"; item.Notes.Add("Its table isn't available here."); continue; }
            item.TargetId = key;
            var unresolved = new List<string>();
            var desired = JsonNode.Parse(Resolve(sv["view"]!.ToJsonString(), unresolved))!.AsObject();
            if (unresolved.Count > 0) { item.Action = "error"; item.Notes.Add($"Can't resolve {string.Join(", ", unresolved.Distinct())} here (a related table isn't promoted or synced)."); continue; }
            var existing = await RawAsync($"SemanticView/{key}");
            if (existing != null && JsonNode.DeepEquals(StripCI(existing, ViewVolatile), StripCI(desired, ViewVolatile))) { item.Action = "unchanged"; continue; }
            item.Action = existing == null ? "create" : "update";
            if (!apply) continue;
            var view = desired.Deserialize<SemanticViewVertex>(CaseInsensitive)!;
            view.TableId = key;
            var catalog = await _arango.GetTableWithColumnsByIdAsync($"Table/{key}");
            view.Table = catalog?.Table!;
            view.Columns = catalog?.Columns ?? new();
            await _views.SaveViewAsync(view);
        }

        // KPIs of the tables (matched by title; tested and certified again in the target)
        foreach (var group in (bundle["kpis"] as JsonArray ?? new()).OfType<JsonObject>())
        {
            var tref = group["table"]!.GetValue<string>();
            tableKey.TryGetValue(tref, out var key);
            var current = key == null ? new List<JsonObject>() : (await _arango.QueryAsync<JsonElement>("FOR k IN 1..1 OUTBOUND CONCAT('Table/', @t) HasKpi RETURN k",
                new Dictionary<string, object> { { "t", key } })).Select(e => JsonNode.Parse(e.GetRawText())!.AsObject()).ToList();
            // one target KPI per source KPI: same title and SQL first, then same title; never the same one twice
            var used = new HashSet<string>();
            JsonObject? Match(string title, string? sql)
            {
                var m = current.FirstOrDefault(c => !used.Contains(c["_key"]!.ToString()) && string.Equals(GetCI(c, "title")?.ToString(), title, StringComparison.OrdinalIgnoreCase)
                                                    && string.Equals(GetCI(c, "sql")?.ToString(), sql, StringComparison.Ordinal))
                        ?? current.FirstOrDefault(c => !used.Contains(c["_key"]!.ToString()) && string.Equals(GetCI(c, "title")?.ToString(), title, StringComparison.OrdinalIgnoreCase));
                if (m != null) used.Add(m["_key"]!.ToString());
                return m;
            }
            foreach (var k in (group["items"] as JsonArray ?? new()).OfType<JsonObject>())
            {
                var title = GetCI(k, "title")?.ToString() ?? "KPI";
                var item = new Item { Kind = "KPI", Ref = tref, Name = title };
                result.Items.Add(item);
                if (key == null) { item.Action = "error"; item.Notes.Add("Its table isn't available here."); continue; }
                var unresolved = new List<string>();
                var desired = JsonNode.Parse(Resolve(k.ToJsonString(), unresolved))!.AsObject();
                if (unresolved.Count > 0) { item.Action = "error"; item.Notes.Add($"Can't resolve {string.Join(", ", unresolved.Distinct())} here."); continue; }
                // an identical KPI first (tables can hold several with the same title and SQL), then by title and SQL, then title
                var existing = current.FirstOrDefault(c => !used.Contains(c["_key"]!.ToString()) && JsonNode.DeepEquals(StripCI(c, KpiVolatile), StripCI(desired, KpiVolatile)));
                if (existing != null) used.Add(existing["_key"]!.ToString());
                else existing = Match(title, GetCI(desired, "sql")?.ToString());
                if (existing != null && JsonNode.DeepEquals(StripCI(existing, KpiVolatile), StripCI(desired, KpiVolatile))) { item.Action = "unchanged"; item.TargetId = existing["_key"]?.ToString(); continue; }
                item.Action = existing == null ? "create" : "update";
                if (!apply) continue;
                foreach (var f in new[] { "isTested", "queryTested", "isValid", "certified" }) SetCI(desired, f, false);
                SetCI(desired, "validationErrors", new JsonArray());
                if (existing == null)
                {
                    SetCI(desired, "createdAt", now.ToString("O"));
                    var newKey = (await _arango.QueryAsync<string>("INSERT @doc INTO TableKpi RETURN NEW._key", new Dictionary<string, object> { { "doc", desired } })).First();
                    await _arango.QueryAsync<string>("INSERT { _from: CONCAT('Table/', @t), _to: CONCAT('TableKpi/', @k) } INTO HasKpi RETURN NEW._key",
                        new Dictionary<string, object> { { "t", key }, { "k", newKey } });
                    item.TargetId = newKey;
                }
                else
                {
                    item.TargetId = existing["_key"]!.ToString();
                    await _arango.QueryAsync<string>("UPDATE @k WITH @doc IN TableKpi RETURN NEW._key", new Dictionary<string, object> { { "k", item.TargetId }, { "doc", desired } });
                }
            }
            // replacing: the table's other KPIs go (only when every KPI of the group resolved, so nothing is lost half-way)
            if (map.ReplaceKpis && key != null && !result.Items.Any(i => i.Kind == "KPI" && i.Ref == tref && i.Action == "error"))
            {
                var extra = current.Where(c => !used.Contains(c["_key"]!.ToString())).ToList();
                foreach (var c in extra)
                    result.Items.Add(new Item { Kind = "KPI", Ref = tref, Name = GetCI(c, "title")?.ToString() ?? "KPI", Action = "delete", TargetId = c["_key"]!.ToString() });
                if (apply && extra.Count > 0)
                {
                    var keys = extra.Select(c => c["_key"]!.ToString()).ToList();
                    await _arango.QueryAsync<string>("FOR e IN HasKpi FILTER e._to IN @ids REMOVE e IN HasKpi RETURN OLD._key",
                        new Dictionary<string, object> { { "ids", keys.Select(k => "TableKpi/" + k).ToList() } });
                    await _arango.QueryAsync<string>("FOR k IN TableKpi FILTER k._key IN @keys REMOVE k IN TableKpi RETURN OLD._key",
                        new Dictionary<string, object> { { "keys", keys } });
                }
            }
        }

        // ontologies of the products (content as curated; the concept graph is rebuilt here; certification goes stale)
        foreach (var p in (bundle["products"] as JsonArray ?? new()).OfType<JsonObject>().Where(x => x["ontology"] is JsonObject))
        {
            var o = p["ontology"]!.AsObject();
            var item = new Item { Kind = "ontology", Ref = p["ref"]!.GetValue<string>(), Name = p["name"]!.GetValue<string>() };
            result.Items.Add(item);
            if (!productId.TryGetValue(item.Ref, out var pid)) { item.Action = "error"; item.Notes.Add("Its data product couldn't be promoted."); continue; }
            var unresolved = new List<string>();
            var content = JsonNode.Parse(Resolve(o["content"]!.ToJsonString(), unresolved))!.AsObject();
            if (unresolved.Count > 0) { item.Action = "error"; item.Notes.Add($"Can't resolve {string.Join(", ", unresolved.Distinct())} here (a mapped table isn't promoted or synced)."); continue; }
            BusinessOntology typed;
            try { typed = content.Deserialize<BusinessOntology>(CaseInsensitive) ?? throw new JsonException("empty"); }
            catch (Exception e) when (e is JsonException or NotSupportedException) { item.Action = "error"; item.Notes.Add($"The ontology content isn't valid: {e.Message.Split(". ")[0]}."); continue; }
            var existingRaw = pid > 0 ? await RawAsync($"Ontology/ontology_{pid}") : null;
            item.TargetId = pid > 0 ? $"ontology_{pid}" : null;
            // compared through the model, so defaults the app fills in (empty rules/actions lists…) don't count as changes
            if (existingRaw != null && GetCI(existingRaw, "content") is JsonNode had &&
                JsonNode.DeepEquals(JsonSerializer.SerializeToNode(had.Deserialize<BusinessOntology>(CaseInsensitive)), JsonSerializer.SerializeToNode(typed)))
            { item.Action = "unchanged"; continue; }
            item.Action = existingRaw == null ? "create" : "update";
            var existing = pid > 0 ? await _arango.GetOntologyByProductIdAsync(pid.ToString()) : null;
            if (existing?.Certification?.Status == "certified")
                item.Notes.Add("It was certified here: the promoted version needs certifying again.");
            if (!apply) continue;
            var v = existing ?? new OntologyVertex { Key = $"ontology_{pid}", ProductId = pid.ToString(), CreatedAt = now, History = new() };
            v.Content = typed;
            v.Domain = o["domain"]?.ToString() ?? v.Domain ?? typed.Domain;
            v.Status = o["status"]?.ToString() ?? v.Status ?? "Active";
            v.TypeColors = o["typeColors"]?.Deserialize<Dictionary<string, string>>() ?? v.TypeColors ?? new();
            v.Version = existing == null ? 1 : existing.Version + 1;
            v.History ??= new();
            v.History.Insert(0, new OntologyChange { At = now, ById = _me.UserId, By = byEmail.Values.FirstOrDefault(x => x.Id == _me.UserId)?.Name, Action = "promoted", Summary = $"Promoted from company {bundle["source"]?["company"]} ({bundle["exportedAt"]})" });
            await _arango.UpsertVertexAsync("Ontology", v.Key, v);
            await _ontologies.RebuildGraphAsync(pid, v, ct);
        }

        // saved queries
        foreach (var q in (bundle["queries"] as JsonArray ?? new()).OfType<JsonObject>())
        {
            var item = new Item { Kind = "query", Ref = q["ref"]!.GetValue<string>(), Name = q["name"]!.GetValue<string>() };
            result.Items.Add(item);
            var unresolved = new List<string>();
            var resolved = JsonNode.Parse(Resolve(q.ToJsonString(), unresolved))!.AsObject();
            if (unresolved.Count > 0) { item.Action = "error"; item.Notes.Add($"Can't resolve {string.Join(", ", unresolved.Distinct())} here."); continue; }
            var existing = await _db.Explorers.FirstOrDefaultAsync(x => x.CompanyId == company && x.Name.ToLower() == item.Name.ToLower(), ct);
            void Fill(ExplorerDb x)
            {
                x.Name = item.Name;
                x.Note = resolved["note"]?.GetValue<string>();
                x.Input = resolved["input"]?.GetValue<string>() ?? "";
                x.Engine = resolved["engine"]?.GetValue<string>();
                x.Grid = resolved["grid"]?.GetValue<string>();
                x.SourceFrom = resolved["sourceFrom"]?.GetValue<string>() ?? "";
                x.SourceEntity = resolved["source"]?.GetValue<string>() ?? "";
                x.Semantic = resolved["semantic"]?.Deserialize<ExplorerSemanticData>();
            }
            if (existing == null)
            {
                item.Action = "create";
                if (apply)
                {
                    var created = new ExplorerDb { CompanyId = company, OwnerId = _me.UserId, CreatedDate = DateTime.UtcNow };
                    Fill(created);
                    _db.Explorers.Add(created);
                    await _db.SaveChangesAsync(ct);
                    queryId[item.Ref] = created.Id;
                    item.TargetId = created.Id.ToString();
                }
                else queryId[item.Ref] = plannedId--;
            }
            else
            {
                var before = JsonSerializer.Serialize(new { existing.Input, existing.Note, existing.Engine, existing.SourceFrom, existing.SourceEntity, existing.Semantic });
                Fill(existing);
                var changed = JsonSerializer.Serialize(new { existing.Input, existing.Note, existing.Engine, existing.SourceFrom, existing.SourceEntity, existing.Semantic }) != before;
                item.Action = changed ? "update" : "unchanged";
                item.TargetId = existing.Id.ToString();
                queryId[item.Ref] = existing.Id;
                if (apply && changed) await _db.SaveChangesAsync(ct);
                else await _db.Entry(existing).ReloadAsync(ct);
            }
        }

        // dashboards (same key in every environment)
        foreach (var b in (bundle["boards"] as JsonArray ?? new()).OfType<JsonObject>())
        {
            var sourceKey = b["key"]!.GetValue<string>();
            var item = new Item { Kind = "dashboard", Ref = sourceKey, Name = b["name"]?.GetValue<string>() ?? sourceKey };
            result.Items.Add(item);
            var unresolved = new List<string>();
            var desired = JsonNode.Parse(Resolve(b["document"]!.ToJsonString(), unresolved))!.AsObject();
            if (unresolved.Count > 0) { item.Action = "error"; item.Notes.Add($"Can't resolve {string.Join(", ", unresolved.Distinct())} here."); continue; }
            async Task<JsonObject?> Load(string k)
            {
                var el = (await _arango.QueryAsync<JsonElement>("RETURN DOCUMENT(CONCAT('Board/', @k))", new Dictionary<string, object> { { "k", k } })).FirstOrDefault();
                return el.ValueKind == JsonValueKind.Object ? JsonNode.Parse(el.GetRawText())!.AsObject() : null;
            }
            // The dashboard keeps its key in every environment. When that key is another company's here (two companies
            // on one server, e.g. staging and production tenants), it gets a key derived from both, the same on every run.
            var key = sourceKey;
            var existing = await Load(key);
            if (existing != null && existing["companyId"]?.GetValue<long>() != company)
            {
                key = $"c{company}-{sourceKey}";
                existing = await Load(key);
                if (existing != null && existing["companyId"]?.GetValue<long>() != company)
                {
                    item.Action = "error";
                    item.Notes.Add("This dashboard's key is taken by another company here.");
                    continue;
                }
            }
            item.TargetId = key;
            if (existing != null && JsonNode.DeepEquals(Strip(existing), Strip(desired))) { item.Action = "unchanged"; continue; }
            item.Action = existing == null ? "create" : "update";
            var nowText = now.ToString("O");
            // what belongs to this environment stays: owner, favourites, views, certification (made stale by the change)
            if (existing != null)
                foreach (var k in new[] { "owner", "favoritedBy", "viewedBy", "certified", "certRequest", "certHistory", "created", "thread", "images" })
                    if (existing[k] != null) desired[k] = existing[k]!.DeepClone();
            if (existing == null)
            {
                desired["owner"] = new JsonObject { ["Id"] = PersonOr(b["owner"]?.GetValue<string>(), item.Notes, "Owner").ToString() };
                desired["created"] = nowText;
            }
            if (desired["certified"] is JsonObject cert)
            {
                cert["stale"] = true;
                cert["editedAt"] = nowText;
                item.Notes.Add("It was certified here: the promoted change marks the certification stale until it is re-certified.");
                var history = desired["certHistory"] as JsonArray ?? new JsonArray();
                history.Insert(0, new JsonObject { ["action"] = "promoted", ["byId"] = _me.UserId, ["at"] = nowText });
                desired["certHistory"] = history;
            }
            desired["_key"] = key;
            desired["companyId"] = company;
            desired["updated"] = nowText;
            // a bundle is an editable file: refuse a dashboard the app couldn't read (it would break the dashboards list)
            try { _ = desired.Deserialize<ValuePulse.Backend.Models.Graph.BoardVertex>() ?? throw new JsonException("empty"); }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
            {
                item.Action = "error";
                item.Notes.Add($"The dashboard document isn't valid: {e.Message.Split(". ")[0]}.");
                continue;
            }
            if (apply)
            {
                await _arango.QueryAsync<string>("UPSERT { _key: @k } INSERT @doc REPLACE @doc IN Board RETURN NEW._key",
                    new Dictionary<string, object> { { "k", key }, { "doc", desired } });
                // every schedule (a single older schedule is a one-item list); paused ones get no recurring job
                var schedule = desired["schedule"];
                var list = ScheduleRules.ReadList(
                    schedule is JsonObject ? schedule.Deserialize<Schedule>() : null,
                    desired["schedules"] is JsonArray arr ? arr.Deserialize<List<Schedule>>() : null);
                if (list.Count > 0) _schedules.UpsertDashboardSchedules(key, list);
                else _schedules.RemoveDashboardSchedule(key);
            }
        }

        foreach (var i in result.Items.Where(i => i.Notes.Count > 0 && i.Action != "error")) result.Warnings.AddRange(i.Notes.Select(n => $"{i.Kind} \"{i.Name}\": {n}"));
        if (apply)
            await _audit.WriteAsync(company, "Promotion", "apply", _me.UserId, "promotion.apply", result.Errors == 0, "promotion",
                detail: string.Join(", ", result.Items.GroupBy(i => i.Action).Select(g => $"{g.Count()} {g.Key}")), collapse: false);
        return result;
    }

    /// <summary>
    /// Renames databases (catalogs) in SQL text where they qualify a name: <c>VALUEPULSE_DEV.GOLD.T</c>,
    /// <c>"VALUEPULSE_DEV"."GOLD"</c>, <c>`dev`.`gold`</c>, <c>[dev].[dbo]</c>. A word that merely contains the name, or isn't
    /// followed by a dot, is left alone.
    /// </summary>
    public static string RenameDatabases(string sql, IEnumerable<KeyValuePair<string, string>> renames)
    {
        foreach (var (from, to) in renames)
        {
            if (string.IsNullOrEmpty(from) || string.Equals(from, to, StringComparison.Ordinal)) continue;
            var pattern = new Regex($@"(?<![A-Za-z0-9_$""`\]])([""`\[]?){Regex.Escape(from)}([""`\]]?)(?=\.)", RegexOptions.IgnoreCase);
            sql = pattern.Replace(sql, m => m.Groups[1].Value + to + m.Groups[2].Value);
        }
        return sql;
    }

    private static string Fingerprint(ProductDB p) => JsonSerializer.Serialize(new
    {
        p.Name, p.Status, p.Note, p.ChatContext, p.Audience, p.Sensitivity, p.Sla, p.Glossary, p.Department, p.RepositoryId, p.ConnectionId,
        Assets = p.Assets ?? new(), Custodians = (p.Custodians ?? new()).Select(c => c.Id),
    });
}

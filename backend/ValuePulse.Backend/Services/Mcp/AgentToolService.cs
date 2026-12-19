using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.Mcp;

/// <summary>A refusal the agent can read: a stable code and one plain sentence that names no value the agent may not see.</summary>
public sealed class AgentToolException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>What a tool call came to. <see cref="Detail"/> is what the audit log keeps: a code and ids, never values.</summary>
public sealed record AgentToolOutcome(object? Value, string Code, string? Message, string Detail)
{
    public bool Ok => Code == "ok";
    /// <summary>The audit row's result: allowed, denied (a refusal) or failed (something went wrong or was malformed).</summary>
    public string Result => Ok ? "allowed" : Code is "not_permitted" or "not_a_member" or "write_not_allowed" or "not_found" or "rate_limited" ? "denied" : "failed";
}

/// <summary>
/// The cross-module agent tools (glossary, KPIs, lineage, certification, read-only queries, dashboard tiles, reading
/// documents, CollabIQ channels). Every tool calls the services and permission checks the screens use; the caller is the
/// agent's own account. Refusals are thrown as <see cref="AgentToolException"/> and come back as an outcome.
/// </summary>
public class AgentToolService
{
    private static readonly ConcurrentDictionary<long, Queue<DateTime>> Calls = new();

    private readonly AppDbContext _db;
    private readonly IResourceAccessEvaluator _access;
    private readonly IServiceProvider _services;
    private readonly ICurrentUserContext _me;

    public AgentToolService(AppDbContext db, IResourceAccessEvaluator access, IServiceProvider services, ICurrentUserContext me)
    { _db = db; _access = access; _services = services; _me = me; }

    private T Svc<T>() where T : notnull => _services.GetService(typeof(T)) is T t ? t : throw new AgentToolException("unavailable", "This tool is not available on this server.");

    private static AgentToolException Denied(string what) => new("not_permitted", what);
    private static AgentToolException NotFound(string what) => new("not_found", what);
    private static AgentToolException Invalid(string what) => new("invalid_input", what);

    /// <summary>Clears the rolling window of one agent (tests).</summary>
    public static void ResetRate(long userId) => Calls.TryRemove(userId, out _);

    private static bool OverLimit(long userId)
    {
        var q = Calls.GetOrAdd(userId, _ => new Queue<DateTime>());
        lock (q)
        {
            var now = DateTime.UtcNow;
            while (q.Count > 0 && now - q.Peek() > TimeSpan.FromMinutes(1)) q.Dequeue();
            if (q.Count >= AgentToolCatalogue.CallsPerMinute) return true;
            q.Enqueue(now);
            return false;
        }
    }

    public async Task<AgentToolOutcome> CallAsync(string name, JsonElement args, ClaimsPrincipal user, CancellationToken ct)
    {
        var detail = new List<string>();
        try
        {
            if (OverLimit(_me.UserId)) throw new AgentToolException("rate_limited", $"At most {AgentToolCatalogue.CallsPerMinute} tool calls a minute. Wait a little and try again.");
            if (args.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined)) throw Invalid("arguments must be an object.");
            object value = name switch
            {
                "search_glossary" => await SearchGlossaryAsync(args, user, detail, ct),
                "search_kpis" => await SearchKpisAsync(args, user, detail, ct),
                "get_lineage" => await LineageAsync(args, user, detail, ct),
                "get_certification" => await CertificationAsync(args, user, detail, ct),
                "run_query" => await RunQueryAsync(args, user, detail, ct),
                "list_dashboard_tiles" => await TilesAsync(args, user, detail, ct),
                "get_tile_data" => await TileDataAsync(args, user, detail, ct),
                "read_document" => await ReadDocumentAsync(args, user, detail, ct),
                "list_channels" => await ChannelsAsync(user, detail, ct),
                "post_message" => await PostMessageAsync(args, user, detail, ct),
                _ => throw NotFound($"Unknown tool: {name}"),
            };
            return new AgentToolOutcome(value, "ok", null, Detail("ok", detail));
        }
        catch (AgentToolException e)
        {
            return new AgentToolOutcome(null, e.Code, e.Message, Detail(e.Code, detail));
        }
        catch (WorkIqException e)
        {
            var code = e.Status == 403 ? "not_permitted" : e.Status == 404 ? "not_found" : "invalid_input";
            return new AgentToolOutcome(null, code, e.Message, Detail(code, detail));
        }
        catch (CollabException e)
        {
            var code = e.Status == 403 ? "not_permitted" : e.Status == 404 ? "not_found" : "invalid_input";
            return new AgentToolOutcome(null, code, e.Message, Detail(code, detail));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // anything unexpected (SQL engine error, no connection, store failure): a coded failure the agent can read, still audited; no internals leak
            return new AgentToolOutcome(null, "failed", "The tool could not complete this call. Nothing was changed. Check the arguments and try again.", Detail("failed", detail));
        }
    }

    /// <summary>"code=ok · product 7 · rows 200": only fixed words, ids and numbers (see AgentActionScope.SafeDetail).</summary>
    private static string Detail(string code, List<string> parts) => string.Join(" · ", new[] { $"code={code}" }.Concat(parts));

    // ---- reading the arguments ----

    private static string? Text(JsonElement a, string key) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null
            ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;

    private static string Required(JsonElement a, string key) =>
        Text(a, key) is { Length: > 0 } s && s.Trim().Length > 0 ? s : throw Invalid($"{key} is required.");

    private static long ProductId(JsonElement a) =>
        long.TryParse(Text(a, "product_id"), out var id) && id > 0 ? id : throw Invalid("product_id is required.");

    private static int Limit(JsonElement a, int max, int fallback) =>
        int.TryParse(Text(a, "limit"), out var n) ? Math.Clamp(n, 1, max) : fallback;

    private static string Safe(string? id) => Regex.Replace(id ?? "", @"[^A-Za-z0-9_.:\-]", "").Trim() is { Length: > 0 } s ? (s.Length > 60 ? s[..60] : s) : "-";

    // ---- products ----

    /// <summary>The product in the caller's own company (another company's answers not_found) that the role may use this way.</summary>
    private async Task<Models.DB.ProductDB> ProductAsync(long id, string permission, string what, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        detail.Add($"product {id}");
        var p = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _me.CompanyId && x.Status != "deleted", ct)
                ?? throw NotFound("That product was not found.");
        if (!await _access.HasProductPermissionAsync(id, permission, user, ct))
            throw Denied($"This agent's role cannot {what} product {id}.");
        return p;
    }

    // seams for tests: the search index, the graph store's KPI formulas and the board lookup
    protected virtual Task<ValuePulse.Backend.API.Service.EverythingResults> SearchAsync(string query, CancellationToken ct)
        => Svc<InternalSearchService>().SearchEverythingAsync(query, null, _me.CompanyId, _me.UserId, ct);

    protected virtual async Task<Models.Graph.BoardVertex?> LoadBoardAsync(string key)
        => await Svc<ArangoGraphService>().GetBoardByIdAsync($"Board/{key}");

    /// <summary>A KPI hit is shown only when its table is the table of a product in the caller's company and the caller may read that table's description.</summary>
    protected virtual async Task<bool> KpiTableAllowedAsync(string tableKey, ClaimsPrincipal user, CancellationToken ct)
    {
        var key = tableKey.StartsWith("Table/") ? tableKey[6..] : tableKey;
        if (key.Length == 0) return false;
        var full = "Table/" + key;
        var mine = await _db.Products.AsNoTracking().AnyAsync(p => p.CompanyId == _me.CompanyId && p.Status != "deleted" && (p.RepositoryId == key || p.RepositoryId == full), ct);
        if (!mine) return false;
        return await Svc<ITableAccessGuard>().DenyReasonAsync(key, "repositoryDetailsRead", user, ct) == null;
    }

    /// <summary>
    /// The permission the product page's Glossary tab is gated on (ProductOptions / ProductRecords:
    /// <c>can(productGlossaryRead, products, entity)</c>) and the one search governance applies to glossary results
    /// (<see cref="InternalSearchService.GovernedKey"/>): held by the role and opened by the product's own access.
    /// </summary>
    public const string GlossaryReadKey = "productGlossaryRead";

    /// <summary>
    /// The glossary text the Glossary tab shows: the product's published glossary (never the AI suggestion held back
    /// for review), of a live product in the caller's company, when the caller may read that product's glossary.
    /// A glossary is one text per product, with no per-term visibility of its own, so the product's check is the term's.
    /// </summary>
    private async Task<Dictionary<long, Models.DB.ProductDB>> ReadableGlossariesAsync(IReadOnlyCollection<long> ids, ClaimsPrincipal user, CancellationToken ct)
    {
        var products = await _db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id) && p.CompanyId == _me.CompanyId
                        && (p.Status == null || (p.Status.ToLower() != "archived" && p.Status.ToLower() != "deleted")))
            .ToListAsync(ct);
        var readable = new Dictionary<long, Models.DB.ProductDB>();
        foreach (var p in products)
        {
            if (string.IsNullOrWhiteSpace(p.Glossary)) continue;
            if (await _access.HasProductPermissionAsync(p.Id, GlossaryReadKey, user, ct)) readable[p.Id] = p;
        }
        return readable;
    }

    private async Task<object> SearchGlossaryAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        var query = Required(a, "query");
        if (query.Trim().Length < 2) throw Invalid("query needs at least 2 characters.");
        if (!JwtScopeClaims.HasScope(user, "products", GlossaryReadKey)) throw Denied("This agent's role cannot view glossaries (productGlossaryRead), so it cannot search them.");
        var found = await SearchAsync(query, ct);
        var ids = found.Groups.Where(g => g.Key == "products").SelectMany(g => g.Hits).Select(h => long.TryParse(h.Id, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();
        var readable = await ReadableGlossariesAsync(ids, user, ct);
        var terms = found.Terms;
        var hits = new List<object>();
        foreach (var id in ids)
        {
            if (!readable.TryGetValue(id, out var p)) continue;
            var lines = p.Glossary!.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && terms.Any(t => l.Contains(t, StringComparison.OrdinalIgnoreCase)))
                .Take(3).Select(l => l.Length > 300 ? l[..300] + "…" : l).ToList();
            if (lines.Count == 0) continue;
            hits.Add(new { productId = p.Id, product = p.Name, certified = p.GlossaryGovernance?.Certified != null && p.GlossaryGovernance.Certified.Stale != true, matches = lines });
            if (hits.Count >= Limit(a, 20, 10)) break;
        }
        detail.Add($"hits {hits.Count}");
        return new { query, count = hits.Count, terms = hits };
    }

    private sealed class KpiRow
    {
        public string Key { get; set; } = "";
        public string? Table { get; set; }
        public string? Title { get; set; }
        public string? Expression { get; set; }
        public string? Tested { get; set; }
    }

    /// <summary>The hit's table name only: "(+N more tables)" counts copies on tables the caller was not checked for.</summary>
    private static string? KpiTable(string? subtitle)
    {
        if (subtitle == null) return null;
        var t = subtitle.StartsWith("KPI · ") ? subtitle[6..] : subtitle;
        return Regex.Replace(t, @"\s*\(\+\d+ more tables?\)$", "");
    }

    private async Task<object> SearchKpisAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        var query = Required(a, "query");
        if (query.Trim().Length < 2) throw Invalid("query needs at least 2 characters.");
        if (!JwtScopeClaims.HasScope(user, "repositories", "repositoryDetailsRead")) throw Denied("This agent's role cannot read table details, so it cannot search KPIs.");
        var found = await SearchAsync(query, ct);
        // keep only KPIs on tables of this company that this caller may describe (checked before any formula is read)
        var hits = new List<ValuePulse.Backend.API.Service.EverythingHit>();
        var limit = Limit(a, 20, 10);
        foreach (var h in found.Groups.Where(g => g.Key == "kpis").SelectMany(g => g.Hits))
        {
            if (hits.Count >= limit) break;
            if (await KpiTableAllowedAsync(h.Id ?? "", user, ct)) hits.Add(h);
        }
        // a hit's id is its table's key: the formula is read by table and name, for the KPIs this person was already shown
        var formulas = new Dictionary<(string Table, string Title), KpiRow>();
        if (hits.Count > 0)
        {
            var tables = hits.Select(h => h.Id ?? "").Where(k => k.Length > 0).Distinct().ToList();
            IEnumerable<KpiRow> rows = Array.Empty<KpiRow>();
            try
            {
                rows = await Svc<ArangoGraphService>().QueryAsync<KpiRow>(
                    "FOR k IN TableKpi FILTER k.tableId IN @tables RETURN { Key: k._key, Table: k.tableId, Title: LOWER(k.title), Expression: k.expression, Tested: TO_STRING(k.isTested) }",
                    new Dictionary<string, object> { ["tables"] = tables });
            }
            catch (Exception) { /* the definition is still returned; only the formula is left out */ }
            formulas = rows.GroupBy(r => (r.Table ?? "", r.Title ?? "")).ToDictionary(g => g.Key, g => g.First());
        }
        KpiRow? Row(ValuePulse.Backend.API.Service.EverythingHit h) => formulas.GetValueOrDefault((h.Id ?? "", (h.Name ?? "").ToLowerInvariant()));
        detail.Add($"hits {hits.Count}");
        return new
        {
            query, count = hits.Count,
            kpis = hits.Select(h => new
            {
                name = h.Name, definition = h.Snippet, table = KpiTable(h.Subtitle),
                formula = Row(h)?.Expression,
                tested = string.Equals(Row(h)?.Tested, "true", StringComparison.OrdinalIgnoreCase),
            }),
        };
    }

    private async Task<object> CertificationAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        var id = ProductId(a);
        var p = await ProductAsync(id, "productOntologyRead", "read", user, detail, ct);
        var cert = p.Certification;
        string? ontology = null;
        try { ontology = (await Svc<ArangoGraphService>().GetOntologyByProductIdAsync(id.ToString()))?.Certification?.Status; } catch (Exception) { /* not drawn yet */ }
        var glossary = p.GlossaryGovernance?.Certified;
        return new
        {
            productId = id, product = p.Name, state = string.IsNullOrEmpty(cert?.Status) ? "pending" : cert.Status.ToLowerInvariant(),
            certifiedBy = cert?.Issuer?.Name, certifiedAt = cert?.Created, qualityNotes = cert?.Note, status = p.Status,
            glossary = glossary == null ? "not certified" : glossary.Stale == true ? "certified, changed since" : "certified",
            ontology,
        };
    }

    private async Task<object> LineageAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        var id = ProductId(a);
        var depth = int.TryParse(Text(a, "depth"), out var d) ? Math.Clamp(d, 1, 3) : 2;
        var root = await ProductAsync(id, "productLineageRead", "read the lineage of", user, detail, ct);
        var nodes = new List<object>();
        const int Max = 50;
        var seen = new HashSet<long> { id };

        async Task Up(Models.DB.ProductDB p, int level)
        {
            if (level > depth || nodes.Count >= Max) return;
            foreach (var childId in p.Assets ?? new())
            {
                if (nodes.Count >= Max || !seen.Add(childId)) continue;
                var child = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == childId && x.CompanyId == _me.CompanyId, ct);
                if (child == null || !await _access.HasProductPermissionAsync(childId, "productOntologyRead", user, ct))
                { nodes.Add(new { direction = "upstream", level, kind = "product", name = "restricted", restricted = true }); continue; }
                nodes.Add(new { direction = "upstream", level, kind = "product", id = childId.ToString(), name = child.Name });
                await Up(child, level + 1);
            }
            if (!string.IsNullOrWhiteSpace(p.RepositoryId) && nodes.Count < Max)
            {
                var key = p.RepositoryId!.StartsWith("Table/") ? p.RepositoryId[6..] : p.RepositoryId;
                var reason = await Svc<ITableAccessGuard>().DenyReasonAsync(key, "repositoryLineageRead", user, ct);
                if (reason != null) nodes.Add(new { direction = "upstream", level, kind = "table", name = "restricted", restricted = true });
                else
                {
                    var t = await Svc<ArangoGraphService>().GetVertexByKeyAsync<Models.Graph.TableVertex>("Table", key);
                    nodes.Add(new { direction = "upstream", level, kind = "table", id = key, name = t?.FullName ?? t?.Name ?? key });
                }
            }
        }
        await Up(root, 1);
        // what was built on it: the service already lists only what this person can open
        foreach (var u in await Svc<AssetLinksService>().UsageAsync(_me.CompanyId, _me.UserId, user, "product", id.ToString(), ct))
        {
            if (nodes.Count >= Max) break;
            nodes.Add(new { direction = "downstream", level = 1, kind = u.Kind, id = u.Id, name = u.Name, how = u.How });
        }
        detail.Add($"nodes {nodes.Count}");
        return new { productId = id, product = root.Name, depth, count = nodes.Count, truncated = nodes.Count >= Max, nodes };
    }

    // ---- read-only queries ----

    private static readonly Regex WriteWords = new(@"\b(insert|update|delete|drop|alter|create|truncate|grant|revoke|merge|call|exec(ute)?|copy|into|returning)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The tables the product's ontology maps that this caller may read (virtual so tests need no graph database).</summary>
    protected virtual async Task<McpWidgetSql.Scope> ScopeAsync(long productId, bool manager, CancellationToken ct)
    {
        var arango = Svc<ArangoGraphService>();
        var entities = (await arango.GetOntologyByProductIdAsync(productId.ToString()))?.Content?.Entities ?? new();
        static IEnumerable<string> Keys(IEnumerable<Models.Graph.Semantic.BusinessEntity> of) =>
            of.SelectMany(e => e.MappedTableIds ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Split('/').Last());
        var keys = Keys(entities).Except(manager ? Enumerable.Empty<string>() : Keys(entities.Where(e => e.Access == "owners")));
        var tables = new List<string>();
        var columns = new List<string>();
        foreach (var key in keys.Distinct())
        {
            var t = await arango.GetVertexByKeyAsync<Models.Graph.TableVertex>("Table", key);
            if ((t?.FullName ?? t?.Name) is not { Length: > 0 } name) continue;
            tables.Add(name);
            if (!manager)
                try { columns.AddRange((await arango.GetColumnsForTable($"Table/{key}")).Select(c => c.Name).Where(c => !string.IsNullOrEmpty(c))); }
                catch (Exception) { /* none known: refused */ }
        }
        return new McpWidgetSql.Scope(tables, manager, columns);
    }

    /// <summary>Entity and column names only the product's owners may see (virtual so tests need no graph database).</summary>
    protected virtual async Task<List<string>> OwnersOnlyAsync(long productId, bool manager)
    {
        if (manager) return new();
        var o = await Svc<ArangoGraphService>().GetOntologyByProductIdAsync(productId.ToString());
        var names = new List<string>();
        foreach (var e in o?.Content?.Entities ?? new())
        {
            if (e.Access == "owners") names.Add(e.Name);
            foreach (var x in e.KeyAttributes ?? new()) if (x.Access == "owners") { names.Add(x.Name); names.Add(x.Column); }
        }
        return names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
    }

    /// <summary>Checks the statement is one read-only SELECT on tables the caller may see, runs it, and applies the caps.</summary>
    private async Task<object> QueryCoreAsync(long productId, string sql, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        var text = sql.Trim().TrimEnd(';').Trim();
        if (text.Length == 0) throw Invalid("sql is required.");
        if (text.Length > 20_000) throw new AgentToolException("cap_exceeded", "The query is longer than 20,000 characters.");
        if (!Regex.IsMatch(text, @"^\s*(select|with)\b", RegexOptions.IgnoreCase) || text.Contains(';') || WriteWords.IsMatch(text))
            throw new AgentToolException("write_not_allowed", "Only one read-only SELECT is allowed. Nothing was run and nothing was changed.");
        var manager = JwtScopeClaims.HasScope(user, "roles", "rolePermissionUpdate");
        McpWidgetSql.Scope? scope = null;
        try
        {
            var blocked = McpBuildInputs.FirstBlocked(text, await OwnersOnlyAsync(productId, manager));
            if (blocked != null) throw new AgentToolException("not_permitted", "The query uses a column only the product's owners may see. Nothing was run.");
            scope = await ScopeAsync(productId, manager, ct);
            McpWidgetSql.Check(text, scope);
        }
        catch (McpInputException e)
        {
            var why = e.Message.Replace(" Nothing was created.", "").Replace("A widget", "The query");
            // the tables are the ones this caller may already read, so naming them tells the agent nothing new
            var hint = scope != null && why.Contains("tables you may see") ? $" Tables you can read: {string.Join(", ", scope.Tables.Take(30))}." : "";
            throw new AgentToolException(why.Contains("only read data") ? "write_not_allowed" : "invalid_query", why + hint + " Nothing was run.");
        }

        var (columns, rows) = await Svc<IOntologyGraphExplorerService>().RunReadOnlyAsync(productId.ToString(), text, AgentToolCatalogue.MaxRows + 1);
        var kept = new List<List<object?>>();
        var bytes = 0;
        var truncated = rows.Count > AgentToolCatalogue.MaxRows;
        string? reason = truncated ? $"more than {AgentToolCatalogue.MaxRows} rows" : null;
        foreach (var r in rows.Take(AgentToolCatalogue.MaxRows))
        {
            var row = r.Select(v => v is DBNull ? null : v).ToList();
            var size = JsonSerializer.Serialize(row).Length;
            if (bytes + size > AgentToolCatalogue.MaxBytes) { truncated = true; reason = $"over {AgentToolCatalogue.MaxBytes / 1024} KB"; break; }
            bytes += size;
            kept.Add(row);
        }
        detail.Add($"rows {kept.Count}");
        detail.Add($"truncated {(truncated ? "yes" : "no")}");
        return new
        {
            columns, rowCount = kept.Count, truncated,
            note = truncated ? $"The result was cut: {reason}. Only the first {kept.Count} rows are shown." : null,
            maxRows = AgentToolCatalogue.MaxRows, maxKilobytes = AgentToolCatalogue.MaxBytes / 1024, rows = kept,
        };
    }

    private async Task<object> RunQueryAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        var id = ProductId(a);
        await ProductAsync(id, "productQuery", "query", user, detail, ct);
        return await QueryCoreAsync(id, Required(a, "sql"), user, detail, ct);
    }

    // ---- dashboards ----

    private async Task<Models.Graph.BoardVertex> BoardAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        var raw = Required(a, "dashboard_id").Trim();
        var key = raw.Contains('/') ? raw.Split('/').Last() : raw;
        detail.Add($"dashboard {Safe(key)}");
        Models.Graph.BoardVertex? board = null;
        try { board = await LoadBoardAsync(key); } catch (AgentToolException) { throw; } catch (Exception) { /* not found */ }
        if (board == null || board.CompanyId != _me.CompanyId) throw NotFound("That dashboard was not found.");
        if (!await _access.HasBiBoardPermissionAsync(board.Key ?? key, "biBoardDetailsRead", user, ct))
            throw Denied($"This agent's role cannot view dashboard {Safe(key)}.");
        return board;
    }

    private async Task<object> TilesAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        var board = await BoardAsync(a, user, detail, ct);
        var tiles = (board.Widgets ?? new()).Take(100).Select(w => new { id = w.Id, title = w.Name, type = w.Type, insight = w.Insight }).ToList();
        detail.Add($"tiles {tiles.Count}");
        return new { dashboard = board.Name, count = tiles.Count, tiles };
    }

    private static long SourceProduct(IEnumerable<SourceRecord>? sources)
    {
        foreach (var s in sources ?? Enumerable.Empty<SourceRecord>())
        {
            var from = s.From ?? (s.TryGetValue("from", out var f) ? f?.ToString() : null);
            if (!string.Equals(from, "product", StringComparison.OrdinalIgnoreCase) || !s.TryGetValue("entity", out var e) || e == null) continue;
            var text = e is JsonElement je ? (je.ValueKind == JsonValueKind.Object && je.TryGetProperty("id", out var idEl) ? idEl.ToString() : je.ToString())
                : e is IDictionary<string, object> d && d.TryGetValue("id", out var idObj) ? idObj?.ToString() : e.ToString();
            if (long.TryParse(text, out var id)) return id;
        }
        return 0;
    }

    private async Task<object> TileDataAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        var board = await BoardAsync(a, user, detail, ct);
        var tileId = Required(a, "tile_id");
        detail.Add($"tile {Safe(tileId)}");
        var tile = (board.Widgets ?? new()).FirstOrDefault(w => w.Id == tileId) ?? throw NotFound("That tile was not found on this dashboard.");
        if (string.IsNullOrWhiteSpace(tile.Query)) throw Invalid("That tile has no query to read.");
        var pid = SourceProduct(tile.Sources);
        if (pid == 0) throw Invalid("That tile does not say which product it reads, so its rows cannot be read here.");
        await ProductAsync(pid, "productQuery", "query", user, detail, ct);
        return await QueryCoreAsync(pid, tile.Query, user, detail, ct);
    }

    // ---- WorkIQ ----

    private static string DocxText(Stream s)
    {
        using var zip = new ZipArchive(s, ZipArchiveMode.Read);
        var entry = zip.GetEntry("word/document.xml") ?? throw Invalid("That file has no readable text.");
        using var r = entry.Open();
        var doc = XDocument.Load(r);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        return string.Join("\n", doc.Descendants(w + "p").Select(p => string.Concat(p.Descendants().Where(x => x.Name == w + "t" || x.Name == w + "tab").Select(x => x.Name == w + "tab" ? "\t" : x.Value))).Where(l => l.Length > 0));
    }

    private static string HtmlText(string html) =>
        System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, @"</(p|h[1-6]|li|tr|div)>", "\n", RegexOptions.IgnoreCase), "<[^>]+>", ""));

    private async Task<object> ReadDocumentAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        if (!JwtScopeClaims.HasScope(user, "workiq", "workiqAccess")) throw Denied("This agent's role cannot use WorkIQ.");
        var id = Required(a, "id").Trim();
        string title, text;
        if (Guid.TryParse(id, out var fileId))
        {
            detail.Add($"file {fileId}");
            var (content, name, type) = await Svc<WorkIqService>().ReadAsync(_me.CompanyId, _me.UserId, fileId, ct, markOpened: false);
            await using (content)
            {
                title = name;
                var lower = name.ToLowerInvariant();
                if (lower.EndsWith(".docx"))
                {
                    var buffer = new MemoryStream();
                    await content.CopyToAsync(buffer, ct);
                    buffer.Position = 0;
                    text = DocxText(buffer);
                }
                else if (lower.EndsWith(".txt") || lower.EndsWith(".md") || lower.EndsWith(".csv") || lower.EndsWith(".json") || type.StartsWith("text/"))
                    text = await new StreamReader(content, Encoding.UTF8).ReadToEndAsync(ct);
                else throw new AgentToolException("invalid_input", "Only docx, txt, md, csv and json files can be read here.");
            }
        }
        else if (long.TryParse(id, out var pageId))
        {
            detail.Add($"page {pageId}");
            var page = await Svc<WikiService>().GetPageAsync(_me.CompanyId, _me.UserId, false, pageId, ct);
            (title, text) = (page.Title, HtmlText(page.ContentHtml));
        }
        else throw Invalid("id must be a file id or a wiki page number.");

        var cut = text.Length > AgentToolCatalogue.MaxDocumentChars;
        if (cut) text = text[..AgentToolCatalogue.MaxDocumentChars];
        detail.Add($"chars {text.Length}");
        detail.Add($"truncated {(cut ? "yes" : "no")}");
        return new { id, title, truncated = cut, note = cut ? $"The text was cut after {AgentToolCatalogue.MaxDocumentChars / 1024} KB." : null, text };
    }

    // ---- CollabIQ ----

    private void NeedCollab(ClaimsPrincipal user)
    {
        if (!JwtScopeClaims.HasScope(user, "collabiq", "collabAccess")) throw Denied("This agent's role cannot use CollabIQ.");
    }

    private async Task<object> ChannelsAsync(ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        NeedCollab(user);
        var mine = _db.CollabChannelMembers.Where(m => m.UserId == _me.UserId).Select(m => m.ChannelId);
        var channels = await _db.CollabChannels.AsNoTracking().Where(c => c.CompanyId == _me.CompanyId && c.Kind == "channel" && mine.Contains(c.Id))
            .OrderBy(c => c.Name).Take(100).Select(c => new { id = c.Id.ToString(), name = c.Name, topic = c.Topic, @private = c.Private }).ToListAsync(ct);
        detail.Add($"channels {channels.Count}");
        return new { count = channels.Count, channels };
    }

    private async Task<object> PostMessageAsync(JsonElement a, ClaimsPrincipal user, List<string> detail, CancellationToken ct)
    {
        NeedCollab(user);
        if (!Guid.TryParse(Required(a, "channel_id"), out var channelId)) throw Invalid("channel_id must be a channel id from list_channels.");
        var body = Required(a, "text");
        detail.Add($"channel {channelId}");
        var channel = await _db.CollabChannels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == channelId && c.CompanyId == _me.CompanyId && c.Kind == "channel", ct)
                      ?? throw NotFound("That channel was not found.");
        if (!await _db.CollabChannelMembers.AnyAsync(m => m.ChannelId == channelId && m.UserId == _me.UserId, ct))
            throw new AgentToolException("not_a_member", "This agent is not a member of that channel, so it cannot post there. Nothing was posted.");
        if (body.Length > AgentToolCatalogue.MaxMessageChars)
            throw new AgentToolException("cap_exceeded", $"A message is limited to {AgentToolCatalogue.MaxMessageChars:N0} characters. Nothing was posted.");
        await Svc<CollabChatService>().PostAsync(_me.CompanyId, _me.UserId, channelId, new CollabPostInput { Body = body }, ct);
        detail.Add($"chars {body.Length}");
        return new { posted = true, channel = channel.Name, channelId = channelId.ToString() };
    }
}

using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.DecisionIq;

/// <summary>
/// DecisionIQ: optimisation scenarios on a product's certified ontology.
/// <para>
/// A scenario binds each dataset of a template (flights, aircraft, plants, employees…) to an ontology entity and each
/// template field to a physical column of that entity's table. A run reads only those columns from each source
/// (projection pushdown) as Arrow, hands them to the DecisionIQ service, which loads them into DuckDB, checks them, builds
/// the model and solves it with HiGHS. Every run records which entity, table, column and connection fed it.
/// </para>
/// Runs require a certified ontology: the bindings are only as trustworthy as the mappings they read through.
/// </summary>
public sealed class PromoteResult
{
    [System.Text.Json.Serialization.JsonPropertyName("added")] public List<string> Added { get; set; } = new();
    [System.Text.Json.Serialization.JsonPropertyName("version")] public int Version { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("certified")] public bool Certified { get; set; }
}

public sealed class DecisionIqService
{
    public const string ScenarioCollection = "DecisionScenario";
    public const string RunCollection = "DecisionRun";
    /// <summary>The model each run solved, as .lp / .mps (gzip, base64), kept apart from the run so runs stay light.</summary>
    public const string ModelCollection = "DecisionRunModel";
    /// <summary>Explain jobs (what moves the result, trade-off, why no plan): progress, results and the runs behind them.</summary>
    public const string ExplainCollection = "DecisionExplainJob";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static bool _collectionsReady;

    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly OntologyGrounding _grounding;
    private readonly RepositoryService _repository;
    private readonly DecisionIqClient _client;
    private readonly ICurrentUserContext _user;
    private readonly IConfiguration _config;
    private readonly ILogger<DecisionIqService> _logger;
    private readonly ValuePulse.Backend.API.Services.Engines.ComposableEngineService _engines;
    private readonly DecisionIqSolvers _solvers;

    public DecisionIqService(ArangoGraphService arango, AppDbContext db, OntologyGrounding grounding, RepositoryService repository,
        DecisionIqClient client, ICurrentUserContext user, IConfiguration config, ILogger<DecisionIqService> logger,
        ValuePulse.Backend.API.Services.Engines.ComposableEngineService engines, DecisionIqSolvers solvers)
    {
        _engines = engines;
        _solvers = solvers;
        _arango = arango;
        _db = db;
        _grounding = grounding;
        _repository = repository;
        _client = client;
        _user = user;
        _config = config;
        _logger = logger;
    }

    private int MaxRows => int.TryParse(_config["DecisionIq:MaxRowsPerDataset"], out var n) && n > 0 ? n : 500_000;

    // ------------------------------------------------------------------ workspace

    public async Task<DecisionIqWorkspaceDto> GetWorkspaceAsync(long productId, CancellationToken ct, bool manager = false)
    {
        await EnsureProductAsync(productId, ct);
        await EnsureCollectionsAsync();
        var dto = new DecisionIqWorkspaceDto();
        var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString());
        if (ontology?.Content != null)
            dto.Ontology = await DescribeOntologyAsync(ontology);
        try
        {
            var specs = await _client.GetTemplatesAsync(ct);
            foreach (var raw in specs)
            {
                var spec = raw.Deserialize<TemplateSpecDto>(Json)!;
                var suggested = dto.Ontology != null ? Suggest(spec, dto.Ontology) : new List<DatasetBinding>();
                var required = spec.Datasets.Where(d => d.Required).ToList();
                var bound = required.Count(d => IsComplete(d, suggested.FirstOrDefault(b => b.Dataset == d.Name)));
                dto.Templates.Add(new TemplateWithSuggestionDto
                {
                    Spec = raw,
                    Suggested = suggested,
                    RequiredDatasets = required.Count,
                    BoundRequiredDatasets = bound,
                    Fit = required.Count == 0 ? 1 : Math.Round((double)bound / required.Count, 2),
                });
            }
            dto.Templates = dto.Templates.OrderByDescending(t => t.Fit).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or DecisionIqException)
        {
            _logger.LogWarning(ex, "DecisionIQ service unavailable.");
            dto.ServiceError = "The DecisionIQ solver service is not reachable.";
        }
        dto.Engines = new List<CatalogItemDto> { DecisionIqCatalog.Pushdown };
        // Composable engines read Iceberg tables of lakehouse sources (Databricks, Snowflake, BigQuery). Operational
        // (OLTP) databases such as SQL Server, Oracle or MySQL always run on compute pushdown, so no engine is offered.
        var (platform, served) = await EnginesForProductAsync(ontology, ct);
        if (platform != null && !IsLakehouse(platform))
            dto.EngineNote = $"{PlatformLabel(platform)} is an operational database: DecisionIQ reads it with compute pushdown. Composable engines apply to Iceberg tables in Databricks, Snowflake or BigQuery.";
        else
            foreach (var e in await _engines.ListAsync(ct))
            {
                if (!served.Contains(e.Key)) continue;
                dto.Engines.Add(new CatalogItemDto
                {
                    Id = "engine:" + e.Key,
                    Available = true,
                    Label = $"{e.Name} ({EngineLabel(e.Type)} on Iceberg)",
                    Description = $"Reads this product's Iceberg tables straight from object storage through {string.Join(", ", e.Catalogs.Select(c => $"{c.Name} ({c.Connection})"))}; storage credentials are vended by the catalog."
                                  + (e.LastTest == null ? "" : e.LastTest.Ok ? " Last test passed." : " Last test did not read data."),
                });
            }
        dto.Scenarios = await _arango.QueryAsync<DecisionScenarioDoc>(
            "FOR s IN @@c FILTER s.productId == @p AND s.companyId == @co SORT s.updatedAt DESC RETURN s",
            new Dictionary<string, object> { { "@c", ScenarioCollection }, { "p", productId.ToString() }, { "co", _user.CompanyId } });
        dto.Solvers = await _solvers.CatalogAsync(ct);
        // only the scenarios the caller may open (owner, shared with them, or open to the product's users)
        dto.Scenarios = dto.Scenarios.Where(x => ScenarioAccess.LevelOf(x, _user.UserId, manager) != null).ToList();
        return dto;
    }

    /// <summary>What "describe it in words" works from: the product's ontology (entities, columns), its decision rules and the templates.</summary>
    public async Task<(DecisionOntologyDto Ontology, List<DecisionRule> Rules, List<JsonElement> Specs)> LoadDescribeBasisAsync(long productId, CancellationToken ct)
    {
        await EnsureProductAsync(productId, ct);
        await EnsureCollectionsAsync();
        var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString());
        if (ontology?.Content == null) throw new DecisionIqException(409, "This data product has no ontology yet. Build and certify it first.");
        var dto = await DescribeOntologyAsync(ontology);
        try { return (dto, ontology.Content.Rules ?? new(), await _client.GetTemplatesAsync(ct)); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "DecisionIQ service unavailable.");
            throw new DecisionIqException(503, "The DecisionIQ solver service is not reachable.");
        }
    }

    /// <summary>The 360 products of the company with their ontology state and scenario count (DecisionIQ page picker).</summary>
    public async Task<List<DecisionProductDto>> GetOverviewAsync(Func<long, Task<bool>> canRead, CancellationToken ct)
    {
        await EnsureCollectionsAsync();
        var products = await _db.Products.Where(p => p.CompanyId == _user.CompanyId && p.Kit == "360" && p.Status != "deleted")
            .OrderBy(p => p.Name).Select(p => new { p.Id, p.Name, p.Note }).ToListAsync(ct);
        var ids = products.Select(p => p.Id.ToString()).ToList();
        var ontologies = await _arango.QueryAsync<DecisionProductDto>(
            "FOR p IN @ids LET o = DOCUMENT(CONCAT('Ontology/ontology_', p)) FILTER o != null " +
            "RETURN { id: p, hasOntology: true, certified: o.certification.status == 'certified', version: o.version, entities: LENGTH(o.content.entities) }",
            new Dictionary<string, object> { { "ids", ids } });
        var scenarios = await _arango.QueryAsync<DecisionProductDto>(
            "FOR s IN @@c FILTER s.companyId == @co AND s.productId IN @ids COLLECT p = s.productId AGGREGATE n = COUNT(1), last = MAX(s.lastRun.at) " +
            "RETURN { id: p, scenarios: n, lastRunAt: last }",
            new Dictionary<string, object> { { "@c", ScenarioCollection }, { "co", _user.CompanyId }, { "ids", ids } });
        var result = new List<DecisionProductDto>();
        foreach (var p in products)
        {
            if (!await canRead(p.Id)) continue;
            var id = p.Id.ToString();
            var o = ontologies.FirstOrDefault(x => x.Id == id);
            var sc = scenarios.FirstOrDefault(x => x.Id == id);
            result.Add(new DecisionProductDto
            {
                Id = id, Name = p.Name, Note = p.Note, HasOntology = o != null, Certified = o?.Certified == true, Version = o?.Version,
                Entities = o?.Entities ?? 0, Scenarios = sc?.Scenarios ?? 0, LastRunAt = sc?.LastRunAt,
            });
        }
        return result.OrderByDescending(r => r.Scenarios > 0).ThenByDescending(r => r.Certified).ThenBy(r => r.Name).ToList();
    }

    /// <summary>Every scenario of the company on products the caller can read (DecisionIQ home: list / grid).</summary>
    /// <param name="canManage">whether the caller manages a product (owner rights on all its scenarios); null = no one</param>
    public async Task<List<ScenarioListItemDto>> ListScenariosAsync(Func<long, Task<bool>> canRead, CancellationToken ct, Func<long, Task<bool>>? canManage = null)
    {
        await EnsureCollectionsAsync();
        var docs = await _arango.QueryAsync<DecisionScenarioDoc>(
            "FOR s IN @@c FILTER s.companyId == @co SORT s.updatedAt DESC RETURN s",
            new Dictionary<string, object> { { "@c", ScenarioCollection }, { "co", _user.CompanyId } });
        var ids = docs.Select(d => long.TryParse(d.ProductId, out var x) ? x : 0).Distinct().ToList();
        var recent = (await _arango.QueryAsync<RecentGroup>(
            "FOR r IN @@runs FILTER r.companyId == @co AND r.explainJob == null COLLECT s = r.scenarioKey INTO g " +
            "LET last = (FOR x IN g[*].r SORT x.startedAt DESC LIMIT 5 RETURN { key: x._key, at: x.startedAt, status: x.status, optimized: x.result.objective.optimized, unit: x.result.objective.unit, by: x.by }) " +
            "RETURN { scenario: s, runs: last }",
            new Dictionary<string, object> { { "@runs", RunCollection }, { "co", _user.CompanyId } })).ToDictionary(x => x.Scenario, x => x.Runs);
        var products = await _db.Products.Where(p => p.CompanyId == _user.CompanyId && ids.Contains(p.Id) && p.Status != "deleted")
            .Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var templates = new Dictionary<string, (string Name, string? Icon, string Category, string Problem)>();
        try
        {
            foreach (var raw in await _client.GetTemplatesAsync(ct))
            {
                var spec = raw.Deserialize<TemplateSpecDto>(Json)!;
                templates[spec.Id] = (spec.Name, spec.Icon, spec.Category, spec.Problem);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or DecisionIqException) { }
        var platforms = new Dictionary<string, string?>();
        var engines = (await _engines.ListAsync(ct)).ToDictionary(e => "engine:" + e.Key, e => $"{e.Name}");
        var allowed = new Dictionary<long, bool>();
        var managed = new Dictionary<long, bool>();
        var list = new List<ScenarioListItemDto>();
        foreach (var d in docs)
        {
            if (!long.TryParse(d.ProductId, out var pid) || !products.TryGetValue(pid, out var pname)) continue;
            if (!allowed.TryGetValue(pid, out var ok)) allowed[pid] = ok = await canRead(pid);
            if (!ok) continue;
            if (!managed.TryGetValue(pid, out var manager)) managed[pid] = manager = canManage != null && await canManage(pid);
            var level = ScenarioAccess.LevelOf(d, _user.UserId, manager);
            if (level == null) continue;
            if (!platforms.TryGetValue(d.ProductId, out var platform))
            {
                var tableId = d.Bindings.Select(b => b.TableId).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                platform = tableId == null ? null : (await ResolveConnectionAsync(tableId))?.PlatformName;
                platforms[d.ProductId] = platform;
            }
            templates.TryGetValue(d.Template, out var t);
            list.Add(new ScenarioListItemDto
            {
                Key = d.Key, Name = d.Name, Description = d.Description, ProductId = d.ProductId, Product = pname,
                Platform = platform?.ToLowerInvariant(), PlatformLabel = platform == null ? null : PlatformLabel(platform),
                Template = d.Template, TemplateName = t.Name ?? d.Template, TemplateIcon = t.Icon, Category = t.Category, Problem = t.Problem,
                Engine = d.Options.Engine.StartsWith("engine:") ? engines.GetValueOrDefault(d.Options.Engine, "Composable engine") : "Compute pushdown",
                LastRun = d.LastRun, CreatedBy = d.CreatedBy, CreatedAt = d.CreatedAt, UpdatedBy = d.UpdatedBy, UpdatedAt = d.UpdatedAt,
                MyAccess = level, SharedCount = d.Shares?.Count ?? 0,
                Running = d.Running is { } rn && DateTime.UtcNow - rn.At < RunStale ? rn : null,
                RecentRuns = (recent.GetValueOrDefault(d.Key) ?? new()).Select(x => { if (x.Status == "running" && DateTime.UtcNow - x.At > RunStale) x.Status = "interrupted"; return x; }).ToList(),
                SharedWithMe = d.CreatedById != _user.UserId && (d.Shares?.Any(x => x.UserId == _user.UserId) ?? false),
            });
        }
        return list;
    }

    private sealed class RecentGroup
    {
        [System.Text.Json.Serialization.JsonPropertyName("scenario")] public string Scenario { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("runs")] public List<RunDot> Runs { get; set; } = new();
    }

    /// <summary>
    /// Every run of the scenarios the caller can open, newest first (the "Runs" list): filter by status
    /// (succeeded / failed / running), scenario, who ran it, and text.
    /// </summary>
    public async Task<List<RunListRow>> ListRunsAsync(Func<long, Task<bool>> canRead, Func<long, Task<bool>>? canManage, string? status, string? scenario,
        bool mine, string? q, int limit, CancellationToken ct)
    {
        var scenarios = await ListScenariosAsync(canRead, ct, canManage);   // already filtered to what the caller may open
        var byKey = scenarios.ToDictionary(x => x.Key);
        if (byKey.Count == 0) return new();
        var keys = string.IsNullOrEmpty(scenario) ? byKey.Keys.ToList() : byKey.Keys.Where(k => k == scenario).ToList();
        var rows = await _arango.QueryAsync<RunListRow>(
            "FOR r IN @@runs FILTER r.companyId == @co AND r.explainJob == null AND r.scenarioKey IN @keys " + (mine ? "AND r.byId == @me " : "") +
            "SORT r.startedAt DESC LIMIT @limit " +
            "RETURN { key: r._key, scenarioKey: r.scenarioKey, scenario: r.scenarioName, productId: r.productId, template: r.template, startedAt: r.startedAt, " +
            "finishedAt: r.finishedAt, by: r.by, byId: r.byId, status: r.status, phase: r.phase, error: r.error, engine: r.engine, solver: r.solver, " +
            "solverUsed: r.result.stats.solver, optimized: r.result.objective.optimized, baseline: r.result.objective.baseline, unit: r.result.objective.unit, " +
            "label: r.result.objective.label, published: LENGTH(r.published || []) }",
            mine ? new Dictionary<string, object> { { "@runs", RunCollection }, { "co", _user.CompanyId }, { "keys", keys }, { "me", _user.UserId }, { "limit", Math.Clamp(limit, 1, 1000) } }
                 : new Dictionary<string, object> { { "@runs", RunCollection }, { "co", _user.CompanyId }, { "keys", keys }, { "limit", Math.Clamp(limit, 1, 1000) } });
        foreach (var r in rows)
        {
            var sc = byKey[r.ScenarioKey];
            r.Product = sc.Product; r.TemplateName = sc.TemplateName; r.Scenario = sc.Name;
            if (r.Status == "running" && DateTime.UtcNow - r.StartedAt > RunStale) r.Status = "interrupted";
            if (r.FinishedAt is { } f && f > r.StartedAt) r.Seconds = Math.Round((f - r.StartedAt).TotalSeconds, 1);
            else { r.FinishedAt = null; if (r.Status == "running") r.Seconds = Math.Round((DateTime.UtcNow - r.StartedAt).TotalSeconds, 1); }
        }
        IEnumerable<RunListRow> list = rows;
        list = status switch
        {
            "succeeded" => list.Where(r => r.Status is "optimal" or "feasible"),
            "failed" => list.Where(r => r.Status is "failed" or "error" or "data_error" or "infeasible" or "interrupted"),
            "running" => list.Where(r => r.Status == "running"),
            _ => list,
        };
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            list = list.Where(r => r.Scenario.Contains(t, StringComparison.OrdinalIgnoreCase) || r.Product.Contains(t, StringComparison.OrdinalIgnoreCase)
                                   || r.Key.Contains(t, StringComparison.OrdinalIgnoreCase) || (r.By ?? "").Contains(t, StringComparison.OrdinalIgnoreCase)
                                   || (r.SolverUsed ?? "").Contains(t, StringComparison.OrdinalIgnoreCase));
        }
        return list.ToList();
    }

    private async Task<DecisionOntologyDto> DescribeOntologyAsync(OntologyVertex ontology)
    {
        var certified = ontology.Certification?.Status == "certified";
        var dto = new DecisionOntologyDto
        {
            Version = ontology.Version,
            Certified = certified,
            CertifiedBy = certified ? ontology.Certification!.CertifiedBy : null,
            CertifiedAt = certified ? ontology.Certification!.CertifiedAt : null,
            CertifiedVersion = certified ? ontology.Certification!.CertifiedVersion : null,
        };
        var connections = new Dictionary<string, (string? Platform, string? Name)>();
        foreach (var e in ontology.Content.Entities ?? new())
        {
            var tableId = e.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            var entity = new DecisionEntityDto
            {
                Key = e.Id, Name = e.Name, Type = e.Type, Color = e.Color, Symbol = e.Symbol, TableId = tableId,
                Reviewed = e.Review?.Reviewed == true,
            };
            if (tableId != null)
            {
                var table = await GetTableAsync(tableId);
                entity.Table = table?.FullName ?? table?.Name;
                var cols = await _grounding.ColumnsForTableAsync(tableId) ?? new List<ColumnVertex>();
                var props = (e.KeyAttributes ?? new())
                    .Select(a => (a, col: OntologyGrounding.Resolve(a.Name, a.Column, cols)))
                    .Where(x => x.col != null)
                    .GroupBy(x => x.col!, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().a, StringComparer.OrdinalIgnoreCase);
                entity.Columns = cols.Where(c => !string.IsNullOrEmpty(c.Name))
                    .OrderBy(c => c.OrdinalPosition ?? int.MaxValue)
                    .Select(c => new DecisionColumnDto
                    {
                        Name = c.Name,
                        Type = c.DataType,
                        Property = props.TryGetValue(c.Name, out var a) ? a.Name : null,
                        Description = props.TryGetValue(c.Name, out var a2) && !string.IsNullOrWhiteSpace(a2.Description) ? a2.Description : c.Description,
                    }).ToList();
                var key = TableKey(tableId);
                if (!connections.TryGetValue(key, out var conn))
                {
                    var c = await ResolveConnectionAsync(tableId);
                    conn = (c?.PlatformName, c?.Name);
                    connections[key] = conn;
                }
                entity.Platform = conn.Platform;
                entity.Connection = conn.Name;
            }
            dto.Entities.Add(entity);
        }
        return dto;
    }

    // ------------------------------------------------------------------ binding suggestions

    /// <summary>Best entity per dataset (by name hints and how many required fields resolve), then each field's column:
    /// ontology properties first (attribute name or its column), then any column of the table.</summary>
    /// <param name="ties">when given: per dataset, the other entities that score within 10% of the chosen one (a real choice for the person)</param>
    internal static List<DatasetBinding> Suggest(TemplateSpecDto spec, DecisionOntologyDto ontology, Dictionary<string, List<DatasetBinding>>? ties = null)
    {
        var result = new List<DatasetBinding>();
        var usedFor = new Dictionary<string, string>();
        foreach (var ds in spec.Datasets)
        {
            DatasetBinding? best = null;
            double bestScore = 0;
            var scored = new List<(double Score, DatasetBinding Binding)>();
            foreach (var e in ontology.Entities.Where(e => e.TableId != null && e.Columns.Count > 0))
            {
                var fields = MatchFields(ds, e);
                var requiredHit = ds.Fields.Count(f => f.Required && fields.ContainsKey(f.Name));
                var requiredAll = ds.Fields.Count(f => f.Required);
                var optionalHit = ds.Fields.Count(f => !f.Required && fields.ContainsKey(f.Name));
                var nameScore = NameScore(ds, e);
                if (nameScore == 0 && requiredHit < requiredAll) continue; // a wrong entity that happens to share a column
                // without a name match, identifiers alone (every table has an id) prove nothing: something else must match
                if (nameScore == 0 && !ds.Fields.Any(f => fields.ContainsKey(f.Name) && !IdLike(f.Name))) continue;
                var score = nameScore * 3 + (requiredAll == 0 ? 1 : (double)requiredHit / requiredAll) * 5 + optionalHit * 0.2
                            - (usedFor.ContainsKey(e.Key) ? 2 : 0);
                var candidate = new DatasetBinding { Dataset = ds.Name, EntityKey = e.Key, EntityName = e.Name, TableId = e.TableId, Table = e.Table, Fields = fields };
                if (score >= 3) scored.Add((score, candidate));
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }
            if (best != null && bestScore >= 3)
            {
                result.Add(best);
                usedFor[best.EntityKey!] = ds.Name;
                if (ties != null)
                {
                    var others = scored.Where(x => x.Binding != best && x.Score >= bestScore * 0.9).Select(x => x.Binding).ToList();
                    if (others.Count > 0) ties[ds.Name] = new[] { best }.Concat(others).ToList();
                }
            }
        }
        return result;
    }

    private static string Clip(string? s, int n) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s[..n];

    private static bool IdLike(string field)
    {
        var f = field.Trim().ToLowerInvariant();
        return f is "id" or "key" or "code" || f.EndsWith("_id") || f.EndsWith("id") && f.Length <= 4 || f.EndsWith("_key");
    }

    private static Dictionary<string, string> MatchFields(TemplateDatasetDto ds, DecisionEntityDto e)
    {
        var fields = new Dictionary<string, string>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in ds.Fields)
        {
            var hints = f.Hints.Select(Norm).Where(h => h.Length > 0).ToList();
            if (hints.Count == 0) continue;
            string? pick = null;
            // exact: column name or property name equals a hint (in hint order)
            foreach (var h in hints)
            {
                pick = e.Columns.FirstOrDefault(c => !taken.Contains(c.Name) && (Norm(c.Name) == h || (c.Property != null && Norm(c.Property) == h)))?.Name;
                if (pick != null) break;
            }
            // contains: the column name contains a (long enough) hint, e.g. "origin_airport_code" ~ "origin"
            if (pick == null)
                foreach (var h in hints.Where(h => h.Length >= 4))
                {
                    pick = e.Columns.FirstOrDefault(c => !taken.Contains(c.Name) && CompatibleType(f.Type, c.Type) && Norm(c.Name).Contains(h))?.Name;
                    if (pick != null) break;
                }
            if (pick != null)
            {
                fields[f.Name] = pick;
                taken.Add(pick);
            }
        }
        return fields;
    }

    private static double NameScore(TemplateDatasetDto ds, DecisionEntityDto e)
    {
        var raw = new[] { e.Name, e.Table?.Split('.').Last(), e.Type }.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        var hints = ds.Hints.Concat(new[] { ds.Name, ds.Label }).Where(h => !string.IsNullOrWhiteSpace(h)).ToList();
        double score = 0;
        foreach (var h in hints)
        {
            foreach (var n in raw)
            {
                var (nn, hh) = (Norm(n), Norm(h));
                if (nn.Length == 0 || hh.Length == 0) continue;
                if (nn == hh || nn == hh + "s" || nn + "s" == hh) score = Math.Max(score, 1.0);
                else if (WordsMatch(h, n)) score = Math.Max(score, 0.6);
            }
        }
        return score;
    }

    /// <summary>
    /// Whole words only: "crew" matches "Crew Member" and "crew_roster", but "labor" no longer matches "laboratory"
    /// (the old contains-match bound unrelated entities). Every word of the shorter name must be a word of the other
    /// (a trailing "s" ignored).
    /// </summary>
    public static bool WordsMatch(string? a, string? b)
    {
        static List<string> Words(string? s) => Regex.Matches(Regex.Replace(s ?? "", "([a-z0-9])([A-Z])", "$1 $2"), "[A-Za-z0-9]+")
            .Select(m => m.Value.ToLowerInvariant().TrimEnd('s')).Where(w => w.Length >= 2).ToList();
        var (wa, wb) = (Words(a), Words(b));
        if (wa.Count == 0 || wb.Count == 0) return false;
        var (small, big) = wa.Count <= wb.Count ? (wa, wb) : (wb, wa);
        return small.All(big.Contains);
    }

    private static bool CompatibleType(string fieldType, string? colType)
    {
        var t = (colType ?? "").ToLowerInvariant();
        if (t.Length == 0) return true;
        var numeric = t.Contains("int") || t.Contains("num") || t.Contains("dec") || t.Contains("float") || t.Contains("double") || t.Contains("real") || t.Contains("money");
        var temporal = t.Contains("date") || t.Contains("time");
        return fieldType switch
        {
            "number" or "integer" => numeric,
            "datetime" or "date" => temporal,
            _ => true,
        };
    }

    private static bool IsComplete(TemplateDatasetDto ds, DatasetBinding? b) =>
        b != null && ds.Fields.Where(f => f.Required).All(f => b.Fields.TryGetValue(f.Name, out var c) && !string.IsNullOrWhiteSpace(c));

    private static string Norm(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    // ------------------------------------------------------------------ scenarios

    public async Task<ScenarioDetailDto> GetScenarioAsync(long productId, string key, CancellationToken ct)
    {
        var s = await LoadScenarioAsync(productId, key, ct);
        var runs = await _arango.QueryAsync<DecisionRunListItem>(
            "FOR r IN @@c FILTER r.scenarioKey == @k AND r.companyId == @co AND r.explainJob == null SORT r.startedAt DESC LIMIT 20 " +
            "RETURN { key: r._key, startedAt: r.startedAt, by: r.by, status: r.status, baseline: r.result.objective.baseline, optimized: r.result.objective.optimized, unit: r.result.objective.unit }",
            new Dictionary<string, object> { { "@c", RunCollection }, { "k", key }, { "co", _user.CompanyId } });
        foreach (var r in runs.Where(r => r.Status == "running" && DateTime.UtcNow - r.StartedAt > RunStale)) r.Status = "interrupted";
        if (s.Running is { } x && DateTime.UtcNow - x.At > RunStale) s.Running = null;
        return new ScenarioDetailDto { Scenario = s, Runs = runs, SharedCount = s.Shares?.Count ?? 0 };
    }

    // ------------------------------------------------------------------ the solved model

    /// <summary>Moves the model files out of the solver's answer into their own document (the summary stays on the run).</summary>
    private async Task<JsonElement> SplitModelFilesAsync(string runKey, JsonElement result)
    {
        if (!result.TryGetProperty("model", out var m) || m.ValueKind != JsonValueKind.Object) return result;
        var node = JsonNode.Parse(result.GetRawText())!.AsObject();
        var model = node["model"]!.AsObject();
        var files = new Dictionary<string, object> { { "_key", runKey } };
        foreach (var f in new[] { "lp", "mps" })
            if (model[f] is JsonValue v && v.TryGetValue<string>(out var b64))
            {
                files[f] = b64;
                model.Remove(f);
                model[f + "Available"] = true;
            }
        if (files.Count > 1)
            try
            {
                await EnsureCollectionsAsync();
                await _arango.UpsertVertexAsync(ModelCollection, runKey, files);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Model files of run {Run} not stored", runKey); }
        return JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();
    }

    /// <summary>The model a run solved, as text (.lp algebra or .mps for other solvers).</summary>
    public async Task<(string Text, string FileName)> GetModelFileAsync(long productId, string runKey, string format, CancellationToken ct)
    {
        var run = await GetRunAsync(productId, runKey, ct);
        if (format is not ("lp" or "mps")) throw new DecisionIqException(400, "Use lp or mps.");
        var docs = await _arango.QueryAsync<Dictionary<string, object>>("FOR d IN @@c FILTER d._key == @k RETURN d",
            new Dictionary<string, object> { { "@c", ModelCollection }, { "k", runKey } });
        var b64 = docs.FirstOrDefault()?.GetValueOrDefault(format)?.ToString();
        if (string.IsNullOrEmpty(b64)) throw new DecisionIqException(404, "This run's model file isn't stored (runs before this feature, or a very large model). Run the scenario again.");
        using var input = new MemoryStream(Convert.FromBase64String(b64));
        using var gz = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(gz);
        var name = System.Text.RegularExpressions.Regex.Replace($"{run.ScenarioName}-{run.Key}", @"[^\w\-]+", "_");
        return (await reader.ReadToEndAsync(ct), $"{name}.{format}");
    }

    public Task<JsonElement> GetTemplateSourceAsync(string templateId, CancellationToken ct) => _client.GetTemplateSourceAsync(templateId, ct);

    // ------------------------------------------------------------------ sharing

    /// <summary>The scenario when the caller has at least <paramref name="need"/> on it (403 otherwise); their level is returned too.</summary>
    public async Task<(DecisionScenarioDoc Doc, string Level)> RequireAsync(long productId, string key, string need, bool manager, CancellationToken ct)
    {
        var s = await LoadScenarioAsync(productId, key, ct);
        var level = ScenarioAccess.LevelOf(s, _user.UserId, manager);
        if (ScenarioAccess.Rank(level) < ScenarioAccess.Rank(need))
            throw new DecisionIqException(403, level == null
                ? "This scenario hasn't been shared with you. Ask its owner to share it."
                : need == ScenarioAccess.Owner ? "Only the scenario's owner (or a company admin) can do this."
                : "You can view this scenario but not change or run it. Ask its owner for run access.");
        // the first time someone it was shared with opens it: shown in the share dialog
        var mine = s.Shares?.FirstOrDefault(x => x.UserId == _user.UserId);
        if (mine != null && need == ScenarioAccess.View && mine.ViewedAt == null)
        {
            mine.ViewedAt = DateTime.UtcNow;
            await _arango.QueryAsync<object>("UPDATE { _key: @k } WITH { shares: @s } IN @@c OPTIONS { mergeObjects: false }",
                new Dictionary<string, object> { { "@c", ScenarioCollection }, { "k", s.Key }, { "s", s.Shares! } });
        }
        return (s, level!);
    }

    public async Task<ScenarioShareDto> GetShareAsync(long productId, string key, bool manager, CancellationToken ct)
    {
        var (s, level) = await RequireAsync(productId, key, ScenarioAccess.View, manager, ct);
        var ids = (s.Shares ?? new()).Select(x => x.UserId).Append(s.CreatedById ?? 0).Distinct().ToList();
        var users = await _db.Users.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Name, u.Email, u.Image }).ToListAsync(ct);
        SharePerson Person(long id, string lvl, DateTime? viewed = null)
        {
            var u = users.FirstOrDefault(x => x.Id == id);
            return new SharePerson { Id = id, Name = u?.Name ?? $"User {id}", Email = u?.Email, Image = u?.Image, Level = lvl, ViewedAt = viewed };
        }
        var product = await _db.Products.Where(p => p.Id == productId).Select(p => p.Name).FirstOrDefaultAsync(ct) ?? "";
        return new ScenarioShareDto
        {
            Access = s.Access ?? "product", GeneralLevel = s.Access == null ? ScenarioAccess.Run : s.GeneralLevel ?? ScenarioAccess.View, Product = product,
            Owner = s.CreatedById is long oid ? Person(oid, ScenarioAccess.Owner) : null,
            People = (s.Shares ?? new()).Where(x => x.UserId != s.CreatedById).Select(x => Person(x.UserId, x.Level, x.ViewedAt)).ToList(),
            CanManage = level == ScenarioAccess.Owner, MyAccess = level,
        };
    }

    public async Task<ScenarioShareDto> SaveShareAsync(long productId, string key, ScenarioShareRequest req, bool manager, CancellationToken ct)
    {
        var (s, _) = await RequireAsync(productId, key, ScenarioAccess.Owner, manager, ct);
        var who = await WhoAsync(ct);
        static string Lvl(string? l) => l == ScenarioAccess.Run ? ScenarioAccess.Run : ScenarioAccess.View;
        var ids = req.People.Select(p => p.Id).Distinct().ToList();
        // only people of the same company
        var valid = await _db.Users.Where(u => ids.Contains(u.Id) && u.CompanyId == _user.CompanyId).Select(u => u.Id).ToListAsync(ct);
        var before = (s.Shares ?? new()).ToDictionary(x => x.UserId);
        s.Shares = req.People.Where(p => valid.Contains(p.Id) && p.Id != s.CreatedById).GroupBy(p => p.Id).Select(g =>
        {
            var old = before.GetValueOrDefault(g.Key);
            return new ScenarioShare { UserId = g.Key, Level = Lvl(g.Last().Level), AddedBy = old?.AddedBy ?? who.Name, AddedAt = old?.AddedAt ?? DateTime.UtcNow, ViewedAt = old?.ViewedAt };
        }).ToList();
        s.Access = req.Access == "restricted" ? "restricted" : "product";
        s.GeneralLevel = Lvl(req.GeneralLevel);
        await _arango.QueryAsync<object>("UPDATE { _key: @k } WITH { shares: @s, access: @a, generalLevel: @g } IN @@c OPTIONS { mergeObjects: false }",
            new Dictionary<string, object> { { "@c", ScenarioCollection }, { "k", s.Key }, { "s", s.Shares }, { "a", s.Access }, { "g", s.GeneralLevel } });
        _logger.LogInformation("DecisionIQ: user {User} shared scenario {Scenario} ({Access}/{Level}) with {People}", _user.UserId, LogSafe.Clean(key), s.Access, s.GeneralLevel,
            string.Join(",", s.Shares.Select(x => $"{x.UserId}:{x.Level}")));
        return await GetShareAsync(productId, key, manager, ct);
    }

    public async Task<DecisionScenarioDoc> SaveScenarioAsync(long productId, string? key, ScenarioSaveRequest req, CancellationToken ct)
    {
        await EnsureProductAsync(productId, ct);
        await EnsureCollectionsAsync();
        var who = await WhoAsync(ct);
        DecisionScenarioDoc doc;
        if (key == null)
        {
            if (string.IsNullOrWhiteSpace(req.Template)) throw new DecisionIqException(400, "A template is required.");
            var specs = await _client.GetTemplatesAsync(ct);
            if (!specs.Any(s => s.GetProperty("id").GetString() == req.Template))
                throw new DecisionIqException(400, $"Unknown template '{req.Template}'.");
            doc = new DecisionScenarioDoc
            {
                Key = Guid.NewGuid().ToString("N")[..16],
                ProductId = productId.ToString(),
                CompanyId = _user.CompanyId,
                Template = req.Template!,
                CreatedBy = who.Name,
                CreatedById = who.Id,
                CreatedAt = DateTime.UtcNow,
                // new scenarios: the product's users can look, the owner and the people added can change and run
                Access = req.PrivateDraft ? "restricted" : "product",
                GeneralLevel = ScenarioAccess.View,
            };
        }
        else
        {
            doc = await LoadScenarioAsync(productId, key, ct);
        }
        if (req.Name != null) doc.Name = req.Name.Trim();
        if (string.IsNullOrWhiteSpace(doc.Name)) doc.Name = "Untitled scenario";
        if (doc.Name.Length > 120) doc.Name = doc.Name[..120];
        if (req.Description != null) doc.Description = req.Description.Trim();
        if (req.Bindings != null) doc.Bindings = req.Bindings.Where(b => !string.IsNullOrWhiteSpace(b.Dataset)).ToList();
        if (req.Params != null) doc.Params = req.Params.Where(p => p.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)).ToDictionary(p => p.Key, p => p.Value);
        if (req.Objective is { ValueKind: JsonValueKind.Object } obj) doc.Objective = obj.Clone();
        if (req.Review != null)
        {
            doc.Review = req.Review.Take(60).Select(r => new ReviewItem
            {
                Id = Clip(r.Id, 40), Group = r.Group is ReviewItem.Included or ReviewItem.Assumed ? r.Group : ReviewItem.NotIncluded,
                Kind = Clip(r.Kind, 20), Part = Clip(r.Part, 300), Landed = r.Landed == null ? null : Clip(r.Landed, 200), Note = r.Note == null ? null : Clip(r.Note, 400),
            }).ToList();
            doc.Request = req.Request == null ? null : Clip(req.Request, 1000);
            doc.TemplateReason = req.TemplateReason == null ? null : Clip(req.TemplateReason, 400);
        }
        if (req.Options != null)
        {
            doc.Options = req.Options;
            doc.Options.TimeLimit = Math.Clamp(doc.Options.TimeLimit <= 0 ? 30 : doc.Options.TimeLimit, 1, 300);
            doc.Options.GapRel = Math.Clamp(doc.Options.GapRel, 0, 0.5);
        }
        doc.UpdatedAt = DateTime.UtcNow;
        doc.UpdatedBy = who.Name;
        await _arango.UpsertVertexAsync(ScenarioCollection, doc.Key, doc);
        // UPSERT merges: an emptied params/bindings object must be replaced, not merged
        await _arango.QueryAsync<object>("UPDATE { _key: @k } WITH { params: @p, bindings: @b, objective: @o } IN @@c OPTIONS { mergeObjects: false }",
            new Dictionary<string, object> { { "@c", ScenarioCollection }, { "k", doc.Key }, { "p", doc.Params }, { "b", doc.Bindings },
                { "o", doc.Objective.HasValue ? JsonSerializer.Deserialize<object>(doc.Objective.Value.GetRawText())! : null! } });
        return doc;
    }

    public async Task DeleteScenarioAsync(long productId, string key, CancellationToken ct)
    {
        await LoadScenarioAsync(productId, key, ct);
        await _arango.DeleteDocumentAsync(ScenarioCollection, key);
        await _arango.QueryAsync<object>("FOR r IN @@c FILTER r.scenarioKey == @k AND r.companyId == @co REMOVE r IN @@c",
            new Dictionary<string, object> { { "@c", RunCollection }, { "k", key }, { "co", _user.CompanyId } });
    }

    public async Task<DecisionRunDoc> GetRunAsync(long productId, string runKey, CancellationToken ct)
    {
        await EnsureProductAsync(productId, ct);
        var runs = await _arango.QueryAsync<DecisionRunDoc>("FOR r IN @@c FILTER r._key == @k AND r.productId == @p AND r.companyId == @co RETURN r",
            new Dictionary<string, object> { { "@c", RunCollection }, { "k", runKey }, { "p", productId.ToString() }, { "co", _user.CompanyId } });
        return runs.FirstOrDefault() ?? throw new DecisionIqException(404, "Run not found.");
    }

    internal async Task<DecisionScenarioDoc> LoadScenarioAsync(long productId, string key, CancellationToken ct)
    {
        await EnsureProductAsync(productId, ct);
        await EnsureCollectionsAsync();
        var list = await _arango.QueryAsync<DecisionScenarioDoc>("FOR s IN @@c FILTER s._key == @k AND s.productId == @p AND s.companyId == @co RETURN s",
            new Dictionary<string, object> { { "@c", ScenarioCollection }, { "k", key }, { "p", productId.ToString() }, { "co", _user.CompanyId } });
        return list.FirstOrDefault() ?? throw new DecisionIqException(404, "Scenario not found.");
    }

    // ------------------------------------------------------------------ promote bound columns to ontology properties

    /// <summary>
    /// Adds every column a scenario binds that is not yet a property of its entity to the ontology as a property
    /// (name from the column's curated display name, else the column name; type from the column type). Goes through
    /// the normal ontology edit, so the version moves on, the change is in the history and certification is removed:
    /// a person reviews and certifies the new properties before the next run.
    /// </summary>
    public async Task<PromoteResult> PromoteColumnsAsync(long productId, string key, OntologyEditService edits, CancellationToken ct)
    {
        var scenario = await LoadScenarioAsync(productId, key, ct);
        var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString())
                       ?? throw new DecisionIqException(409, "This product has no ontology yet.");
        var graph = OntologyEditService.ToGraph(ontology);
        var added = new List<string>();
        foreach (var b in scenario.Bindings)
        {
            var node = graph.Entities.FirstOrDefault(e => e.Key == b.EntityKey);
            var entity = ontology.Content.Entities.FirstOrDefault(e => e.Id == b.EntityKey);
            var tableId = entity?.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            if (node == null || entity == null || tableId == null) continue;
            var cols = await _grounding.ColumnsForTableAsync(tableId) ?? new List<ColumnVertex>();
            foreach (var column in b.Fields.Values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var col = cols.FirstOrDefault(c => string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase));
                if (col == null) continue;
                var already = node.Attributes.Any(a => string.Equals(OntologyGrounding.Resolve(a.Name, a.Column, cols), col.Name, StringComparison.OrdinalIgnoreCase));
                if (already) continue;
                var name = Humanize(col.SemanticProfile?.DisplayName ?? col.Name);
                if (node.Attributes.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))) name = $"{name} ({col.Name})";
                node.Attributes.Add(new ValuePulse.Backend.Models.API.Semantic.OntologyEntityAttribute
                {
                    Name = name,
                    Type = AttributeType(col.DataType),
                    Description = string.IsNullOrWhiteSpace(col.Description) ? col.BusinessMeaning ?? "" : col.Description,
                    Column = col.Name,
                });
                added.Add($"{node.Name}.{name}");
            }
        }
        if (added.Count == 0) return new PromoteResult { Added = added, Version = ontology.Version };
        var request = new OntologySaveRequest
        {
            Version = ontology.Version,
            Entities = graph.Entities.Select(e => new OntologySaveEntity
            {
                Key = e.Key, Name = e.Name, Type = e.Type, Description = e.Description, Symbol = e.Symbol, Color = e.Color,
                Attributes = e.Attributes.Select(a => new ValuePulse.Backend.Models.API.Semantic.OntologyEntityAttribute
                    { Name = a.Name, Type = a.Type, Description = a.Description, Column = a.Column }).ToList(),
            }).ToList(),
            Edges = graph.Edges.Select(x => new OntologySaveEdge { Source = x.Source, Target = x.Target, Label = x.Label, Description = x.Description }).ToList(),
        };
        try
        {
            var saved = await edits.SaveAsync(productId, request, ct);
            return new PromoteResult { Added = added, Version = saved.Version, Certified = saved.Certification?.Status == "certified" };
        }
        catch (OntologyEditException ex)
        {
            throw new DecisionIqException(ex.Status, ex.Message);
        }
    }

    /// <summary>"delay_cost_per_pax_minute" → "Delay cost per passenger minute"; "DC_ID" → "DC ID".</summary>
    private static string Humanize(string s)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["pax"] = "passenger", ["pct"] = "%", ["id"] = "ID", ["dc"] = "DC", ["qty"] = "quantity" };
        var words = s.Replace('-', '_').Split(new[] { '_', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => map.TryGetValue(w, out var r) ? r : w.ToLowerInvariant()).ToList();
        if (words.Count == 0) return s;
        var text = string.Join(' ', words);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string AttributeType(string? dataType)
    {
        var t = (dataType ?? "").ToLowerInvariant();
        if (t.Contains("bool") || t == "bit") return "boolean";
        if (t.Contains("timestamp") || t.Contains("datetime") || t.Contains("time")) return "datetime";
        if (t.Contains("date")) return "date";
        if (t.Contains("int")) return "integer";
        if (t.Contains("dec") || t.Contains("num") || t.Contains("float") || t.Contains("double") || t.Contains("real") || t.Contains("money")) return "decimal";
        return "string";
    }

    // ------------------------------------------------------------------ run

    /// <summary>A run still marked running after this long was cut off (service restart): shown as interrupted.</summary>
    private Func<string, int, int, Task>? _progress;
    private Task Progress(string phase, int step, int steps) => _progress?.Invoke(phase, step, steps) ?? Task.CompletedTask;

    public static readonly TimeSpan RunStale = TimeSpan.FromMinutes(35);

    /// <summary>The run in progress: saved on the run and on the scenario, so every page can show it.</summary>
    private async Task ProgressAsync(DecisionScenarioDoc scenario, DecisionRunDoc run, string phase, int step, int steps)
    {
        run.Phase = phase;
        try
        {
            await _arango.QueryAsync<object>("UPDATE { _key: @r } WITH { phase: @p, steps: @s } IN @@runs OPTIONS { mergeObjects: false }",
                new Dictionary<string, object> { { "@runs", RunCollection }, { "r", run.Key }, { "p", phase }, { "s", run.Steps } });
            await _arango.QueryAsync<object>("UPDATE { _key: @k } WITH { running: @x } IN @@c OPTIONS { mergeObjects: false }",
                new Dictionary<string, object> { { "@c", ScenarioCollection }, { "k", scenario.Key },
                    { "x", new RunningInfo { RunKey = run.Key, At = run.StartedAt, By = run.By, Phase = phase, Solver = run.Solver, Step = step, Steps = steps } } });
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Run progress not saved"); }
    }

    private static string SolverName(string id) => id switch
    {
        "highs" => "HiGHS", "scip" => "OR-Tools SCIP", "cpsat" => "OR-Tools CP-SAT", "cbc" => "COIN-OR CBC", "gurobi" => "Gurobi",
        "cuopt" => "NVIDIA cuOpt", "cuopt_dbx" => "NVIDIA cuOpt · Databricks GPU (serverless job, a few minutes)", "compare" => "all solvers (compare)", _ => id,
    };

    public async Task<DecisionRunDoc> RunAsync(long productId, string key, CancellationToken requestAborted)
    {
        // a run finishes and is saved even when the page that started it is closed
        var ct = CancellationToken.None;
        var scenario = await LoadScenarioAsync(productId, key, ct);
        if (scenario.Running is { } busy && DateTime.UtcNow - busy.At < RunStale)
            throw new DecisionIqException(409, $"{busy.By ?? "Someone"} started a run of this scenario at {busy.At:HH:mm} UTC and it is still going ({busy.Phase}). Wait for it to finish.");
        var who = await WhoAsync(ct);
        var run = new DecisionRunDoc
        {
            Key = Guid.NewGuid().ToString("N")[..16],
            ProductId = productId.ToString(),
            CompanyId = _user.CompanyId,
            ScenarioKey = scenario.Key,
            ScenarioName = scenario.Name,
            Template = scenario.Template,
            StartedAt = DateTime.UtcNow,
            By = who.Name,
            ById = who.Id,
            Engine = scenario.Options.Engine,
            Solver = scenario.Options.Solver,
            Bindings = scenario.Bindings,
            Status = "running",
        };
        await EnsureCollectionsAsync();
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        _progress = (phase, step, steps) => ProgressAsync(scenario, run, phase, step, steps);
        await ProgressAsync(scenario, run, "Checking the certified ontology", 1, 4);
        try
        {
            await ExecuteAsync(productId, scenario, run, ct);
        }
        catch (DecisionIqException ex)
        {
            run.Status = "failed";
            run.Error = ex.Message;
            run.Steps.Add(new RunStep { Kind = "check", Label = "Run stopped", Detail = ex.Message, Status = "error" });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "DecisionIQ run {Run} of scenario {Scenario} failed.", run.Key, scenario.Key);
            run.Status = "failed";
            run.Error = ex.Message;
            run.Steps.Add(new RunStep { Kind = "check", Label = "Run failed", Detail = ex.Message, Status = "error" });
        }
        run.FinishedAt = DateTime.UtcNow;
        run.Phase = null;
        _progress = null;
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        await _arango.QueryAsync<object>("UPDATE { _key: @k } WITH { running: null } IN @@c OPTIONS { keepNull: false }",
            new Dictionary<string, object> { { "@c", ScenarioCollection }, { "k", scenario.Key } });
        scenario.LastRun = new DecisionRunSummary
        {
            RunKey = run.Key, At = run.StartedAt, By = run.By, Status = run.Status,
            Baseline = Num(run.Result, "objective", "baseline"), Optimized = Num(run.Result, "objective", "optimized"),
            Unit = Str(run.Result, "objective", "unit"), Label = Str(run.Result, "objective", "label"),
            Seconds = (run.FinishedAt - run.StartedAt).TotalSeconds,
        };
        await _arango.UpsertVertexAsync(ScenarioCollection, scenario.Key, new { lastRun = scenario.LastRun });
        return run;
    }

    // ------------------------------------------------------------------ explain: variant runs and copies

    /// <summary>
    /// Solves the scenario once with some limits moved, rules switched off or the objective's targets changed, with the
    /// same solver and the same data reading as a normal run. The run is stored (so a bar or a point can open it) and tagged
    /// with the explain job; the scenario itself, its run list and its last run are not touched.
    /// </summary>
    public async Task<DecisionRunDoc> RunVariantAsync(DecisionScenarioDoc scenario, RunOverrides ov)
    {
        var ct = CancellationToken.None; // a solve that started finishes and is saved
        var productId = long.Parse(scenario.ProductId);
        var who = await WhoAsync(ct);
        var run = new DecisionRunDoc
        {
            Key = Guid.NewGuid().ToString("N")[..16], ProductId = scenario.ProductId, CompanyId = _user.CompanyId,
            ScenarioKey = scenario.Key, ScenarioName = scenario.Name, Template = scenario.Template, StartedAt = DateTime.UtcNow,
            By = who.Name, ById = who.Id, Engine = scenario.Options.Engine, Solver = scenario.Options.Solver, Bindings = scenario.Bindings,
            Status = "running", ExplainJob = ov.JobKey, Variant = ov.Label, ExplainBase = ov.BaseRunKey, ExplainKind = ov.Kind,
        };
        await EnsureCollectionsAsync();
        _progress = null;
        try
        {
            await ExecuteAsync(productId, scenario, run, ct, ov);
        }
        catch (DecisionIqException ex)
        {
            run.Status = "failed"; run.Error = ex.Message;
            run.Steps.Add(new RunStep { Kind = "check", Label = "Run stopped", Detail = ex.Message, Status = "error" });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "DecisionIQ explain run {Run} of scenario {Scenario} failed.", run.Key, scenario.Key);
            run.Status = "failed"; run.Error = ex.Message;
            run.Steps.Add(new RunStep { Kind = "check", Label = "Run failed", Detail = ex.Message, Status = "error" });
        }
        run.FinishedAt = DateTime.UtcNow;
        run.Phase = null;
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        return run;
    }

    /// <summary>The enabled ontology rules that apply to the scenario's bound entities and that its template enforces.</summary>
    public async Task<List<DecisionRule>> ApplyingRulesAsync(DecisionScenarioDoc scenario, TemplateSpecDto spec)
    {
        var ontology = await _arango.GetOntologyByProductIdAsync(scenario.ProductId);
        var subjects = spec.Rules?.Subjects ?? new List<string>();
        if (ontology?.Content == null || subjects.Count == 0) return new();
        var off = scenario.DisabledRules ?? new();
        return (ontology.Content.Rules ?? new()).Where(r => r.Enabled && !off.Contains(r.Id) && spec.Rules!.Kinds.Contains(r.Kind)
            && subjects.Any(d => scenario.Bindings.Any(b => b.Dataset == d && b.EntityKey == r.AppliesTo))).ToList();
    }

    public async Task<TemplateSpecDto> GetSpecAsync(string template, CancellationToken ct)
    {
        var raw = (await _client.GetTemplatesAsync(ct)).FirstOrDefault(s => s.GetProperty("id").GetString() == template);
        if (raw.ValueKind == JsonValueKind.Undefined) throw new DecisionIqException(400, $"Unknown template '{template}'.");
        return raw.Deserialize<TemplateSpecDto>(Json)!;
    }

    /// <summary>
    /// A new scenario that is a copy of <paramref name="source"/> with its own name and objective (and rules switched off).
    /// The source is only read: its definition, runs and approvals stay exactly as they were.
    /// </summary>
    public async Task<DecisionScenarioDoc> CopyScenarioAsync(DecisionScenarioDoc source, string name, string description, JsonObject? objective,
        IEnumerable<string>? disableRules, bool approximate)
    {
        var who = await WhoAsync(CancellationToken.None);
        var copy = JsonSerializer.Deserialize<DecisionScenarioDoc>(JsonSerializer.Serialize(source), Json)!;
        copy.Key = Guid.NewGuid().ToString("N")[..16];
        copy.Name = name.Length > 120 ? name[..120] : name;
        copy.Description = description;
        copy.CreatedBy = who.Name; copy.CreatedById = who.Id; copy.CreatedAt = DateTime.UtcNow;
        copy.UpdatedBy = who.Name; copy.UpdatedAt = DateTime.UtcNow;
        copy.LastRun = null; copy.Running = null; copy.Shares = null; copy.Review = null; copy.Request = null; copy.TemplateReason = null;
        // a copy is never more visible than its source: a restricted scenario's copy stays restricted (its creator owns it,
        // nobody else is shared on it); a product-wide source gives a product-wide copy that others may only view
        (copy.Access, copy.GeneralLevel) = ScenarioAccess.ForCopy(source);
        copy.CopiedFrom = source.Key; copy.Approximate = approximate;
        if (objective != null) copy.Objective = JsonDocument.Parse(objective.ToJsonString()).RootElement.Clone();
        var off = new HashSet<string>(source.DisabledRules ?? new());
        if (disableRules != null) off.UnionWith(disableRules);
        copy.DisabledRules = off.Count == 0 ? null : off.OrderBy(x => x).ToList();
        await EnsureCollectionsAsync();
        await _arango.UpsertVertexAsync(ScenarioCollection, copy.Key, copy);
        return copy;
    }

    private static bool IsLakehouse(string platform) => platform.ToLowerInvariant() is "databricks" or "snowflake" or "bigquery";

    /// <summary>The product's source platform (from its first mapped table) and the engines with a catalog for it.</summary>
    private async Task<(string? Platform, HashSet<string> Served)> EnginesForProductAsync(OntologyVertex? ontology, CancellationToken ct)
    {
        var served = new HashSet<string>();
        var tableId = ontology?.Content?.Entities?.SelectMany(e => e.MappedTableIds ?? new()).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        if (tableId == null) return (null, served);
        var conn = await ResolveConnectionAsync(tableId);
        if (conn?.PlatformName == null) return (null, served);
        if (IsLakehouse(conn.PlatformName))
            foreach (var a in await _engines.AvailableForTableAsync(tableId, ct)) served.Add(a.Key);
        return (conn.PlatformName, served);
    }

    private async Task ExecuteAsync(long productId, DecisionScenarioDoc scenario, DecisionRunDoc run, CancellationToken ct, RunOverrides? ov = null)
    {
        var off = new HashSet<string>(scenario.DisabledRules ?? new(), StringComparer.Ordinal);
        if (ov != null) off.UnionWith(ov.DisabledRules);
        if (scenario.Options.Engine.StartsWith("engine:"))
        {
            var (platform, _) = await EnginesForProductAsync(await _arango.GetOntologyByProductIdAsync(productId.ToString()), ct);
            if (platform != null && !IsLakehouse(platform))
                throw new DecisionIqException(409, $"{PlatformLabel(platform)} is an operational database: run this scenario with compute pushdown. Composable engines read Iceberg tables in Databricks, Snowflake or BigQuery.");
        }
        ValuePulse.Backend.API.Services.Engines.ComposableEngineDoc? engine = null;
        if (scenario.Options.Engine.StartsWith("engine:"))
        {
            try
            {
                engine = await _engines.LoadAsync(scenario.Options.Engine["engine:".Length..], ct);
            }
            catch (ValuePulse.Backend.API.Services.Engines.EngineException)
            {
                throw new DecisionIqException(409, "The composable engine chosen for this scenario no longer exists. Pick another engine or compute pushdown.");
            }
            run.Engine = $"{engine.Name} ({EngineLabel(engine.Type)})";
        }
        else if (scenario.Options.Engine != DecisionIqCatalog.DefaultEngine)
            throw new DecisionIqException(400, $"Unknown engine '{scenario.Options.Engine}'.");
        else run.Engine = "Compute pushdown";
        var catalog = await _solvers.CatalogAsync(ct);
        // "compare" needs two or more solvers; with only one installed the run uses HiGHS instead of failing
        if (scenario.Options.Solver == "compare" && catalog.FirstOrDefault(x => x.Id == "compare") is { Available: false })
            scenario.Options.Solver = DecisionIqCatalog.DefaultSolver;
        var solverChoice = catalog.FirstOrDefault(x => x.Id == scenario.Options.Solver);
        if (solverChoice == null || !solverChoice.Available)
            throw new DecisionIqException(400, $"{solverChoice?.Label ?? $"Solver '{scenario.Options.Solver}'"} can't run: {solverChoice?.Description ?? "unknown solver"} Pick another solver in Engine & solver.");

        // 1. certified ontology
        var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString());
        if (ontology?.Content == null) throw new DecisionIqException(409, "This product has no ontology yet.");
        run.Ontology = new RunOntology
        {
            Version = ontology.Version, CertifiedVersion = ontology.Certification?.CertifiedVersion,
            CertifiedBy = ontology.Certification?.CertifiedBy, CertifiedAt = ontology.Certification?.CertifiedAt,
        };
        if (ontology.Certification?.Status != "certified")
            throw new DecisionIqException(409, "The ontology is not certified. Review and certify it before running decisions on it.");
        run.Steps.Add(new RunStep
        {
            Kind = "check", Label = $"Ontology version {ontology.Version} is certified",
            Detail = $"Certified by {ontology.Certification.CertifiedBy} on {ontology.Certification.CertifiedAt:yyyy-MM-dd}.",
        });

        // 2. template + bindings
        var specs = await _client.GetTemplatesAsync(ct);
        var raw = specs.FirstOrDefault(s => s.GetProperty("id").GetString() == scenario.Template);
        if (raw.ValueKind == JsonValueKind.Undefined) throw new DecisionIqException(400, $"Unknown template '{scenario.Template}'.");
        var spec = raw.Deserialize<TemplateSpecDto>(Json)!;
        var entities = (ontology.Content.Entities ?? new()).Where(e => e.Id != null).ToDictionary(e => e.Id, e => e);
        var datasets = new JsonObject();

        // decision rules that apply: enabled rules on an entity bound to one of the template's rule subjects
        var subjectSets = spec.Rules?.Subjects ?? new List<string>();
        var ruleSubjects = new Dictionary<string, List<string>>(); // rule id -> subject datasets
        var extraCols = new Dictionary<string, Dictionary<string, string>>(); // dataset -> x_col -> column
        var conditions = new Dictionary<string, JsonArray>(); // rule id -> resolved conditions
        var applying = new List<DecisionRule>();
        foreach (var r in (ontology.Content.Rules ?? new()).Where(r => r.Enabled && !off.Contains(r.Id)))
        {
            var subs = subjectSets.Where(d => scenario.Bindings.Any(b => b.Dataset == d && b.EntityKey == r.AppliesTo)).ToList();
            if (subs.Count == 0) continue;
            applying.Add(r);
            ruleSubjects[r.Id] = subs;
            if (r.Params is not { ValueKind: JsonValueKind.Object } rp || !rp.TryGetProperty("when", out var when) || when.ValueKind != JsonValueKind.Array) continue;
            if (!entities.TryGetValue(r.AppliesTo, out var subjEntity)) continue;
            var subjTable = subjEntity.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            var subjCols = subjTable == null ? new List<ColumnVertex>() : await _grounding.ColumnsForTableAsync(subjTable) ?? new List<ColumnVertex>();
            var resolved = new JsonArray();
            foreach (var c in when.EnumerateArray())
            {
                var an = c.TryGetProperty("attribute", out var av) ? av.GetString() : null;
                var attr = (subjEntity.KeyAttributes ?? new()).FirstOrDefault(a => string.Equals(a.Name, an, StringComparison.OrdinalIgnoreCase));
                var col = attr == null ? null : OntologyGrounding.Resolve(attr.Name, attr.Column, subjCols);
                if (col == null) throw new DecisionIqException(409, $"Rule \"{r.Name}\" has a condition on \"{an}\", which matches no column of {subjEntity.Name}.");
                var node = new JsonObject
                {
                    ["attribute"] = attr!.Name, ["field"] = "x_" + col.ToLowerInvariant(),
                    ["op"] = c.TryGetProperty("op", out var op) ? op.GetString() : "=",
                    ["value"] = c.TryGetProperty("value", out var v) ? JsonNode.Parse(v.GetRawText()) : null,
                };
                foreach (var d in subs)
                {
                    var b = scenario.Bindings.First(x => x.Dataset == d);
                    var tf = b.Fields.FirstOrDefault(kv => string.Equals(kv.Value, col, StringComparison.OrdinalIgnoreCase)).Key;
                    if (tf != null) node["templateField"] = tf;
                    else
                    {
                        if (!extraCols.TryGetValue(d, out var ex)) extraCols[d] = ex = new Dictionary<string, string>();
                        ex["x_" + col.ToLowerInvariant()] = col;
                    }
                }
                resolved.Add(node);
            }
            conditions[r.Id] = resolved;
        }
        foreach (var ds in spec.Datasets)
        {
            var b = scenario.Bindings.FirstOrDefault(x => x.Dataset == ds.Name);
            if (b == null || string.IsNullOrWhiteSpace(b.EntityKey))
            {
                if (ds.Required) throw new DecisionIqException(400, $"Bind \"{ds.Label}\" to an ontology entity first.");
                continue;
            }
            if (!entities.TryGetValue(b.EntityKey, out var entity))
                throw new DecisionIqException(409, $"\"{ds.Label}\" is bound to an entity that is no longer in the certified ontology.");
            var tableId = entity.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
                          ?? throw new DecisionIqException(409, $"Entity {entity.Name} is not mapped to a table.");
            var cols = await _grounding.ColumnsForTableAsync(tableId) ?? new List<ColumnVertex>();
            var mapping = new Dictionary<string, string>();
            var runCols = new List<RunColumn>();
            foreach (var f in ds.Fields)
            {
                if (!b.Fields.TryGetValue(f.Name, out var column) || string.IsNullOrWhiteSpace(column))
                {
                    if (f.Required) throw new DecisionIqException(400, $"\"{ds.Label}\" needs a column for {f.Label}.");
                    continue;
                }
                var physical = cols.FirstOrDefault(c => string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase))?.Name
                               ?? throw new DecisionIqException(409, $"Column {column} (for {ds.Label} · {f.Label}) does not exist in {entity.Name}'s table.");
                mapping[f.Name] = physical;
                var prop = (entity.KeyAttributes ?? new()).FirstOrDefault(a =>
                    string.Equals(OntologyGrounding.Resolve(a.Name, a.Column, cols), physical, StringComparison.OrdinalIgnoreCase));
                runCols.Add(new RunColumn { Field = f.Label, Column = physical, Property = prop?.Name });
            }
            if (extraCols.TryGetValue(ds.Name, out var extras))
                foreach (var kv in extras)
                    if (cols.Any(c => string.Equals(c.Name, kv.Value, StringComparison.OrdinalIgnoreCase))) mapping[kv.Key] = kv.Value;
            var physicalCols = mapping.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var mappingJson = new JsonObject(mapping.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, kv.Value)));
            var filters = RowFilters.Validate(b.Filters, cols, ds.Label);
            await Progress($"Reading {ds.Label} from {entity.Name}{(engine == null ? "" : $" with {engine.Name}")}", 2, 4);
            RunStep step;
            if (engine == null)
            {
                var (arrow, _, readStep) = await ReadAsync(tableId, entity.Name, physicalCols, ds.Label, ct, filters);
                step = readStep;
                datasets[ds.Name] = new JsonObject { ["arrow"] = Convert.ToBase64String(arrow), ["mapping"] = mappingJson };
            }
            else
            {
                (step, var payload) = await ReadViaEngineAsync(engine, tableId, entity.Name, physicalCols, ds.Label, ct, filters);
                payload["mapping"] = mappingJson;
                datasets[ds.Name] = payload;
            }
            step.Columns = runCols;
            if (filters.Count > 0) step.Detail += $" Rows where {RowFilters.Describe(filters)}.";
            var raw2 = runCols.Count(c => c.Property == null);
            if (raw2 > 0) step.Detail += $" {raw2} column(s) are not ontology properties.";
            run.Steps.Add(step);
            // nothing to plan with: say which filter emptied it instead of the solver failing on an empty Arrow stream
            if (engine == null && step.Rows == 0 && ds.Required)
            {
                step.Status = "warning";
                throw new DecisionIqException(422, filters.Count > 0
                    ? $"No {ds.Label} rows match your filters (0 rows where {RowFilters.Describe(filters)}). Widen or remove the filter under Which rows."
                    : $"{entity.Name} has no rows, so there is nothing to plan for {ds.Label}.");
            }
        }

        // 3. decision rules from the certified ontology, for the entity the template's rules apply to
        var rulesJson = new JsonArray();
        var ruleInputs = new JsonObject();
        if (spec.Rules is { } rs && subjectSets.Count > 0)
        {
            var subjectNames = subjectSets.Select(d => scenario.Bindings.FirstOrDefault(x => x.Dataset == d)?.EntityKey)
                .Where(k => k != null && entities.ContainsKey(k)).Select(k => entities[k!].Name).Distinct().ToList();
            var subjectName = subjectNames.Count == 0 ? string.Join(", ", subjectSets) : string.Join(", ", subjectNames);
            foreach (var r in applying)
                rulesJson.Add(new JsonObject
                {
                    ["id"] = r.Id, ["name"] = r.Name, ["kind"] = r.Kind, ["severity"] = r.Severity, ["penalty"] = r.Penalty,
                    ["enabled"] = true, ["citation"] = r.Citation, ["pack"] = r.Pack,
                    ["params"] = r.Params is { ValueKind: JsonValueKind.Object } rp ? JsonNode.Parse(rp.GetRawText()) : new JsonObject(),
                    ["subjects"] = new JsonArray(ruleSubjects[r.Id].Select(d => (JsonNode)JsonValue.Create(d)!).ToArray()),
                });
            foreach (var node in rulesJson.OfType<JsonObject>())
                if (conditions.TryGetValue(node["id"]!.GetValue<string>(), out var conds))
                    ((JsonObject)node["params"]!)["when"] = JsonNode.Parse(conds.ToJsonString());
            // an explain run may move a rule's own limit (never stored on the rule or the scenario)
            if (ov != null)
                foreach (var node in rulesJson.OfType<JsonObject>())
                    if (ov.RuleLimits.TryGetValue(node["id"]!.GetValue<string>(), out var movedLimit))
                        ((JsonObject)node["params"]!)["limit"] = movedLimit;
            // limits linked to data: read that column like a dataset (pushdown or the chosen engine)
            foreach (var r in applying)
            {
                if (r.Params is not { ValueKind: JsonValueKind.Object } rp || !rp.TryGetProperty("limitFrom", out var lf) || lf.ValueKind != JsonValueKind.Object) continue;
                var ek = lf.TryGetProperty("entity", out var ev) ? ev.GetString() : null;
                var an = lf.TryGetProperty("attribute", out var av) ? av.GetString() : null;
                if (ek == null || !entities.TryGetValue(ek, out var src))
                    throw new DecisionIqException(409, $"Rule \"{r.Name}\" takes its limit from an entity that is no longer in the certified ontology.");
                var srcTable = src.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
                               ?? throw new DecisionIqException(409, $"Rule \"{r.Name}\": {src.Name} is not mapped to a table.");
                var srcCols = await _grounding.ColumnsForTableAsync(srcTable) ?? new List<ColumnVertex>();
                var attr = (src.KeyAttributes ?? new()).FirstOrDefault(a => string.Equals(a.Name, an, StringComparison.OrdinalIgnoreCase));
                var col = attr == null ? null : OntologyGrounding.Resolve(attr.Name, attr.Column, srcCols);
                if (col == null)
                    throw new DecisionIqException(409, $"Rule \"{r.Name}\" takes its limit from {src.Name} · {an}, which matches no column.");
                var label = $"Rule limit: {r.Name}";
                RunStep limitStep;
                JsonObject payload;
                if (engine == null)
                {
                    var (limitArrow, _, limitRead) = await ReadAsync(srcTable, src.Name, new List<string> { col }, label, ct);
                    limitStep = limitRead;
                    payload = new JsonObject { ["arrow"] = Convert.ToBase64String(limitArrow) };
                }
                else
                    (limitStep, payload) = await ReadViaEngineAsync(engine, srcTable, src.Name, new List<string> { col }, label, ct);
                payload["mapping"] = new JsonObject { ["value"] = col };
                limitStep.Columns = new List<RunColumn> { new() { Field = "Limit", Column = col, Property = attr!.Name } };
                run.Steps.Add(limitStep);
                ruleInputs[r.Id] = payload;
                var node = rulesJson.OfType<JsonObject>().First(x => x["id"]!.GetValue<string>() == r.Id);
                var pnode = (JsonObject)node["params"]!;
                pnode["limitFrom"] = new JsonObject { ["entity"] = ek, ["entityName"] = src.Name, ["attribute"] = attr.Name, ["column"] = col };
            }
            var unsupported = applying.Where(r => !rs.Kinds.Contains(r.Kind)).Select(r => r.Name).ToList();
            run.Steps.Add(new RunStep
            {
                Kind = "check",
                Label = applying.Count == 0 ? $"No decision rules for {subjectName}" : $"{applying.Count} decision rule(s) apply to {subjectName}",
                Detail = applying.Count == 0
                    ? "The certified ontology has no rules for this entity, so plans are not checked against duty, rest or qualification limits."
                    : string.Join(" · ", applying.Select(r => r.Name + (string.IsNullOrEmpty(r.Citation) ? "" : $" ({r.Citation})")))
                      + (unsupported.Count > 0 ? $". Not enforced by this template: {string.Join(", ", unsupported)}." : ""),
                Status = applying.Count == 0 ? "warning" : "ok",
            });
        }

        // 4. solve
        var paramsJson = JsonNode.Parse(JsonSerializer.Serialize(scenario.Params))!.AsObject();
        if (ov != null)
            foreach (var kv in ov.Params) paramsJson[kv.Key] = kv.Value;
        var request = new JsonObject
        {
            ["rules"] = rulesJson,
            ["ruleInputs"] = ruleInputs,
            ["template"] = scenario.Template,
            ["datasets"] = datasets,
            ["params"] = paramsJson,
            ["options"] = new JsonObject
            {
                ["timeLimit"] = scenario.Options.TimeLimit, ["gapRel"] = scenario.Options.GapRel,
                ["solver"] = scenario.Options.Solver, ["solverConfig"] = await _solvers.ConfigAsync(),
            },
            ["objective"] = ov?.Objective != null ? JsonNode.Parse(ov.Objective.ToJsonString())
                : scenario.Objective is { ValueKind: JsonValueKind.Object } o ? JsonNode.Parse(o.GetRawText()) : null,
        };
        await Progress($"Building the model and solving with {SolverName(scenario.Options.Solver)}", 3, 4);
        var sw = Stopwatch.StartNew();
        var result = await _client.SolveAsync(request, ct);
        sw.Stop();
        result = await SplitModelFilesAsync(run.Key, result);
        run.Result = result;
        var status = Str(result, "status") ?? "error";
        run.Status = status;
        if (status is "data_error" or "error")
        {
            run.Error = Str(result, "error");
            run.Steps.Add(new RunStep { Kind = "solve", Label = "The data could not be used", Detail = run.Error, Status = "error", Ms = sw.Elapsed.TotalMilliseconds });
            return;
        }
        if (result.TryGetProperty("ruleLimits", out var limits) && limits.ValueKind == JsonValueKind.Object)
            foreach (var lp in limits.EnumerateObject())
            {
                var rule = (ontology.Content.Rules ?? new()).FirstOrDefault(r => r.Id == lp.Name);
                var stp = run.Steps.FirstOrDefault(x => rule != null && x.Label.StartsWith($"Rule limit: {rule.Name} ←"));
                if (stp == null) continue;
                var rows = lp.Value.TryGetProperty("rows", out var rv) ? rv.GetInt64() : 1;
                stp.Detail = stp.Detail.Replace("{rows}", rows.ToString("N0"))
                             + $" Limit = {lp.Value.GetProperty("limit").GetDouble():0.##}.";
            }
        if (result.TryGetProperty("icebergReads", out var reads) && reads.ValueKind == JsonValueKind.Array)
            foreach (var r in reads.EnumerateArray())
            {
                var dsName = r.GetProperty("dataset").GetString();
                var label = spec.Datasets.FirstOrDefault(d => d.Name == dsName)?.Label;
                var stp = run.Steps.FirstOrDefault(x => x.Kind == "read" && label != null && x.Label.StartsWith(label + " ←"));
                if (stp == null) continue;
                stp.Rows = r.GetProperty("rows").GetInt64();
                stp.Ms = r.GetProperty("ms").GetDouble();
                stp.Detail = stp.Detail?.Replace("{rows}", $"{stp.Rows:N0}");
            }
        var stats = result.TryGetProperty("stats", out var st) ? st : default;
        var vars = Num(stats, "variables");
        var ints = Num(stats, "integerVariables");
        var cons = Num(stats, "constraints");
        var secs = Num(stats, "seconds");
        var gap = Num(stats, "gap");
        run.Steps.Add(new RunStep
        {
            Kind = "solve",
            Label = (stats.ValueKind == JsonValueKind.Object && stats.TryGetProperty("comparison", out var cmp) && cmp.ValueKind == JsonValueKind.Array
                        ? $"Compared {cmp.EnumerateArray().Count(c => c.TryGetProperty("objective", out var o) && o.ValueKind == JsonValueKind.Number)} solvers · kept {Str(stats, "solver")} {Str(stats, "version")} ({spec.Problem})"
                        : $"Solved with {Str(stats, "solver") ?? "HiGHS"} {Str(stats, "version")} ({spec.Problem})") +
                    (Num(stats, "solves") is > 1 ? $" in {Num(stats, "solves"):0} steps" : ""),
            Detail = $"{vars:N0} variables ({ints:N0} integer), {cons:N0} constraints · {secs:0.###} s · {Str(stats, "status")}" +
                     (gap != null ? $" · gap {gap * 100:0.##}%" : "") + (stats.ValueKind == JsonValueKind.Object && stats.TryGetProperty("hitTimeLimit", out var h) && h.ValueKind == JsonValueKind.True ? " · stopped at the time limit" : ""),
            Status = status == "optimal" ? "ok" : "warning",
            Ms = sw.Elapsed.TotalMilliseconds,
        });
    }

    /// <summary>Reads the bound columns of a table from its source as an Arrow stream (projection pushdown).</summary>
    private async Task<(byte[] Arrow, long Rows, RunStep Step)> ReadAsync(string tableId, string entityName, List<string> columns, string datasetLabel, CancellationToken ct,
        List<(RowFilter F, ColumnVertex Col)>? filters = null)
    {
        var connection = await ResolveConnectionAsync(tableId)
                         ?? throw new DecisionIqException(409, $"No connection found for {entityName}'s table.");
        var table = await GetTableAsync(tableId) ?? throw new DecisionIqException(409, $"{entityName}'s table is no longer in the catalog.");
        var tableName = table.FullName ?? table.Name;
        var dialect = Dialect(connection.PlatformName);
        var sql = OntologyGraphExplorerService.BuildSelect(dialect, tableName, columns, MaxRows, 0, filters == null ? null : RowFilters.Where(filters, dialect));
        var ctx = new DefaultHttpContext();
        using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        var sw = Stopwatch.StartNew();
        try
        {
            await _repository.StreamOnConnectionAsync(connection, sql, MaxRows, ctx.Response, ct);
        }
        catch (NotSupportedException)
        {
            throw new DecisionIqException(400, $"{connection.PlatformName} sources can't be read by DecisionIQ yet.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not DecisionIqException)
        {
            throw new DecisionIqException(502, $"Reading {tableName} from {connection.Name} failed: {ex.Message}");
        }
        sw.Stop();
        var bytes = buffer.ToArray();
        long rows = 0;
        if (bytes.Length > 0)
        {
            using var reader = new Apache.Arrow.Ipc.ArrowStreamReader(new MemoryStream(bytes));
            Apache.Arrow.RecordBatch? batch;
            while ((batch = await reader.ReadNextRecordBatchAsync(ct)) != null)
                using (batch) rows += batch.Length;
        }
        var step = new RunStep
        {
            Kind = "read",
            Label = $"{datasetLabel} ← {entityName}",
            Detail = $"Read {rows:N0} rows × {columns.Count} columns from {tableName} ({PlatformLabel(connection.PlatformName)}) as Arrow." +
                     (rows >= MaxRows ? $" Capped at {MaxRows:N0} rows." : ""),
            Status = rows >= MaxRows ? "warning" : "ok",
            Ms = sw.Elapsed.TotalMilliseconds,
            Rows = rows,
            Sql = sql,
            Platform = connection.PlatformName,
            Connection = connection.Name,
            Table = tableName,
            Entity = entityName,
        };
        return (bytes, rows, step);
    }

    /// <summary>Reads a bound table through a composable engine: the engine catalog that serves the table's connection
    /// reads the Iceberg table from object storage (Trino here; Spark and DuckDB through the DecisionIQ service).</summary>
    private async Task<(RunStep Step, JsonObject Payload)> ReadViaEngineAsync(ValuePulse.Backend.API.Services.Engines.ComposableEngineDoc engine,
        string tableId, string entityName, List<string> columns, string datasetLabel, CancellationToken ct,
        List<(RowFilter F, ColumnVertex Col)>? filters = null)
    {
        filters ??= new();
        var connection = await ResolveConnectionAsync(tableId) ?? throw new DecisionIqException(409, $"No connection found for {entityName}'s table.");
        var table = await GetTableAsync(tableId) ?? throw new DecisionIqException(409, $"{entityName}'s table is no longer in the catalog.");
        var fullName = table.FullName ?? table.Name;
        var match = ValuePulse.Backend.API.Services.Engines.ComposableEngineService.Match(engine, await _engines.SameSourceAsync(connection, ct), fullName)
                    ?? throw new DecisionIqException(409, $"{engine.Name} has no Iceberg catalog for {connection.Name} ({fullName}). Register one on the engine (Connections → Composable engines) or use compute pushdown.");
        ValuePulse.Backend.API.Services.Engines.ResolvedCatalog cat;
        try
        {
            cat = await _engines.ResolveAsync(match.Catalog, ct);
        }
        catch (ValuePulse.Backend.API.Services.Engines.EngineException ex)
        {
            throw new DecisionIqException(ex.Status, ex.Message);
        }
        var where = $"Iceberg table {match.Catalog.Name}.{match.Namespace}.{match.Table} ({PlatformLabel(connection.PlatformName)} catalog, vended credentials)";
        if (engine.Type == "spark")
        {
            var step = new RunStep
            {
                Kind = "read", Label = $"{datasetLabel} ← {entityName}",
                Detail = $"Spark read {{rows}} rows × {columns.Count} columns from {where}.",
                Platform = "spark", Connection = engine.Name, Table = fullName, Entity = entityName,
                Sql = $"SELECT {string.Join(", ", columns)} FROM {match.Catalog.Name}.{match.Namespace}.{match.Table}" + (filters.Count > 0 ? $" WHERE {RowFilters.Where(filters, "spark")}" : ""),
            };
            var sparkDs = ValuePulse.Backend.API.Services.Engines.ComposableEngineService.SparkDataset(engine, cat, match.Namespace, match.Table, columns, MaxRows);
            if (filters.Count > 0) sparkDs["where"] = RowFilters.Where(filters, "spark");
            return (step, new JsonObject { ["spark"] = sparkDs });
        }
        if (engine.Type == "duckdb")
        {
            var step = new RunStep
            {
                Kind = "read", Label = $"{datasetLabel} ← {entityName}",
                Detail = $"DuckDB read {{rows}} rows × {columns.Count} columns from {where}.",
                Platform = "duckdb", Connection = engine.Name, Table = fullName, Entity = entityName,
                Sql = $"SELECT {string.Join(", ", columns)} FROM {match.Catalog.Name}.{match.Namespace}.{match.Table}" + (filters.Count > 0 ? $" WHERE {RowFilters.Where(filters, "duckdb")}" : ""),
            };
            var duckDs = ValuePulse.Backend.API.Services.Engines.ComposableEngineService.DuckDbDataset(cat, match.Namespace, match.Table, columns, MaxRows);
            if (filters.Count > 0) duckDs["where"] = RowFilters.Where(filters, "duckdb");
            return (step, new JsonObject { ["iceberg"] = duckDs });
        }
        try
        {
            var (arrow, rows, sql, ms) = await _engines.ReadArrowAsync(engine, cat, match.Namespace, match.Table, columns, MaxRows, ct,
                filters.Count > 0 ? RowFilters.Where(filters, "trino") : null);
            var step = new RunStep
            {
                Kind = "read", Label = $"{datasetLabel} ← {entityName}",
                Detail = $"{EngineLabel(engine.Type)} read {rows:N0} rows × {columns.Count} columns from {where}.",
                Ms = ms, Rows = rows, Sql = sql, Platform = engine.Type, Connection = engine.Name, Table = fullName, Entity = entityName,
            };
            return (step, new JsonObject { ["arrow"] = Convert.ToBase64String(arrow) });
        }
        catch (ValuePulse.Backend.API.Services.Engines.EngineException ex)
        {
            throw new DecisionIqException(502, $"{engine.Name} could not read {where}: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ helpers

    private async Task<ValuePulse.Backend.Models.DB.ConnectionDB?> ResolveConnectionAsync(string tableId)
    {
        var id = tableId.Contains('/') ? tableId : $"Table/{tableId}";
        var dbv = await _arango.GetDatabaseByTableIdAsync(id);
        if (dbv?.ConnectionId == null || !long.TryParse(dbv.ConnectionId, out var cid)) return null;
        return await _db.Connections.FirstOrDefaultAsync(c => c.Id == cid && c.CompanyId == _user.CompanyId);
    }

    private async Task<TableVertex?> GetTableAsync(string tableId)
    {
        try
        {
            return await _arango.GetVertexByKeyAsync<TableVertex>("Table", TableKey(tableId));
        }
        catch
        {
            return null;
        }
    }

    private static string TableKey(string tableId) => tableId.Contains('/') ? tableId.Split('/').Last() : tableId;

    private static string Dialect(string? platform) => platform?.ToLowerInvariant() switch
    {
        "mysql" => "mysql",
        "oracledb" => "oracle",
        "mssql" or "sqlserver" => "sqlserver",
        "snowflake" => "snowflake",
        "databricks" => "databricks",
        "bigquery" => "bigquery",
        _ => "postgres",
    };

    private static string EngineLabel(string type) => type switch { "trino" => "Trino", "spark" => "Spark", "duckdb" => "DuckDB", _ => type };

    internal static string PlatformLabel(string? platform) => platform?.ToLowerInvariant() switch
    {
        "mysql" => "MySQL",
        "oracledb" => "Oracle",
        "mssql" or "sqlserver" => "SQL Server",
        "snowflake" => "Snowflake",
        "databricks" => "Databricks",
        "bigquery" => "BigQuery",
        "postgresql" or "postgres" => "PostgreSQL",
        _ => platform ?? "source",
    };

    private async Task EnsureProductAsync(long productId, CancellationToken ct)
    {
        var ok = await _db.Products.AnyAsync(p => p.Id == productId && p.CompanyId == _user.CompanyId, ct);
        if (!ok) throw new DecisionIqException(404, "Product not found.");
    }

    internal async Task<(long Id, string? Name)> WhoAsync(CancellationToken ct)
    {
        var name = await _db.Users.Where(u => u.Id == _user.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct);
        return (_user.UserId, name);
    }

    internal async Task EnsureCollectionsAsync()
    {
        if (_collectionsReady) return;
        foreach (var c in new[] { ScenarioCollection, RunCollection, ModelCollection, ExplainCollection })
        {
            try
            {
                await _arango.CreateCollectionAsync(c);
            }
            catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207)
            {
                // duplicate name: it exists
            }
        }
        _collectionsReady = true;
    }

    private static JsonElement Get(JsonElement? root, params string[] path)
    {
        if (root is not { } e) return default;
        foreach (var p in path)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return default;
        }
        return e;
    }

    internal static double? Num(JsonElement? root, params string[] path)
    {
        var e = Get(root, path);
        return e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null;
    }

    internal static string? Str(JsonElement? root, params string[] path)
    {
        var e = Get(root, path);
        return e.ValueKind == JsonValueKind.String ? e.GetString() : null;
    }
}

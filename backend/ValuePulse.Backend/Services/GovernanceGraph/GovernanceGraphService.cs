using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using VDS.RDF;
using VDS.RDF.Writing;

namespace ValuePulse.Backend.API.Services.GovernanceGraph;

public sealed record SyncReport(DateTime At, long DurationMs, int Products, int Graphs, int Changed, int Removed, int Triples, int Inferred, List<string> Skipped);

/// <summary>What this process has put into the sidecar (memory only: a restart rebuilds).</summary>
public sealed class GovernanceGraphState
{
    public sealed record Entry(long Product, GovArtifact? Artifact, string Hash, int Triples, bool Certified);
    public ConcurrentDictionary<long, ConcurrentDictionary<string, Entry>> Companies { get; } = new();
    public ConcurrentDictionary<long, SyncReport> Reports { get; } = new();
    public SemaphoreSlim Gate { get; } = new(1, 1);
}

public sealed class GovernanceGraphService
{
    private readonly AppDbContext _db;
    private readonly ArangoGraphService _arango;
    private readonly IOntologySparqlService _ontology;
    private readonly IResourceAccessEvaluator _access;
    private readonly WorkIqService _files;
    private readonly IGraphStore _store;
    private readonly GovernanceGraphState _state;
    private readonly ILogger<GovernanceGraphService> _log;

    public GovernanceGraphService(AppDbContext db, ArangoGraphService arango, IOntologySparqlService ontology, IResourceAccessEvaluator access,
        WorkIqService files, IGraphStore store, GovernanceGraphState state, ILogger<GovernanceGraphService> log)
    { _db = db; _arango = arango; _ontology = ontology; _access = access; _files = files; _store = store; _state = state; _log = log; }

    public Task<bool> IsUpAsync(CancellationToken ct) => _store.IsUpAsync(ct);
    public SyncReport? LastSync(long companyId) => _state.Reports.GetValueOrDefault(companyId);

    // ------------------------------------------------------------------ snapshot

    private sealed record TableRef(string Id, string Name);

    private async Task<List<TableRef>> TableRefsAsync(string repositoryId) => await _arango.QueryAsync<TableRef>(@"
        FOR id IN [CONCAT('Table/', @k), CONCAT('Schema/', @k), CONCAT('Database/', @k)]
          LET v = DOCUMENT(id) FILTER v != null LIMIT 1
          LET tables = IS_SAME_COLLECTION('Table', v) ? [v]
            : IS_SAME_COLLECTION('Schema', v) ? (FOR t IN 1..1 OUTBOUND v._id HasTable RETURN t)
            : (FOR s IN 1..1 OUTBOUND v._id HasSchema FOR t IN 1..1 OUTBOUND s._id HasTable RETURN t)
          FOR t IN tables
            FILTER t.removedAt == null && t.RemovedAt == null
            RETURN { Id: t._key, Name: NOT_NULL(t.friendlyName, t.name, t.Name) }",
        new Dictionary<string, object> { { "k", repositoryId } });

    private static readonly Regex GlossaryTerm = new(@"^\s*(?:[-*]\s*)?\*\*(?<term>[^*\n]{2,80})\*\*\s*[:\-–]\s*(?<definition>.{3,500})$", RegexOptions.Multiline | RegexOptions.Compiled);

    private async Task<GovTable> TableAsync(TableRef t)
    {
        var columns = await _arango.GetColumnsForTable("Table/" + t.Id);
        return new GovTable(t.Id, t.Name, columns.Select(c => new GovColumn(c.Key, c.Name, c.PersonalData == true,
            c.Classification?.AttributeLabel, c.Description,
            c.Stewardship?.DescriptionBy == "person" ? c.Stewardship.DescriptionAt : null)).ToList());
    }

    /// <summary>Every product of the company as metadata, with what could not be read in <paramref name="skipped"/>.</summary>
    public async Task<List<GovProduct>> SnapshotAsync(long companyId, List<string> skipped, CancellationToken ct, long? only = null)
    {
        var products = await _db.Products.AsNoTracking().Include(p => p.Owner).Where(p => p.CompanyId == companyId).ToListAsync(ct);
        var byId = products.ToDictionary(p => p.Id);
        var boards = (await _arango.GetBoardsAsync(companyId)).Where(b => b.Key != null).ToList();
        var links = await _db.AssetLinks.AsNoTracking().Where(x => x.CompanyId == companyId && x.TargetKind == "workiq_file").ToListAsync(ct);
        var fileIds = links.Select(l => Guid.TryParse(l.TargetId, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToList();
        var files = await _db.WorkIqFiles.AsNoTracking().Where(f => fileIds.Contains(f.Id) && f.CompanyId == companyId && f.TrashedAt == null
            && (f.Kind == "document" || f.Kind == "spreadsheet")).ToListAsync(ct);
        var tableCache = new Dictionary<string, GovTable>();
        var result = new List<GovProduct>();
        foreach (var p in products.Where(p => only == null || p.Id == only))
        {
            var tables = new List<GovTable>();
            try
            {
                var repositories = (p.Assets?.Count > 0 ? p.Assets.Select(a => byId.GetValueOrDefault(a)?.RepositoryId) : new[] { p.RepositoryId })
                    .Where(r => !string.IsNullOrWhiteSpace(r)).Distinct();
                foreach (var repository in repositories)
                    foreach (var t in await TableRefsAsync(repository!))
                    {
                        if (tables.Any(x => x.Id == t.Id)) continue;
                        if (!tableCache.TryGetValue(t.Id, out var table)) tableCache[t.Id] = table = await TableAsync(t);
                        tables.Add(table);
                    }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Governance graph: tables of product {Product} could not be read", p.Id);
                skipped.Add($"product:{p.Id}: tables could not be read");
            }

            var kpis = new List<GovKpi>();
            if (tables.Count > 0)
            {
                try
                {
                    foreach (var k in await _arango.GetKpisForTablesAsync(tables.Select(t => t.Id)))
                    {
                        var changed = k.CertifiedAt != null && k.LastUpdatedAt > k.CertifiedAt.Value.AddSeconds(5) ? k.LastUpdatedAt : (DateTime?)null;
                        kpis.Add(new GovKpi(k.Key, k.Title, k.Description, k.TableId.Split('/').Last(), k.UsedColumns ?? new(), k.Certified, k.CertifiedAt, changed, k.CertifiedBy));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning(ex, "Governance graph: KPIs of product {Product} could not be read", p.Id);
                    skipped.Add($"product:{p.Id}: KPIs could not be read");
                }
            }

            var artifacts = boards.Where(b => (b.Sources ?? new()).Any(s => WorkIq.AssetLinksService.SourceProductId(s) == p.Id))
                .Select(b => new GovArtifact("dashboard", b.Key!, b.Name, $"/bi/{b.Key}")).ToList();
            foreach (var f in files)
            {
                var mine = links.Where(l => l.TargetId == f.Id.ToString()).ToList();
                if (mine.Any(l => l.SourceKind == "product" && l.SourceId == p.Id.ToString()))
                    artifacts.Add(new GovArtifact("report", f.Id.ToString(), f.Name, $"/workiq/file/{f.Id}"));
                else if (mine.FirstOrDefault(l => l.SourceKind == "table" && tables.Any(t => t.Id == l.SourceId.Split('/').Last())) is { } table)
                    artifacts.Add(new GovArtifact("report", f.Id.ToString(), f.Name, $"/workiq/file/{f.Id}", table.SourceId.Split('/').Last()));
            }

            var terms = GlossaryTerm.Matches(p.Glossary ?? "").Select(m => (m.Groups["term"].Value.Trim(), m.Groups["definition"].Value.Trim())).ToList();
            result.Add(new GovProduct(companyId, p.Id, p.Name, p.Owner?.Name, p.Sensitivity, p.Audience, tables, kpis, artifacts, terms));
        }
        return result;
    }

    // ------------------------------------------------------------------ sync

    private static string Hash(IGraph g)
    {
        using var writer = new System.IO.StringWriter();
        new NTriplesWriter().Save(g, writer);
        var lines = writer.ToString().Split('\n').OrderBy(l => l, StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    /// <summary>The graphs one product becomes: stated, inferred, and whether it holds a certified ontology.</summary>
    private async Task<List<(string Graph, IGraph Content, GovArtifact? Artifact, bool Certified, int Inferred)>> BuildAsync(GovProduct p, List<string> skipped)
    {
        var stated = Gov.Stated(p);
        var main = Gov.ProductGraph(p.CompanyId, p.Id);
        var certified = false;
        var content = new VDS.RDF.Graph();
        Gov.Assert(content, stated[main]);
        var ontology = await _arango.GetOntologyByProductIdAsync(p.Id.ToString());
        if (ontology?.Certification?.Status == "certified")
        {
            try
            {
                content.Merge(await _ontology.LoadGraphAsync(p.Id.ToString()));
                certified = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Governance graph: ontology of product {Product} skipped", p.Id);
                skipped.Add($"product:{p.Id}: certified ontology could not be converted to RDF");
            }
        }

        // the ontology's subclass hierarchy is reasoned with the product's own facts
        var facts = stated[main].ToList();
        foreach (var t in content.Triples)
            if (t.Subject is IUriNode s && t.Predicate is IUriNode { } pr && t.Object is IUriNode o
                && (pr.Uri.AbsoluteUri == Gov.SubClassOf || pr.Uri.AbsoluteUri == Gov.Type))
                facts.Add(new Fact(s.Uri.AbsoluteUri, pr.Uri.AbsoluteUri, new INodeValue(o.Uri.AbsoluteUri, true)));

        var result = new List<(string, IGraph, GovArtifact?, bool, int)>();
        void Inferred(string graph, List<Inference> made, GovArtifact? artifact)
        {
            if (made.Count == 0) return;
            var g = new VDS.RDF.Graph();
            Gov.AssertInferred(g, made);
            result.Add((graph + Gov.InferredSuffix, g, artifact, certified, made.Count));
        }
        result.Add((main, content, null, certified, 0));
        Inferred(main, Gov.Infer(facts), null);
        foreach (var a in p.Artifacts)
        {
            var graph = Gov.ArtifactGraph(p.CompanyId, p.Id, a);
            var g = new VDS.RDF.Graph();
            Gov.Assert(g, stated[graph]);
            result.Add((graph, g, a, certified, 0));
            Inferred(graph, Gov.Infer(stated[graph], facts), a);
        }
        return result;
    }

    /// <summary>Writes only the graphs whose content changed (all of them after a restart or when forced).</summary>
    public async Task<SyncReport> SyncAsync(long companyId, bool force, CancellationToken ct, long? only = null)
    {
        await _state.Gate.WaitAsync(ct);
        try
        {
            var clock = Stopwatch.StartNew();
            var skipped = new List<string>();
            var known = _state.Companies.GetOrAdd(companyId, _ => new());
            var first = !_state.Reports.ContainsKey(companyId); // no full sync yet in this process
            var snapshot = await SnapshotAsync(companyId, skipped, ct, only);
            var seen = new HashSet<string>();
            int changed = 0, removed = 0, triples = 0, inferred = 0;
            foreach (var product in snapshot)
                foreach (var (graph, content, artifact, certified, made) in await BuildAsync(product, skipped))
                {
                    seen.Add(graph);
                    triples += content.Triples.Count;
                    inferred += made;
                    var hash = Hash(content);
                    if (!force && known.TryGetValue(graph, out var was) && was.Hash == hash && was.Certified == certified) continue;
                    await _store.PutGraphAsync(graph, content, ct);
                    known[graph] = new(product.Id, artifact, hash, content.Triples.Count, certified);
                    changed++;
                }
            // deleted items go, with the facts inferred from them (also what an earlier run left in the store)
            var stale = known.Where(k => !seen.Contains(k.Key) && (only == null || k.Value.Product == only)).Select(k => k.Key).ToList();
            if (first && only == null)
                stale = stale.Union((await _store.GraphsAsync(Gov.CompanyPrefix(companyId), ct)).Where(g => !seen.Contains(g))).ToList();
            foreach (var graph in stale)
            {
                await _store.DropGraphAsync(graph, ct);
                known.TryRemove(graph, out _);
                removed++;
            }
            var report = new SyncReport(DateTime.UtcNow, clock.ElapsedMilliseconds, snapshot.Count, seen.Count, changed, removed, triples, inferred, skipped);
            if (only == null) _state.Reports[companyId] = report;
            return report;
        }
        catch
        {
            // the store may hold part of this run: forget what was written so the next run writes it all again
            if (_state.Companies.TryGetValue(companyId, out var k)) k.Clear();
            _state.Reports.TryRemove(companyId, out _);
            throw;
        }
        finally { _state.Gate.Release(); }
    }

    // ------------------------------------------------------------------ access

    /// <summary>
    /// The graphs this person may read: those of products they may open, and of a dashboard or report only when they
    /// may open it too. Everything else is left out of the query's dataset, so it can't be named or counted.
    /// </summary>
    public async Task<List<string>> AllowedGraphsAsync(long companyId, long userId, ClaimsPrincipal user, CancellationToken ct)
    {
        if (!_state.Companies.TryGetValue(companyId, out var known)) return new();
        var entries = known.ToArray();
        var none = new Dictionary<string, IReadOnlyDictionary<string, bool>>();
        async Task<HashSet<string>> May(string kind, List<string> ids, string key)
        {
            var found = ids.Count == 0 ? none : await _access.EvaluatePermissionsForManyAsync(kind, ids, new[] { key }, user, ct);
            return ids.Where(i => found.TryGetValue(i, out var f) && f.GetValueOrDefault(key)).ToHashSet();
        }
        var products = await May(ResourceGrantKinds.Product, entries.Select(e => e.Value.Product.ToString()).Distinct().ToList(), "productDetailsRead");
        var boards = await May(ResourceGrantKinds.BiBoard, entries.Where(e => e.Value.Artifact?.Kind == "dashboard").Select(e => e.Value.Artifact!.Id).Distinct().ToList(), "biBoardDetailsRead");
        var files = new HashSet<string>();
        var fileIds = entries.Where(e => e.Value.Artifact?.Kind == "report").Select(e => Guid.Parse(e.Value.Artifact!.Id)).Distinct().ToList();
        if (fileIds.Count > 0 && JwtScopeClaims.HasScope(user, "workiq", "workiqAccess"))
            files = (await _files.VisibleAsync(companyId, userId, fileIds, ct)).Select(g => g.ToString()).ToHashSet();
        return entries.Where(e => products.Contains(e.Value.Product.ToString()) && e.Value.Artifact switch
        {
            null => true,
            { Kind: "dashboard" } a => boards.Contains(a.Id),
            { } a => files.Contains(a.Id),
        }).Select(e => e.Key).ToList();
    }

    // ------------------------------------------------------------------ questions and endpoints

    /// <summary>Null when the question isn't a governance one; an "unavailable" answer (never a partial list) when the graph is down.</summary>
    public async Task<GovernanceAnswer?> TryAnswerAsync(string question, long companyId, long userId, ClaimsPrincipal user, CancellationToken ct)
    {
        if (GovernanceAnswers.Recognise(question) is not { } asked) return null;
        try
        {
            var report = LastSync(companyId);
            if (report == null || !await _store.IsUpAsync(ct)) return Unavailable();
            var graphs = await AllowedGraphsAsync(companyId, userId, user, ct);
            var answer = await GovernanceAnswers.AnswerAsync(_store, asked.Kind, asked.Column, graphs, ct);
            answer.SyncedAt = report.At;
            // only what was skipped in products this person may read is mentioned
            var mine = _state.Companies[companyId].Where(k => graphs.Contains(k.Key)).Select(k => $"product:{k.Value.Product}:").ToHashSet();
            answer.Skipped = report.Skipped.Where(s => mine.Any(s.StartsWith)).ToList();
            return answer;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Governance graph question failed");
            return Unavailable();
        }
        static GovernanceAnswer Unavailable() => new() { Kind = "unavailable", Headline = GovernanceAnswers.Unavailable };
    }

    /// <summary>The sidecar's results for one product's SPARQL, or null when memory should answer instead.</summary>
    public async Task<VDS.RDF.Query.SparqlResultSet?> SparqlAsync(long companyId, long userId, long productId, string query, ClaimsPrincipal user, CancellationToken ct)
    {
        var main = Gov.ProductGraph(companyId, productId);
        // without a certified ontology in the graph, memory answers (it serves drafts too, as before)
        if (!_state.Companies.TryGetValue(companyId, out var known) || !known.TryGetValue(main, out var entry) || !entry.Certified
            || !await _store.IsUpAsync(ct)) return null;
        var graphs = await AllowedGraphsAsync(companyId, userId, user, ct);
        var own = graphs.Where(g => g == main || g.StartsWith(main + "/", StringComparison.Ordinal)).ToList();
        return await _store.SelectAsync(query, own, graphs, ct);
    }

    /// <summary>The rule engine's inferences for one product, from current metadata; null when the sidecar is down.</summary>
    public async Task<List<Inference>?> ReasonAsync(long companyId, long userId, long productId, ClaimsPrincipal user, CancellationToken ct)
    {
        if (!await _store.IsUpAsync(ct)) return null;
        await SyncAsync(companyId, false, ct, productId);
        var graphs = await AllowedGraphsAsync(companyId, userId, user, ct);
        var product = (await SnapshotAsync(companyId, new(), ct, productId)).FirstOrDefault();
        if (product == null) return null;
        var built = await BuildAsync(product, new());
        return built.Where(b => b.Graph.EndsWith(Gov.InferredSuffix) && graphs.Contains(b.Graph))
            .SelectMany(b => Read(b.Content)).ToList();

        static IEnumerable<Inference> Read(IGraph g)
        {
            var rule = g.CreateUriNode(UriFactory.Create(Gov.Ns + "rule"));
            foreach (var t in g.GetTriplesWithPredicate(rule).ToList())
            {
                string One(string p) => g.GetTriplesWithSubjectPredicate(t.Subject, g.CreateUriNode(UriFactory.Create(p))).First().Object.ToString();
                var because = g.GetTriplesWithSubjectPredicate(t.Subject, g.CreateUriNode(UriFactory.Create(Gov.Ns + "because"))).Select(x => x.Object.ToString()).ToList();
                yield return new Inference(new Fact(One(Gov.Rdf + "subject"), One(Gov.Rdf + "predicate"), new INodeValue(One(Gov.Rdf + "object"), true)),
                    t.Object.ToString(), because);
            }
        }
    }
}

/// <summary>Keeps the sidecar in step: a full build when it first answers, then only what changed.</summary>
public sealed class GovernanceGraphSync : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly GovernanceGraphState _state;
    private readonly ILogger<GovernanceGraphSync> _log;
    public GovernanceGraphSync(IServiceScopeFactory scopes, GovernanceGraphState state, ILogger<GovernanceGraphSync> log) { _scopes = scopes; _state = state; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("VALUEPULSE_GRAPH_SYNC_SECONDS"), out var s) && s >= 5 ? s : 20;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var graph = scope.ServiceProvider.GetRequiredService<GovernanceGraphService>();
                if (await graph.IsUpAsync(stoppingToken))
                {
                    var companies = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Products.Select(p => p.CompanyId).Distinct().ToListAsync(stoppingToken);
                    foreach (var company in companies)
                        await graph.SyncAsync(company, false, stoppingToken);
                }
                else
                {
                    // a sidecar that comes back may be empty: rebuild from scratch
                    _state.Companies.Clear();
                    _state.Reports.Clear();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Governance graph sync failed; it is retried");
            }
            await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken);
        }
    }
}

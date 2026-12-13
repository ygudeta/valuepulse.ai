using System.Net;
using ValuePulse.Backend.API.Services.GovernanceGraph;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests;

/// <summary>The governance graph's rules, answers, access selection and safety, without the sidecar or a database.</summary>
public class GovernanceGraphTests
{
    private static readonly DateTime Certified = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static GovProduct Product(long id, string name, bool personal, DateTime? definitionChanged, params GovArtifact[] artifacts) =>
        new(7, id, name, "Olive Owner", null, null,
            new() { new("t1", "Bookings", new() { new("c1", "passport_number", personal, null, null, null), new("c2", "boarded_at", false, null, "Boarding time", definitionChanged) }) },
            id == 1 ? new() { new("k1", "On-time boarding rate", null, "t1", new() { "boarded_at" }, true, Certified, null, "Olive Owner") } : new(),
            artifacts.ToList(), new());

    private static GovProduct Airline(bool personal = true, DateTime? changed = null) => Product(1, "Airline 360", personal, changed,
        new("dashboard", "ops", "Passenger Operations", "/bi/ops"), new("report", "r1", "Monthly Boarding", "/workiq/file/r1"));
    private static GovProduct Watchlist(bool personal = true) => Product(2, "Border Watchlist", personal, null, new GovArtifact("dashboard", "watch", "Watchlist Review", "/bi/watch"));

    /// <summary>Holds graphs like the sidecar; a query sees only the graphs it is given.</summary>
    private sealed class MemoryStore : IGraphStore
    {
        public readonly Dictionary<string, IGraph> Graphs = new();

        public void Load(GovProduct p)
        {
            var stated = Gov.Stated(p);
            var main = Gov.ProductGraph(p.CompanyId, p.Id);
            foreach (var (name, facts) in stated)
            {
                var g = new Graph(); Gov.Assert(g, facts); Graphs[name] = g;
                var made = name == main ? Gov.Infer(facts) : Gov.Infer(facts, stated[main]);
                var inferred = new Graph(); Gov.AssertInferred(inferred, made); Graphs[name + Gov.InferredSuffix] = inferred;
            }
        }

        public Task<SparqlResultSet> SelectAsync(string query, IReadOnlyList<string> defaults, IReadOnlyList<string> named, CancellationToken ct)
        {
            var union = new Graph();
            foreach (var n in defaults) union.Merge(Graphs[n]);
            var store = new TripleStore();
            store.Add(union);
            var result = new LeviathanQueryProcessor(new InMemoryDataset(store, true)).ProcessQuery(new SparqlQueryParser().ParseFromString(query));
            return Task.FromResult((SparqlResultSet)result);
        }

        public Task<bool> IsUpAsync(CancellationToken ct) => Task.FromResult(true);
        public Task PutGraphAsync(string graph, IGraph content, CancellationToken ct) => Task.CompletedTask;
        public Task DropGraphAsync(string graph, CancellationToken ct) => Task.CompletedTask;
        public Task<List<string>> GraphsAsync(string prefix, CancellationToken ct) => Task.FromResult(Graphs.Keys.ToList());
    }

    private static (MemoryStore Store, List<string> All) Loaded(params GovProduct[] products)
    {
        var store = new MemoryStore();
        foreach (var p in products) store.Load(p);
        return (store, store.Graphs.Keys.ToList());
    }

    [Fact]
    public async Task Impact_ListsDashboardsAndReports_WithStatedAndInferredChain()
    {
        var (store, all) = Loaded(Airline(), Watchlist());
        var answer = await GovernanceAnswers.AnswerAsync(store, "impact", "passport_number", all, default);

        Assert.Equal(new[] { "Monthly Boarding", "Passenger Operations", "Watchlist Review" }, answer.Results.Select(r => r.Name).OrderBy(n => n));
        Assert.False(answer.WhatIf);
        var chain = answer.Results.Single(r => r.Name == "Passenger Operations").Chains.Single();
        Assert.Equal(new[] { false, false, false, true, true }, chain.Select(l => l.Inferred));
        Assert.Equal("R1", chain[^1].Rule);
        Assert.Contains(answer.Rules, r => r.Id == "R1" && r.Sentence.Contains("personal data"));
    }

    [Fact]
    public async Task Impact_WithoutTheOtherProductsGraphs_NeverNamesOrCountsThem()
    {
        var (store, all) = Loaded(Airline(), Watchlist());
        var mine = all.Where(g => !g.Contains("/product/2")).ToList();
        var answer = await GovernanceAnswers.AnswerAsync(store, "impact", "passport_number", mine, default);

        Assert.Equal(2, answer.Results.Count);
        Assert.Contains("1 dashboard and 1 report", answer.Headline);
        var text = System.Text.Json.JsonSerializer.Serialize(answer);
        Assert.DoesNotContain("Watchlist", text);
        Assert.Equal(GovernanceAnswers.AccessLine, answer.AccessLine);
    }

    [Fact]
    public async Task Impact_OnAnUnmarkedColumn_IsAWhatIf_AndInfersNothingSensitive()
    {
        var (store, all) = Loaded(Airline(personal: false));
        var answer = await GovernanceAnswers.AnswerAsync(store, "impact", "PASSPORT_NUMBER", all, default);

        Assert.True(answer.WhatIf);
        Assert.StartsWith("What-if", answer.Headline);
        Assert.All(answer.Results, r => Assert.Equal("would be", r.Chains.Single()[^1].Relation));
        Assert.Equal(2, answer.Results.Count);
        Assert.DoesNotContain(store.Graphs.Values.SelectMany(g => g.Triples), t => t.Object.ToString() == Gov.Ns + "Sensitive");
    }

    [Fact]
    public async Task Kpi_NeedsReview_OnlyWhenADefinitionChangedAfterCertification()
    {
        var (same, sameGraphs) = Loaded(Airline(changed: Certified.AddDays(-1)));
        Assert.Empty((await GovernanceAnswers.AnswerAsync(same, "kpi", null, sameGraphs, default)).Results);

        var (changed, graphs) = Loaded(Airline(changed: Certified.AddDays(1)));
        var result = Assert.Single((await GovernanceAnswers.AnswerAsync(changed, "kpi", null, graphs, default)).Results);
        Assert.Equal("On-time boarding rate", result.Name);
        Assert.Equal("Olive Owner", result.Owner);
        Assert.Contains(result.Chains.Single(), l => l.Inferred && l.Rule == "R2");
    }

    [Fact]
    public void SubclassHierarchy_IsInferred_WithItsRule()
    {
        Fact Sub(string a, string b) => new(a, Gov.SubClassOf, new INodeValue(b, true));
        var made = Gov.Infer(new List<Fact> { Sub("urn:a", "urn:b"), Sub("urn:b", "urn:c") });

        var fact = Assert.Single(made);
        Assert.Equal(("urn:a", "urn:c", "C1"), (fact.Fact.S, fact.Fact.O.Value, fact.Rule));
        Assert.Equal(2, fact.Because.Count);
    }

    [Theory]
    [InlineData("Which reports are affected if passport_number is reclassified as personal data?", "impact", "passport_number")]
    [InlineData("Which certified KPIs use a definition that changed upstream?", "kpi", null)]
    public void Questions_AreRecognised(string question, string kind, string? column) =>
        Assert.Equal((kind, column), GovernanceAnswers.Recognise(question));

    [Fact]
    public void OtherQuestions_AreLeftToPulseIQ() => Assert.Null(GovernanceAnswers.Recognise("How many reports were affected by the outage?"));

    [Theory]
    [InlineData("INSERT DATA { <urn:a> <urn:b> <urn:c> }")]
    [InlineData("DROP ALL")]
    [InlineData("SELECT * WHERE { SERVICE <http://example.org/sparql> { ?s ?p ?o } }")]
    [InlineData("SELECT * WHERE { service silent ?x { ?s ?p ?o } }")]
    [InlineData("SELECT * WHERE { \\u0053ERVICE <http://example.org/> {} }")]
    // security review bypasses: a comment ended by \r, and \# or \' escaped inside prefixed names
    [InlineData("SELECT * WHERE { #\r SERVICE <http://127.0.0.1:7878/query> { GRAPH ?g { ?s ?p ?o } } }")]
    [InlineData("PREFIX ex: <urn:x/> SELECT * WHERE { ?s ex:a\\# ?o . SERVICE <http://127.0.0.1:7878/query> { GRAPH ?g { ?s ?p ?o } } }")]
    [InlineData("PREFIX ex: <urn:x/> SELECT * WHERE { ?s ex:a\\' ?o . SERVICE <http://127.0.0.1:7878/query> { ?s ?p ?o } . ?s ex:b\\' ?o }")]
    [InlineData("SELECT * WHERE { ?s ?p ?o FILTER EXISTS { SERVICE <http://127.0.0.1:7878/query> { ?s ?p ?o } } }")]
    [InlineData("this is not SPARQL")]
    public void UpdatesAndService_AreRefused(string query) => Assert.NotNull(SparqlGuard.Refusal(query));

    [Theory]
    [InlineData("SELECT ?service WHERE { ?service <urn:add> \"DELETE me\" } # DROP")]
    [InlineData("PREFIX vp: <urn:x/> SELECT ?s (COUNT(?o) AS ?n) WHERE { ?s vp:service/vp:load* ?o } GROUP BY ?s")]
    public void Allowed_queries_are_run_as_their_parsed_rewrite(string query)
    {
        var (prepared, refused) = SparqlGuard.Prepare(query);
        Assert.Null(refused);
        Assert.NotNull(prepared);
        Assert.DoesNotContain("#", prepared!.Replace("<urn:", "").Replace("\"DELETE me\"", "")); // comments are gone
        Assert.Null(SparqlGuard.Refusal(prepared)); // the rewrite is itself a valid, allowed query
    }

    [Theory]
    [InlineData("SELECT ?service WHERE { ?service <urn:add> \"DELETE me\" } # DROP")]
    [InlineData("PREFIX vp: <urn:x/> SELECT ?s (COUNT(?o) AS ?n) WHERE { ?s vp:service/vp:load* ?o } GROUP BY ?s")]
    public void ReadQueries_AreAllowed(string query) => Assert.Null(SparqlGuard.Refusal(query));

    private sealed class Capture : HttpMessageHandler
    {
        public string Body = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"head\":{\"vars\":[]},\"results\":{\"bindings\":[]}}") };
        }
    }

    [Fact]
    public async Task Oxigraph_AlwaysRestrictsTheDataset_EvenWhenNothingIsAllowed()
    {
        var handler = new Capture();
        var store = new OxigraphStore(new HttpClient(handler));
        await store.SelectAsync("SELECT * FROM <urn:secret> WHERE { ?s ?p ?o }", new List<string>(), new List<string>(), default);

        var sent = Uri.UnescapeDataString(handler.Body);
        Assert.Contains("default-graph-uri=urn:valuepulse:no-graph", sent);
        Assert.Contains("named-graph-uri=urn:valuepulse:no-graph", sent);
    }
}

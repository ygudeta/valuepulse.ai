using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Writing;

namespace ValuePulse.Backend.API.Services.GovernanceGraph;

/// <summary>The graph sidecar, as the SPARQL 1.1 protocol and graph store protocol see it.</summary>
public interface IGraphStore
{
    Task<bool> IsUpAsync(CancellationToken ct);
    Task PutGraphAsync(string graph, IGraph content, CancellationToken ct);
    Task DropGraphAsync(string graph, CancellationToken ct);
    Task<List<string>> GraphsAsync(string prefix, CancellationToken ct);
    /// <summary>Runs a read-only query over exactly these graphs (the protocol dataset overrides the query's FROM).</summary>
    Task<SparqlResultSet> SelectAsync(string query, IReadOnlyList<string> defaultGraphs, IReadOnlyList<string> namedGraphs, CancellationToken ct);
}

/// <summary>Oxigraph over HTTP on localhost. Not installed or not running: IsUpAsync is false and nothing else changes.</summary>
public sealed class OxigraphStore : IGraphStore
{
    public const string DefaultUrl = "http://127.0.0.1:7878";
    /// <summary>Matches no graph: an empty selection must never fall back to the whole store.</summary>
    private const string NoGraph = "urn:valuepulse:no-graph";
    private readonly HttpClient _http;

    public OxigraphStore(HttpClient http)
    {
        var url = Environment.GetEnvironmentVariable("VALUEPULSE_GRAPH_URL");
        http.BaseAddress = new Uri(string.IsNullOrWhiteSpace(url) ? DefaultUrl : url);
        http.Timeout = TimeSpan.FromSeconds(20);
        _http = http;
    }

    public async Task<bool> IsUpAsync(CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(2));
            using var res = await _http.GetAsync("/query?query=ASK%7B%7D", limit.Token);
            return res.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return false;
        }
    }

    public async Task PutGraphAsync(string graph, IGraph content, CancellationToken ct)
    {
        using var writer = new System.IO.StringWriter();
        new NTriplesWriter().Save(content, writer);
        using var body = new StringContent(writer.ToString(), Encoding.UTF8, "application/n-triples");
        using var res = await _http.PutAsync("/store?graph=" + Uri.EscapeDataString(graph), body, ct);
        res.EnsureSuccessStatusCode();
    }

    public async Task DropGraphAsync(string graph, CancellationToken ct)
    {
        using var res = await _http.DeleteAsync("/store?graph=" + Uri.EscapeDataString(graph), ct);
        if (res.StatusCode != System.Net.HttpStatusCode.NotFound) res.EnsureSuccessStatusCode();
    }

    public async Task<List<string>> GraphsAsync(string prefix, CancellationToken ct)
    {
        var rows = await SendAsync(new List<KeyValuePair<string, string>>
        {
            new("query", $"SELECT DISTINCT ?g WHERE {{ GRAPH ?g {{ ?s ?p ?o }} FILTER(STRSTARTS(STR(?g), \"{prefix}\")) }}"),
        }, ct);
        return rows.Select(r => ((IUriNode)r["g"]).Uri.AbsoluteUri).ToList();
    }

    public Task<SparqlResultSet> SelectAsync(string query, IReadOnlyList<string> defaultGraphs, IReadOnlyList<string> namedGraphs, CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>> { new("query", query) };
        form.AddRange((defaultGraphs.Count > 0 ? defaultGraphs : new[] { NoGraph }).Select(g => new KeyValuePair<string, string>("default-graph-uri", g)));
        form.AddRange((namedGraphs.Count > 0 ? namedGraphs : new[] { NoGraph }).Select(g => new KeyValuePair<string, string>("named-graph-uri", g)));
        return SendAsync(form, ct);
    }

    private async Task<SparqlResultSet> SendAsync(List<KeyValuePair<string, string>> form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/query") { Content = new FormUrlEncodedContent(form) };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/sparql-results+json"));
        using var res = await _http.SendAsync(request, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new ArgumentException("The query could not be run: " + text);
        var results = new SparqlResultSet();
        new SparqlJsonParser().Load(results, new System.IO.StringReader(text));
        return results;
    }
}

/// <summary>What a caller's SPARQL may do, the same whether the sidecar or memory runs it: read only, no SERVICE.</summary>
public static class SparqlGuard
{
    public const int RowLimit = 5000;
    // strings, IRIs and comments are blanked first, so a keyword inside them is not a keyword
    private static readonly Regex Quoted = new("\"\"\"[\\s\\S]*?\"\"\"|'''[\\s\\S]*?'''|\"(\\\\.|[^\"\\\\\\n])*\"|'(\\\\.|[^'\\\\\\n])*'|<[^<>\"{}|^`\\\\\\s]*>|#[^\\n]*", RegexOptions.Compiled);
    private static readonly Regex Service = new(@"(?<![\w?$:\-])SERVICE(?![\w:\-])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Update = new(@"(?<![\w?$:\-])(INSERT|DELETE|LOAD|CLEAR|CREATE|DROP|COPY|MOVE|ADD)(?![\w:\-])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Null when allowed, else why not.</summary>
    public static string? Refusal(string query) => Prepare(query).Refusal;

    /// <summary>
    /// The query to run, or why it is refused. A text scan alone can be fooled (a comment ended by \r, an escaped \# or \'
    /// in a prefixed name), so the query is parsed with a real SPARQL parser, re-written from the parsed form, and the
    /// re-written text is tokenised and checked again. Only that re-written text is ever run, so the engine executes
    /// exactly what was checked.
    /// </summary>
    public static (string? Query, string? Refusal) Prepare(string query)
    {
        // \u escapes are decoded before SPARQL is tokenised, so they could spell a refused keyword
        if (query.Contains("\\u", StringComparison.OrdinalIgnoreCase)) return (null, "Unicode escapes are not allowed in queries here.");
        var bare = Quoted.Replace(query, " ");
        if (Update.IsMatch(bare)) return (null, "Only read queries are allowed: SPARQL Update is refused.");
        if (Service.IsMatch(bare)) return (null, ServiceRefused);
        string canonical;
        try { canonical = new SparqlQueryParser(SparqlQuerySyntax.Sparql_1_1).ParseFromString(query).ToString(); }
        catch (Exception e) when (e is RdfParseException or RdfQueryException or NotSupportedException)
        {
            return (null, "The query could not be read as a SPARQL query: " + e.Message);
        }
        if (HasServiceToken(canonical)) return (null, ServiceRefused);
        return (canonical, null);
    }

    private const string ServiceRefused = "SERVICE is refused: queries can't call other endpoints.";

    private static bool HasServiceToken(string sparql)
    {
        using var reader = new System.IO.StringReader(sparql);
        var tokens = new VDS.RDF.Parsing.Tokens.SparqlTokeniser(reader, SparqlQuerySyntax.Sparql_1_1);
        for (var t = tokens.GetNextToken(); t.TokenType != VDS.RDF.Parsing.Tokens.Token.EOF; t = tokens.GetNextToken())
            if (t.TokenType == VDS.RDF.Parsing.Tokens.Token.SERVICE) return true;
        return false;
    }
}

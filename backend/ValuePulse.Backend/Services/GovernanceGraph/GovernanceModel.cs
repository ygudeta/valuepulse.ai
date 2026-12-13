using System.Security.Cryptography;
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;

namespace ValuePulse.Backend.API.Services.GovernanceGraph;

// One product's governance metadata, the RDF it becomes, and the rules that infer over it. Metadata only: there is no
// field for row or sample values, so none can reach the graph. Each product is reasoned on its own, so an inferred
// fact never depends on a product its reader can't open.

public sealed record GovColumn(string Id, string Name, bool Personal, string? Classification, string? Definition, DateTime? DefinitionChangedAt);
public sealed record GovTable(string Id, string Name, List<GovColumn> Columns);
public sealed record GovKpi(string Id, string Title, string? Description, string TableId, List<string> UsedColumns, bool Certified,
    DateTime? CertifiedAt, DateTime? ChangedAt, string? Owner);
/// <summary>Kind: dashboard | report. TableId: set when a report's lineage is to one table rather than the product.</summary>
public sealed record GovArtifact(string Kind, string Id, string Name, string Url, string? TableId = null);
public sealed record GovProduct(long CompanyId, long Id, string Name, string? Owner, string? Sensitivity, string? Audience,
    List<GovTable> Tables, List<GovKpi> Kpis, List<GovArtifact> Artifacts, List<(string Term, string Definition)> Terms);

public sealed record Fact(string S, string P, INodeValue O);
/// <summary>An object: an IRI or a literal (with an optional datatype).</summary>
public readonly record struct INodeValue(string Value, bool IsIri, string? Datatype = null);
public sealed record Inference(Fact Fact, string Rule, List<string> Because);

public sealed record GovRule(string Id, string Sentence);

public static class Gov
{
    public const string Ns = "https://valuepulse.ai/ns/governance#";
    public const string Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    public const string Rdfs = "http://www.w3.org/2000/01/rdf-schema#";
    public const string Xsd = "http://www.w3.org/2001/XMLSchema#";
    public const string Type = Rdf + "type";
    public const string Label = Rdfs + "label";
    public const string SubClassOf = Rdfs + "subClassOf";

    public static readonly GovRule R1 = new("R1", "A report or dashboard that uses a column marked as personal data is sensitive.");
    public static readonly GovRule R2 = new("R2", "A certified KPI whose definition, or a term it rests on, changed after certification needs review.");
    public static readonly GovRule Chain = new("P1", "What uses a product uses the columns of that product's tables.");
    public static readonly GovRule SubClass = new("C1", "A subclass of a subclass is a subclass, and members of a class belong to its superclasses.");
    public static readonly IReadOnlyList<GovRule> Rules = new[] { R1, R2, Chain, SubClass };

    public static string CompanyPrefix(long company) => $"https://valuepulse.ai/graph/company/{company}/";
    public static string ProductGraph(long company, long product) => $"{CompanyPrefix(company)}product/{product}";
    public static string ArtifactGraph(long company, long product, GovArtifact a) => $"{ProductGraph(company, product)}/{a.Kind}/{Uri.EscapeDataString(a.Id)}";
    public const string InferredSuffix = "/inferred";

    public static string ProductIri(long id) => $"urn:valuepulse:product:{id}";
    public static string TableIri(string id) => "urn:valuepulse:table:" + Uri.EscapeDataString(id);
    public static string ColumnIri(string id) => "urn:valuepulse:column:" + Uri.EscapeDataString(id);
    public static string KpiIri(string id) => "urn:valuepulse:kpi:" + Uri.EscapeDataString(id);
    public static string ArtifactIri(GovArtifact a) => $"urn:valuepulse:{a.Kind}:{Uri.EscapeDataString(a.Id)}";

    private static INodeValue Iri(string v) => new(v, true);
    private static INodeValue Text(string v) => new(v, false);
    private static INodeValue Bool(bool v) => new(v ? "true" : "false", false, Xsd + "boolean");
    private static INodeValue Time(DateTime v) => new(v.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"), false, Xsd + "dateTime");

    /// <summary>The stated facts: graph IRI → facts. The product graph, plus one graph per dashboard and report.</summary>
    public static Dictionary<string, List<Fact>> Stated(GovProduct p)
    {
        var main = new List<Fact>();
        var product = ProductIri(p.Id);
        void Add(string s, string prop, INodeValue o) => main.Add(new Fact(s, prop, o));
        void Optional(string s, string prop, string? v) { if (!string.IsNullOrWhiteSpace(v)) Add(s, prop, Text(v)); }
        Add(product, Type, Iri(Ns + "DataProduct"));
        Add(product, Label, Text(p.Name));
        Optional(product, Ns + "owner", p.Owner);
        Optional(product, Ns + "sensitivityPolicy", p.Sensitivity);
        Optional(product, Ns + "audiencePolicy", p.Audience);
        foreach (var t in p.Tables)
        {
            var table = TableIri(t.Id);
            Add(product, Ns + "hasTable", Iri(table));
            Add(table, Type, Iri(Ns + "Table"));
            Add(table, Label, Text(t.Name));
            foreach (var c in t.Columns)
            {
                var col = ColumnIri(c.Id);
                Add(table, Ns + "hasColumn", Iri(col));
                Add(col, Type, Iri(Ns + "Column"));
                Add(col, Label, Text(c.Name));
                Add(col, Ns + "personalData", Bool(c.Personal));
                Optional(col, Ns + "classification", c.Classification);
                Optional(col, Ns + "definition", c.Definition);
                if (c.DefinitionChangedAt is { } at) Add(col, Ns + "definitionChangedAt", Time(at));
            }
        }
        foreach (var k in p.Kpis)
        {
            var kpi = KpiIri(k.Id);
            Add(kpi, Type, Iri(Ns + "Kpi"));
            Add(kpi, Label, Text(k.Title));
            Add(kpi, Ns + "onTable", Iri(TableIri(k.TableId)));
            Add(kpi, Ns + "certified", Bool(k.Certified));
            Optional(kpi, Ns + "definition", k.Description);
            Optional(kpi, Ns + "owner", k.Owner);
            if (k.CertifiedAt is { } certified) Add(kpi, Ns + "certifiedAt", Time(certified));
            if (k.ChangedAt is { } changed) Add(kpi, Ns + "definitionChangedAt", Time(changed));
            var columns = p.Tables.FirstOrDefault(t => t.Id == k.TableId)?.Columns ?? new();
            foreach (var c in columns.Where(c => k.UsedColumns.Contains(c.Name, StringComparer.OrdinalIgnoreCase)))
                Add(kpi, Ns + "restsOn", Iri(ColumnIri(c.Id)));
        }
        foreach (var (term, definition) in p.Terms)
        {
            var iri = $"urn:valuepulse:term:{p.Id}:{Uri.EscapeDataString(term)}";
            Add(iri, Type, Iri(Ns + "GlossaryTerm"));
            Add(iri, Label, Text(term));
            Add(iri, Ns + "definition", Text(definition));
            Add(product, Ns + "hasTerm", Iri(iri));
        }

        var graphs = new Dictionary<string, List<Fact>> { [ProductGraph(p.CompanyId, p.Id)] = main };
        foreach (var a in p.Artifacts)
        {
            var iri = ArtifactIri(a);
            var facts = new List<Fact>
            {
                new(iri, Type, Iri(Ns + (a.Kind == "dashboard" ? "Dashboard" : "Report"))),
                new(iri, Label, Text(a.Name)),
                new(iri, Ns + "url", Text(a.Url)),
                new(iri, Ns + "usesProduct", Iri(product)),
            };
            if (a.TableId != null) facts.Add(new(iri, Ns + "usesTable", Iri(TableIri(a.TableId))));
            graphs[ArtifactGraph(p.CompanyId, p.Id, a)] = facts;
        }
        return graphs;
    }

    private static string Short(string iri) => iri.StartsWith(Ns) ? "gov:" + iri[Ns.Length..] : iri;
    public static string Describe(Fact f) => $"{Short(f.S)} {Short(f.P)} {(f.O.IsIri ? Short(f.O.Value) : f.O.Value)}";

    /// <summary>Forward chaining over one graph's facts (with the product's own facts as context for an artifact's graph).</summary>
    public static List<Inference> Infer(IReadOnlyList<Fact> own, IReadOnlyList<Fact>? context = null)
    {
        var all = (context ?? Array.Empty<Fact>()).Concat(own).ToList();
        var known = all.ToHashSet();
        var mine = own.Select(f => f.S).ToHashSet();
        var made = new List<Inference>();
        bool grew;
        do
        {
            grew = false;
            var bySubject = all.ToLookup(f => (f.S, f.P));
            var next = new List<Inference>();
            void Derive(string s, string p, string o, GovRule rule, params Fact[] because)
            {
                var fact = new Fact(s, p, Iri(o));
                if (mine.Contains(s) && known.Add(fact)) next.Add(new Inference(fact, rule.Id, because.Select(Describe).ToList()));
            }
            foreach (var f in all)
            {
                // C1: subclass hierarchies
                if (f.P == SubClassOf)
                    foreach (var up in bySubject[(f.O.Value, SubClassOf)]) Derive(f.S, SubClassOf, up.O.Value, SubClass, f, up);
                if (f.P == Type)
                    foreach (var up in bySubject[(f.O.Value, SubClassOf)]) Derive(f.S, Type, up.O.Value, SubClass, f, up);
                // P1: artifact → product → table → column
                if (f.P == Ns + "usesProduct")
                {
                    var narrow = bySubject[(f.S, Ns + "usesTable")].Select(x => x.O.Value).ToHashSet();
                    foreach (var t in bySubject[(f.O.Value, Ns + "hasTable")].Where(t => narrow.Count == 0 || narrow.Contains(t.O.Value)))
                        foreach (var c in bySubject[(t.O.Value, Ns + "hasColumn")])
                            Derive(f.S, Ns + "usesColumn", c.O.Value, Chain, f, t, c);
                }
                // R1
                if (f.P == Ns + "usesColumn")
                    foreach (var personal in bySubject[(f.O.Value, Ns + "personalData")].Where(x => x.O.Value == "true"))
                        Derive(f.S, Type, Ns + "Sensitive", R1, f, personal);
                // R2: the KPI's own definition, or a column it rests on, changed after certification
                if (f.P == Ns + "certifiedAt" && bySubject[(f.S, Ns + "certified")].Any(x => x.O.Value == "true"))
                {
                    var since = DateTime.Parse(f.O.Value, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
                    bool Later(Fact x) => DateTime.Parse(x.O.Value, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal) > since;
                    foreach (var own2 in bySubject[(f.S, Ns + "definitionChangedAt")].Where(Later))
                        Derive(f.S, Type, Ns + "NeedsReview", R2, f, own2);
                    foreach (var rest in bySubject[(f.S, Ns + "restsOn")])
                        foreach (var changed in bySubject[(rest.O.Value, Ns + "definitionChangedAt")].Where(Later))
                            Derive(f.S, Type, Ns + "NeedsReview", R2, f, rest, changed);
                }
            }
            if (next.Count > 0)
            {
                made.AddRange(next);
                all.AddRange(next.Select(i => i.Fact));
                grew = true;
            }
        } while (grew);
        return made;
    }

    private static INode Node(IGraph g, INodeValue v) => v.IsIri
        ? g.CreateUriNode(UriFactory.Create(v.Value))
        : v.Datatype == null ? g.CreateLiteralNode(v.Value) : g.CreateLiteralNode(v.Value, UriFactory.Create(v.Datatype));

    public static void Assert(IGraph g, IEnumerable<Fact> facts)
    {
        foreach (var f in facts)
            g.Assert(new Triple(g.CreateUriNode(UriFactory.Create(f.S)), g.CreateUriNode(UriFactory.Create(f.P)), Node(g, f.O)));
    }

    /// <summary>The inferred graph: each inferred triple, plus a record saying it is inferred, by which rule, from what.</summary>
    public static void AssertInferred(IGraph g, IEnumerable<Inference> inferences)
    {
        foreach (var i in inferences)
        {
            Assert(g, new[] { i.Fact });
            var id = "urn:valuepulse:inference:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Describe(i.Fact))))[..24].ToLowerInvariant();
            var record = new List<Fact>
            {
                new(id, Type, Iri(Ns + "Inference")),
                new(id, Rdf + "subject", Iri(i.Fact.S)),
                new(id, Rdf + "predicate", Iri(i.Fact.P)),
                new(id, Rdf + "object", i.Fact.O),
                new(id, Ns + "rule", Text(i.Rule)),
            };
            record.AddRange(i.Because.Select(b => new Fact(id, Ns + "because", Text(b))));
            Assert(g, record);
        }
    }
}

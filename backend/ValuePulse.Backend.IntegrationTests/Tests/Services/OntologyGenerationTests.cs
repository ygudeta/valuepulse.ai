using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.IntegrationTests.Infrastructure;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

[Trait("Category", "Integration")]
[Collection("Integration")]
public class OntologyGenerationTests : IClassFixture<TestWebFactory>
{
    private readonly TestWebFactory _factory;

    public OntologyGenerationTests(TestWebFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Generate_Ontology_For_Airline360_Product()
    {
        var sp = _factory.Services;
        var arango = sp.GetRequiredService<ArangoGraphService>();
        var ontologyService = sp.GetRequiredService<IOntologyGenerationService>();
        var dbContext = sp.GetRequiredService<AppDbContext>();

        Log("=== ONTOLOGY GENERATION TEST: Airline 360 ===");

        var product = await dbContext.Products
            .Where(p => p.Kit == "360" && p.Name.ToLower().Contains("airline"))
            .FirstOrDefaultAsync();

        Assert.NotNull(product);
        Log($"Found 360 product: ID={product.Id}, Name={product.Name}");

        var assets = await dbContext.Products
            .Where(p => product.Assets != null && product.Assets.Contains(p.Id))
            .ToListAsync();

        Assert.NotEmpty(assets);
        Log($"Child assets ({assets.Count}):");
        foreach (var a in assets)
            Log($"  - Asset ID={a.Id}, Name={a.Name}, RepoId={a.RepositoryId}");

        var repoIds = assets
            .Select(p => p.RepositoryId)
            .Where(r => !string.IsNullOrEmpty(r))
            .ToList()!;

        Assert.True(repoIds.Count > 1, "360 product must have >1 repos");
        Log($"Repository IDs: {string.Join(", ", repoIds)}");

        Log("");
        Log("Step 1: Checking semantic views in ArangoDB...");
        foreach (var repoId in repoIds)
        {
            var tableId = repoId.StartsWith("Table/") ? repoId : $"Table/{repoId}";
            var views = await arango.GetSemanticViewsByTableIdAsync(tableId);
            var viewList = views?.ToList() ?? new List<SemanticViewVertex>();
            Log($"  Table {tableId}: {viewList.Count} semantic views");
            foreach (var v in viewList)
                    Log($"    View: Label={v.Label}, Dims={v.Dimensions?.Count ?? 0}, Measures={v.Measures?.Count ?? 0}");
        }

        Log("");
        Log("Step 2: Running ontology generation (3-step LLM pipeline)...");
        await ontologyService.GenerateAndPersistOntologyAsync(product.Id.ToString(), repoIds);
        Log("Generation complete.");

        Log("");
        Log("Step 3: Verifying OntologyConcept nodes...");
        var concepts = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        Log($"OntologyConcept nodes: {concepts.Count}");
        foreach (var c in concepts)
        {
            Log($"  CONCEPT: {c.Label}");
            Log($"    Iri={c.Iri}");
            Log($"    Type={c.Type}, Color={c.Color}, Symbol={c.Symbol}");
            Log($"    Desc={c.Description}");
            Log($"    MappedTables=[{string.Join(", ", c.MappedTableIds ?? new())}]");
            Log($"    SubClassOf=[{string.Join(", ", c.SubClassOfIris ?? new())}]");
        }

        Log("");
        Log("Step 4: Verifying OntologyProperty nodes...");
        var properties = await arango.GetOntologyPropertiesByProductIdAsync(product.Id.ToString());
        Log($"OntologyProperty nodes: {properties.Count}");
        foreach (var p in properties)
        {
            Log($"  PROPERTY: {p.Label} (Kind={p.Kind})");
            Log($"    Iri={p.Iri}");
            Log($"    Verb={p.Verb}, Domain={p.DomainIri}, Range={p.RangeIri}");
            Log($"    Inverse={p.InverseIri}, Cardinality={p.Cardinality}, XsdRange={p.XsdRange}");
        }

        Log("");
        Log("Step 5: Verifying legacy blob...");
        var legacyBlob = await arango.GetOntologyByProductIdAsync(product.Id.ToString());
        Assert.NotNull(legacyBlob);
        Assert.NotNull(legacyBlob.Content);
        Log($"Legacy blob: Domain={legacyBlob.Domain}, Entities={legacyBlob.Content.Entities.Count}, Rels={legacyBlob.Content.Relationships.Count}");
        foreach (var e in legacyBlob.Content.Entities)
            Log($"  ENTITY: {e.Name} (Type={e.Type}, Tables=[{string.Join(",", e.MappedTableIds ?? new())}], Attrs={e.KeyAttributes?.Count ?? 0})");
        foreach (var r in legacyBlob.Content.Relationships)
            Log($"  REL: {r.SourceEntityId} --{r.RelationshipVerb}--> {r.TargetEntityId} [{r.Cardinality}] Inv={r.InverseVerb} Desc={r.Description}");

        Log("");
        Log("Step 6: AQL traversal test (2 hops from first concept)...");
        if (concepts.Any())
        {
            var first = concepts.First();
            var traversal = await ExecuteAqlAsync(arango, @"
                FOR v, e, p IN 1..2 OUTBOUND @startNode GRAPH MetadataGraph
                    RETURN {
                        collection: PARSE_IDENTIFIER(v._id).collection,
                        key: v._key,
                        label: v.Label || v.Name || v._key,
                        edgeType: PARSE_IDENTIFIER(e._id).collection
                    }",
                new Dictionary<string, object> { { "startNode", $"OntologyConcept/{first.Key}" } });

            Log($"Traversal from '{first.Label}' (2 hops): {traversal.Count} results");
            foreach (var node in traversal)
                Log($"  -> {JsonSerializer.Serialize(node)}");
        }

        Log("");
        Log("=== ASSERTIONS ===");
        Assert.NotEmpty(concepts);
        Assert.True(concepts.Count >= 2, $"Expected >=2 concepts, got {concepts.Count}");
        Assert.NotEmpty(properties);
        Assert.NotNull(legacyBlob.Content);

        var objProps = properties.Where(p => p.Kind == PropertyKind.ObjectProperty).ToList();
        var dtProps = properties.Where(p => p.Kind == PropertyKind.DatatypeProperty).ToList();
        Log($"ObjectProperties: {objProps.Count}, DatatypeProperties: {dtProps.Count}");
        Log($"Concepts with IRIs: {concepts.Count(c => !string.IsNullOrEmpty(c.Iri))}/{concepts.Count}");
        Log($"Properties with InverseIri: {properties.Count(p => !string.IsNullOrEmpty(p.InverseIri))}/{properties.Count}");
        Log($"Relationships with Description: {legacyBlob.Content.Relationships.Count(r => !string.IsNullOrEmpty(r.Description))}/{legacyBlob.Content.Relationships.Count}");
        Log($"Relationships with InverseVerb: {legacyBlob.Content.Relationships.Count(r => !string.IsNullOrEmpty(r.InverseVerb))}/{legacyBlob.Content.Relationships.Count}");

        Log("");
        Log("=== TEST COMPLETE ===");

        Assert.True(concepts.All(c => !string.IsNullOrEmpty(c.Iri)), "All concepts must have IRIs");
        Assert.True(objProps.All(p => !string.IsNullOrEmpty(p.DomainIri)), "All object properties must have DomainIri");
    }

    private static void Log(string message) => Console.WriteLine(message);

    private static async Task<List<JsonElement>> ExecuteAqlAsync(ArangoGraphService arango, string query, Dictionary<string, object> bindVars)
    {
        var response = await arango._client.Cursor.PostCursorAsync<JsonElement>(
            new ArangoDBNetStandard.CursorApi.Models.PostCursorBody
            {
                Query = query,
                BindVars = bindVars
            });
        return response.Result?.ToList() ?? new List<JsonElement>();
    }
}

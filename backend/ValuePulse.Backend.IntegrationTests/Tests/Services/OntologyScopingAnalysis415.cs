using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.IntegrationTests.Infrastructure;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

[Trait("Category", "Integration")]
[Collection("Integration")]
public class OntologyScopingAnalysis415 : IClassFixture<TestWebFactory>
{
    private readonly TestWebFactory _factory;

    public OntologyScopingAnalysis415(TestWebFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Analyze_Product_415_Ontology_Scoping()
    {
        var sp = _factory.Services;
        var arango = sp.GetRequiredService<ArangoGraphService>();
        var conceptTool = sp.GetRequiredService<ConceptResolutionTool>();
        var traversalTool = sp.GetRequiredService<OntologyTraversalTool>();
        var dbContext = sp.GetRequiredService<AppDbContext>();
        var ontologyService = sp.GetRequiredService<IOntologyGenerationService>();

        const long productId = 415;

        Log("\n" + new string('=', 80));
        Log("ONTOLOGY SCOPING ANALYSIS — Product 415 (Airline 360)");
        Log(new string('=', 80));

        var product = await dbContext.Products.FindAsync(productId);
        Assert.NotNull(product);
        Log($"\nProduct: {product.Name} (ID={product.Id}, Kit={product.Kit})");

        var concepts = await arango.GetOntologyConceptsByProductIdAsync(productId.ToString());
        if (!concepts.Any())
        {
            Log("No ontology found — generating...");
            await EnsureOntologyExistsAsync(dbContext, ontologyService, product);
            
            // Retry with delay for ArangoDB consistency
            for (int i = 0; i < 3; i++)
            {
                await Task.Delay(1000);
                concepts = await arango.GetOntologyConceptsByProductIdAsync(productId.ToString());
                if (concepts.Any()) break;
                Log($"Retry {i + 1}: still 0 concepts, waiting...");
            }
        }
        
        Assert.NotEmpty(concepts);
        Assert.True(concepts.Count >= 2, $"Expected >=2 concepts, got {concepts.Count}");

        Log($"\n📊 ONTOLOGY OVERVIEW");
        Log($"   Total concepts: {concepts.Count}");
        foreach (var c in concepts.OrderBy(x => x.Label))
        {
            var tables = c.MappedTableIds?.Count ?? 0;
            Log($"   • {c.Label} ({c.Type}) — {tables} table(s) mapped");
        }

        var properties = await arango.GetOntologyPropertiesByProductIdAsync(productId.ToString());
        var objProps = properties.Where(p => p.Kind == PropertyKind.ObjectProperty).ToList();
        Log($"\n   Total properties: {properties.Count} ({objProps.Count} object, {properties.Count - objProps.Count} datatype)");
        foreach (var p in objProps)
        {
            Log($"   • {p.Label}: {p.DomainIri?.Split('/').Last()} → {p.RangeIri?.Split('/').Last()}");
        }

        var semanticViews = await LoadSemanticViewsForProductAsync(arango, dbContext, product);
        Log($"\n📋 SEMANTIC VIEWS (total: {semanticViews.Count})");
        foreach (var sv in semanticViews)
        {
            Log($"   • {sv.TableId}: {sv.Label}");
        }

        var testQueries = new[]
        {
            "Show me flight delays by aircraft type",
            "Which routes have the most cancellations",
            "Average passenger count per route",
            "Top 10 airports by number of flights",
            "Crew schedule conflicts for Boeing 737 flights",
            "Maintenance events causing flight disruptions",
            "Booking trends by passenger segment",
            "Weather impact on flight delays",
        };

        Log("\n" + new string('-', 80));
        Log("QUERY SCOPING RESULTS");
        Log(new string('-', 80));

        foreach (var query in testQueries)
        {
            Log($"\n🔍 Query: \"{query}\"");

            var resolved = await conceptTool.ResolveAsync(query, concepts);
            if (!resolved.Any())
            {
                Log("   ⚠️  No concepts resolved — would use full schema (no scoping)");
                continue;
            }

            Log($"   ✅ Resolved concepts: [{string.Join(", ", resolved.Select(c => c.Label))}]");

            var conceptIds = resolved.Select(c => c.Id).ToList();
            var traversalResult = await traversalTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "concept_ids", conceptIds },
                { "max_hops", 3 }
            }, new OrchestrationContext()) as List<OntologyTraversalResult>;

            if (traversalResult?.Any() != true)
            {
                Log("   ⚠️  No traversal results — using resolved concepts only");
                var directTables = resolved.SelectMany(c => c.MappedTableIds ?? new()).Distinct().ToList();
                Log($"   📁 Scoped tables ({directTables.Count}): [{string.Join(", ", directTables)}]");
                continue;
            }

            var scopedTableIds = traversalResult
                .SelectMany(r => r.TableIds ?? new())
                .Distinct()
                .ToList();
            scopedTableIds.AddRange(resolved.SelectMany(c => c.MappedTableIds ?? new()));
            scopedTableIds = scopedTableIds.Distinct().ToList();

            var scopedViews = semanticViews.Where(sv => scopedTableIds.Contains(sv.TableId)).ToList();
            var scopedViewLabels = scopedViews.Select(sv => sv.Label).ToList();

            Log($"   📁 Scoped tables ({scopedTableIds.Count}/{semanticViews.Count}): [{string.Join(", ", scopedViewLabels)}]");
            Log($"   🔗 Traversal found {traversalResult.Count} related concepts:");
            foreach (var t in traversalResult.OrderBy(r => r.Distance).Take(5))
            {
                Log($"      [{t.Distance} hops] {t.Label} → tables: [{string.Join(", ", t.TableIds ?? new())}]");
            }
            if (traversalResult.Count > 5)
                Log($"      ... and {traversalResult.Count - 5} more");
        }

        Log("\n" + new string('=', 80));
        Log("SUMMARY");
        Log(new string('=', 80));
        Log($"Product: {product.Name} (ID: {productId})");
        Log($"Ontology: {concepts.Count} concepts, {objProps.Count} relationships");
        Log($"Semantic views: {semanticViews.Count} tables");
        Log("\nScoping effectiveness:");
        Log("  • Queries with multi-hop relationships (Flight→Aircraft→Maintenance)");
        Log("    get broadened to include intermediate tables");
        Log("  • Queries with direct concept matches get narrowed to 1-3 tables");
        Log("  • Unmatched queries fall through to full schema (safe fallback)");
        Log("\n" + new string('=', 80));
    }

    private static async Task EnsureOntologyExistsAsync(AppDbContext dbContext, IOntologyGenerationService ontologyService, ProductDB product)
    {
        var assets = await dbContext.Products
            .Where(p => product.Assets != null && product.Assets.Contains(p.Id))
            .ToListAsync();

        var repoIds = assets
            .Select(p => p.RepositoryId)
            .Where(r => !string.IsNullOrEmpty(r))
            .ToList()!;

        if (repoIds.Count > 1)
        {
            await ontologyService.GenerateAndPersistOntologyAsync(product.Id.ToString(), repoIds);
        }
    }

    private static async Task<List<SemanticViewVertex>> LoadSemanticViewsForProductAsync(
        ArangoGraphService arango, AppDbContext dbContext, ProductDB product)
    {
        var views = new List<SemanticViewVertex>();
        if (product.Assets?.Any() != true) return views;

        var assets = await dbContext.Products
            .Where(p => product.Assets.Contains(p.Id))
            .ToListAsync();

        foreach (var asset in assets)
        {
            if (string.IsNullOrEmpty(asset.RepositoryId)) continue;
            var tableId = asset.RepositoryId.StartsWith("Table/")
                ? asset.RepositoryId
                : $"Table/{asset.RepositoryId}";
            var assetViews = await arango.GetSemanticViewsByTableIdAsync(tableId);
            if (assetViews != null)
                views.AddRange(assetViews);
        }

        return views;
    }

    private static void Log(string message) => Console.WriteLine(message);
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.IntegrationTests.Infrastructure;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.API.Service;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

[Trait("Category", "Integration")]
[Collection("Integration")]
public class RelationshipDiscoveryBigQueryTests : IClassFixture<TestWebFactory>
{
    // Change this to target a different 360 product.
    private const long ProductId = 635;

    private readonly TestWebFactory _factory;

    public RelationshipDiscoveryBigQueryTests(TestWebFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Run_Relationship_Discovery_And_Ontology_For_Product()
    {
        var sp = _factory.Services;
        var dbContext = sp.GetRequiredService<AppDbContext>();
        var arango = sp.GetRequiredService<ArangoGraphService>();
        var discoveryService = sp.GetRequiredService<IRelationshipDiscoveryService>();
        var ontologyService = sp.GetRequiredService<IOntologyGenerationService>();

        Log($"=== RELATIONSHIP DISCOVERY TEST: Product {ProductId} ===");

        // 1. Load the 360 product + its assets.
        var product = await dbContext.Products.FindAsync(ProductId);
        Assert.NotNull(product);
        Assert.True(product.Kit == "360", $"Product {ProductId} is kit='{product.Kit}', expected '360'.");
        Assert.True(product.Assets != null && product.Assets.Count >= 2,
            $"Product {ProductId} needs >=2 assets for discovery, has {product.Assets?.Count ?? 0}.");
        Log($"360 product: Name='{product.Name}', Assets=[{string.Join(",", product.Assets)}]");

        var assets = await dbContext.Products
            .Include(p => p.Connection)
            .Where(p => product.Assets.Contains(p.Id))
            .ToListAsync();
        Assert.NotEmpty(assets);

        var repoIds = assets
            .Select(p => p.RepositoryId)
            .Where(r => !string.IsNullOrEmpty(r))
            .ToList();
        Assert.True(repoIds.Count > 1, $"Need >=2 repo ids, got {repoIds.Count}.");

        var activeConnection = assets
            .Where(p => p.Connection != null)
            .Select(p => p.Connection)
            .FirstOrDefault();
        Assert.NotNull(activeConnection);
        Log($"Connection: Name='{activeConnection.Name}', Platform='{activeConnection.PlatformName}'");

        // 2. Snapshot relationship counts BEFORE (per semantic view).
        Log("");
        Log("Step 1: Semantic view relationships BEFORE discovery:");
        var beforeCounts = new Dictionary<string, int>();
        foreach (var repoId in repoIds)
        {
            var tableId = repoId.StartsWith("Table/") ? repoId : $"Table/{repoId}";
            var view = await arango.GetSemanticViewsByTableIdAsync(tableId);
            var v = view?.FirstOrDefault();
            var count = v?.Relationships?.Count ?? 0;
            beforeCounts[tableId] = count;
            Log($"  {tableId}: {count} relationships (provenance='{v?.Provenance?.SourceTable}')");
        }

        // 3. Run discovery — this is the code path the BigQuery quoting fix targets.
        Log("");
        Log("Step 2: Running RelationshipDiscoveryService (hits BigQuery SQL probes)...");
        await discoveryService.DiscoverAndPersistRelationshipsAsync(repoIds, activeConnection);
        Log("Discovery finished.");

        // 4. Snapshot relationship counts AFTER and dump the generated JoinExpressions.
        //    A correctly quoted BigQuery join looks like:
        //      LEFT JOIN `proj`.`ds`.`t2` ON `proj`.`ds`.`t1`.`id` = `proj`.`ds`.`t2`.`id`
        Log("");
        Log("Step 3: Semantic view relationships AFTER discovery:");
        var totalDiscovered = 0;
        foreach (var repoId in repoIds)
        {
            var tableId = repoId.StartsWith("Table/") ? repoId : $"Table/{repoId}";
            var view = await arango.GetSemanticViewsByTableIdAsync(tableId);
            var v = view?.FirstOrDefault();
            var rels = v?.Relationships ?? new List<Models.Graph.Semantic.Relationship>();
            totalDiscovered += rels.Count;
            Log($"  {tableId}: {rels.Count} relationships (was {beforeCounts[tableId]})");
            foreach (var r in rels)
                Log($"    - {r.Name} | confidence={r.Confidence} | join='{r.JoinExpression}'");
        }

        Log("");
        Log($"Total relationships across views: {totalDiscovered}");

        // 5. Run ontology generation (depends on the joins discovered above).
        Log("");
        Log("Step 4: Running ontology generation...");
        await ontologyService.GenerateAndPersistOntologyAsync(product.Id.ToString(), repoIds);

        // 6. Verify the ontology blob exists (this is what /products/{id}/ontology reads).
        var ontology = await arango.GetOntologyByProductIdAsync(product.Id.ToString());
        Log("");
        Log("Step 5: Ontology result:");
        Log($"  Persisted: {ontology != null && ontology.Content != null}");
        if (ontology?.Content != null)
        {
            Log($"  Entities: {ontology.Content.Entities?.Count ?? 0}");
            Log($"  Relationships: {ontology.Content.Relationships?.Count ?? 0}");
        }

        Assert.True(totalDiscovered > 0,
            "No relationships were discovered. The BigQuery SQL probes likely still fail — check logs for [REL-DIAG].");
        Assert.NotNull(ontology?.Content);

        Log("");
        Log("=== TEST COMPLETE: discovery + ontology succeeded ===");
    }

    private static void Log(string message) => Console.WriteLine(message);
}

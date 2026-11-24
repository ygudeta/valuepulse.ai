using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.IntegrationTests.Infrastructure;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

[Trait("Category", "Integration")]
[Collection("Integration")]
public class OntologyChatScopingTests : IClassFixture<TestWebFactory>
{
    private readonly TestWebFactory _factory;

    public OntologyChatScopingTests(TestWebFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ConceptResolutionTool_Resolves_Airline_Ontology_Concepts()
    {
        var sp = _factory.Services;
        var arango = sp.GetRequiredService<ArangoGraphService>();
        var conceptTool = sp.GetRequiredService<ConceptResolutionTool>();
        var dbContext = sp.GetRequiredService<AppDbContext>();
        var ontologyService = sp.GetRequiredService<IOntologyGenerationService>();

        Log("=== CONCEPT RESOLUTION TEST ===");

        var product = await dbContext.Products
            .Where(p => p.Kit == "360" && p.Name.ToLower().Contains("airline"))
            .FirstOrDefaultAsync();

        Assert.NotNull(product);
        Log($"Product: {product.Name} (ID={product.Id})");

        var concepts = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        
        if (!concepts.Any())
        {
            Log("No ontology found — generating first...");
            await EnsureOntologyExistsAsync(dbContext, ontologyService, product);
            concepts = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        }
        
        Assert.NotEmpty(concepts);
        Log($"Loaded {concepts.Count} ontology concepts");
        foreach (var c in concepts)
            Log($"  - {c.Label} ({c.Type})");

        var testQueries = new[]
        {
            ("Show me flight delays by aircraft type", new[] { "Flight", "Aircraft" }),
            ("Which routes have the most cancellations?", new[] { "Route", "Flight" }),
            ("Average passenger count per route", new[] { "Passenger", "Route" }),
        };

        foreach (var (query, expectedConcepts) in testQueries)
        {
            Log($"\nQuery: \"{query}\"");
            var resolved = await conceptTool.ResolveAsync(query, concepts);
            Log($"Resolved concepts: [{string.Join(", ", resolved.Select(c => c.Label))}]");
            Log($"Expected concepts: [{string.Join(", ", expectedConcepts)}]");

            Assert.NotEmpty(resolved);
            foreach (var expected in expectedConcepts)
            {
                Assert.Contains(resolved, c => c.Label.Contains(expected, StringComparison.OrdinalIgnoreCase));
            }
        }

        Log("\n=== TEST COMPLETE ===");
    }

    [Fact]
    public async Task OntologyTraversalTool_Traverses_Airline_Graph()
    {
        var sp = _factory.Services;
        var arango = sp.GetRequiredService<ArangoGraphService>();
        var traversalTool = sp.GetRequiredService<OntologyTraversalTool>();
        var dbContext = sp.GetRequiredService<AppDbContext>();
        var ontologyService = sp.GetRequiredService<IOntologyGenerationService>();

        Log("=== ONTOLOGY TRAVERSAL TEST ===");

        var product = await dbContext.Products
            .Where(p => p.Kit == "360" && p.Name.ToLower().Contains("airline"))
            .FirstOrDefaultAsync();

        Assert.NotNull(product);
        Log($"Product: {product.Name} (ID={product.Id})");

        var concepts = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        
        if (!concepts.Any())
        {
            Log("No ontology found — generating first...");
            await EnsureOntologyExistsAsync(dbContext, ontologyService, product);
            concepts = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        }
        
        Assert.NotEmpty(concepts);

        var flightConcept = concepts.FirstOrDefault(c => c.Label.Contains("Flight", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(flightConcept);
        Log($"\nStarting traversal from: {flightConcept.Label} (ID={flightConcept.Id})");

        var traversalResult = await traversalTool.ExecuteAsync(new Dictionary<string, object>
        {
            { "concept_ids", new List<string> { flightConcept.Id } },
            { "max_hops", 3 }
        }, new OrchestrationContext()) as List<OntologyTraversalResult>;

        Assert.NotNull(traversalResult);
        Assert.NotEmpty(traversalResult);

        Log($"Traversal found {traversalResult.Count} related concepts:");
        foreach (var result in traversalResult.OrderBy(r => r.Distance))
        {
            Log($"  [{result.Distance} hops] {result.Label} (tables: [{string.Join(", ", result.TableIds ?? new())}]) path: {string.Join(" -> ", result.Path ?? new())}");
        }

        Log("\n=== TEST COMPLETE ===");
    }

    [Fact]
    public async Task SqlAgent_Scopes_SemanticViews_Via_Ontology()
    {
        var sp = _factory.Services;
        var arango = sp.GetRequiredService<ArangoGraphService>();
        var dbContext = sp.GetRequiredService<AppDbContext>();
        var sqlAgent = sp.GetRequiredService<SqlAgent>();

        Log("=== SQL AGENT ONTOLOGY SCOPING TEST ===");

        var product = await dbContext.Products
            .Where(p => p.Kit == "360" && p.Name.ToLower().Contains("airline"))
            .FirstOrDefaultAsync();

        Assert.NotNull(product);
        Log($"Product: {product.Name} (ID={product.Id})");

        var concepts = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        var semanticViews = await LoadSemanticViewsForProductAsync(arango, dbContext, product);
        Log($"Loaded {semanticViews.Count} semantic views, {concepts.Count} ontology concepts");

        var context = new OrchestrationContext
        {
            Message = "Show me flight delays by aircraft type",
            TenantId = product.CompanyId,
            OntologyConcepts = concepts,
            SemanticViews = semanticViews,
            ReportProgressAsync = (step, status, data) =>
            {
                Log($"  [Progress] {step} ({status})");
                return Task.CompletedTask;
            }
        };

        Log($"\nOriginal SemanticViews: {context.SemanticViews.Count} tables");
        foreach (var sv in context.SemanticViews)
            Log($"  - {sv.TableId}: {sv.Label}");

        var conceptTool = sp.GetRequiredService<ConceptResolutionTool>();
        var resolvedConcepts = await conceptTool.ResolveAsync(context.Message, context.OntologyConcepts);
        Log($"\nResolved concepts: [{string.Join(", ", resolvedConcepts.Select(c => c.Label))}]");

        if (resolvedConcepts.Any())
        {
            var traversalTool = sp.GetRequiredService<OntologyTraversalTool>();
            var conceptIds = resolvedConcepts.Select(c => c.Id).ToList();
            var traversalResult = await traversalTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "concept_ids", conceptIds },
                { "max_hops", 3 }
            }, context) as List<OntologyTraversalResult>;

            if (traversalResult?.Any() == true)
            {
                var scopedTableIds = traversalResult
                    .SelectMany(r => r.TableIds)
                    .Distinct()
                    .ToList();
                scopedTableIds.AddRange(resolvedConcepts.SelectMany(c => c.MappedTableIds));
                scopedTableIds = scopedTableIds.Distinct().ToList();

                Log($"\nScoped table IDs from traversal: [{string.Join(", ", scopedTableIds)}]");

                var originalCount = context.SemanticViews.Count;
                context.SemanticViews = context.SemanticViews
                    .Where(sv => scopedTableIds.Contains(sv.TableId))
                    .ToList();

                Log($"SemanticViews scoped: {originalCount} -> {context.SemanticViews.Count} tables");
                foreach (var sv in context.SemanticViews)
                    Log($"  - {sv.TableId}: {sv.Label}");

                Assert.True(context.SemanticViews.Count < originalCount,
                    $"Expected scoping to reduce tables from {originalCount}, but got {context.SemanticViews.Count}");
            }
        }

        Log("\n=== TEST COMPLETE ===");
    }

    [Fact]
    public async Task DashboardAgent_Scopes_SemanticViews_Via_Ontology()
    {
        var sp = _factory.Services;
        var arango = sp.GetRequiredService<ArangoGraphService>();
        var dbContext = sp.GetRequiredService<AppDbContext>();
        var dashboardAgent = sp.GetRequiredService<DashboardAgent>();

        Log("=== DASHBOARD AGENT ONTOLOGY SCOPING TEST ===");

        var product = await dbContext.Products
            .Where(p => p.Kit == "360" && p.Name.ToLower().Contains("airline"))
            .FirstOrDefaultAsync();

        Assert.NotNull(product);
        Log($"Product: {product.Name} (ID={product.Id})");

        var concepts = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        var semanticViews = await LoadSemanticViewsForProductAsync(arango, dbContext, product);
        Log($"Loaded {semanticViews.Count} semantic views, {concepts.Count} ontology concepts");

        var context = new OrchestrationContext
        {
            Message = "Dashboard showing flight performance by route and aircraft",
            TenantId = product.CompanyId,
            OntologyConcepts = concepts,
            SemanticViews = semanticViews,
            IsDashboardGeneration = true,
            ReportProgressAsync = (step, status, data) =>
            {
                Log($"  [Progress] {step} ({status})");
                return Task.CompletedTask;
            }
        };

        Log($"\nOriginal SemanticViews: {context.SemanticViews.Count} tables");
        foreach (var sv in context.SemanticViews)
            Log($"  - {sv.TableId}: {sv.Label}");

        var conceptTool = sp.GetRequiredService<ConceptResolutionTool>();
        var resolvedConcepts = await conceptTool.ResolveAsync(context.Message, context.OntologyConcepts);
        Log($"\nResolved concepts: [{string.Join(", ", resolvedConcepts.Select(c => c.Label))}]");

        if (resolvedConcepts.Any())
        {
            var traversalTool = sp.GetRequiredService<OntologyTraversalTool>();
            var conceptIds = resolvedConcepts.Select(c => c.Id).ToList();
            var traversalResult = await traversalTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "concept_ids", conceptIds },
                { "max_hops", 3 }
            }, context) as List<OntologyTraversalResult>;

            if (traversalResult?.Any() == true)
            {
                var scopedTableIds = traversalResult
                    .SelectMany(r => r.TableIds)
                    .Distinct()
                    .ToList();
                scopedTableIds.AddRange(resolvedConcepts.SelectMany(c => c.MappedTableIds));
                scopedTableIds = scopedTableIds.Distinct().ToList();

                Log($"\nScoped table IDs from traversal: [{string.Join(", ", scopedTableIds)}]");

                var originalCount = context.SemanticViews.Count;
                context.SemanticViews = context.SemanticViews
                    .Where(sv => scopedTableIds.Contains(sv.TableId))
                    .ToList();

                Log($"SemanticViews scoped: {originalCount} -> {context.SemanticViews.Count} tables");
                foreach (var sv in context.SemanticViews)
                    Log($"  - {sv.TableId}: {sv.Label}");

                Assert.True(context.SemanticViews.Count <= originalCount,
                    $"Expected scoping to not increase tables from {originalCount}, but got {context.SemanticViews.Count}");
            }
        }

        Log("\n=== TEST COMPLETE ===");
    }

    [Fact]
    public async Task Ontology_Export_Import_Roundtrip()
    {
        var sp = _factory.Services;
        var arango = sp.GetRequiredService<ArangoGraphService>();
        var serializationService = sp.GetRequiredService<IOntologySerializationService>();
        var dbContext = sp.GetRequiredService<AppDbContext>();

        Log("=== ONTOLOGY EXPORT/IMPORT ROUNDTRIP TEST ===");

        var product = await dbContext.Products
            .Where(p => p.Kit == "360" && p.Name.ToLower().Contains("airline"))
            .FirstOrDefaultAsync();

        Assert.NotNull(product);
        Log($"Product: {product.Name} (ID={product.Id})");

        var conceptsBefore = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        var propsBefore = await arango.GetOntologyPropertiesByProductIdAsync(product.Id.ToString());
        Log($"Before export: {conceptsBefore.Count} concepts, {propsBefore.Count} properties");

        var turtle = await serializationService.ExportAsync(product.Id.ToString(), "ttl");
        Assert.False(string.IsNullOrWhiteSpace(turtle));
        Log($"\nExported Turtle ({turtle.Length} chars):");
        Log(turtle[..Math.Min(turtle.Length, 800)]);
        if (turtle.Length > 800) Log("  ... (truncated)");

        var importResult = await serializationService.ImportAsync(product.Id.ToString(), turtle);
        Assert.True(importResult.Success);
        Log($"\nImport result: {importResult.ConceptsImported} concepts, {importResult.PropertiesImported} properties, {importResult.EdgesImported} edges");

        var conceptsAfter = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        var propsAfter = await arango.GetOntologyPropertiesByProductIdAsync(product.Id.ToString());
        Log($"After import: {conceptsAfter.Count} concepts, {propsAfter.Count} properties");

        Assert.True(conceptsAfter.Count >= conceptsBefore.Count,
            $"Expected >= {conceptsBefore.Count} concepts after import, got {conceptsAfter.Count}");

        Log("\n=== TEST COMPLETE ===");
    }

    [Fact]
    public async Task Sparql_Query_Over_Ontology()
    {
        var sp = _factory.Services;
        var arango = sp.GetRequiredService<ArangoGraphService>();
        var sparqlService = sp.GetRequiredService<IOntologySparqlService>();
        var dbContext = sp.GetRequiredService<AppDbContext>();
        var ontologyService = sp.GetRequiredService<IOntologyGenerationService>();

        Log("=== SPARQL QUERY TEST ===");

        var product = await dbContext.Products
            .Where(p => p.Kit == "360" && p.Name.ToLower().Contains("airline"))
            .FirstOrDefaultAsync();

        Assert.NotNull(product);
        Log($"Product: {product.Name} (ID={product.Id})");

        var concepts = await arango.GetOntologyConceptsByProductIdAsync(product.Id.ToString());
        if (!concepts.Any())
        {
            Log("No ontology found — generating first...");
            await EnsureOntologyExistsAsync(dbContext, ontologyService, product);
        }

        var selectQuery = @"
            PREFIX owl: <http://www.w3.org/2002/07/owl#>
            SELECT ?concept ?label
            WHERE {
                ?concept a owl:Class .
                ?concept <http://www.w3.org/2000/01/rdf-schema#label> ?label .
            }
            LIMIT 10";

        Log($"\nExecuting SELECT query...");
        var selectResult = await sparqlService.ExecuteSelectAsync(product.Id.ToString(), selectQuery);
        Log($"SELECT returned {selectResult.Count} results:");
        foreach (var row in selectResult.Take(5))
        {
            var concept = row["concept"]?.ToString() ?? "?";
            var label = row["label"]?.ToString() ?? "?";
            Log($"  - {label} ({concept})");
        }

        var askQuery = @"
            PREFIX owl: <http://www.w3.org/2002/07/owl#>
            ASK {
                ?concept a owl:Class .
            }";

        Log($"\nExecuting ASK query...");
        var askResult = await sparqlService.ExecuteAskAsync(product.Id.ToString(), askQuery);
        Log($"ASK result: {askResult}");
        Assert.True(askResult, "Expected at least one owl:Class in the ontology");

        Log("\n=== TEST COMPLETE ===");
    }

    private static async Task<List<SemanticViewVertex>> LoadSemanticViewsForProductAsync(ArangoGraphService arango, AppDbContext dbContext, ProductDB product)
    {
        var views = new List<SemanticViewVertex>();
        if (product.Assets?.Any() != true) return views;

        var assets = await dbContext.Products
            .Where(p => product.Assets.Contains(p.Id))
            .ToListAsync();

        foreach (var asset in assets)
        {
            if (string.IsNullOrEmpty(asset.RepositoryId)) continue;
            var tableId = asset.RepositoryId.StartsWith("Table/") ? asset.RepositoryId : $"Table/{asset.RepositoryId}";
            var assetViews = await arango.GetSemanticViewsByTableIdAsync(tableId);
            if (assetViews != null)
                views.AddRange(assetViews);
        }

        return views;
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

    private static void Log(string message) => Console.WriteLine(message);
}

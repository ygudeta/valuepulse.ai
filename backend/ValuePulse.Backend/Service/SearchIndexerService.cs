using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Repository.Graph;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Service
{
    public class SearchIndexerService
    {
        private readonly AppDbContext _context;
        private readonly ISemanticViewRepository _semanticRepo;
        private readonly ArangoGraphService _graphService;
        private readonly QdrantVectorService _qdrantService;
        private readonly AzureOpenAIEmbeddingService _embeddingService;
        private readonly ILogger<SearchIndexerService> _logger;

        private const string COLLECTION_NAME = "metadata_collection";

        public SearchIndexerService(
            AppDbContext context,
            ISemanticViewRepository semanticRepo,
            ArangoGraphService graphService,
            QdrantVectorService qdrantService,
            AzureOpenAIEmbeddingService embeddingService,
            ILogger<SearchIndexerService> logger)
        {
            _context = context;
            _semanticRepo = semanticRepo;
            _graphService = graphService;
            _qdrantService = qdrantService;
            _embeddingService = embeddingService;
            _logger = logger;
        }

        // --- 1. INDEX PRODUCTS (Enhanced with Children Info & Sparse Vectors) ---
        public async Task IndexProductsAsync()
        {
            var products = await _context.Products.Include(p => p.Owner).ToListAsync();
            var docs = new List<UniversalSearchDocument>();

            foreach (var p in products)
            {
                // A. Resolve Child Asset Names for Context
                var assetNames = new List<string>();
                if (p.Assets != null && p.Assets.Any())
                {
                    // Fetch asset names for context
                    var assets = await _context.Products
                        .Where(x => p.Assets.Contains(x.Id))
                        .Select(x => x.Name)
                        .ToListAsync();
                    assetNames.AddRange(assets);
                }

                // B. DENSE VECTOR (Semantic Meaning)
                string embeddingText = $"Product: {p.Name}. Description: {p.Note}. Department: {p.Department}. Status: {p.Status}.";
                if (assetNames.Any())
                {
                    embeddingText += $" Contains Datasets: {string.Join(", ", assetNames)}.";
                }
                var vector = await _embeddingService.GetEmbeddingAsync(embeddingText);

                // C. SPARSE VECTOR (Exact Keywords)
                // We index the Product Name, Kit Type, and Contained Table Names for exact matching.
                // e.g., searching for "flight360" will match the product containing that table.
                string sparseInput = $"{p.Name} {p.Kit} {string.Join(" ", assetNames)}";
                var sparseVec = _qdrantService.GenerateSparseVector(sparseInput);

                docs.Add(new UniversalSearchDocument
                {
                    Id = $"Product/{p.Id}",
                    Type = "Product",
                    SubType = p.Kit,
                    Name = p.Name,
                    Description = p.Note ?? "",
                    Route = $"/products/{p.Id}",
                    DenseVector = vector.ToArray(),

                    // [NEW] Sparse Vector for Hybrid Search
                    SparseVector = sparseVec,

                    TenantId = p.CompanyId,
                    Owner = p.Owner?.Name ?? "System",
                    CertificationLevel = p.CertificationJson?.Contains("certified") == true ? "Certified" : "None",
                    AdditionalPayload = new Dictionary<string, object>
                    {
                        { "department", p.Department },
                        { "repository_id", p.RepositoryId },
                        { "contained_tables", assetNames }
                    }
                });

                // D. Index Glossary (kept separate)
                if (!string.IsNullOrWhiteSpace(p.Glossary))
                {
                    var glossaryText = $"Term: {p.Name}. Definition: {p.Glossary}";
                    var glossVector = await _embeddingService.GetEmbeddingAsync(glossaryText);

                    // Sparse for Glossary Term
                    var glossSparse = _qdrantService.GenerateSparseVector(p.Name);

                    docs.Add(new UniversalSearchDocument
                    {
                        Id = $"Glossary/{p.Id}",
                        Type = "Glossary",
                        SubType = "Definition",
                        Name = p.Name,
                        Description = p.Glossary.Length > 200 ? p.Glossary.Substring(0, 200) + "..." : p.Glossary,
                        Route = $"/products/{p.Id}?tab=glossary",
                        DenseVector = glossVector.ToArray(),
                        SparseVector = glossSparse,
                        TenantId = p.CompanyId,
                        Owner = "AI Generated"
                    });
                }
            }

            await _qdrantService.UpsertUniversalDocumentsAsync(COLLECTION_NAME, docs);
            _logger.LogInformation($"Indexed {docs.Count} product documents.");
        }

        // --- 2. INDEX EXPLORER QUERIES ---
        public async Task IndexExplorerQueriesAsync()
        {
            var queries = await _context.Explorers.ToListAsync();
            var docs = new List<UniversalSearchDocument>();

            foreach (var q in queries)
            {
                // Dense
                string embeddingText = $"Question: {q.Input}. Title: {q.Name}. Notes: {q.Note}";
                var vector = await _embeddingService.GetEmbeddingAsync(embeddingText);

                // Sparse (Focus on Title and SQL Table Names if possible, here we use Title + Input keywords)
                string sparseInput = $"{q.Name} {q.Input}";
                var sparseVec = _qdrantService.GenerateSparseVector(sparseInput);

                docs.Add(new UniversalSearchDocument
                {
                    Id = $"Query/{q.Id}",
                    Type = "Query",
                    SubType = "Explorer",
                    Name = q.Name,
                    Description = q.Input,
                    Route = $"/explorer/{q.Id}",
                    DenseVector = vector.ToArray(),
                    SparseVector = sparseVec,
                    TenantId = q.CompanyId,
                    Owner = "User",
                    AdditionalPayload = new Dictionary<string, object>
                    {
                        { "source", q.SourceFrom },
                        { "source_entity", q.SourceEntity }
                    }
                });
            }

            await _qdrantService.UpsertUniversalDocumentsAsync(COLLECTION_NAME, docs);
        }

        // --- 3. INDEX SEMANTIC METRICS (KPIs) ---
        public async Task IndexSemanticMetricsAsync()
        {
            var views = await _semanticRepo.GetAllLatestViewsAsync();
            var docs = new List<UniversalSearchDocument>();

            foreach (var view in views)
            {
                if (view.Measures == null) continue;

                foreach (var measure in view.Measures)
                {
                    // Dense
                    string embeddingText = $"Metric: {measure.Name}. {measure.Description}. Synonyms: {string.Join(",", measure.Synonyms ?? new List<string>())}";
                    var vector = await _embeddingService.GetEmbeddingAsync(embeddingText);

                    // Sparse (Metric Name + Parent Table Name)
                    string sparseInput = $"{measure.Name} {view.Provenance.SourceTable}";
                    var sparseVec = _qdrantService.GenerateSparseVector(sparseInput);

                    docs.Add(new UniversalSearchDocument
                    {
                        Id = $"Metric/{view.Key}/{measure.Name}",
                        Type = "Metric",
                        SubType = "Semantic",
                        Name = measure.Label ?? measure.Name,
                        Description = measure.Description,
                        Route = $"/semantics/view/{view.Key}",
                        DenseVector = vector.ToArray(),
                        SparseVector = sparseVec,
                        TenantId = 6,
                        Owner = "System",
                        AdditionalPayload = new Dictionary<string, object>
                        {
                            { "expression", measure.Expression },
                            { "view_name", view.Provenance.SourceTable }
                        }
                    });
                }
            }

            await _qdrantService.UpsertUniversalDocumentsAsync(COLLECTION_NAME, docs);
        }

        // --- 4. INDEX BI DASHBOARDS & WIDGETS ---
        public async Task IndexBiAssetsAsync()
        {
            var boards = await _graphService.GetBoardsAsync();
            var docs = new List<UniversalSearchDocument>();

            foreach (var board in boards)
            {
                var widgetNames = board.Widgets?.Select(w => w.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? new List<string>();
                var widgetInsights = board.Widgets?.Select(w => w.Insight).Where(i => !string.IsNullOrWhiteSpace(i)).ToList() ?? new List<string>();

                // A. DASHBOARD
                string dashboardEmbeddingText = $"Dashboard: {board.Name}. Description: {board.Description}. " +
                                                $"Contains Widgets: {string.Join(", ", widgetNames)}. " +
                                                $"Key Insights: {string.Join(" ", widgetInsights)}";
                var dashboardVector = await _embeddingService.GetEmbeddingAsync(dashboardEmbeddingText);

                // Sparse: Dashboard Name + Widget Names
                string boardSparseInput = $"{board.Name} {string.Join(" ", widgetNames)}";
                var boardSparseVec = _qdrantService.GenerateSparseVector(boardSparseInput);

                docs.Add(new UniversalSearchDocument
                {
                    Id = $"Dashboard/{board.Key}",
                    Type = "Dashboard",
                    SubType = "Board",
                    Name = board.Name,
                    Description = board.Description ?? "No description",
                    Route = $"/bi/board/{board.Key}",
                    DenseVector = dashboardVector.ToArray(),
                    SparseVector = boardSparseVec,
                    TenantId = board.CompanyId ?? 0, // the board's own company (was a fixed 6: boards leaked across companies)
                    Owner = board.Owner?.Name ?? "System",
                    AdditionalPayload = new Dictionary<string, object>
                    {
                        { "widget_count", board.Widgets?.Count ?? 0 },
                        { "status", board.Status }
                    }
                });

                // B. WIDGETS
                if (board.Widgets != null)
                {
                    foreach (var widget in board.Widgets)
                    {
                        if (string.IsNullOrWhiteSpace(widget.Name) && string.IsNullOrWhiteSpace(widget.Insight)) continue;

                        string widgetEmbeddingText = $"Chart: {widget.Name}. Type: {widget.Type}. " +
                                                     $"Insight: {widget.Insight}. Parent Dashboard: {board.Name}";
                        var widgetVector = await _embeddingService.GetEmbeddingAsync(widgetEmbeddingText);

                        // Sparse: Widget Name + Dashboard Name
                        string widgetSparseInput = $"{widget.Name} {board.Name} {widget.Type}";
                        var widgetSparseVec = _qdrantService.GenerateSparseVector(widgetSparseInput);

                        docs.Add(new UniversalSearchDocument
                        {
                            Id = $"Widget/{board.Key}/{widget.Id}",
                            Type = "Widget",
                            SubType = widget.Type ?? "Chart",
                            Name = widget.Name,
                            Description = widget.Insight ?? widget.Description ?? "Visual component",
                            Route = $"/bi/board/{board.Key}?widgetId={widget.Id}",
                            DenseVector = widgetVector.ToArray(),
                            SparseVector = widgetSparseVec,
                            TenantId = board.CompanyId ?? 0, // the board's own company (was a fixed 6: boards leaked across companies)
                            Owner = board.Owner?.Name ?? "System",
                            AdditionalPayload = new Dictionary<string, object>
                            {
                                { "parent_dashboard_name", board.Name }
                            }
                        });
                    }
                }
            }

            if (docs.Any())
                await _qdrantService.UpsertUniversalDocumentsAsync(COLLECTION_NAME, docs);
        }
    }
}
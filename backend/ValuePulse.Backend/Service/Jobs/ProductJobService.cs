using ValuePulse.Backend.Models.API.Products;
using Hangfire;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Services; 
using Hangfire;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Services; // For IRelationshipDiscoveryService, IOntologyGenerationService

namespace ValuePulse.Backend.API.Service.Jobs
{
    [Queue("default")]
    [AutomaticRetry(Attempts = 0)]
    public class ProductJobService
    {
        private readonly AppDbContext _context;
        private readonly IRelationshipDiscoveryService _discoveryService;
        private readonly IOntologyGenerationService _ontologyService;
        private readonly RepositoryService _repositoryService;
        private readonly ILogger<ProductJobService> _logger;

        public ProductJobService(
            AppDbContext context,
            IRelationshipDiscoveryService discoveryService,
            IOntologyGenerationService ontologyService,
            RepositoryService repositoryService,
            ILogger<ProductJobService> logger)
        {
            _context = context;
            _discoveryService = discoveryService;
            _ontologyService = ontologyService;
            _repositoryService = repositoryService;
            _logger = logger;
        }

        // --- JOB 1: RELATIONSHIP DISCOVERY ---
        [JobDisplayName("Discover Relationships: Product {1}")]
        public async Task RunRelationshipDiscoveryAsync(long jobExecutionId, long productId)
        {
            await TrackJobAsync(jobExecutionId, async () =>
            {
                _logger.LogWarning(
                    "[REL-DIAG] Starting relationship discovery job {JobExecutionId} for product {ProductId}",
                    jobExecutionId,
                    productId);

                // 1. Fetch the 360 Product to get its Assets
                var product = await _context.Products.FindAsync(productId);
                if (product == null || product.Kit != "360" || product.Assets == null || product.Assets.Count < 2)
                {
                    _logger.LogWarning($"Job {jobExecutionId}: Product {productId} is not valid for discovery (Not 360 or < 2 assets).");
                    return;
                }

                // 2. Fetch Asset Details
                var assetIds = product.Assets;
                var assets = await _context.Products
                    .Include(p => p.Connection)
                    .Where(p => assetIds.Contains(p.Id))
                    .ToListAsync();

                // 3. Extract Repos & Connection
                var repoIds = assets
                    .Select(p => p.RepositoryId)
                    .Where(r => !string.IsNullOrEmpty(r))
                    .ToList();

                var activeConnection = assets
                    .Where(p => p.Connection != null)
                    .Select(p => p.Connection)
                    .FirstOrDefault();

                // 4. Run Logic
                if (repoIds.Count > 1 && activeConnection != null)
                {
                    _logger.LogWarning(
                        "[REL-DIAG] Invoking discovery service for product {ProductId} with repositories: {RepositoryIds}",
                        productId,
                        string.Join(", ", repoIds));
                    await _discoveryService.DiscoverAndPersistRelationshipsAsync(repoIds, activeConnection);
                }
                else
                {
                    throw new Exception("Insufficient data: Need at least 2 repositories and 1 valid connection.");
                }
            });
        }

        // --- JOB 2: ONTOLOGY GENERATION ---
        [JobDisplayName("Generate Ontology: Product {1}")]
        public async Task RunOntologyGenerationAsync(long jobExecutionId, long productId)
        {
            await TrackJobAsync(jobExecutionId, async () =>
            {
                // 1. Fetch Data
                var product = await _context.Products.FindAsync(productId);
                if (product == null) throw new Exception($"Product {productId} not found.");

                // Get repo IDs again (cleanest to re-fetch to ensure freshness)
                var assets = await _context.Products
                    .Where(p => product.Assets.Contains(p.Id))
                    .ToListAsync();

                var repoIds = assets
                     .Select(p => p.RepositoryId)
                     .Where(r => !string.IsNullOrEmpty(r))
                     .ToList();

                // 2. Run Logic
                if (repoIds.Count > 1)
                {
                    await _ontologyService.GenerateAndPersistOntologyAsync(productId.ToString(), repoIds);
                }
            });
        }

        // --- JOB 3: GLOSSARY GENERATION (Legacy Port) ---
        //[JobDisplayName("Generate Glossary: Product {1}")]
        //public async Task RunGlossaryGenerationAsync(long jobExecutionId, long productId)
        //{
        //    await TrackJobAsync(jobExecutionId, async () =>
        //    {
        //        var product = await _context.Products.FindAsync(productId);
        //        if (product != null && product.Kit == "asset" && !string.IsNullOrEmpty(product.RepositoryId))
        //        {
        //            var tableId = $"Table/{product.RepositoryId}";
        //            var generatedMarkdown = await _repositoryService.GenerateBusinessGlossaryAsync(tableId);

        //            if (!string.IsNullOrWhiteSpace(generatedMarkdown) && !generatedMarkdown.StartsWith("# Error"))
        //            {
        //                product.Glossary = generatedMarkdown;
        //                await _context.SaveChangesAsync();
        //            }
        //        }
        //    });
        //}

        // --- JOB 3: GLOSSARY GENERATION (UPDATED to support 360 products) ---
        [JobDisplayName("Generate Glossary: Product {1}")]
        public async Task RunGlossaryGenerationAsync(long jobExecutionId, long productId)
        {
            await TrackJobAsync(jobExecutionId, async () =>
            {
                var product = await _context.Products.FindAsync(productId);
                if (product == null)
                {
                    _logger.LogWarning("Glossary generation job {JobId} failed: Product {ProductId} not found.", jobExecutionId, productId);
                    return; // Exit gracefully if the product was deleted before the job ran.
                }

                string generatedMarkdown = null;

                // --- Logic Branching based on Product Kit ---

                // A. Handle 'asset' type products (single table)
                if (product.Kit == "asset" && !string.IsNullOrEmpty(product.RepositoryId))
                {
                    var tableId = $"Table/{product.RepositoryId}";
                    generatedMarkdown = await _repositoryService.GenerateBusinessGlossaryAsync(tableId);
                }
                // B. Handle '360' type products (multiple tables)
                else if (product.Kit == "360" && product.Assets != null && product.Assets.Any())
                {
                    // 1. Fetch the constituent asset products to get their repository IDs
                    var assets = await _context.Products
                        .Where(p => product.Assets.Contains(p.Id))
                        .ToListAsync();

                    // 2. Extract the valid repository IDs and format them as full Arango Table IDs
                    var tableIds = assets
                        .Where(a => !string.IsNullOrEmpty(a.RepositoryId))
                        .Select(a => $"Table/{a.RepositoryId}")
                        .ToList();

                    if (tableIds.Any())
                    {
                        // 3. Call the new service method designed for 360 products
                        _logger.LogInformation("Generating 360 glossary for Product {ProductId} using {TableCount} tables.", productId, tableIds.Count);
                        generatedMarkdown = await _repositoryService.GenerateProduct360GlossaryAsync(product.Name, tableIds);
                    }
                    else
                    {
                        _logger.LogWarning("Glossary generation for 360 Product {ProductId} skipped: None of its assets are linked to a data repository.", productId);
                    }
                }

                // --- Common logic to save the generated glossary ---
                if (!string.IsNullOrWhiteSpace(generatedMarkdown) && !generatedMarkdown.StartsWith("# Error"))
                {
                    // never overwrite a glossary a person edited or certified: keep the new one as a suggested update
                    var gov = product.GlossaryGovernance;
                    var replaced = GlossaryRules.AiGenerated(gov, generatedMarkdown, string.IsNullOrWhiteSpace(product.Glossary), "Product tables changed");
                    if (replaced) product.Glossary = generatedMarkdown;
                    product.GlossaryGovernance = gov;
                    await _context.SaveChangesAsync();
                    _logger.LogInformation(replaced ? "Generated and saved glossary for Product {ProductId}." : "Glossary for Product {ProductId} is owned by a person: kept the AI version as a suggested update.", productId);
                }
                else if (generatedMarkdown != null) // Log any errors returned from the generator
                {
                    _logger.LogWarning("Glossary generation for Product {ProductId} returned an error or was empty.", productId);
                }
            });
        }

        // --- HELPER: TRACKING ---
        private async Task TrackJobAsync(long jobExecutionId, Func<Task> action)
        {
            var job = await _context.JobExecutions.FindAsync(jobExecutionId);
            if (job == null) return;

            try
            {
                job.Status = JobStatus.Running;
                job.StartedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();

                await action();

                job.Status = JobStatus.Succeeded;
                job.FinishedAt = DateTime.UtcNow;
                job.DurationMs = (long)(DateTime.UtcNow - job.StartedAt.Value).TotalMilliseconds;
            }
            catch (Exception ex)
            {
                job.Status = JobStatus.Failed;
                job.Error = ex.Message;
                _logger.LogError(ex, "Job {JobId} failed", jobExecutionId);
                throw; // Retry
            }
            finally
            {
                job.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                if (job.ParentJobId is long parentId)
                    await RollUpParentAsync(parentId);
            }
        }

        /// <summary>
        /// Keeps a grouping parent (e.g. a bulk glossary batch) in step with its children:
        /// Running while any child is queued/running, then Failed if any child failed, else Succeeded,
        /// spanning first start to last finish.
        /// </summary>
        private async Task RollUpParentAsync(long parentId)
        {
            var parent = await _context.JobExecutions.FindAsync(parentId);
            if (parent == null) return;
            var children = await _context.JobExecutions.AsNoTracking().Where(j => j.ParentJobId == parentId).ToListAsync();
            if (children.Count == 0) return;

            var started = children.Where(c => c.StartedAt != null).Select(c => c.StartedAt).Min();
            parent.StartedAt ??= started;
            if (children.Any(c => c.Status is JobStatus.Queued or JobStatus.Running))
            {
                parent.Status = JobStatus.Running;
                parent.FinishedAt = null;
            }
            else
            {
                var failed = children.Count(c => c.Status == JobStatus.Failed);
                parent.Status = failed > 0 ? JobStatus.Failed : JobStatus.Succeeded;
                parent.Error = failed > 0 ? $"{failed} of {children.Count} products failed." : null;
                parent.FinishedAt = children.Where(c => c.FinishedAt != null).Select(c => c.FinishedAt).Max();
                if (parent.StartedAt != null && parent.FinishedAt != null)
                    parent.DurationMs = (long)(parent.FinishedAt.Value - parent.StartedAt.Value).TotalMilliseconds;
            }
            parent.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }
    }
}